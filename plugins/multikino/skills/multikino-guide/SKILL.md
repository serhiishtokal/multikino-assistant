---
name: multikino-guide
description: Explain Multikino seats, price zones, screening labels, and venue information. Use to compare VIP, Lux, Ultra Lux, or available seat pairs, explain Infinity Vision, SUPERHIT, MEGAHIT, or language and projection labels, or answer accessibility and pricing questions.
---

# Multikino guide

Answer the user's question and expand when they ask for more detail. Use the venue page for venue-specific facts. Follow its current price-list link when explaining fees, discounts, or surcharges.

- **Seats and layout.** Use `check` with the screening's booking link, `seatLabels` for named seats, or `includeLayout: true` for the whole hall map. Explain row and seat labels, physical adjacency, listed zone, and availability. Relative position comes from the map's row and column coordinates. Give front, back, aisle, or center advice only when the map has enough context. Label estimated positions and relate recommendations to the user's stated preference. Label the screen on a small layout diagram when confirmed.
- **Chairs and price zones.** Explain the seat hardware and advertised pricing zone as separate facts. At some cinemas, several pricing zones use the same chair type. Use the specific venue's published information when comparing comfort or accessibility.
- **Screening version.** Explain advertised tags such as `NAPISY`, `DUBBING`, `2D`, and `3D`. Use official information for branded projection formats and price classes. Give an exact spoken or subtitle language when the listing specifies it.
- **Pricing labels and vouchers.** For tags such as `SUPERHIT` and `MEGAHIT`, check the cinema's current price list and any voucher conditions the user provides. Explain which listed price or surcharge applies to the screening.
- **Price and availability.** Use the live seat map for the listed price and the subtotal for the requested group. Identify verified fees separately from any price still to be confirmed at checkout. Recheck the map for current availability and give its timestamp. Use precise statuses for unavailable, reserved, and sold seats when the data supports them.
- **Venue questions.** Use the cinema's own page for accessibility, wheelchair spaces, companion seats, parking, and other visitor information. For seat selection, distinguish a wheelchair space from a chair and use the exact map or venue description to identify it.

Use the bundled executable in [Lookup commands and fields](../../references/lookup.md) for specific screenings. Resolve paths from this installed skill's directory.

Official references to consult as relevant:

- [Multikino Ultra Lux chairs](https://www.multikino.pl/swiat-multikina/ultra-lux)
- [Multikino Lux chairs](https://www.multikino.pl/swiat-multikina/lux)
- [Multikino VIP chairs](https://www.multikino.pl/swiat-multikina/vip)
- [Multikino cinema formats](https://www.multikino.pl/swiat-multikina)
- [Warszawa G City Targówek venue and current price list](https://www.multikino.pl/repertuar/warszawa-g-city-targowek/teraz-gramy)
