# Multikino Assistant

Find screenings, check adjacent seats, and understand seat zones, screen formats, and prices at Multikino. Multikino Assistant is an independent plugin for Codex and Claude Code.

The plugin bundles the lookup executable for Windows, macOS, and glibc-based Linux (Ubuntu 22.04 or compatible), each on x64 and ARM64. It runs in local Codex and Claude Code sessions with the operating system's standard HTTPS and globalization libraries. The lookup queries `www.multikino.pl` directly using a short-lived guest session. Booking links take users to Multikino to choose seats and buy tickets.

## Install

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

## Example prompts

Paste a film or booking link into your chat for questions about a specific screening.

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

### Find a screening

The `multikino-screenings` skill returns showtimes, confirmed seats, prices, and booking links.

- "Find the earliest showing of Diuna: Część Trzecia with two Ultra Lux seats together at Warsaw Targówek. Weekdays from 14:00, weekends anytime."
- "What are the cheapest two seats together in Warsaw this weekend for Avengers: Doomsday with subtitles? Give me the total for two and the booking link."

See [lookup commands and request fields](plugins/multikino/references/lookup.md) to run the bundled executable directly or inspect the HTTP requests it uses.

## Updating the lookup

The [native lookup workflow](.github/workflows/build-lookup.yml) builds and tests the executables from the shared C# source. When releasing an update, copy each workflow artifact into `plugins/multikino/bin/<artifact-name>/`. Preserve the executable bit on Linux and macOS binaries and update both plugin manifests to the same version. The bundled .NET runtime components have accompanying [license and third-party notices](plugins/multikino/notices/).
