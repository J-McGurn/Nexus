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
├── app/                  route table and the application shell
├── pages/                one component per route
├── features/             one folder per feature; system-status is the only one
├── shared/api/           typed HTTP client used by every feature
├── styles/               design tokens and global styles
└── test/                 test setup and shared test helpers
```

Routes are `/` (home) and `*` (not found). The shell provides a skip link, a header and a `main` landmark.

## API calls

Features call the backend through `shared/api/http.ts`:

- `getJson(path, parse, signal)` accepts only relative paths that start with `/api/`.
- `parse` receives the untrusted response body and must throw if its shape is wrong. This keeps API types checked at runtime.
- Failures are reported as `ApiError`. A Problem Details response contributes its `detail`, or its `title`. `status` is `null` when the API could not be reached.

Every data-backed view handles loading, success and error states. The system-status feature, which calls `GET /api/v1/health`, shows the pattern.

## Styling

Plain CSS. `styles/tokens.css` defines semantic tokens for colour, spacing and typography, with light and dark values that follow the operating system setting. Components use token names, not raw values. The colour pairs meet WCAG AA contrast in both themes. There is no theme switcher.

## Tests

Vitest with jsdom and Testing Library. Test files sit beside the code they test (`*.test.ts` and `*.test.tsx`), and shared helpers are in `src/test/`. Tests stub `fetch`, so they need neither the backend nor the database.

## Packages

All versions are pinned exactly in `package.json`, and the resolved tree is in `package-lock.json`. Upgrading a pinned version needs a decision first. Some pins are below the newest release for compatibility:

- TypeScript is 6.0.x because `typescript-eslint` does not support TypeScript 7.
- Accessibility lint rules come from `eslint-plugin-jsx-a11y-x`, a maintained fork of `eslint-plugin-jsx-a11y`, because the original does not support ESLint 10. Its rules are named `jsx-a11y-x/...`. It omits three rules that the original deprecated: `accessible-emoji`, `label-has-for` and `no-onchange`.
- `react-router` is 7.x because 8.x requires Node 22.22 or later.
- `jsdom` is 29.x because 30.x requires Node 22.22.2 or later.
