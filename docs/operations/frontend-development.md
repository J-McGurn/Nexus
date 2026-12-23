# Frontend development

The frontend is a React and TypeScript single-page application built with Vite, in `src/frontend/`. Run all commands below from that folder:

```powershell
Set-Location src/frontend
```

## Prerequisites

- Node.js 22.18 or later, with npm. `.npmrc` sets `engine-strict`, so installation fails on an older Node.
- To use the API from the running application, the backend and the local database. See [Backend development](backend-development.md) and [Local database](local-database.md).

## Install

```powershell
npm ci
```

`package-lock.json` is committed. Use `npm install` only when changing dependencies. `.npmrc` sets `save-exact`, so versions are recorded without a range.

## Run

```powershell
npm run dev
```

The application is served at `http://localhost:5173`. Start the backend first so that API calls succeed.

The browser only calls relative `/api/...` paths. Vite forwards them to the backend, so no CORS configuration is needed. The target is `http://localhost:5012`, the backend's launch profile. To use another backend address, set `NEXUS_API_URL` before starting Vite:

```powershell
$env:NEXUS_API_URL = 'http://localhost:5012'
```

The proxy also applies to `npm run preview`, which serves the production build from `dist/`.

## Scripts

| Script | Purpose |
|---|---|
| `npm run dev` | Development server with the API proxy |
| `npm run build` | Type-check, then build to `dist/` |
| `npm run preview` | Serve the production build |
| `npm run typecheck` | TypeScript project check |
| `npm run lint` | ESLint, including React Hooks and accessibility rules |
| `npm run format` | Format with Prettier |
| `npm run format:check` | Check formatting without changing files |
| `npm test` | Run the Vitest tests once |
| `npm run e2e` | Build the application, serve it, and run the Playwright tests in Chrome, with the API stubbed |
| `npm run e2e:integration` | Run the Playwright journeys against the real API and an isolated database (see End-to-end tests) |

Before opening a pull request, run `typecheck`, `lint`, `format:check`, `test` and `build`. Run `e2e` too when changing the shell, the design system, focus behaviour, or colours, and `e2e:integration` when changing authentication, the API client, the preferences, projects, tasks, notes or the calendar.

## Structure

```text
src/
├── main.tsx              entry point: StrictMode and BrowserRouter
├── app/                  route table, application shell, primary navigation and appearance dialog
├── pages/                one component per route
├── features/             one folder per feature: auth, calendar, dashboard, notes, preferences, projects, system-status, tasks
├── shared/               dates, list parameters in the address, sign-out and account-change guards and the page announcement hook
├── shared/api/           typed HTTP client, antiforgery token, the loading hook, paging and parsing
├── shared/appearance/    theme and accent colour: provider, hook, browser storage and save queue
├── shared/ui/            design system components (see Design system below)
├── styles/               design tokens and global styles
└── test/                 test setup, the axe-core audit helper and shared test helpers
```

End-to-end tests are outside `src/`, in `e2e/`, with the Playwright configurations in `playwright.config.ts` and `playwright.integration.config.ts`.

Routes are `/sign-in` and `/register` (open to everyone), and `/` (home), `/tasks`, `/tasks/:taskId`, `/notes`, `/notes/:noteId`, `/projects`, `/projects/:projectId`, `/calendar`, `/calendar/settings` and `*` (not found), which need a signed-in user. An anonymous visitor to a protected route is sent to `/sign-in`, with the page they asked for in `returnTo`, and is brought back to it after signing in. The shell provides a skip link, a header with the brand, a menu button, the Appearance button and the Account button, a primary navigation (`nav` named "Primary") and a `main` landmark.

## Application shell

On screens 48rem wide or more, the navigation is a sticky sidebar beside the content, under a sticky header. On narrower screens the sidebar is hidden and the header's Menu button (`aria-expanded`, `aria-controls`) opens it over the content. The menu closes on Escape, with focus returned to the Menu button, on any navigation (following a link, the brand link, or browser back and forward), on a click outside it, and when keyboard focus moves into the page content, which the open menu covers.

After a client-side navigation to a different path, focus moves to the `main` landmark, so that assistive technology announces the new page and the next Tab press continues from there. Notes counts as one page: choosing another note changes the address and leaves focus where it is. Focus does not move on the first page load, and the skip link works as before.

Navigation items are listed in `app/navigation.ts`: Home, Tasks, Notes, Projects and Calendar. The current page is marked with `aria-current`, and a module's entry is also current on the pages of its records.

## Home page

The home page (`features/dashboard`) shows a greeting for the local time of day (morning from 05:00, afternoon from 12:00, evening from 18:00) and today's date. Below it is a fixed grid of cards: the system status card and a link card for Tasks, Notes, Projects and Calendar. The grid is a plain list in code. The widget registry, per-user layout and rearranging are **Not yet implemented**.

## Accounts

The `auth` feature (`src/features/auth`) holds the authentication state. `AuthProvider` asks `GET /api/v1/me` who is signed in, and `useAuth()` returns the state (`loading`, `error`, `anonymous` with a reason, or `authenticated` with the user) and the actions `signIn`, `register`, `signOut` and `retry`. The session is an HTTP-only cookie that script cannot read, so the frontend stores no token, identifier or session value, and the browser does the rest. `RequireAuth` guards the routes inside it. `SignInPage` and `RegisterPage` share `AuthForm`, `AccountMenu` is in the shell's header, and `returnTo.ts` checks the page to return to (a path within the application only).

When any request that needs a session is answered `401`, the API client tells `AuthProvider`, which becomes anonymous with the reason "expired", and the protected routes send the user to sign in with a notice. A `401` that is the result of the request itself (a wrong password) is not treated that way.

Password fields never have a `maxlength` attribute, and the length rules (12 to 128 characters) are in `passwordPolicy.ts`. The forms send the password exactly as typed.

### Appearance and accounts

`AppearanceProvider` (in `shared/appearance`) keeps the theme and accent, and `AccountAppearanceProvider` (in `features/preferences`) tells it who is signed in, so that the shared code does not depend on the auth feature.

| Who | Where the choice is kept |
|---|---|
| An anonymous visitor | The browser, under `nexus.appearance`. The device appearance |
| A signed-in user | The account, through `GET` and `PUT /api/v1/me/preferences`. The account is the authority |

After sign-in the account's preferences are loaded once and applied. If the account has none, the device appearance is adopted and saved to it. A change is applied at once and saved to the account, and a quick series of changes is coalesced so that the newest wins. A change made while the preferences are loading wins, for the parts that changed. The user's choice is cached in `nexus.appearance.account`, tagged with the account's identifier, so that the next page load paints without a flash. Signing out, or an ended session, removes that cache and returns to the device appearance, so the next person never starts from the previous user's choice. If the account cannot be reached, the appearance still works on this device, and the Appearance dialog says that the change was not saved to the account. The device appearance is never overwritten by an account's.

## API calls

Features call the backend through `shared/api/http.ts`:

- `getJson(path, parse, signal)` and `requestJson(method, path, { parse, body, signal })` accept only relative paths that start with `/api/`. `requestJson` supports `GET`, `POST`, `PUT` and `DELETE`, and sends the body as JSON.
- `parse` receives the untrusted response body and must throw if its shape is wrong. This keeps API types checked at runtime.
- Failures are reported as `ApiError`. A Problem Details response contributes its `detail`, or its `title`, its `code` and its field errors. `status` is `null` when the API could not be reached.
- Unsafe methods carry an antiforgery token (`shared/api/antiforgery.ts`). The token is fetched when first needed, kept in memory only, forgotten after signing in and out, and, if the server rejects it, replaced and the request repeated once.
- `setUnauthorizedHandler` registers the one function that is told when a request that needs a session gets `401`. A request whose `401` is its own result passes `handleUnauthorized: false`.

Every data-backed view handles loading, success and error states. A feature keeps its types, response parsers and calls in `api.ts`, and loads with `useApiResource` (`shared/api/useApiResource.ts`):

```ts
const { state, lastValue, reload, refresh } = useApiResource(key, load);
```

- `key` names what is loaded, for example the list request as text. A new key starts a new load and aborts the previous one. `load` is given an `AbortSignal`, and may be a new function on every render.
- `state` is `loading`, `success` with a value, or `error` with a message and HTTP status. Loading is derived: it lasts until the stored answer belongs to the current key.
- `reload` loads again and shows loading, for a retry. `refresh` loads again and keeps the content, after a change, so that focus is not lost. If a refresh fails, the content stays and `refreshError` says why, for `StaleNotice` to show with a way to try again. A 404 is the exception: the record is gone, so the state is that error.
- `lastValue` is the last value loaded for any key, which keeps paging controls in place while the next page loads.
- There is no cache. Changes are plain `async` calls with their own pending state.

The system-status feature predates the hook and has its own.

### Projects and tasks

List filters, search, sort and page are read from the query string and written with `shared/listParams.ts`. A value that is not one of the allowed ones falls back to the default, and changing anything but the page returns to page 1. A page past the end gives way to the last page.

`shared/dates.ts` handles task and project dates, which are `YYYY-MM-DD` text: `localToday()` reads the local date parts (never `toISOString()`, which is the UTC date), and it is called for each request that needs it, so that a page left open past midnight does not ask about yesterday.

The task form offers active projects and the task's current project, even if that is archived or not among the first 200 by name, so that saving never takes a task out of its project. When there are more than 200, the form and the filter say that only the first 200 are listed.

The project page's tabs (`?tab=`) are Overview, Board, Tasks, Notes and Timeline. The Notes tab lists the notes whose effective project is this one, from the note tree. The Tasks tab and the Tasks page are the same component, `TaskBrowser`. Columns are a list of definitions, so that the table can be changed without rewriting it.

What is being typed in a task's comments is kept by `TaskActivity`, so that changing between its tabs does not lose it. An edit keeps the version of the comment it started from: if the comment has changed since, the newer text is shown beside the edit, which cannot be saved over it.

A task's status changes only through `MoveControls` or by dragging a card on the board. Both use the `moves` that came with the task, and neither decides for itself what is allowed. Dragging is a shortcut: every move is also on a button.

The full task page is inside the application shell, with breadcrumbs above the task's title. `app/FocusOnNavigation.tsx` moves focus to the new page's `main` after any navigation.

On the Tasks page, project pages, the task page and Notes, a confirmation of a change (a task created, saved or moved, a comment added, a project archived, a note or folder moved or deleted) goes to a visually hidden `role="status"` region, so it is announced but not shown: what changed is already on the page. A message is shown when the page gives no other sign, such as the link copied by Share, a problem, a card dropped on a column it cannot move to, or a new task that the filters or page leave out of the table. The Projects page shows its messages.

### Notes

The `notes` feature is loaded on demand, because the editor is the largest part of the application (the build reports that its chunk is over 500 kB). What it holds:

| File | Responsibility |
|---|---|
| `NotesPage.tsx` | The two panels, tabs, dialogs and tree actions |
| `treeModel.ts` | Pure functions over the tree: order, visible rows, drop and keyboard targets. No recursion |
| `NoteTree.tsx` | The ARIA tree, its keys and drag and drop |
| `noteSession.ts`, `sessionStore.ts` | One open note and its saving. Kept outside the components, so that leaving Notes loses nothing. Only the signed-in account saves: `AuthProvider` reports each change of account through `shared/signOutGuards.ts` |
| `storage.ts` | Open tabs, open folders and unsaved drafts, keyed by account |
| `editor/schema.ts` | The editor's schema, which is exactly what the server accepts, and what a paste is reduced to |

A change to the editor's schema needs the matching change to the server's `NoteContentDocument`, or saves are refused. A save that the user starts no other way is triggered by the session: components call `session.edit` and `session.flush`, and never the save request themselves.

### Calendar

The `calendar` feature is loaded on demand, and uses no calendar or date library: the grids are its own, drag and resize use `@dnd-kit/core`, and dates and zones use `Intl`. What it holds:

| File | Responsibility |
|---|---|
| `CalendarPage.tsx` | The toolbar, the period, what is shown, the dialogs and the drag context |
| `dates.ts` | Date arithmetic on `YYYY-MM-DD` text, and the conversion between instants and wall-clock times in a zone, by the same daylight saving rules as the server |
| `dragModel.ts` | What a move or resize means for each kind of entry. Drag and the keyboard both use it |
| `month.ts`, `timeGrid.ts` | Lanes for entries over several days, and columns for overlapping events |
| `recurrence.ts`, `recurrenceValues.ts`, `RecurrenceFieldset.tsx` | Repeat rules: the preview and description, and the editor's fields |
| `scope.ts`, `ScopeDialog.tsx` | Which occurrences a change is for, and the warning about those changed on their own |
| `views/` | The month grid, the week and day time grid, and one entry |
| `useCalendarChanges.ts` | Moves shown at once, sent one after another for each entry, and undone if refused; and calendar visibility and colour |
| `EventEditorDialog.tsx`, `EventDetailsDialog.tsx`, `CalendarSidebar.tsx`, `CalendarSettingsPage.tsx` | The dialogs, the sidebar and the time zone setting |
| `GoogleSettings.tsx`, `googleApi.ts`, `googleText.ts` | Connecting Google, choosing calendars and what NEXUS may change, sync now, notices and disconnect, and what is said about them |
| `storage.ts` | The view, date and sidebar choices kept per account, removed on sign-out |

A change to the daylight saving rule in `dates.ts` needs the matching change to `ZonedTime` on the server. The two test suites use the same cases. `recurrence.ts` expands rules for the preview only, and is tested against `tests/fixtures/recurrence-cases.json`, as the server is.

The colours of the calendars are eight presets in `styles/tokens.css` (`--color-cal-<name>-edge`, `-tint` and `-ink`), which the contrast test checks. Adding one also needs its name in the server's `CalendarColours` and a migration for the check constraint.

## Styling

Plain CSS. `styles/tokens.css` defines semantic tokens for colour, spacing, typography, radius, motion, elevation and layout. Components use token names, not raw values.

### Colour, theme and accent

Each colour token is declared once with `light-dark(light value, dark value)`. The value used depends on the colour scheme of the root element. By default it is the operating system setting. The `data-theme` attribute on `<html>` (`light` or `dark`) overrides it.

The accent colour is one group of tokens: `--color-accent`, `--color-accent-hover`, `--color-on-accent` and `--color-accent-subtle`. Blue is the default. The `data-accent` attribute (`teal`, `violet` or `rose`) replaces the whole group, so every accent has values for both schemes. To add a preset, add a `:root[data-accent='name']` rule in `tokens.css` and the name to `accents` in `shared/appearance/appearance.ts`. The contrast test covers it automatically.

`src/styles/tokens.contrast.test.ts` reads `tokens.css` and checks WCAG AA contrast for the text, border, focus and accent pairs in both schemes and for every accent: 4.5:1 for text, 3:1 for borders, focus rings and accent fills. It fails if a token change drops a pair below the limit. Keep colour values as six-digit hex inside `light-dark()` so that the test can read them.

`AppearanceProvider` (wrapped around the routes in `App`) holds the theme (`system`, `light` or `dark`) and the accent, and applies them to the root element before the browser paints. Where a choice is kept is described under Appearance and accounts above. Saved values are validated when read, and a missing, malformed or blocked storage falls back to the default. `useAppearance()` returns the current value, a setter, where the choice is kept (`device` or `account`) and whether the last save to the account failed. Users change it in the Appearance dialog, opened from the header.

### Design system

Shared components in `shared/ui/`. Each component imports its own stylesheet.

| Component | Purpose |
|---|---|
| `Button` | `primary` and `quiet` variants, with a disabled state. `type` defaults to `button`. |
| `Card` | A titled region, with an optional icon and an `aria-busy` state. |
| `Icon` | Decorative inline SVG icons, hidden from assistive technology. New icons are added to the path list in `Icon.tsx`; there is no icon library. |
| `TextField`, `TextArea`, `SelectField` | A native control with a visible label, an optional hint and an optional error. |
| `Checkbox` | A native checkbox with a label and optional hint. |
| `RadioGroup` | A `fieldset` of native radio buttons named by its legend. |
| `Dialog` | A modal built on the native `dialog` element. |
| `ConfirmDialog` | Confirmation of a destructive action, with focus starting on Cancel, a pending state and an error. |
| `FormAlert` | A problem announced with `role="alert"`, with an icon as well as colour. |
| `StaleNotice` | Says that the content may be out of date because a refresh failed, and offers to try again. |
| `SearchForm` | A `search` landmark with a labelled field, run on submit and clearable. |
| `Pagination` | Previous, Next and "Page X of Y". The buttons stay focusable at the ends, marked `aria-disabled`. |
| `StatusBadge` | A status in words, with an icon. |
| `ProgressBar` | A `progressbar` with its values, and the same information as text. |
| `DataTable` | A table built from column definitions, with headings that sort and `aria-sort`. Narrow screens scroll the table, not the page. |
| `Tabs` | A tab list with one panel, operated with the arrow keys, Home and End. |
| `EmptyState` | What to show where there is nothing to list, with an optional explanation and action. |
| `LoadingState` | A status message with a spinner. The spinner stops moving when the user prefers reduced motion. |

Form patterns:

- Every control has a visible label, which is also its accessible name. There are no placeholder-only fields.
- The hint and the error are linked to the control with `aria-describedby`, so they are read when the control receives focus. An error also sets `aria-invalid`, and is shown with an icon and a thicker border, so it does not rely on colour alone.
- `required` sets the native attribute and shows "(required)" after the label.
- Controls take their other attributes (`name`, `value`, `onChange`, `disabled`, `autoComplete` and so on) as the native element does.
- Validation rules and when errors appear belong to each form. The components only display an error they are given.

Dialog pattern: the dialog is controlled with `open` and `onClose`. The browser makes the rest of the page inert, keeps focus inside the dialog, closes it on Escape, and returns focus to the control that opened it. A close button, and a click on the backdrop, also call `onClose`. The content is only rendered while the dialog is open. Put the action buttons in a `.dialog-actions` container at the end of the content.

Empty and loading states: use `LoadingState` while data loads and `EmptyState` when a successful load returns nothing. `EmptyState` is not a heading, so it fits under the heading of the card or section that holds it. Error states are shown as in `SystemStatus`: a message with `role="alert"` and a way to try again.

`styles/global.css` holds element defaults, the page-level scroll padding that clears the sticky header, and a few shared classes: the utilities `.muted`, `.visually-hidden` and `.skip-link`, and the system-status classes `.status-ok`, `.status-error`, `.check-list` and `.check-name`.

Motion is limited to short colour transitions and the loading spinner, and both are turned off when the user prefers reduced motion.

## Tests

Vitest with jsdom and Testing Library. Test files sit beside the code they test (`*.test.ts` and `*.test.tsx`), and shared helpers are in `src/test/`. Tests replace `fetch` with `src/test/fakeApi.ts`, a fake API that keeps state like the real one (accounts, the session, preferences and antiforgery tokens bound to an identity, with `fakeModules.ts` for projects and tasks, `fakeNotes.ts` for notes and `fakeCalendar.ts` for the calendar) and records every request, so they need neither the backend nor the database. `src/test/renderApp.tsx` renders the whole application at a path.

jsdom does not implement the modal methods of the `dialog` element, so `test/setup.ts` adds a minimal stand-in that tracks the open state and the `close` event. Focus handling and the inert page are browser behaviour that jsdom cannot show, so the end-to-end tests cover them.

### End-to-end tests

Playwright tests in `e2e/` run in the installed Google Chrome, so no browser download is needed. Google Chrome must be installed. `npm run e2e` builds the application, serves the production build with `vite preview` on port 4179, and runs every test outside `e2e/integration/`. The tests stub the API at the network level (`e2e/support.ts`: the health endpoint, a signed-in session whose preferences are remembered, and project, task, folder, note and calendar routes served by the same stateful fakes as the unit tests, `src/test/fakeModules.ts`, `src/test/fakeNotes.ts` and `src/test/fakeCalendar.ts`, the last including the Google routes), so the backend and the database are not needed. Attachments are not stubbed; their journeys run against the real API. Failed tests keep a trace in `test-results/`, which is git-ignored. Open one with `npx playwright show-trace`.

| File | What it covers |
|---|---|
| `calendar.spec.ts` | Creating from a slot, dragging and resizing, the remembered view and date, keyboard moves, a repeating event, a task's date changed from its page, Google events that can and cannot be changed, a 375px screen, and axe audits of the views and dialogs in both themes. |
| `appearance.spec.ts` | The Appearance dialog: opening, naming, initial focus, focus kept inside while tabbing in both directions, the page behind being inert, closing with Escape, the Close and Done buttons and the backdrop, and focus returning to the opening button. Theme and accent switching, including every accent in both themes, and the system setting. Persistence after reload, a saved choice applied before the first paint, and damaged or unrecognised saved values. |
| `keyboard.spec.ts` | Tab and Shift+Tab order on a wide screen, every module reached, the skip link (shown on focus, moves focus to the main content), visible focus rings, `aria-current`, and focus moving to the main content after navigation, including browser back. |
| `mobile-navigation.spec.ts` | The narrow-screen menu: hidden by default, opening, toggling, Escape, backdrop, following links, browser back, tab order, closing when focus would enter the content, widening the screen, no sideways scrolling, and the dialog fitting the screen. |
| `anonymous.spec.ts` | An anonymous visitor: the redirect to sign in with the page to return to, the Appearance control saving to the device and making no account request, the sign-in tab order and Enter, and an axe-core audit of the sign-in and registration pages, with and without errors, for every theme and accent. |
| `notes.spec.ts` | The notes screen: saving and tabs across a reload, dragging, formatting and undo per tab, search, the keyboard and context menu, axe audits in both themes, and a 375px screen. |
| `accessibility.spec.ts` | An axe-core audit, with colour contrast, of the home page loading, loaded and failed, the not-found page, the open dialog, and the open mobile menu, in the light and dark themes. The home page and dialog are also audited for each accent in both themes. |
| `projects.spec.ts` | Creating by keyboard, editing, archiving and deleting, the project tabs, moving cards by button and by dragging, axe audits of every view in both themes, and a 375px screen. |
| `tasks.spec.ts` | Creating, the full task view, moves and the workflow popup by keyboard, comments and activity, axe audits in both themes, and a 375px screen. |
| `task-organisation.spec.ts` | Sorting by headings, filtering, searching and paging, keyboard operation, and the local date either side of midnight in two time zones. |

### End-to-end tests against the real API

`npm run e2e:integration` runs the tests in `e2e/integration/` with `playwright.integration.config.ts`. Nothing is stubbed: Playwright starts the real API (`dotnet run`, port 5013, Development environment, registration on and the rate limits raised) and the production build of the frontend (port 4180, proxying `/api` to it), against a real PostgreSQL database. It needs the .NET 10 SDK, and Google Chrome.

The database is the one thing you provide, through `NEXUS_E2E_CONNECTION`. It must be an isolated database called `nexus_e2e`. The configuration refuses any other name, so the development database cannot be used by mistake. Create it in a PostgreSQL that is not holding data you care about, for example a second container, with its own volume and port:

```powershell
$env:NEXUS_E2E_CONNECTION = 'Host=localhost;Port=<port>;Database=nexus_e2e;Username=<user>;Password=<password>'
npm run e2e:integration
```

Before the tests start, the migrations are applied to that database with the EF Core tool (`e2e/integration/globalSetup.ts`). Each test registers users with addresses that no earlier run used, so nothing needs cleaning up between runs.

| File | What it covers |
|---|---|
| `calendar.spec.ts` | An event created and moved by keyboard, a task's due date moved from the calendar, saved visibility, another user who sees none of it, and a repeating event changed one occurrence at a time, from one on, and deleted. |
| `journeys.spec.ts` | A new account registers and its appearance survives a reload and cleared browser storage. An existing account signs out and back in, gets its preferences back, shows the right account menu, and gets the same preferences on another device. Two users share one browser and never see each other's preferences, and each gets their own back. An anonymous visitor's choice is adopted by the new account. Registration and sign-in error messages. |
| `projects.spec.ts`, `tasks.spec.ts` | Creating, editing, archiving, moving and deleting with persistence, a project's deletion keeping its tasks, edits from two tabs, paging, and two users who cannot see, change or link each other's records. |
| `organisation.spec.ts` | One journey through a project's figures, sorting, the board, comments, activity and the workflow, and the default order across pages. |
| `notes.spec.ts` | Folders, formatting, search and folder deletion; images, resizing, downloads and file removal; project inheritance and project deletion; conflicts between two windows; body size limits; and two users on one browser. |
| `security.spec.ts` | Anonymous requests are refused. Unsafe requests without a valid antiforgery token fail, and a token is not valid after signing in or in another session. The cookies are `HttpOnly`, `SameSite=Strict` and persistent, and script cannot read them. The session survives a reload and a new tab. A request that another site starts (a link from `127.0.0.1` to `localhost`) carries no cookie. Signing out ends the session. An ended session sends the user to sign in and back to the page afterwards. An altered cookie is rejected. A server that cannot be reached leaves the page usable. Another user's preferences cannot be named or changed. |

The server's own session limits (14 days sliding, 30 days absolute, and the security stamp) cannot be shown by moving a real clock, so the backend tests prove them with a clock that the test moves. An ended session is shown in the browser by removing its cookie.

A native modal dialog does not wrap focus. After its last control, focus passes to the browser's own interface and then returns to the first control, and it never reaches the page behind. The tests assert exactly that.

### Accessibility checks

- `src/app/accessibility.test.tsx` and `src/shared/ui/patterns.accessibility.test.tsx` run axe-core (`test/axe.ts`) on every page state and on each pattern, including the open menu and dialogs. A violation fails the test. axe-core does not check colour contrast in jsdom, so contrast is covered by the token test above.
- Component tests cover keyboard operation: the skip link, tab order, the narrow-screen menu, radio group arrow keys, and focus after navigation.
- ESLint runs the `jsx-a11y-x` rules.
- The end-to-end tests above repeat the audit in a real browser, with colour contrast included, for the light and dark themes and every accent.

## Packages

All versions are pinned exactly in `package.json`, and the resolved tree is in `package-lock.json`. The editor uses the Tiptap packages (`@tiptap/core`, `react`, `pm`, `starter-kit`, `extension-link`, `extension-list`, `extension-table`, `extension-text-align`), and drag and drop uses `@dnd-kit/core`. All of these and what they bring with them are MIT licensed, except `tslib` (0BSD). No paid Tiptap extension or service is used. `axe-core` and `@playwright/test` are development dependencies used only by the tests. Upgrading a pinned version needs a decision first. Some pins are below the newest release for compatibility:

- TypeScript is 6.0.x because `typescript-eslint` does not support TypeScript 7.
- Accessibility lint rules come from `eslint-plugin-jsx-a11y-x`, a maintained fork of `eslint-plugin-jsx-a11y`, because the original does not support ESLint 10. Its rules are named `jsx-a11y-x/...`. It omits three rules that the original deprecated: `accessible-emoji`, `label-has-for` and `no-onchange`.
- `react-router` is 7.x because 8.x requires Node 22.22 or later.
- `jsdom` is 29.x because 30.x requires Node 22.22.2 or later.
