# Lookup commands and fields

Both Multikino Assistant skills use the file-based C# script at `scripts/multikino.cs`. It runs with the .NET 10 SDK or newer and returns JSON. Use a request file or pass UTF-8 JSON on stdin.

```sh
dotnet run --file "<plugin root>/scripts/multikino.cs" --verbosity quiet -- search request.json
dotnet run --file "<plugin root>/scripts/multikino.cs" --verbosity quiet -- check request.json
```

## Search

| Field | Meaning |
|---|---|
| `film` | Multikino title, film link, or ID. A booking link or `bookingUrl` can supply the film. |
| `city`, `cinema` | City selects its venues. Cinema selects a venue by name, ID, or Multikino venue link. A venue-specific film link or booking link can supply the cinema. |
| `dateFrom`, `dateTo` | Optional inclusive local dates in `YYYY-MM-DD`. The site supplies the available range. |
| `timeWindows` | Optional list of allowed windows. A screening can match any window. Each window takes `days` (`mon` through `sun`), inclusive `from`, and exclusive `until`. Omitted days mean every day. Omitted bounds mean start or end of day. Use two windows for a time range that crosses midnight. |
| `seats` | Optional `zone` name, `count` (default 1), and `together` (default false). Group searches use seats in the same zone. |
| `format`, `languageVersion`, `screenType` | Optional advertised tags, for example `2D`, `subtitles`, and `Infinity Vision`. `subtitles` and `dubbing` also match the Polish tags. |
| `maxPricePerSeat` | Optional ceiling for the listed price in PLN. |
| `sort`, `limit` | `earliest` by default or `cheapest`. Omit `limit` for all matches. The total match count is calculated before applying the limit. |

Example request for a subtitled screening and two adjacent Ultra Lux seats:

```json
{
  "film": "Diuna: Część Trzecia",
  "city": "Warszawa",
  "cinema": "Targówek",
  "timeWindows": [
    { "days": ["mon", "tue", "wed", "thu", "fri"], "from": "14:00" },
    { "days": ["sat", "sun"] }
  ],
  "seats": { "zone": "Ultra Lux", "count": 2, "together": true },
  "format": "2D",
  "languageVersion": "subtitles",
  "limit": 5
}
```

## Exact screening check

Pass `bookingUrl`. Use `seatLabels` to inspect exact seat codes. Use `seats` and `maxPricePerSeat` when looking for a qualifying group or validating the requested seats. Set `includeLayout` when an explanation needs every seat position.

```json
{
  "bookingUrl": "https://www.multikino.pl/rezerwacja-biletow/podsumowanie/0024/HO00002571/121997",
  "seatLabels": ["H11", "H12"],
  "includeLayout": false
}
```

## Response

The envelope contains `status` (`ok`, `no_match`, `partial`, or `failed`), `checkedAt`, `timeZone`, `matchCount`, `data`, and `issues`. Request validation failures return `failed` and `issues` with exit code 1. Treat partial result counts as confirmed minima.

Search results are in `data.matches`. The response includes the film, checked venues, published calendar end where available, and screening and seat-map counts. A screening includes its film, cinema and session IDs, local start and end timestamps with UTC offsets, screen, site tags, bookability, currency, and booking URL.

With seat filters, `seating` includes offers by zone. Each offer has `availableCount`, `matchingGroups`, and any listed `pricePerSeatGrosz` and `groupSubtotalGrosz`. For requests without adjacency, `matchingGroups` provides one example group per qualifying zone. For adjacent groups, it lists the eligible consecutive groups, which can overlap. Use the price in grosz divided by 100 for display in PLN.

An exact check returns `data.screening`, zone prices and counts, requested-seat statuses, missing seat codes, the single-seat rule when supplied, and optional layout data. Layout positions supply row, column, area, zone and raw seat status. They support relative location within a row. A consecutive group uses the same row and area. An available seat has raw status 0.

## Website requests

The script uses the Multikino website service at `https://www.multikino.pl/api/microservice`. It creates a guest session and shares its cookies within the process.

| Method and path | Data |
|---|---|
| `POST /auth/token` | Guest session |
| `GET /showings/cinemas` | Cinema IDs and venue URLs |
| `GET /showings/films` | Film IDs and film URLs |
| `GET /showings/showingDates?cinemaId={id}&filmId={id}` | Published dates |
| `GET /showings/cinemas/{id}/films/{id}/showingGroups?showingDate={date}` | Screening groups |
| `GET /showings/cinemas/{id}/showings/{sessionId}` | Exact screening details |
| `GET /booking/Session/{id}/{sessionId}/seats` | Seat categories, prices, and map |
