#:property PublishAot=false
#:property JsonSerializerIsReflectionEnabledByDefault=false

using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;

if (args.Length == 1 && args[0] is "--help" or "-h")
{
    Console.WriteLine("Usage: multikino <search|check> [query.json]");
    Console.WriteLine("Read the JSON request from stdin when a file is omitted.");
    return 0;
}

try
{
    if (args.Length is < 1 or > 2 || args[0] is not ("search" or "check"))
        throw new LookupException("Use search or check, followed by an optional JSON file path.");

    using var input = args.Length == 2 ? File.OpenRead(args[1]) : Console.OpenStandardInput();
    var query = await JsonSerializer.DeserializeAsync(input, LookupJson.Default.Query)
        ?? throw new LookupException("The request must be a JSON object.");
    var operation = args[0];
    query.Validate(operation);
    using var website = new MultikinoApi();
    var lookup = new Lookup(website, DateTimeOffset.UtcNow);
    var result = operation == "search" ? await lookup.Search(query) : await lookup.Check(query);
    Console.WriteLine(result.ResponseJson);
    return result.ExitCode;
}
catch (Exception error) when (Lookup.IsLookupFailure(error) || error is IOException or UnauthorizedAccessException)
{
    var failure = new RequestFailure("failed", [new Issue("request", null, error.Message)]);
    Console.WriteLine(JsonSerializer.Serialize(failure, LookupJson.Default.RequestFailure));
    return 1;
}

static class Wire
{
    public static readonly Uri Site = new("https://www.multikino.pl");
    public static string Escape(string value) => Uri.EscapeDataString(value);
}

sealed class MultikinoApi : IDisposable
{
    private readonly HttpClient _http = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        MaxConnectionsPerServer = 4
    }) { BaseAddress = Wire.Site, Timeout = TimeSpan.FromSeconds(15) };
    private readonly SemaphoreSlim _slots = new(4);
    private readonly object _guestLock = new();
    private Task? _guest;

    public MultikinoApi() => _http.DefaultRequestHeaders.Accept.ParseAdd("application/json");

    public async Task<T> Get<T>(string path, JsonTypeInfo<ApiEnvelope<T>> model)
    {
        var guest = GuestSession();
        await guest;
        using var response = await Read(path);
        if (response.StatusCode != HttpStatusCode.Unauthorized)
            return await Decode(response, path, model);

        await GuestSession(guest);
        using var retry = await Read(path);
        return await Decode(retry, path, model);
    }

    private Task GuestSession(Task? rejected = null)
    {
        lock (_guestLock)
        {
            if (ReferenceEquals(_guest, rejected))
                _guest = Authenticate();
            return _guest!;
        }
    }

    private async Task Authenticate()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/microservice/auth/token");
        request.Headers.Add("Origin", Wire.Site.GetLeftPart(UriPartial.Authority));
        using var response = await _http.SendAsync(request);
        _ = await Decode(response, "/auth/token", LookupJson.Default.GuestEnvelope);
    }

    private async Task<HttpResponseMessage> Read(string path)
    {
        await _slots.WaitAsync();
        try { return await _http.GetAsync("/api/microservice" + path); }
        finally { _slots.Release(); }
    }

    private static async Task<T> Decode<T>(HttpResponseMessage response, string path, JsonTypeInfo<ApiEnvelope<T>> model)
    {
        if (!response.IsSuccessStatusCode)
            throw new LookupException($"Multikino returned HTTP {(int)response.StatusCode} for {path}.");
        var envelope = await response.Content.ReadFromJsonAsync(model);
        if (envelope is not { ResponseCode: 0, Result: { } result }
            || result is JsonElement { ValueKind: JsonValueKind.Null or JsonValueKind.Undefined })
            throw new LookupException($"Multikino did not return usable data for {path} (code {envelope?.ResponseCode}).");
        return result;
    }

    public void Dispose()
    {
        _http.Dispose();
        _slots.Dispose();
    }
}

sealed class Lookup(MultikinoApi website, DateTimeOffset now)
{
    private const string TimeZone = "Europe/Warsaw";
    private readonly TimeZoneInfo _warsaw = TimeZoneInfo.FindSystemTimeZoneById(TimeZone);

    public async Task<CommandResult> Search(Query query)
    {
        var anchor = query.BookingUrl is null ? BookingLink.TryParse(query.Film) : BookingLink.Parse(query.BookingUrl);
        var filmSelector = Values.FilmSelector(query.Film) ?? anchor?.FilmId
            ?? throw new LookupException("Provide a film title, film link, film ID, or screening booking link.");
        var cinemaSelector = Values.CinemaSelector(query.Cinema) ?? anchor?.CinemaId ?? Values.CinemaFromLink(query.Film);
        if (cinemaSelector is null && string.IsNullOrWhiteSpace(query.City))
            throw new LookupException("Provide a city or cinema, or use a link that identifies the cinema.");

        var venuesTask = website.Get("/showings/cinemas", LookupJson.Default.CinemaEnvelope);
        var filmsTask = website.Get("/showings/films", LookupJson.Default.FilmEnvelope);
        await Task.WhenAll(venuesTask, filmsTask);

        var film = Pick(
            (await filmsTask).Where(item => !string.IsNullOrWhiteSpace(item.FilmId)),
            filmSelector, "film", item => item.FilmTitle,
            item => [item.FilmId, item.FilmTitle, item.OriginalTitle, Values.FilmSelector(item.FilmUrl)]);
        var venues = (await venuesTask).SelectMany(group => group.Cinemas ?? [])
            .Where(item => !string.IsNullOrWhiteSpace(item.CinemaId) && Values.InCity(item, query.City))
            .DistinctBy(item => item.CinemaId).ToArray();
        if (cinemaSelector is not null)
            venues = [Pick(venues, cinemaSelector, "cinema", item => item.FullName,
                item => [item.CinemaId, item.CinemaName, item.FullName, Values.CinemaFromLink(item.WhatsOnUrl)])];
        if (venues.Length == 0)
            throw new LookupException($"No Multikino cinema matched city '{query.City}'.");

        var dates = await Task.WhenAll(venues.Select(cinema => Read("published dates", cinema.CinemaId, async () =>
        {
            var days = await website.Get(
                $"/showings/showingDates?cinemaId={Wire.Escape(cinema.CinemaId)}&filmId={Wire.Escape(film.FilmId)}",
                LookupJson.Default.ShowingDayEnvelope);
            return new PublishedDays(cinema, days.Where(day => day.HasShowings)
                .Select(day => Values.DatePart(day.ShowingDate)).Distinct().Order().ToArray());
        })));
        var plans = dates.Select(result => result.Value).OfType<PublishedDays>().ToArray();
        var publishedThrough = plans.SelectMany(plan => plan.Days).Order().LastOrDefault();

        // A screening after midnight can be filed under the previous cinema business date.
        var businessFrom = query.DateFrom?.DayNumber > 0 ? query.DateFrom.Value.AddDays(-1) : query.DateFrom;
        var groups = await Task.WhenAll(plans.SelectMany(plan => plan.Days
            .Where(day => day >= businessFrom.GetValueOrDefault(DateOnly.MinValue)
                && day <= query.DateTo.GetValueOrDefault(DateOnly.MaxValue))
            .Select(day => Read("screenings", $"{plan.Cinema.CinemaId}/{day:yyyy-MM-dd}", async () =>
            {
                var sessions = await website.Get(
                    $"/showings/cinemas/{Wire.Escape(plan.Cinema.CinemaId)}/films/{Wire.Escape(film.FilmId)}/showingGroups?showingDate={day:yyyy-MM-dd}",
                    LookupJson.Default.ShowingGroupEnvelope);
                return new DailyProgram(plan.Cinema, sessions.SelectMany(group => group.Sessions ?? []).ToArray());
            }))));
        var issues = dates.Select(result => result.Issue).Concat(groups.Select(result => result.Issue))
            .OfType<Issue>().ToList();
        var candidates = ReadScreenings(groups.Select(group => group.Value).OfType<DailyProgram>(), film, issues)
            .DistinctBy(item => (item.CinemaId, item.SessionId))
            .Where(item => MatchesSchedule(item, query)).ToArray();
        var mapsChecked = 0;
        var matches = candidates;
        if (query.WantsSeats)
        {
            var maps = await Task.WhenAll(candidates.Where(item => item.Bookable).Select(item =>
                Read("seat map", item.BookingUrl, async () =>
                {
                    var map = await ReadMap(item.CinemaId, item.SessionId);
                    var assessment = SeatRules.Assess(map, query.Seats ?? new SeatFilter(), query.MaxPricePerSeat);
                    return new InspectedScreening(item with { Seating = assessment.Offers }, assessment.Problems);
                })));
            var inspected = maps.Select(result => result.Value).OfType<InspectedScreening>().ToArray();
            mapsChecked = inspected.Length;
            issues.AddRange(maps.Select(result => result.Issue).OfType<Issue>());
            issues.AddRange(inspected.SelectMany(item => item.Problems.Select(message =>
                new Issue("seat map", item.Screening.BookingUrl, message))));
            matches = inspected.Select(item => item.Screening)
                .Where(item => item.Seating is { Length: > 0 }).ToArray();
        }

        var sorted = Values.Same(query.Sort, "cheapest")
            ? matches.OrderBy(item => item.Seating!.Min(zone => zone.PricePerSeatGrosz ?? int.MaxValue))
                .ThenBy(item => item.StartsAt)
            : matches.OrderBy(item => item.StartsAt);
        var verified = groups.Any(result => result.Value is not null)
            || (groups.Length == 0 && plans.Length > 0);
        var data = new SearchData(
            film,
            venues.Select(item => new VenueResult(item.CinemaId, item.FullName, item.WhatsOnUrl)).ToArray(),
            publishedThrough == default ? null : publishedThrough,
            candidates.Length, mapsChecked, sorted.Take(query.Limit ?? matches.Length).ToArray());
        return Output(issues, verified, matches.Length, data, LookupJson.Default.SearchResponse);
    }

    public async Task<CommandResult> Check(Query query)
    {
        var link = BookingLink.Parse(query.BookingUrl);
        var detailTask = Read("screening", link.Url, () => website.Get(
            $"/showings/cinemas/{Wire.Escape(link.CinemaId)}/showings/{Wire.Escape(link.SessionId)}",
            LookupJson.Default.SessionEnvelope));
        var mapTask = Read("seat map", link.Url, () => ReadMap(link.CinemaId, link.SessionId));
        await Task.WhenAll(detailTask, mapTask);
        var detail = await detailTask;
        var map = await mapTask;
        var issues = new[] { detail.Issue, map.Issue }.OfType<Issue>().ToList();
        if (detail.Value is not { } session)
            return Output(issues, false, 0, new CheckData(), LookupJson.Default.CheckResponse);
        if (!Values.Same(session.FilmId, link.FilmId) || !Values.Same(session.VenueCode, link.CinemaId))
            throw new LookupException("The screening details did not match the film and cinema in the booking link.");

        var screening = MakeScreening(session, link.SessionId, link.FilmId, session.Title,
            link.CinemaId, session.VenueName, session.VenueCurrency, session.Url ?? link.Url);
        var labels = query.SeatLabels ?? [];
        var filter = query.Seats ?? new SeatFilter();
        var seats = map.Value is { } seatMap ? SeatRules.Positions(seatMap) : null;
        ExactSelection? selection = null;
        var matched = false;
        if (map.Value is { } verifiedMap)
        {
            if (labels.Length > 0)
            {
                selection = SeatRules.InspectSelection(verifiedMap, seats!, labels, filter, query.MaxPricePerSeat);
                issues.AddRange(selection.Problems.Select(message => new Issue("selected seats", link.Url, message)));
                matched = selection.Matches;
            }
            else
            {
                var assessment = SeatRules.Assess(verifiedMap, filter, query.MaxPricePerSeat);
                issues.AddRange(assessment.Problems.Select(message => new Issue("seat map", link.Url, message)));
                if (query.WantsSeats)
                    screening = screening with { Seating = assessment.Offers };
                matched = assessment.Offers.Length > 0;
            }
        }

        var zones = map.Value?.AreaCategories?.Select(zone => new ZoneResult(
            zone.AreaName, SeatRules.Price(zone), zone.IsSoldOut,
            seats?.Count(seat => seat.ZoneCode == zone.AreaCategoryCode && seat.StatusCode == 0))).ToArray();
        var layout = query.IncludeLayout && seats is not null
            ? new LayoutResult(map.Value!.SeatingData?.ScreenLabel, seats)
            : null;
        var data = new CheckData(
            screening,
            zones, selection?.Seats, selection?.Missing, selection?.Available, selection?.Together,
            map.Value?.SingleSeatRule?.UseSingleSeatRule, layout);
        return Output(issues, true, screening.Bookable && matched ? 1 : 0, data, LookupJson.Default.CheckResponse);
    }

    private IEnumerable<Screening> ReadScreenings(IEnumerable<DailyProgram> programs, Film film, List<Issue> issues)
    {
        foreach (var program in programs)
        {
            foreach (var session in program.Sessions)
            {
                Screening item;
                try
                {
                    item = MakeScreening(session, session.SessionId, film.FilmId, film.FilmTitle,
                        program.Cinema.CinemaId, program.Cinema.FullName, program.Cinema.VenueCurrency, session.BookingUrl);
                }
                catch (LookupException error)
                {
                    issues.Add(new Issue("screening", $"{program.Cinema.CinemaId}/{session.SessionId}", error.Message));
                    continue;
                }
                yield return item;
            }
        }
    }

    private async Task<SeatMap> ReadMap(string cinema, string session)
    {
        var map = await website.Get($"/booking/Session/{Wire.Escape(cinema)}/{Wire.Escape(session)}/seats",
            LookupJson.Default.SeatMapEnvelope);
        if (map.SeatRows is null || map.AreaCategories is null)
            throw new LookupException("Multikino did not return both seat rows and seat categories.");
        return map;
    }

    private bool MatchesSchedule(Screening item, Query query)
    {
        if (item.StartsAt <= now)
            return false;
        var local = TimeZoneInfo.ConvertTime(item.StartsAt, _warsaw);
        var day = DateOnly.FromDateTime(local.DateTime);
        return (query.DateFrom is null || day >= query.DateFrom)
            && (query.DateTo is null || day <= query.DateTo)
            && (query.TimeWindows is not { Length: > 0 } || query.TimeWindows.Any(window => window.Matches(local)))
            && Values.HasAttribute(item.Tags, query.Format)
            && Values.HasAttribute(item.Tags, query.ScreenType)
            && Values.HasAttribute(item.Tags, Values.LanguageTag(query.LanguageVersion));
    }

    private Screening MakeScreening(Session session, string? id, string filmId, string? title,
        string cinemaId, string? cinema, string? currency, string? bookingUrl)
    {
        if (string.IsNullOrWhiteSpace(id) || !Values.IsOffsetTime(session.ShowTimeWithTimeZone)
            || !DateTimeOffset.TryParse(session.ShowTimeWithTimeZone, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var startsAt))
            throw new LookupException("Multikino returned a screening without a usable ID or start time.");
        var bookable = session.IsBookingAvailable != false && session.IsBookingClosed != true && session.IsSoldOut != true;
        if (bookable && string.IsNullOrWhiteSpace(bookingUrl))
            throw new LookupException("Multikino did not return a booking link for the bookable screening.");
        var tags = (session.Attributes ?? []).Select(attribute => Values.First(attribute.ShortName, attribute.Name, attribute.Value))
            .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return new Screening(id, filmId, title, cinemaId, cinema, session.ScreenName, startsAt,
            Values.EndTime(session.EndTime, startsAt, _warsaw), tags,
            bookable, currency, string.IsNullOrWhiteSpace(bookingUrl) ? null : Values.AbsoluteLink(bookingUrl));
    }

    private static T Pick<T>(IEnumerable<T> items, string selector, string kind, Func<T, string?> display,
        Func<T, string?[]> aliases)
    {
        var normalized = Values.Normalize(selector);
        if (normalized.Length == 0)
            throw new LookupException($"Provide a {kind} name, ID, or Multikino link.");
        var candidates = items.Where(item => aliases(item).Any(alias => Values.Normalize(alias) == normalized)).ToArray();
        if (candidates.Length == 0)
            candidates = items.Where(item => aliases(item).Any(alias =>
                Values.Normalize(alias).Contains(normalized, StringComparison.Ordinal))).ToArray();
        return candidates.Length switch
        {
            1 => candidates[0],
            0 => throw new LookupException($"No {kind} matched '{selector}'."),
            _ => throw new LookupException($"'{selector}' matched multiple {kind} entries: {string.Join(", ", candidates.Take(8).Select(display))}.")
        };
    }

    private static async Task<Attempt<T>> Read<T>(string stage, string? scope, Func<Task<T>> action) where T : class
    {
        try { return new(await action(), null); }
        catch (Exception error) when (IsLookupFailure(error))
        {
            return new(null, new Issue(stage, scope, error.Message));
        }
    }

    private static CommandResult Output<T>(List<Issue> issues, bool verified, int count, T data,
        JsonTypeInfo<LookupResponse<T>> model)
    {
        var status = issues.Count == 0 ? (count == 0 ? "no_match" : "ok") : (verified ? "partial" : "failed");
        var response = new LookupResponse<T>(status, DateTimeOffset.UtcNow, TimeZone, count, data, issues);
        return new(JsonSerializer.Serialize(response, model), status == "failed" ? 1 : 0);
    }

    public static bool IsLookupFailure(Exception error) =>
        error is LookupException or HttpRequestException or JsonException or OperationCanceledException;
}

static class SeatRules
{
    public static SeatAssessment Assess(SeatMap map, SeatFilter filter, decimal? maxPrice)
    {
        var offers = new List<ZoneOffer>();
        var problems = new List<string>();
        foreach (var zone in map.AreaCategories!)
        {
            if (filter.Zone is not null && !Values.Same(filter.Zone, zone.AreaName))
                continue;
            var free = (map.SeatRows ?? []).SelectMany(row => row.Columns ?? []).OfType<Seat>()
                .Where(seat => seat.AreaCategoryCode == zone.AreaCategoryCode && seat.SeatStatus == 0)
                .OrderBy(seat => seat.RowIndex).ThenBy(seat => seat.ColumnIndex).ToArray();
            if (zone.IsSoldOut && free.Length > 0)
            {
                problems.Add($"The sold-out flag conflicts with available seats in zone '{zone.AreaName}'.");
                continue;
            }
            if (free.Length < filter.Count)
                continue;
            var groups = MatchingGroups(free, filter.Count, filter.Together);
            if (groups.Length == 0)
                continue;
            var price = Price(zone);
            if (maxPrice is { } max && (price is null || price / 100m > max))
            {
                if (price is null)
                    problems.Add($"Multikino did not list a price for zone '{zone.AreaName}'.");
                continue;
            }
            offers.Add(new(zone.AreaName, free.Length, groups, price,
                price is { } grosz ? (long)grosz * filter.Count : null));
        }
        return new(offers.ToArray(), problems.ToArray());
    }

    public static ExactSelection InspectSelection(SeatMap map, SeatInfo[] seats, string[] labels, SeatFilter filter, decimal? maxPrice)
    {
        var chosen = seats.Where(seat => labels.Any(label => Values.Same(label, seat.Label))).ToArray();
        var missing = labels.Where(label => !chosen.Any(seat => Values.Same(label, seat.Label))).ToArray();
        var unambiguous = missing.Length == 0 && chosen.Length == labels.Length;
        bool? together = unambiguous && labels.Length > 1 ? Together(chosen) : null;
        var zones = map.AreaCategories!.ToLookup(zone => zone.AreaCategoryCode);
        var problems = new List<string>();
        bool? available = unambiguous && chosen.All(seat => seat.StatusCode == 0);
        if (available == true && chosen.Any(seat => zones[seat.ZoneCode].Any(zone => zone.IsSoldOut)))
        {
            problems.Add("A requested seat is marked free but its zone is marked sold out.");
            available = null;
        }
        var matches = available == true && labels.Length >= filter.Count
            && (!filter.Together || labels.Length == 1 || together == true)
            && chosen.All(seat => filter.Zone is null || Values.Same(seat.Zone, filter.Zone));
        if (matches && maxPrice is { } max)
        {
            var prices = chosen.Select(seat => zones[seat.ZoneCode].Select(Price).FirstOrDefault()).ToArray();
            if (prices.Any(price => price is null))
                problems.Add("Multikino did not list a price for every requested seat.");
            matches = prices.All(price => price is { } grosz && grosz / 100m <= max);
        }
        return new(chosen, missing, available, together, matches, problems.ToArray());
    }

    private static string[][] MatchingGroups(Seat[] free, int count, bool together)
    {
        if (!together || count == 1)
            return [free.Take(count).Select(seat => seat.Name).ToArray()];
        var groups = new List<string[]>();
        for (var start = 0; start <= free.Length - count; start++)
        {
            var block = free.AsSpan(start, count);
            var first = block[0];
            var last = block[^1];
            if (first.RowIndex == last.RowIndex && first.AreaNumber == last.AreaNumber
                && Enumerable.Range(start + 1, count - 1).All(index =>
                    free[index].AreaNumber == first.AreaNumber && free[index].ColumnIndex == first.ColumnIndex + index - start))
                groups.Add(block.ToArray().Select(seat => seat.Name).ToArray());
        }
        return groups.ToArray();
    }

    public static SeatInfo[] Positions(SeatMap map)
    {
        var zones = map.AreaCategories!.GroupBy(zone => zone.AreaCategoryCode).ToDictionary(group => group.Key, group => group.First().AreaName);
        return map.SeatRows!.SelectMany(row => (row.Columns ?? []).OfType<Seat>().Select(seat => new SeatInfo(
            seat.Name, row.RowLabel, seat.RowIndex, seat.ColumnIndex, seat.AreaNumber, seat.AreaCategoryCode,
            zones.GetValueOrDefault(seat.AreaCategoryCode), seat.SeatStatus,
            seat.SeatStatus switch { 0 => "available", 1 => "sold", 4 => "reserved", _ => "special_or_unavailable" },
            seat.SofaSeatCount))).ToArray();
    }

    public static bool Together(SeatInfo[] seats)
    {
        var ordered = seats.OrderBy(seat => seat.ColumnIndex).ToArray();
        var first = ordered[0];
        return ordered.Select((seat, index) => seat.RowIndex == first.RowIndex && seat.AreaNumber == first.AreaNumber
            && seat.ColumnIndex == first.ColumnIndex + index).All(match => match);
    }

    public static int? Price(AreaCategory zone) => zone.AreaMainPriceInCents > 0 ? zone.AreaMainPriceInCents : null;
}

static class Values
{
    public static string Normalize(string? value) => Regex.Replace(
        new string((value ?? "").ToLowerInvariant().Replace('ł', 'l').Normalize(NormalizationForm.FormD)
            .Where(character => CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark).ToArray()),
        @"[^\p{L}\d]+", " ").Trim();
    public static bool Same(string? left, string? right) => Normalize(left) == Normalize(right);
    public static string? First(params string?[] values) => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim();
    public static DateOnly DatePart(string value) => value is { Length: >= 10 }
        && DateOnly.TryParseExact(value[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day : throw new LookupException("Multikino returned an unreadable showing date.");
    public static bool InCity(Cinema item, string? city)
    {
        if (string.IsNullOrWhiteSpace(city))
            return true;
        var name = Normalize(city);
        if (name == "warsaw")
            name = "warszawa";
        var venue = Normalize(item.FullName ?? item.CinemaName);
        return venue == name || venue.StartsWith(name + " ", StringComparison.Ordinal);
    }
    public static string? FilmSelector(string? input)
    {
        if (BookingLink.TryParse(input) is { } booking)
            return booking.FilmId;
        if (WebsiteLink(input) is not { } uri)
            return First(input);
        var parts = Segments(uri);
        var index = Array.FindIndex(parts, part => part is "filmy" or "film");
        return index >= 0 && index + 1 < parts.Length ? parts[index + 1] : null;
    }
    public static string? CinemaSelector(string? input) => BookingLink.TryParse(input)?.CinemaId
        ?? CinemaFromLink(input) ?? First(input);
    public static string? CinemaFromLink(string? input) =>
        WebsiteLink(input) is { } uri && Segments(uri) is [("repertuar" or "cinema"), var slug, ..] ? slug : null;
    public static string[] Segments(Uri uri) => uri.AbsolutePath.Trim('/').Split('/').Select(Uri.UnescapeDataString).ToArray();
    public static Uri? WebsiteLink(string? input)
    {
        if (input is null || !input.Contains("://", StringComparison.Ordinal))
            return null;
        if (!Uri.TryCreate(input, UriKind.Absolute, out var uri) || uri.Scheme != "https"
            || uri.Host is not ("www.multikino.pl" or "multikino.pl")
            || !uri.IsDefaultPort || uri.UserInfo.Length != 0)
            throw new LookupException("Use a link on https://www.multikino.pl.");
        return uri;
    }
    public static string AbsoluteLink(string input)
    {
        if (!Uri.TryCreate(Wire.Site, input, out var uri))
            throw new LookupException("Multikino returned an invalid booking link.");
        return WebsiteLink(uri.AbsoluteUri)?.AbsoluteUri
            ?? throw new LookupException("Multikino returned an invalid booking link.");
    }
    public static bool IsOffsetTime(string? input) => input is not null && Regex.IsMatch(input, @"(?:Z|[+-]\d\d:\d\d)$");
    public static DateTimeOffset? EndTime(string? value, DateTimeOffset start, TimeZoneInfo zone)
    {
        if (!DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time))
            return null;
        if (IsOffsetTime(value))
            return DateTimeOffset.Parse(value!, CultureInfo.InvariantCulture);
        if (zone.IsInvalidTime(time))
            return null;
        var offset = zone.IsAmbiguousTime(time) ? start.Offset : zone.GetUtcOffset(time);
        return new DateTimeOffset(time, offset);
    }
    public static string? LanguageTag(string? language) => Normalize(language) switch
    {
        "subtitles" or "subtitled" => "NAPISY",
        "dubbed" or "dub" => "DUBBING",
        _ => language
    };
    public static bool HasAttribute(string[] attributes, string? value) =>
        string.IsNullOrWhiteSpace(value) || attributes.Any(attribute => Same(attribute, value));
}

sealed record BookingLink(string CinemaId, string FilmId, string SessionId, string Url)
{
    public static BookingLink Parse(string? input) => TryParse(input)
        ?? throw new LookupException("Provide a Multikino booking link with cinema, film, and screening IDs.");
    public static BookingLink? TryParse(string? input)
    {
        if (Values.WebsiteLink(input) is not { } uri
            || Values.Segments(uri) is not [var route, var subroute, var cinema, var film, var session]
            || (route, subroute) is not (("rezerwacja-biletow", "podsumowanie") or ("book-tickets", "summary"))
            || !Regex.IsMatch(cinema, @"^[0-9]+$") || !Regex.IsMatch(film, @"^[A-Za-z0-9]+$")
            || !Regex.IsMatch(session, @"^[0-9]+$"))
            return null;
        return new(cinema, film, session, uri.GetLeftPart(UriPartial.Path));
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
sealed record Query(string? Film = null, string? City = null, string? Cinema = null, string? BookingUrl = null,
    DateOnly? DateFrom = null, DateOnly? DateTo = null, TimeWindow[]? TimeWindows = null, SeatFilter? Seats = null,
    string? Format = null, string? LanguageVersion = null, string? ScreenType = null, decimal? MaxPricePerSeat = null,
    string? Sort = null, int? Limit = null, string[]? SeatLabels = null, bool IncludeLayout = false)
{
    [JsonIgnore]
    public bool WantsSeats => Seats is not null || MaxPricePerSeat is not null || Values.Same(Sort, "cheapest");

    public void Validate(string operation)
    {
        if (DateFrom > DateTo)
            throw new LookupException("dateFrom must be on or before dateTo.");
        if (Seats is { Count: < 1 } || Limit is < 1 || MaxPricePerSeat is < 0)
            throw new LookupException("seats.count and limit must be positive. maxPricePerSeat must be nonnegative.");
        if (Sort is not null && Values.Normalize(Sort) is not ("earliest" or "cheapest"))
            throw new LookupException("sort must be earliest or cheapest.");
        if (operation == "search" && (SeatLabels is not null || IncludeLayout))
            throw new LookupException("seatLabels and includeLayout are available for an exact screening check.");
        if (operation == "check" && (Values.First(Film, City, Cinema, Format, LanguageVersion, ScreenType, Sort) is not null
            || DateFrom is not null || DateTo is not null || TimeWindows is not null || Limit is not null))
            throw new LookupException("Use bookingUrl, seatLabels, seats, maxPricePerSeat, or includeLayout for an exact screening check.");
        if (SeatLabels is { } labels && (labels.Any(string.IsNullOrWhiteSpace)
            || labels.Select(Values.Normalize).Distinct().Count() != labels.Length))
            throw new LookupException("seatLabels must contain distinct, nonempty seat codes.");
        foreach (var window in TimeWindows ?? [])
            (window ?? throw new LookupException("A time window must be a JSON object.")).Validate();
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
sealed record TimeWindow(string[]? Days = null, string? From = null, string? Until = null)
{
    private static readonly string[] DayNames = ["sun", "mon", "tue", "wed", "thu", "fri", "sat"];
    public void Validate()
    {
        if (Days is not null && (Days.Length == 0 || Days.Any(day => !DayNames.Contains(day, StringComparer.OrdinalIgnoreCase))))
            throw new LookupException("Time-window days must use sun, mon, tue, wed, thu, fri, or sat.");
        if ((From is not null && !IsTime(From)) || (Until is not null && Until != "24:00" && !IsTime(Until))
            || string.CompareOrdinal(From ?? "00:00", Until ?? "24:00") >= 0)
            throw new LookupException("Use same-day time windows with HH:mm, an inclusive from, and an exclusive until.");
    }
    public bool Matches(DateTimeOffset local)
    {
        var time = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        return (Days is null || Days.Contains(DayNames[(int)local.DayOfWeek], StringComparer.OrdinalIgnoreCase))
            && string.CompareOrdinal(time, From ?? "00:00") >= 0 && string.CompareOrdinal(time, Until ?? "24:00") < 0;
    }
    private static bool IsTime(string value) => Regex.IsMatch(value, @"^(?:[01][0-9]|2[0-3]):[0-5][0-9]$");
}

sealed class LookupException(string message) : Exception(message);
sealed record CommandResult(string ResponseJson, int ExitCode);
sealed record RequestFailure(string Status, Issue[] Issues);
sealed record LookupResponse<T>(string Status, DateTimeOffset CheckedAt, string TimeZone, int MatchCount,
    T Data, List<Issue> Issues);
sealed record SearchData(Film Film, VenueResult[] Cinemas, DateOnly? PublishedThrough, int ScreeningsChecked,
    int SeatMapsChecked, Screening[] Matches);
sealed record VenueResult(string Id, string? Name, string? Url);
sealed record CheckData(Screening? Screening = null, ZoneResult[]? Zones = null, SeatInfo[]? RequestedSeats = null,
    string[]? MissingSeats = null, bool? RequestedSeatsAvailable = null, bool? RequestedSeatsTogether = null,
    bool? SingleSeatRule = null, LayoutResult? Layout = null);
sealed record ZoneResult(string Name, int? PricePerSeatGrosz, bool IsSoldOut, int? AvailableCount);
sealed record LayoutResult(string? ScreenLabel, SeatInfo[] Seats);
sealed record Issue(string Stage, string? Scope, string Message);
sealed record Attempt<T>(T? Value, Issue? Issue) where T : class;
sealed record ApiEnvelope<T>(int? ResponseCode, T? Result);
sealed record CinemaGroup(Cinema[]? Cinemas);
sealed record Cinema(string CinemaId, string? CinemaName, string? FullName, string? WhatsOnUrl, string? VenueCurrency);
sealed record Film(string FilmId, string? FilmTitle, string? OriginalTitle, string? FilmUrl);
sealed record ShowingDay(string ShowingDate, bool HasShowings);
sealed record PublishedDays(Cinema Cinema, DateOnly[] Days);
sealed record ShowingGroup(Session[]? Sessions);
sealed record DailyProgram(Cinema Cinema, Session[] Sessions);
sealed record Session(string? SessionId, string? FilmId, string? Title, string? VenueCode, string? VenueName,
    string? VenueCurrency, string? ScreenName, string? ShowTimeWithTimeZone, string? EndTime, string? BookingUrl,
    string? Url, bool? IsBookingAvailable, bool? IsBookingClosed, bool? IsSoldOut, SessionAttribute[]? Attributes);
sealed record SessionAttribute(string? ShortName, string? Name, string? Value);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
sealed record SeatFilter(string? Zone = null, int Count = 1, bool Together = false);
sealed record SeatMap(SeatingData? SeatingData, SeatRow[]? SeatRows, AreaCategory[]? AreaCategories, SingleSeatRule? SingleSeatRule);
sealed record SeatingData(string? ScreenLabel);
sealed record SingleSeatRule(bool UseSingleSeatRule);
sealed record SeatRow(string? RowLabel, Seat?[]? Columns);
sealed record AreaCategory([property: JsonRequired] string AreaCategoryCode, [property: JsonRequired] string AreaName,
    int? AreaMainPriceInCents, bool IsSoldOut);
sealed record Seat([property: JsonRequired] string Name, [property: JsonRequired] int RowIndex,
    [property: JsonRequired] int ColumnIndex, [property: JsonRequired] int AreaNumber,
    [property: JsonRequired] string AreaCategoryCode, [property: JsonRequired] int SeatStatus, int SofaSeatCount);
sealed record SeatInfo(string Label, string? Row, int RowIndex, int ColumnIndex, int AreaNumber, string ZoneCode, string? Zone,
    int StatusCode, string Status, int SofaSeatCount);
sealed record ZoneOffer(string Zone, int AvailableCount, string[][] MatchingGroups, int? PricePerSeatGrosz, long? GroupSubtotalGrosz);
sealed record SeatAssessment(ZoneOffer[] Offers, string[] Problems);
sealed record InspectedScreening(Screening Screening, string[] Problems);
sealed record ExactSelection(SeatInfo[] Seats, string[] Missing, bool? Available, bool? Together, bool Matches, string[] Problems);
sealed record Screening(string SessionId, string FilmId, string? FilmTitle, string CinemaId, string? CinemaName, string? Screen,
    DateTimeOffset StartsAt, DateTimeOffset? EndsAt, string[] Tags, bool Bookable, string? Currency, string? BookingUrl,
    ZoneOffer[]? Seating = null);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(Query))]
[JsonSerializable(typeof(RequestFailure))]
[JsonSerializable(typeof(LookupResponse<SearchData>), TypeInfoPropertyName = "SearchResponse")]
[JsonSerializable(typeof(LookupResponse<CheckData>), TypeInfoPropertyName = "CheckResponse")]
[JsonSerializable(typeof(ApiEnvelope<JsonElement>), TypeInfoPropertyName = "GuestEnvelope")]
[JsonSerializable(typeof(ApiEnvelope<CinemaGroup[]>), TypeInfoPropertyName = "CinemaEnvelope")]
[JsonSerializable(typeof(ApiEnvelope<Film[]>), TypeInfoPropertyName = "FilmEnvelope")]
[JsonSerializable(typeof(ApiEnvelope<ShowingDay[]>), TypeInfoPropertyName = "ShowingDayEnvelope")]
[JsonSerializable(typeof(ApiEnvelope<ShowingGroup[]>), TypeInfoPropertyName = "ShowingGroupEnvelope")]
[JsonSerializable(typeof(ApiEnvelope<Session>), TypeInfoPropertyName = "SessionEnvelope")]
[JsonSerializable(typeof(ApiEnvelope<SeatMap>), TypeInfoPropertyName = "SeatMapEnvelope")]
sealed partial class LookupJson : JsonSerializerContext;
