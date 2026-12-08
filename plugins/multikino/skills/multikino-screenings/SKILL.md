---
name: multikino-screenings
description: Find Multikino showtimes, locate available seats or adjacent seat groups, and recheck seats for a specific Multikino booking link. Use for seanse, showtimes, wolne miejsca, Ultra Lux availability, or screening searches by city, cinema, film, and hours.
---

# Multikino screenings

Use the bundled lookup executable described in [Lookup commands and fields](../../references/lookup.md). Resolve paths from this installed skill's directory.

- Use `search` for cinema, film, hours, and seat filters. A booking link can supply the film and cinema for a search for alternatives.
- Use `check` for one exact booking link. Pass `seatLabels` to verify named seats. Use the same booking link from an earlier result when the user asks for a refresh.
- Carry forward the user's established location, hours, and seat requirements when they change a filter. Ask for clarification when a title or cinema is ambiguous and the conversation leaves the selection open.
- Use `timeWindows` for weekday and weekend hours. Express “two seats together” as a count of two with `together: true`. Request a price ceiling only when the user gives one.

Summarize the film, active filters, match count, and check time in Warsaw. Give the earliest five results by default and honor requests for all matches or a different sort. Include local start and end, cinema and screen, advertised version, matching seat groups, listed price per seat, and the direct booking link. Mark price and seat details as unavailable for fields the site did not provide.

A `no_match` result means the checked search found zero matches. For `partial` or `failed` results, report the verified information and identify the unverified films, dates, or screenings from `issues`. An offered adjacent group reflects the live seat map at the check time. If the single-seat rule applies, the checkout page validates the final selection.

Provide booking links so users can continue in Multikino. Use host browser controls to open links when the user explicitly asks and those controls are available.
