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
| `npm run e2e` | Build the application, serve it, and run the Playwright tests in Chrome |

Before opening a pull request, run `typecheck`, `lint`, `format:check`, `test` and `build`. Run `e2e` too when changing the shell, the design system, focus behaviour, or colours.

## Structure

```text
src/
├── main.tsx              entry point: StrictMode and BrowserRouter
├── app/                  route table, application shell, primary navigation and appearance dialog
├── pages/                one component per route
├── features/             one folder per feature: dashboard, system-status
├── shared/api/           typed HTTP client used by every feature
├── shared/appearance/    theme and accent colour: provider, hook and browser storage
├── shared/ui/            design system components (see Design system below)
├── styles/               design tokens and global styles
└── test/                 test setup, the axe-core audit helper and shared test helpers
```

End-to-end tests are outside `src/`, in `e2e/`, with the Playwright configuration in `playwright.config.ts`.

Routes are `/` (home) and `*` (not found). The shell provides a skip link, a header with the brand, a menu button and the Appearance button, a primary navigation (`nav` named "Primary") and a `main` landmark.

## Application shell

On screens 48rem wide or more, the navigation is a sticky sidebar beside the content, under a sticky header. On narrower screens the sidebar is hidden and the header's Menu button (`aria-expanded`, `aria-controls`) opens it over the content. The menu closes on Escape, with focus returned to the Menu button, on any navigation (following a link, the brand link, or browser back and forward), on a click outside it, and when keyboard focus moves into the page content, which the open menu covers.

After a client-side navigation to a different path, focus moves to the `main` landmark, so that assistive technology announces the new page and the next Tab press continues from there. Focus does not move on the first page load, and the skip link works as before.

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

Plain CSS. `styles/tokens.css` defines semantic tokens for colour, spacing, typography, radius, motion, elevation and layout. Components use token names, not raw values.

### Colour, theme and accent

Each colour token is declared once with `light-dark(light value, dark value)`. The value used depends on the colour scheme of the root element. By default it is the operating system setting. The `data-theme` attribute on `<html>` (`light` or `dark`) overrides it.

The accent colour is one group of tokens: `--color-accent`, `--color-accent-hover`, `--color-on-accent` and `--color-accent-subtle`. Blue is the default. The `data-accent` attribute (`teal`, `violet` or `rose`) replaces the whole group, so every accent has values for both schemes. To add a preset, add a `:root[data-accent='name']` rule in `tokens.css` and the name to `accents` in `shared/appearance/appearance.ts`. The contrast test covers it automatically.

`src/styles/tokens.contrast.test.ts` reads `tokens.css` and checks WCAG AA contrast for the text, border, focus and accent pairs in both schemes and for every accent: 4.5:1 for text, 3:1 for borders, focus rings and accent fills. It fails if a token change drops a pair below the limit. Keep colour values as six-digit hex inside `light-dark()` so that the test can read them.

`AppearanceProvider` (wrapped around the routes in `App`) holds the theme (`system`, `light` or `dark`) and the accent, applies them to the root element before the browser paints, and saves them in the browser's local storage under `nexus.appearance`. The saved value is validated when read, and a missing, malformed or blocked storage falls back to the default. `useAppearance()` returns the current value and a setter. Users change it in the Appearance dialog, opened from the header. The choice is stored on that device only. It is not saved with an account, because accounts are not implemented.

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

Vitest with jsdom and Testing Library. Test files sit beside the code they test (`*.test.ts` and `*.test.tsx`), and shared helpers are in `src/test/`. Tests stub `fetch`, so they need neither the backend nor the database.

jsdom does not implement the modal methods of the `dialog` element, so `test/setup.ts` adds a minimal stand-in that tracks the open state and the `close` event. Focus handling and the inert page are browser behaviour that jsdom cannot show, so the end-to-end tests cover them.

### End-to-end tests

Playwright tests in `e2e/` run in the installed Google Chrome, so no browser download is needed. Google Chrome must be installed. `npm run e2e` builds the application, serves the production build with `vite preview` on port 4179, and runs every test. The tests stub `GET /api/v1/health` at the network level (`e2e/support.ts`), so the backend and the database are not needed. Failed tests keep a trace in `test-results/`, which is git-ignored. Open one with `npx playwright show-trace`.

| File | What it covers |
|---|---|
| `appearance.spec.ts` | The Appearance dialog: opening, naming, initial focus, focus kept inside while tabbing in both directions, the page behind being inert, closing with Escape, the Close and Done buttons and the backdrop, and focus returning to the opening button. Theme and accent switching, including every accent in both themes, and the system setting. Persistence after reload, a saved choice applied before the first paint, and damaged or unrecognised saved values. |
| `keyboard.spec.ts` | Tab and Shift+Tab order on a wide screen, unavailable modules skipped, the skip link (shown on focus, moves focus to the main content), visible focus rings, `aria-current`, and focus moving to the main content after navigation, including browser back. |
| `mobile-navigation.spec.ts` | The narrow-screen menu: hidden by default, opening, toggling, Escape, backdrop, following links, browser back, tab order, closing when focus would enter the content, widening the screen, no sideways scrolling, and the dialog fitting the screen. |
| `accessibility.spec.ts` | An axe-core audit, with colour contrast, of the home page loading, loaded and failed, the not-found page, the open dialog, and the open mobile menu, in the light and dark themes. The home page and dialog are also audited for each accent in both themes. |

A native modal dialog does not wrap focus. After its last control, focus passes to the browser's own interface and then returns to the first control, and it never reaches the page behind. The tests assert exactly that.

### Accessibility checks

- `src/app/accessibility.test.tsx` and `src/shared/ui/patterns.accessibility.test.tsx` run axe-core (`test/axe.ts`) on every page state and on each pattern, including the open menu and dialogs. A violation fails the test. axe-core does not check colour contrast in jsdom, so contrast is covered by the token test above.
- Component tests cover keyboard operation: the skip link, tab order, the narrow-screen menu, radio group arrow keys, and focus after navigation.
- ESLint runs the `jsx-a11y-x` rules.
- The end-to-end tests above repeat the audit in a real browser, with colour contrast included, for the light and dark themes and every accent.

## Packages

All versions are pinned exactly in `package.json`, and the resolved tree is in `package-lock.json`. `axe-core` and `@playwright/test` are development dependencies used only by the tests. Upgrading a pinned version needs a decision first. Some pins are below the newest release for compatibility:

- TypeScript is 6.0.x because `typescript-eslint` does not support TypeScript 7.
- Accessibility lint rules come from `eslint-plugin-jsx-a11y-x`, a maintained fork of `eslint-plugin-jsx-a11y`, because the original does not support ESLint 10. Its rules are named `jsx-a11y-x/...`. It omits three rules that the original deprecated: `accessible-emoji`, `label-has-for` and `no-onchange`.
- `react-router` is 7.x because 8.x requires Node 22.22 or later.
- `jsdom` is 29.x because 30.x requires Node 22.22.2 or later.
