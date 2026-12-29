# Assets bundle split (target: no JS file > 2 MB, ideally route chunks < 500 kB)

Written 2026-12-28 after the `feat/assets-latest-design` merge. Read-only analysis of `frontend` main (ddd74b9f); no code was changed.
The temporary 8 MB error budget (angular.json, `assets` > `anyScript`) must be reverted to 6 MB, then to 2 MB, when this is done.

## Why the chunk is 6.6 MB

Measured on the deployed `fe-site` image:

| File (mf/assets) | Size | What |
|---|---|---|
| `chunk-V3WO5G2Q.js` | 6.61 MB (1.16 MB gz) | whole app: bootstrap + every route + every page |
| `routes-ECPHBVIK.js` | 6.61 MB | the federated `./routes` entry: the same code again |
| `lucide_angular`, `xlsx`, `jspdf`, `html2canvas`, `shared_ui` | 640 / 610 / 416 / 204 / 202 kB | shared vendor chunks (already separate, not the problem) |

Root cause: `projects/assets/src/app/app.routes.ts` imports **all 40 page components statically** (60 `component:` routes, 0 `loadComponent`).
So the whole module is one chunk, and it is emitted twice (standalone bootstrap `main` and the federated `routes` entry).
The browser loads one of them (`routes-*.js`) on first visit to any /assets page, 6.6 MB raw / ~1.2 MB gzip, before the first Assets page can render.

Source reachable from the routes file: 243 files, 4.45 MB (`.ts` 2.15 MB, `.html` 1.52 MB, `.css` 0.79 MB). The AOT output is ~1.5x that.
Nothing is shared much: only 5 files are used by 10+ routes (32 kB total), so splitting per route loses almost nothing.

Top contributors (source kB, exclusive to that page / total reachable):
AssetRegistration 263/292, AssetCustomFields 186/217, NewassetAudit 178/256, AssetBulk 146/188, AssetHierarchy 133/154,
AssetList 121/156, AssetTypesModels 117/144, AssetDocuments 113/145, AssetImages 110/142, RelationshipsPage 108/126,
AssignAsset 108/193, BulkAssignment 105/185, AssetCategories 103/145. LifecycleOverview/NewDisposal pull ~580 kB reachable
(they import the big lifecycle + components code). By folder: asset-components 345, asset-maintenance 331, asset-registration 264,
asset-audit 256, asset-assignment 251, asset-lifecycle 225, asset-bulk 222, asset-criticality 216, asset-custom-fields 216.
CSS: 20+ component stylesheets are above the 16 kB warning (asset-list 22 kB, newasset-audit 24 kB, asset-custom-fields 21 kB, ...).

## Plan (in order; each step is independently shippable)

1. **Lazy-load every route (the big win).** In `app.routes.ts` replace each static import + `component: X` with
   `loadComponent: () => import('./x/x').then(m => m.X)` and delete the top-of-file imports. Keep `data`, guards and redirects as they are.
   - 60 routes / 40 components; many routes share one component (e.g. `AssetDetailTab` with `data.view`): one `loadComponent` helper per component, reused.
   - Group child routes under a `path` with `loadChildren` per feature folder (`criticality`, `lifecycle`, `disposal`, `audit`, `assignment`, `service-requests`, `maintenance`) so each feature is one chunk.
   - Expected result: entry/routes file ~100-300 kB; page chunks 0.1-0.9 MB each (largest: lifecycle group ~0.9 MB, registration ~0.45 MB). Everything < 2 MB.
2. **Remove the duplicate.** After step 1 the `main`/bootstrap chunk and `routes-*` both only contain the route table, so the 6.6 MB duplicate disappears with step 1. Check with `ls -S dist/site/mf/assets/*.js | head`.
3. **Import vendor libs on demand.** `xlsx` (11 files: asset-bulk, assignment, maintenance, spare-parts, relationships, ...) is already its own shared chunk (610 kB) but is loaded eagerly by those pages. Use `const XLSX = await import('xlsx')` inside the export/import handlers. `leaflet` (only `location-overview-map.ts`): load the map component with `@defer` or a dynamic import.
4. **Reduce CSS.** Move repeated blocks (tables, forms, cards, dialogs) from the 20+ >16 kB component stylesheets to `shared-ui` or one `assets-common.css`; goal: every component stylesheet < 16 kB (removes the budget warnings too). `asset-status-condition-panels.css` (11 kB) and `asset-status-condition.css` (8 kB) are pulled in by 10 routes each, good candidates for a shared file.
5. **Optional later:** `@defer` for heavy tabs inside `AssetRegistration` (263 kB) and `NewassetAudit` (178 kB); prefetch the likely next route (`withPreloading(PreloadAllModules)` is fine here as chunks are small).

## Done when

- `npm run build:site:api` passes with the assets `anyScript` error budget back at **2 MB** (then try 1 MB; the warning budget is already 1 MB).
- `ls -S dist/site/mf/assets/*.js | head -3` shows no file above 2 MB, and `routes-*.js` is a few hundred kB.
- Startup check `tests/run_startup.sh` exits 0, and a crawl of `/assets/*` shows the same real data / No data pattern as before (`tests/routes-assets-20261224.json`).
- Assets first load is faster than today. Baseline 2026-12-28 (unthrottled, networkidle, `tests/perf_assets.py`): cold 1.35-1.39 s, warm 1.0 s, Assets JS 1,311 kB over the wire / 7.25 MB decoded.

## Risks / notes

- Guards and `data` on routes must stay on the same route object; test deep links `/assets/criticality/assessments/:id`, `/assets/service-requests/:id`, `/assets/audit/:id/results` directly (not only via the menu).
- Services provided at route level (`providers: [...]`) must move with their `loadChildren` group.
- Both the `main` (standalone) and federated `routes` entries use the same route table, so one change covers both.
