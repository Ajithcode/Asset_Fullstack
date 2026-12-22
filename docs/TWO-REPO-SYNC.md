# Two repos, one UI: findings and sync process

Status: READ-ONLY analysis, written 2026-12-21. No code changed. Nothing pushed, nothing deployed to a360demo.
Supersedes the "serve the assets360-frontend-new build on a360demo" idea in COMMON-FRONTEND-PLAN.md (that plan stays valid for piq-a360demo and the runtime config).

Names used here
- D = MadheshSiva/assets360-frontend-new (design first, hardcoded/mock UI) -> piq-a360demo.
- F = Ajithcode/Asset_Fullstack (full stack, real API) -> a360demo through the normal dev flow.

How the numbers were made: a full bare clone of F (all branches) plus D main fetched into it (scratch copy, nothing written to /opt). File comparisons are by git blob id; "mock/API" counts are file-level greps, so treat them as approximate.

## 1. What Madhesh pushed to Asset_Fullstack vs assets360-frontend-new main

Layout: F is one repo with the Angular workspace at the repo root (src/, projects/*, angular.json, public/) and the backend in `backend/` (Services, worker, ApiGateway, ...). D has the same workspace layout without backend/. The UI folder to sync is therefore the repo root minus backend/ and deploy files.

Shared history: both repos descend from commit c3470fd8 (2026-11-16, "trackingchanges"). Since then D main has 135 commits that F lacks, F main has 124 commits that D lacks.

What Madhesh pushed to F (UI work arrives as PRs from feature branches in Ajithcode/Asset_Fullstack, merged to F main by MadheshSiva):
- feat/wip-operations-latest, PR #6, 2026-12-21: "WIP / Operations: latest UI for all WIP sub-modules" (113 files, 111 identical to D).
- feat/platform-services-ui, PR #5, 2026-12-18: Shared Platform Services module UI, sample data (274 files, 201 identical to D).
- feat/maps-floor-plans-ui, 2026-12-16: Maps & Floor Plans new UI, "API integration kept" (26 of 30 files identical to D).
- feat/movement-custody-ui, 2026-12-14: Movement & Custody UI, static sample data (35 of 77 identical).
- feat/header-sidebar-refresh, 2026-12-08: white header, full-height sidebar, Appearance panel, solid KPI tiles, styled dropdowns (only the tiny solid-tile/dropdown commits differ; header/sidebar mostly differs from D).
- Earlier (Nov): theme toggle, Asset List/Hierarchy sub-asset work, login readability, tab branding, etc.
- `backend` branch (not UI), 2026-12-17 and 2026-12-21: RBAC & Security Engine, Integration Engine, Inventory service, Inspection endpoints, Media, Shared Platform APIs.
- F main is 17 commits ahead of demo/customer and 142 commits behind it (the demo/customer branch holds Ajithcode's customer fixes, e.g. tracking/device-health/analytics; a360demo is built from that branch today).

Which of our D PRs #3 to #13 are in F (checked file by file: a PR counts as present only if its changed files are byte-identical in F main):
- None of them is in F. #3 (UI polish/perf), #4 (i18n), #5 and #6 (P360 style/polish), #7 (demo UI bugs), #8 and #9 (sample mock data passes), #10 (UI smoothness), #11 (Dashboard IoT/trackBy), #12 (native import map), #13 (runtime config): 0 files identical for #4, #5, #6, #7, #10, #11, #12, #13; a handful of coincidental matches for #3, #8, #9 (the large sample-data rewrites differ in 87 and 129 files).
- Concretely missing in F main: `src/app/i18n/`, `src/app/runtime-config/`, `public/config.json`, `scripts/native-importmap.mjs`, `scripts/perf-lint.mjs`, `docs/PERF-RULES.md`, `docs/P360-STYLE-DIFFERENCES.md`, the sample-data pass 2 dataset, and three remote projects: `projects/audit-compliance`, `projects/financial`, `projects/inventory`.
- Present in F but not (identically) in D: the module work above came over by copy, so most of WIP is identical, but M&C, Platform Services and header/sidebar are partly different.
- File totals: in both repos 2,244 files; identical 1,637; different 607 (111 html, 91 style, 112 service/api .ts, 32 data/sample .ts, 242 other .ts); only in F 2,969 (mostly backend/); only in D 659 (audit-compliance 97, maintenance 95, inventory 91, financial 47, assets 72, dashboard 50, mdm 51, src/app 52).

## 2. Mock/sample data and dataMode in F's new UI

- F main environment.ts has no `dataMode` key. `sample-data.ts` exists, but its `dataMode()` reads `environment.dataMode` through a cast, gets `undefined` and returns 'mock'. So every page that reads through `mockOnly()` / `isMockMode()` shows sample data always. There is no api mode and no runtime config in F.
- Where sample data is used in F main:
  - WIP / Operations: 22 files use mockOnly/isMockMode, plus *.data.ts (1 file uses HttpClient).
  - Shared Platform Services: 54 data/sample files (2 files use HttpClient).
  - Movement & Custody (shell, src/app/.../movement-custody): 72 files, 0 use HttpClient, static data.
  - Administration (12 data files), Master Data (32 data/seed files, 3 use HttpClient), Reports (14 data files).
  - Inspection and Maintenance remotes: no data files, 2 HttpClient files each (API based).
- Where F's new UI is real API: Auth (real AuthService: login, verify-totp, refresh, logout), AccessService (`api/users/me`), Dashboard (service with 23 HttpClient calls, no demo data), Assets (42 files with HttpClient), Tracking & IoT (22), Administration (16).
- So: F's Dashboard, Assets, Tracking and login are already real-API. The work I started on D (BackendAuthService, Dashboard api adapter) duplicates what F already has. It is uncommitted in the worktree /opt/ui-standalone/src-work (branch feat/backend-auth-dashboard, nothing pushed); I propose to discard it and not send it anywhere.
- For a360demo with "no mock fallback": F needs a `dataMode: 'api'` switch. Once F has D's runtime config (PR #13), `isMockMode()` becomes false, `mockOnly()` returns the empty value, and WIP, Platform Services, M&C, etc. show their empty states automatically. Module lock-down (only some modules on) uses the same config.json.

## 3. How a360demo builds and serves the UI today, and what changes for the new UI

Today (dev stack /opt/asset360-dev/stack):
- Source: /opt/asset360-dev/frontend is a clone of F on branch demo/customer (backend/network/worker are separate clones, branches demo/customer-api, -network, -worker). The Dockerfile `frontend.Dockerfile` builds ONE Angular project per image: `npm ci` + `ng build $PROJECT`, then nginx. Before building it rewrites environment.ts with sed (every `'http://localhost:NNNN/'` and `` `${HOST}:NNNN/` `` becomes `'/'`, same-origin) and fails the build if `HOST}:` is still there.
- Containers: 9 frontend containers, fe-shell plus 8 remotes (dashboard, locating, reports, administration, master-data-management, assets, tracking-iot, wip-operations). The 8-remote list is the same in stack/federation.manifest.json (mounted into fe-shell) and in the dev Caddyfile (`handle_path /mf/<name>/*` per remote, everything else to fe-shell). Idle RAM is 2 to 4 MiB per container (about 27 MiB for all 9, measured today).
- Release flow per CLAUDE.md: dev-update.sh fetches, resets the repos to origin/backend and origin/main, rebuilds only the changed repo's services (all fe-* for a frontend change) and writes TESTED_COMMITS (frontend=a7e4ff89, date 2026-11-16 at the moment). I could not read the script itself (the auto-mode rules block it), so this is the documented behaviour. Note the conflict with the bug-fix workflow, which uses branches demo/customer*: running dev-update.sh would move a360demo to F main, i.e. to the new UI without the Ajithcode customer fixes. The user runs it, never me.

What the new UI needs (remotes 14 vs 8 containers):
- D builds 14 remotes (dashboard, assets, locating, trackingIot, wipOperations, inspection, maintenance, reports, administration, masterDataManagement, financial, inventory, platformServices, auditCompliance). F main has 13 remote projects (adds events and process-automation, lacks financial, inventory, audit-compliance) but the dev stack runs 8.
- Missing containers/manifest/Caddy entries in the dev stack for the new UI: inspection, maintenance, platform-services (exist in F main), financial, inventory, audit-compliance (not in F yet). A remote missing from the manifest does not break the shell: its routes show the "section unavailable" page.
- Options, both within the dev flow (F's side, Ajithcode's decision):
  - A. Keep the existing pattern: add one fe-* service per missing remote in docker-compose.yml, one line per remote in stack/federation.manifest.json and one `handle_path /mf/<name>/*` per remote in stack/Caddyfile. Cheap in RAM (about 3 MiB each). Cost is build time: each image repeats `npm ci` and its own `ng build`, so 9 builds become 14 to 16.
  - B. One image built with `npm run build:site` (what ui-standalone does): one nginx with the shell and `/mf/*` folders, Caddy `/mf/*` handles removed, one container instead of 9 to 16, one `npm ci`. Needs a manifest that points at /mf/<name>/ (the build-site script already generates it).
- Two blockers when F takes D's runtime config (PR #13 style): the sed in frontend.Dockerfile must go (environment.ts then uses `svc(port)` and still contains `HOST}:`, which the guard fails on); replace it with a config.json whose `apiBaseUrl` is `"/"`, mounted per site. Also no old-UI fallback is lost: the old fe-* containers stay as they are until Ajithcode decides.
- Not decided by me: whether a360demo moves to F main (new UI) or stays on demo/customer. This document does not change a360demo and the old fe-* containers stay running.

## 4. Sync process: design changes only in D, API code only in adapter files in F

### Principle
- UI (templates, styles, component logic, routes, shared-ui components, i18n, mock data, build/perf scripts) is edited only in D and reaches F by sync. F never edits these files.
- API code lives only in a small set of F-owned files (data services / adapters, auth, environment/config, deploy). D never has to know about them.
- Because both repos share history since c3470fd8, a normal `git merge` works and keeps history. Plain path copying would lose the merge base and make every file a conflict.

### File ownership
Must stay byte-identical in F after every sync (design-owned):
- `src/app/**` except the files listed under F-owned (shell, routes, layout, login page, licence/module guards, runtime-config code, i18n, M&C pages).
- `projects/*/src/app/**` except adapters: `*.html`, `*.css/scss`, components `*.ts`, routes, `*.data.ts` / seed / mock data, charts, pipes.
- `projects/shared-ui/**` except the F-owned files below (components, sample-data, menus, map, floor-plan, import-file-modal, success-dialog, site-scope, desktop-alerts, `public-api.ts`).
- `public/**` assets (images, fonts, logos), `scripts/**` (perf-lint, native-importmap, build-site), `docs/**`, tailwind/postcss, `tsconfig*.json`, `angular.json`, `package.json` (dependencies are added in D first), `federation.config.js` files.

F-owned (never overwritten by a sync; kept with `merge=fullstack-owned`):
- Data-service / adapter files: `projects/*/src/app/**/*api*.ts`, `**/services/**/*.ts` that use HttpClient, `projects/dashboard/src/app/services/dashboard/dashboard.ts` (real), `module-widgets.ts`, `projects/maintenance/src/app/shared/maintenance-api.ts`. Today about 55 to 105 files; the first list is generated with `git grep -l HttpClient` in F.
- Auth: `projects/shared-ui/src/lib/auth/{auth.service,access.service}.ts` (real implementations), `projects/shared-ui/src/lib/asset-data/asset-data.ts`.
- Environment and config: `src/environments/*.ts`, `projects/shared-ui/src/lib/environment/library-environment.ts`, `public/config.json` (site config, not in the build), `public/federation.manifest*.json`.
- Deploy and backend: `backend/**`, `wrangler*.jsonc`, `package-lock.json` (regenerate after dependency sync), and the dev-stack files (those live outside the workspace).
- piq-only code stays in /opt/ui-standalone (demo/overlay), in neither repo.

Changes needed in D so the split holds (done as normal D PRs, module by module):
1. Every data access goes through a per-module data-service interface plus a mock implementation (D). The UI imports the interface only. F provides the api implementation under the same file/class name, so the UI code is identical. Today D mixes both in one file (Dashboard) or has mock data inline in components; those components get refactored one module at a time, Dashboard first.
2. D's demo AuthService implements the same two-step contract as F's real one (login returns a TOTP challenge, verifyTotp starts the session). Then D's login page is identical to F's, with no `authMode` branching in login.ts.
3. Runtime config (D PR #13) goes to F so F gets `dataMode`, `apiBaseUrl`, module map. F's `public/config.json` has `dataMode: "api"`.

### Exact git steps
One-time, in a normal clone of F (as Ajithcode or with PRs from the collaborator account):
1. `git remote add design https://github.com/MadheshSiva/assets360-frontend-new.git`
2. Make a merge driver that keeps F's side: `git config merge.fullstack-owned.driver true` (per clone; put it in a `scripts/sync-setup.sh` so everybody runs it).
3. Commit `.gitattributes` in F with one line per F-owned glob: `projects/*/src/app/**/*api*.ts merge=fullstack-owned`, `src/environments/** merge=fullstack-owned`, `backend/** merge=fullstack-owned`, and so on.
4. Baseline merge (one big, reviewed PR; expect about 600 conflicts, by rule): `git fetch design main && git checkout -b sync/baseline origin/main && git merge --no-ff design/main`. Resolve by ownership: design-owned paths take D (`git checkout --theirs -- <paths>`), F-owned paths keep F. Components in F that call HttpClient directly must first be moved behind an F adapter (same refactor as D step 1) or they stay F-owned for now and are listed in `.sync-exceptions`. Build all remotes and test before merging. The merge commit becomes the merge base, so later syncs are small.

Every sync after that (after Madhesh merges a design PR in D):
1. `git fetch design && git checkout -b sync/ui-$(date +%F) origin/main && git merge --no-ff design/main`
2. F-owned files stay as they are by the driver; design-owned files merge cleanly as long as nobody edited them in F. A conflict in a design-owned file means somebody edited it in F: take D's version, and move the fix to D.
3. `scripts/sync-check.sh design/main` (to add in F, about 20 lines): for every design-owned path compares the blob id with `design/main`, prints any drift, exit 1 on drift. This is the "files that must stay identical" guard, run before the PR and in CI.
4. Open the PR to F main, test on a360demo as today (dev flow), merge. Record `SYNCED_FROM=<D sha>` in a file in F, tag D with `ui-sync-N`.

Rules to enforce
- Fix a UI bug in D, never in F. A change in F to a design-owned file is rejected by sync-check.
- New API endpoint: only an F-owned adapter file changes (plus backend/). If the UI needs a new field, D adds it to the interface and the mock first.
- Dependency changes go to D first (package.json), then sync, then regenerate F's package-lock.
- piq gets D main (plus the local overlay); a360demo gets F main. Both use runtime config, so one build per repo.
- Module lock: a360demo's config.json decides which modules are on (e.g. Dashboard only).

Alternatives considered and rejected
- Copy the module folders by hand (what happens today): works for single modules (that is how WIP and Platform Services got in), but loses the merge base and drifts silently (607 differing files now).
- git subtree or submodule for the UI: the Angular workspace needs the files in one tree (angular.json, tsconfig paths), and the F-owned adapters live inside the module folders, so a separate UI tree does not fit.

## 5. Summary and open decisions
- F has the new UI for WIP, Platform Services, Maps, M&C, header/sidebar (copied from D), real login/Dashboard/Assets/Tracking, but none of our PRs #3 to #13 and no dataMode/runtime config; its remotes are 13 vs D's 14 (financial, inventory, audit-compliance missing).
- a360demo builds 9 containers from the demo/customer branch (8 remotes in manifest, Caddy and compose); the new UI needs 6 more remotes there or one site image.
- Proposed first step after your OK: a small PR to F with D's runtime config (config.json, environment reads it, Dockerfile uses config instead of sed, `dataMode: "api"`), because it is the prerequisite for "no mock fallback" and for module lock-down on a360demo.
- Needs your decision: (a) discard my unfinished auth/Dashboard work in src-work, (b) option A or B for the dev containers, (c) whether a360demo moves to F main or stays on demo/customer until the sync baseline is done, (d) who runs the baseline merge (Ajithcode or Madhesh).

---
## Implemented in this repo (sync/baseline)
- `.sync/fullstack-owned.txt`: paths owned by Asset_Fullstack (backend, auth, environment, data services/adapters, package-lock).
- `scripts/sync-setup.sh`: one-time per clone. Adds remote `design`, sets merge driver `fullstack-owned` (keep ours), regenerates `.gitattributes`.
- `scripts/sync-check.sh`: compares every design-owned file with `design/main` by blob id. Lists drift and missing files, exit 1 on any. Allowed differences live in `.sync/design-exceptions.txt` (to be upstreamed to the design repo, then removed).
- Sync recipe: `scripts/sync-setup.sh; git fetch design; git merge design/main` (then restore F side of owned files that only design changed, `git checkout HEAD -- <path>`: the merge driver only runs when both sides changed a file). Run `scripts/sync-check.sh` before the PR.
- Runtime config: `public/config.json` is the default; a360demo mounts its own (`stack/site.config.json`: dataMode api, authMode backend, apiBaseUrl `/`, unfinished modules locked). No `sed` on environment.ts any more.

## Preview startup check (run after every fe-site rebuild)
`scripts/preview-startup.py [BASE]` (Playwright): the page must show the login/app, log zero console or page errors, and every
remote's routes chunk must load. A blank page cannot pass. Run:
`docker run --rm --network host -v /opt/asset360-dev/tests:/tests mcr.microsoft.com/playwright/python:v1.48.0-jammy bash -c "pip install -q playwright==1.48.0 >/dev/null 2>&1; python3 -I /tests/preview_startup.py"`
(copy of the script in /opt/asset360-dev/tests/preview_startup.py).
