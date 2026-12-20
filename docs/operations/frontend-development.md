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

Before opening a pull request, run `typecheck`, `lint`, `format:check`, `test` and `build`.

## Structure

```text
src/
├── main.tsx              entry point: StrictMode and BrowserRouter
├── app/                  route table, application shell and primary navigation
├── pages/                one component per route
├── features/             one folder per feature: dashboard, system-status
├── shared/api/           typed HTTP client used by every feature
├── shared/ui/            design system components: Button, Card, Icon
├── styles/               design tokens and global styles
└── test/                 test setup and shared test helpers
```

Routes are `/` (home) and `*` (not found). The shell provides a skip link, a header with the brand and a menu button, a primary navigation (`nav` named "Primary") and a `main` landmark.

## Application shell

On screens 48rem wide or more, the navigation is a sticky sidebar beside the content, under a sticky header. On narrower screens the sidebar is hidden and the header's Menu button (`aria-expanded`, `aria-controls`) opens it over the content. The menu closes on Escape, with focus returned to the Menu button, on any navigation (following a link, the brand link, or browser back and forward), on a click outside it, and when keyboard focus moves into the page content, which the open menu covers.

Navigation items are listed in `app/navigation.ts`. An item with a `to` route is a link, and the current page is marked with `aria-current`. An item without one is shown as unavailable: it is muted, is not a link, cannot be focused, and is announced as "not yet available". Only Home has a route. Tasks, Notes, Projects and Calendar are not implemented.

## Home page

The home page (`features/dashboard`) shows a greeting for the local time of day (morning from 05:00, afternoon from 12:00, evening from 18:00) and today's date. There is no user name, because accounts are not implemented. Below it is a fixed grid of cards: the system status card, and a placeholder card for each module that is not yet available. The grid is a plain list in code. The widget registry, per-user layout and rearranging are **Not yet implemented**.

## API calls

Features call the backend through `shared/api/http.ts`:

- `getJson(path, parse, signal)` accepts only relative paths that start with `/api/`.
- `parse` receives the untrusted response body and must throw if its shape is wrong. This keeps API types checked at runtime.
- Failures are reported as `ApiError`. A Problem Details response contributes its `detail`, or its `title`. `status` is `null` when the API could not be reached.

Every data-backed view handles loading, success and error states. The system-status feature, which calls `GET /api/v1/health`, shows the pattern.

## Styling

Plain CSS. `styles/tokens.css` defines semantic tokens for colour, spacing, typography and layout (sidebar width, header height), with light and dark values that follow the operating system setting. Components use token names, not raw values. The colour pairs meet WCAG AA contrast in both themes. There is no theme switcher.

Shared components in `shared/ui/` are the design system: `Button` (`primary` and `quiet` variants), `Card` (a titled region, with an optional icon and an `aria-busy` state) and `Icon` (decorative inline SVG icons, hidden from assistive technology). Each component imports its own stylesheet. `styles/global.css` holds element defaults, the page-level scroll padding that clears the sticky header, and a few shared classes: the utilities `.muted`, `.visually-hidden` and `.skip-link`, and the system-status classes `.status-ok`, `.status-error`, `.check-list` and `.check-name`. New icons are added to the path list in `Icon.tsx`; there is no icon library.

## Tests

Vitest with jsdom and Testing Library. Test files sit beside the code they test (`*.test.ts` and `*.test.tsx`), and shared helpers are in `src/test/`. Tests stub `fetch`, so they need neither the backend nor the database.

## Packages

All versions are pinned exactly in `package.json`, and the resolved tree is in `package-lock.json`. Upgrading a pinned version needs a decision first. Some pins are below the newest release for compatibility:

- TypeScript is 6.0.x because `typescript-eslint` does not support TypeScript 7.
- Accessibility lint rules come from `eslint-plugin-jsx-a11y-x`, a maintained fork of `eslint-plugin-jsx-a11y`, because the original does not support ESLint 10. Its rules are named `jsx-a11y-x/...`. It omits three rules that the original deprecated: `accessible-emoji`, `label-has-for` and `no-onchange`.
- `react-router` is 7.x because 8.x requires Node 22.22 or later.
- `jsdom` is 29.x because 30.x requires Node 22.22.2 or later.
