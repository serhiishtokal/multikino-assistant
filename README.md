# Multikino Assistant

Find screenings, check adjacent seats, and understand seat zones, screen formats, and prices at Multikino. Multikino Assistant is an independent plugin for Codex and Claude Code.

The shared lookup script needs the **.NET 10 SDK or newer** and access to `www.multikino.pl`. It reads the public website's showtime and seat-map data using a short-lived guest session. Booking links take users to Multikino to choose seats and buy tickets.

## Install

### Codex

```sh
codex plugin marketplace add serhiishtokal/multikino-assistant
codex plugin add multikino-assistant@multikino-assistant
```

Start a new Codex chat to use the installed skills, or install the plugin from the `Multikino Assistant` marketplace in the Codex desktop app.

### Claude Code

```sh
claude plugin marketplace add serhiishtokal/multikino-assistant
claude plugin install multikino-assistant@multikino-assistant
```

Start a new Claude Code session. Use `/multikino-assistant:multikino-screenings` or `/multikino-assistant:multikino-guide` to invoke a skill by name.

## Skills

| Skill | Example |
|---|---|
| `multikino-screenings` | Find two Ultra Lux seats together for Diuna at Warsaw Targówek. Weekdays from 14:00, weekends anytime. |
| `multikino-guide` | Compare H1–H2 with H11–H12 for this screening and explain the seat type and price. |

You can provide a film or screening link from Multikino. The screenings skill returns showtimes, confirmed seat groups, listed prices, the check time, and booking links. The guide skill uses the seat map and official venue information when you ask for more detail.

See [lookup commands and request fields](plugins/multikino/references/lookup.md) to run the C# script directly or inspect the HTTP requests it uses.
