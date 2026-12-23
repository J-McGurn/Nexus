# Google Calendar setup

NEXUS can show the calendars of one Google account beside its own, and change their events where you let it. Each installation uses its own Google OAuth client, so this has to be set up once, by the person who runs it. Without it NEXUS works as usual, and calendar settings say that Google is not set up.

## What NEXUS asks Google for

| Scope | Why |
|---|---|
| `https://www.googleapis.com/auth/calendar.calendarlist.readonly` | To list the account's calendars, so that some can be chosen |
| `https://www.googleapis.com/auth/calendar.events` | To read the events of the chosen calendars, and to create, change and delete events there when you do so in NEXUS |

Both must be granted, or nothing is connected.

A chosen calendar that you own or can write to may be changed from NEXUS as soon as you choose it. Untick **Let NEXUS change events** in calendar settings to keep it read only. Changes made in NEXUS send nobody a message from Google. Try it first with a test account or a test calendar.

## In the Google Cloud console

1. Create a project, and enable the **Google Calendar API** for it.
2. Configure the OAuth consent screen as an **External** app in **Testing** status, add the two scopes above, and add your own Google account as a test user.
3. Create an **OAuth client ID** of type **Web application**, with this authorised redirect URI:

   ```text
   http://localhost:5173/api/v1/calendar/google/callback
   ```

While an app is in Testing status, Google ends a connection after seven days. NEXUS then says that Google needs to be connected again. Publishing the app, and Google's verification of it, are Google's processes and are outside this repository.

## Configure NEXUS

Run these from the repository root. All of them are stored in user secrets, outside the repository. Never put a client secret or a key in a committed file.

```powershell
dotnet user-secrets set "Google:Calendar:ClientId" "<client id>" --project src/backend/Nexus.Api
```

```powershell
dotnet user-secrets set "Google:Calendar:ClientSecret" "<client secret>" --project src/backend/Nexus.Api
```

```powershell
dotnet user-secrets set "Google:Calendar:RedirectUri" "http://localhost:5173/api/v1/calendar/google/callback" --project src/backend/Nexus.Api
```

The token Google gives is encrypted before it is stored, with a 256-bit key that is not in the database. Make one:

```powershell
$key = New-Object byte[] 32; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($key); dotnet user-secrets set "Calendar:TokenKeys:Keys:k1" ([Convert]::ToBase64String($key)) --project src/backend/Nexus.Api
```

```powershell
dotnet user-secrets set "Calendar:TokenKeys:Current" "k1" --project src/backend/Nexus.Api
```

The three `Google:Calendar` settings are given together or not at all, and every configured key must be 32 bytes in base64, or the API does not start. Restart the API after changing them.

Apply the migrations (see [Backend development](backend-development.md)), run the API and the frontend, open `http://localhost:5173/calendar/settings` and choose **Connect Google Calendar**. Use that address, not the API's own port: the redirect URI, the session and the cookie of the connection belong to it.

## Keys

- **Keep the key apart from database backups.** A backup holds the encrypted token, and the key is what reads it.
- **Replacing the key:** add a new one as `Calendar:TokenKeys:Keys:k2`, set `Calendar:TokenKeys:Current` to `k2`, and keep `k1` until the next sync has run. The stored token is then encrypted under the new key, and `k1` can be removed.
- **A lost key** cannot be recovered. NEXUS says that Google needs to be connected again, and connecting again stores a new token.

## Disconnecting

**Disconnect Google** in calendar settings withdraws the grant at Google and removes the account, its calendars and their events from NEXUS. Nothing at Google is changed. If Google cannot be reached, the local data is removed all the same, and the grant can be removed in the Google account's security settings.

## Without a Google account

The tests use a fake of Google's APIs, written from their documentation. They make no network calls and need none of the settings above.
