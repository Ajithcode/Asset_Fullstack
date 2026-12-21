# Baseline merge: conflicts and judgement calls (for Madhesh to review)

Branch `sync/baseline` = Asset_Fullstack `main` + `origin/demo/customer` frontend commits + `design/main` (assets360-frontend-new, `07125317`).

## Step 1: demo/customer into main (27 conflicting files)
| Files | How | Result |
|---|---|---|
| 13 WIP files (asset-linking, issues-delays, job-orders, job-templates, location-management, material-consumption, permit-compliance, product-output, progress-log, resources, sla-management .html/.ts, task-master) | rule (design-owned UI) | main/design side. Demo's shared `pushToast` and shared time-zone picker are NOT applied to the redesigned WIP pages: follow-up in the design repo. |
| layout.css, sidebar-component.scss, topbar.html/.scss/.ts, src/index.html, src/styles.css, src/styles/_theme.scss | rule | design side (header/sidebar refresh, accent colours, theme). |
| shared-ui/public-api.ts | **judgement** | union of both export lists. |
| src/app/app.ts | **judgement** | design `ThemeService` path + demo `ToastHost`. |
| maps `tabs/map-library.ts` | **judgement** | design `MapCatalog` + demo `MapOpacity`, `ZoneColorPicker`. |
| maps `tabs/plotting.html/.ts` | **judgement** | design layout; demo's `<app-map-opacity>` re-added to the map footer. |
| maps `zone-form/zone-form.ts` | **judgement** | demo "Zone Colour" picker kept; label is the design's "Location". |

Counts: 21 by rule, 6 by judgement (27 files).

## Step 2: design/main into the result (346 conflicting files, 1,183 hunks)
- 3 `backend/` services deleted by design (design has no backend) plus 2,849 more backend deletions: **rule**, `backend/**` restored from F.
- 42 data services/adapters that design deleted or restructured (e.g. `projects/assets/.../*.service.ts`, `tracking-iot` `*-api.ts`, `reports` `generated-report.service.ts`): **rule**, F side kept.
- 55 UI files deleted by design (maintenance overview/predictive/preventive/service-requests/work-orders, reports create-report/report-view, asset location-overview, nameplate svgs, ...): **rule**, deletion accepted. **Judgement:** the reports pages and location overview lose their old F-side API wiring until the design pages are adapted. See "Locked/limited" below.
- Remaining conflicting hunks in UI files: **rule**, design side (`-X theirs`), except the exceptions below.
- 11 owned files that only design changed (auth `access.service.ts`, `*-api.ts`, `dashboard-widgets.api.ts`, ...): **rule**, F side restored (a clean merge does not run the keep-ours driver).
- `src/environments/*`, `library-environment.ts`: **judgement**. Owned by F, but replaced by design's runtime-config version: same service keys, plus `dataMode`, `authMode`, and every URL from `apiBaseUrl`.
- `src/app/components/pages/login/login/login.ts`: **rule**, F's real login (user/password, then TOTP). Design's demo shortcut is not used.
- 13 UI files changed only in F since the common base (tracking-iot map css, inspection css, asset-registration.html): **judgement**, design side taken, F-only edits dropped. List: see `git show` of the sync-check commit.
- 316 UI files where demo/customer made functional changes (`.sync/design-exceptions.txt`): **judgement**, merged result kept so no demo fix is lost. These must be upstreamed to the design repo.

## Locked / limited (a360demo config.json)
Locked: Movement & Custody, WIP / Operations, Shared Platform Services, Inventory, Audit & Compliance, Contracts & Warranty, Financial (no real API; they would only show empty states).
On: Dashboard, Assets, Tracking & IoT, Maintenance, Inspection, Reports & Analytics, Administration, Master Data Management. Maintenance, Inspection and Reports have only part of their API adapters; pages without one show empty states in api mode.

## Result of making it compile (read this first, all judgement calls)
The design UI and Asset_Fullstack's data layer do not fit file by file: the design pages (Assets, Tracking, Administration,
Inspection, Reports, MDM) have no HttpClient calls at all and call mock-only service methods. Mixing the two produced ~1,300 type errors.
Resolution, per module (so the real API keeps working):
- **Dashboard**: design UI + F's `dashboard.ts` / `module-widgets.ts` / `dashboard-widgets.api.ts` (real API). F types extended (`lifecycleValue?`, `siteIds?`, `dateRange?`). Design's `module-widgets.data.ts` INSPECTIONS list stubbed empty.
- **Assets, Administration, Tracking & IoT, Inspection, Reports, Master Data Management**: the whole module is Asset_Fullstack + demo/customer state (the state before this merge), NOT the design restyle. Pages that exist only in design are locked in `config.json` (Assets: lifecycle, disposal, bulk-assignment, assign-asset, all-criticality, all-health-score, all-status-condition).
- **Taken wholesale from design (compiles, mock-only)**: Locating, WIP, Maintenance, Financial, Inventory, Platform Services, Audit & Compliance, shell, shared-ui (except `map-controls.ts` from demo). Those with no API are locked.
- `angular.json`: anyScript error budget 2MB -> 6MB for assets, master-data-management, tracking-iot (shared sample-data chunk is about 5.5 MB).
- All files that differ from design are in `.sync/design-exceptions.txt`; `scripts/sync-check.sh` exits 0. To move a module to the design restyle, adapt its design pages to F's services in a follow-up PR per module, then delete its exception lines.
- Deleted orphans (design replaced the page): `asset-assignment.service.ts`.
