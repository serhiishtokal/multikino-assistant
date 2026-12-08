# Multikino Assistant

Find Multikino screenings with available seats that match your plans. Multikino Assistant is an independent plugin for Codex and Claude Code.

## Find screenings

The `multikino-screenings` skill finds showtimes for a film in your city or at a specific cinema. Filter by dates, weekday and weekend hours, screening format, subtitles or dubbing, and ticket price. Ask for seats in a zone such as Ultra Lux or for a group of seats together.

Results include local showtimes, the cinema and screen, and direct booking links when available. When you ask for seats, the skill checks the live seat map and reports matching seat numbers, listed prices, and when it checked. Paste a film or booking link into your chat to start a search or recheck a screening.

### Example prompts

- "Find the earliest showing of Diuna: Część Trzecia with two Ultra Lux seats together at Warsaw Targówek. Weekdays from 14:00, weekends anytime."
- "What are the cheapest two seats together in Warsaw this weekend for Avengers: Doomsday with subtitles? Give me the total for two and the booking link."
- "Recheck this screening. Are there still two Ultra Lux seats together?"

## Install

The plugin bundles the lookup executable for Windows, macOS, and glibc-based Linux (Ubuntu 22.04 or compatible), each on x64 and ARM64. It runs in local Codex and Claude Code sessions with the operating system's standard HTTPS and globalization libraries. The lookup queries `www.multikino.pl` directly using a short-lived guest session.

### Codex

1. In Codex, open **Plugins** and choose **Add custom marketplace**.
2. Paste `https://github.com/serhiishtokal/multikino-assistant`.
3. Install **Multikino Assistant** from the marketplace and start a local chat.

The Codex CLI supports the same marketplace:

```sh
codex plugin marketplace add https://github.com/serhiishtokal/multikino-assistant
codex plugin add multikino-assistant@multikino-assistant
```

Codex needs Git available to add a GitHub marketplace. The plugin includes its lookup, so the marketplace install is all you need to run it.

### Claude Code

```sh
claude plugin marketplace add https://github.com/serhiishtokal/multikino-assistant
claude plugin install multikino-assistant@multikino-assistant
```

Start a new Claude Code session. Use `/multikino-assistant:multikino-screenings` or `/multikino-assistant:multikino-guide` to invoke a skill by name.

## Seat and screening guide

The `multikino-guide` skill helps you compare seats, understand prices, and interpret the labels you see on a Multikino booking page.

### Seats and prices

The `multikino-guide` skill uses the seat map and Multikino's venue information.

- "What's the difference between VIP, Lux, and Ultra Lux at Multikino Warszawa G City Targówek? Which seats recline, and which have a footrest or a table?"
- "Are H11 and H12 still free and next to each other? How close are they to the center of the row, and what would I pay for both?"
- "This cinema has Standard, VIP, and Lux zones. Do the zones have different chairs, or am I paying for a different position in the room?"

### Screening labels

The `multikino-guide` skill checks what the labels mean for the screening and venue you choose.

- "The booking page shows `INFINITY VISION` and `Projektor laserowy`. What does each label tell me about the room or projection? What would I notice compared with a regular showing?"
- "What's the difference between `SUPERHIT` and `MEGAHIT` at this cinema? Check the current price list. Is there a surcharge if I use a voucher?"
- "One screening says `NAPISY`, another says `DUBBING`, and another says `NAPISY ANGIELSKIE`. Which one has the original audio, and what language are the subtitles in?"
- "Does the `3D` ticket include glasses? Can I bring the pair I kept from my last visit?"

See [lookup commands and request fields](plugins/multikino/references/lookup.md) to run the bundled executable directly or inspect the HTTP requests it uses.

## Updating the lookup

The [native lookup workflow](.github/workflows/build-lookup.yml) builds and tests the executables from the shared C# source. When releasing an update, copy each workflow artifact into `plugins/multikino/bin/<artifact-name>/`. Preserve the executable bit on Linux and macOS binaries and update both plugin manifests to the same version. The bundled .NET runtime components have accompanying [license and third-party notices](plugins/multikino/notices/).
