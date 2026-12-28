# ADR-0008: Google Calendar integration

- **Status:** Accepted
- **Date:** 2026-12-28

## Context

NEXUS shows a user's Google calendars beside its own and lets them change events there. This is the first integration with another provider, and the first work that runs without a request: a background sync, and notifications that Google posts with no signed-in user. It holds a long-lived credential for another service, and it can change data that NEXUS does not own. The session cookie is `SameSite=Strict`, so it is not sent when Google redirects the browser back. There is no hosted deployment, and the Data Protection keys are not persisted.

## Decision

**Connection**

- The OAuth authorisation code flow with PKCE, for one Google account for each user, with the scopes `calendar.calendarlist.readonly` and `calendar.events` and no others. Both or nothing.
- The callback is anonymous, saves nothing and redirects to calendar settings. The signed-in page finishes the connection with an ordinary request, which must match a short-lived state cookie. The session cookie is unchanged.
- Only the refresh token is stored, encrypted with AES-256-GCM under a key from configuration, never from the database. Each row names its key, and the ciphertext is bound to its owner and purpose.

**Data**

- Google is the source of truth for its events. Chosen calendars are mirrored into the same tables as NEXUS events, marked with their origin.
- Text from Google is stored as plain text. Of an event's guests, only their number is kept.

**Ownership without a request**

- Exactly two queries read past the ownership filter: which accounts are due for a sync, and whose a notification is, matching both the channel identifier and a hash of its secret. Both return identifiers only and write nothing.
- Whatever is then done for an account is done in a scope that acts for its owner, through the ordinary filter and save checks. Only the sync runner says whom a scope acts for, and a request's user always comes from its claims.

**Reading**

- Polling every five minutes, with sync tokens, a full read once a day, and a lease on the account so that two runs never overlap.
- Google's notifications are an addition, off unless a public `https` address is configured. Polling continues beside them.

**Writing**

- A change is saved in NEXUS and queued in an outbox in one transaction, and sent by the background sync.
- NEXUS chooses the identifier of a new event, so that a repeated create is recognised. An update sends only the changed fields. No write makes Google send anyone a message (`sendUpdates=none`).
- An event is read before it is changed or deleted. When both sides changed it, the later change wins, and the user is told which was replaced.
- A calendar is changed only when the user's role in Google allows it and the user has not turned it off.

## Alternatives considered

- **Data Protection for the token:** rejected while its keys are not persisted, since a restart would make the token unreadable.
- **A `SameSite=Lax` session cookie, or finishing in the callback:** rejected. It would weaken the session, or write data for an unauthenticated request.
- **A background context that sees every user's rows:** rejected. One mistake in it would cross accounts.
- **A signed notification secret that carries the account:** it needs no cross-user lookup, but cannot check a notification against the channel that was opened.
- **Calling Google during the user's request:** rejected. A change would fail or wait when Google is slow or unreachable.
- **Writing whole events:** rejected. Fields that NEXUS does not know would be lost.
- **Keeping guests' names:** rejected. It would store other people's details for a list that Google already shows.

## Consequences

- Each installation needs its own Google OAuth client and a token key, and the key must be kept apart from database backups. A lost key means connecting again.
- While the Google app is in Testing status, a connection has to be renewed every seven days.
- A change shows in Google a few seconds after it is saved, and a change made in Google shows within five minutes, or sooner with notifications. Sync runs only while the API is running.
- "Later" compares Google's time with NEXUS's, so two changes within a few seconds of each other can be ordered wrongly.
- A series whose rule NEXUS cannot describe is read only here, apart from deleting it whole.
- A second account or provider adds rows and a client, but no change to the ownership rules.
- Any further query that reads past the ownership filter is a new decision. An architecture test holds the list to these two.
