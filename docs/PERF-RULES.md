# Performance rules (keep the UI smooth)

These rules exist because the demo felt slow: a sidebar toggle took about 0.6 s to the first frame, page switches lagged, and every click on some
Dashboard pages rebuilt thousands of SVG nodes. They are enforced by `scripts/perf-lint.mjs` (static) and `perf.sh` (browser budget); both run in
`deploy.sh` and only **warn** (no rollback).

## Rules

1. **No `transition: all`** (or `transition-property: all`). List the properties, and prefer `transform` / `opacity` / colours. `perf-lint` fails on it.
2. **Never animate layout properties of the page shell** (`width`, `margin-*`, `padding-*`, `left`) on the main content: every frame re-lays out the whole
   page and re-renders every chart. The sidebar width may animate (it is its own box); the content area snaps.
3. **`*ngFor` needs `trackBy`, `@for` needs a real `track` expression** (an id, not `$index` unless the list is positional). Without it, a list that is rebuilt
   as a new array is destroyed and recreated in the DOM on every change-detection pass. `perf-lint` ratchets the count of `*ngFor` without `trackBy`
   (`scripts/perf-lint.baseline.json`): it may only go down. Lower it with `node scripts/perf-lint.mjs --update-baseline` after fixing templates.
4. **No work in templates**: no method calls, `.filter()/.map()/.sort()`, or getters that build a new array/object. Use a `computed()` signal, or a getter
   memoised on its inputs (see `timeline` in `projects/dashboard/src/app/iot-tracking-overview/`). A getter that returns a fresh object every call makes
   `*ngIf` / `*ngFor` rebuild its subtree on every click, hover and timer.
5. **Change detection**: new heavy components use `ChangeDetectionStrategy.OnPush` with signals. Converting old default-strategy components is welcome, one
   at a time, with a test (they are not all safe to flip).
6. **ResizeObserver / `window:resize` handlers must be debounced** (about 100 to 150 ms, or on `transitionend`) and must do nothing when the size did not
   change. Never redraw a chart or a map once per frame of an animation.
7. **Build the sample dataset once**: `shared-ui` (`sample-data/*`) is a federated shared library, loaded once from the shell. Keep it frozen/lazy, never rebuild
   it per component or per call, and import it only from `shared-ui` (never copy the arrays into a remote).
8. **Heavy libraries load per route**: Leaflet, xlsx, chart libraries and map code are imported lazily (`import()`) from the route that uses them.
9. **CSS cost**: no `backdrop-filter` / large blurs, large box-shadows or `filter` on list rows or repeated cards. `perf-lint` ratchets `backdrop-filter`.
   Use `contain: content` / `content-visibility: auto` on long off-screen card lists.
10. **Servers**: hashed JS/CSS/fonts are `Cache-Control: public, max-age=31536000, immutable`; `index.html`, `federation.manifest.json` and every
    `remoteEntry.json` are `no-cache`; gzip on (Caddy adds brotli and HTTP/2/3 in front). See `nginx.conf` in the deploy folder.

## Budgets (checked by `perf.sh`, Playwright, 4x CPU throttle = a normal laptop)

| Metric | Budget |
|---|---|
| Sidebar toggle, click to first painted frame | < 200 ms |
| In-app route switch (module already fetched) | < 1 s |
| Dashboard ready, warm cache | < 2.5 s |
| Long tasks during toggle and route switches | none > 200 ms |

`angular.json` also warns when a remote's initial bundle passes 150 kB (error at 300 kB) or any single script file passes 1 MB (error at 2 MB).

## How to find a regression

- The measurement scripts are in `scripts/perf/` (copies of the demo server's `/opt/ui-standalone/perf` tooling: Playwright in a container on the preview's docker network, with a throw-away test user). `perf.sh` prints the budget table; `perf2.py` (toggle trace, cold loads, route switches) gives layout/style/script times.
- Sidebar toggle slow but CSS is fine: run `probe_mut.py <base> 1366 <route>` and `probe_idle_all.py`; a page that mutates thousands of DOM nodes on an
  idle click is rebuilding its templates (rules 3 and 4).

## Heavy dashboard pages
- A page with many cards should not render them all in one task: measure first (`scripts/perf/warm.py`, `probe_iot_timeline.py`), then consider showing the numbers first and rendering the cards in steps (`@defer`, `on viewport` for cards below the fold). Give placeholders the grid classes and a `min-height` so nothing jumps.
- Steps are not free: each one costs about a frame of extra wall time at 4x CPU, so compare "first content" and "ready" before and after (an earlier attempt on the IoT widget halved the longest task but finished its first screen later, so it was not kept).
- With `ChangeDetectionStrategy.OnPush`, every async path (subscribe, timers, ResizeObserver, map events) must call `markForCheck()`.
- `perf.sh` reports two Dashboard numbers: **first content** (KPI numbers on screen) and **ready** (all cards rendered, DOM quiet).
## Module loading: native import map, no shim mode
- `build:site` runs `scripts/native-importmap.mjs`: the merged federation import map is computed at build time and written into `index.html` before any module script, `main` loads as a normal `type="module"`, and the shell chunk plus the shared libraries have `<link rel="modulepreload">`. es-module-shims stays in `polyfills` only as a fallback for browsers without import map support.
- Why: Native Federation's default (`shimMode: true`, import map built at runtime) makes es-module-shims fetch, rewrite and blob-evaluate every chunk: about 0.4 to 0.5 s of main-thread time and about 1.1 s of first contentful paint at 4x CPU. Browsers reject an import map added after a module started loading, so just switching shim mode off breaks the app in Chromium, Firefox and WebKit.
- If you add a shared package the shell needs on every page, add it to `PRELOAD` in the script. If a new remote or a different federation version changes the runtime's import map format, the build fails (it checks the output) instead of shipping a broken index.html.
