# ADR-0007: Repeating events

- **Status:** Accepted
- **Date:** 2026-12-23

## Context

Calendar events can repeat daily, weekly, monthly or yearly, and a user can change, move or delete one occurrence, that one and the following, or all of them. A series may have no end. Occurrences have a time of day in a zone, so daylight saving time changes the instant but not the time on the clock. External calendars, when they are added, describe repeating events with the RFC 5545 rules and with instances identified by their original start.

## Decision

**Storage**

- A series is one row, holding its first occurrence and an RFC 5545 `RRULE`. An occurrence that was changed or deleted on its own is a further row, `confirmed` or `cancelled`, that names the series and the occurrence's **original start**: its date and time in the series' zone as the rule gives it. No other occurrence is stored.
- The original start, not a UTC instant, names an occurrence, so that a change of clocks does not change which one is meant.
- An occurrence's row holds its own copy of the text and times. A field it had not changed follows a change to the series.

**Rules**

- NEXUS writes a subset of RFC 5545: every 1 to 99 days, weeks, months or years; chosen weekdays; a day of the month, the first to fourth weekday or the last weekday; ending never or with `UNTIL`.
- A number of occurrences is turned into the `UNTIL` of the last one when the series is saved.
- The start date is the first occurrence and must be a day the rule includes. A month or year without the day is skipped.

**Expansion**

- Dates are expanded by **Ical.Net** (MIT licence), which brings NodaTime (Apache-2.0), behind `IRecurrenceExpander` in the Application layer. Only `Nexus.Infrastructure` references it.
- The library does calendar arithmetic only. The domain applies the time of day and zone, so that a series and a single event read the clocks by the same rule. An occurrence starts at the series' wall-clock time and lasts as long as the first.

**Changes**

- A change to a series names a scope: `occurrence`, `following` or `series`. `following` ends the series the day before and starts a new one.
- An occurrence's row survives a change while the series still has an occurrence at its original start. Otherwise it is reset, and the user is shown which occurrences that affects, and can cancel, before anything is saved. The server works this out by running the change without saving it.
- Every change to a series changes the series' row, so its `version` covers all its occurrences.
- **Deleting an event, or part of a series, requires the `version`**, so that something changed elsewhere is not deleted unseen. This differs from [ADR-0003](0003-module-conventions.md), where deletion takes none.

**API**

- A rule is a structured object, not rule text. The server writes the `RRULE`. Its shape is in the [technical architecture](../architecture/TECHNICAL-ARCHITECTURE.md) (section 12).

## Alternatives considered

- **A row for every occurrence:** rejected. A series without an end has no last row, and changing "this and following" would rewrite many.
- **Structured columns instead of the `RRULE`:** rejected. They cannot hold what external calendars return.
- **Our own expander:** rejected. The rules are easy to get subtly wrong, and external calendars use more of RFC 5545 than NEXUS writes.
- **Rule text in the API:** rejected. The server would have to parse and judge arbitrary rules from a client.
- **Letting the library handle time zones:** rejected. Its zone data is not the runtime's, and single events would follow a different rule from series.

## Consequences

- A range read expands every series that can reach the range. Daily and weekly series are counted from near the range, not from their start.
- Changing the time of day of a whole series resets every individually changed occurrence.
- After a split, the two series are unrelated: a later change to "all occurrences" applies to one of them.
- The browser expands the same subset to preview a rule. The two implementations are tested against one set of cases, and a change to the subset needs both.
- The number of occurrences a user typed is not kept, only the date it led to.
