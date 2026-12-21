# Asset360 — rules for every session
1. DESIGN FIDELITY: Before building any screen, open the matching image in design/ and study it.
   Match layout, order of sections, spacing, corner radius, colors, icons, font sizes and wording.
   Each design image shows 3 phone screens side by side (left, middle, right).
2. DATA: All data comes from lib/data/ (mock repositories). Never hard-code data inside widgets.
   Where a design image shows numbers or names that contradict the mock data, the MOCK DATA WINS.
3. COUNTS: Every count on a tab, badge, tile or "X of Y" is computed from the mock lists, so they
   always agree. Org-wide totals larger than 50 (e.g. 12,458 assets) are stored as summary figures;
   lists then show sample records plus a "Showing X of Y" footer.
4. EVERY TAP WORKS: Every button, tile, chip, tab, list row, icon and menu item must do something real:
   navigate, change state, open a dialog/bottom sheet, pick a photo/file, or start a simulated process.
   If a feature truly cannot work offline/hard-coded, show a SnackBar that says what WOULD happen
   (e.g. "Signed in with Google (demo)"). No dead taps, ever.
5. STATE: Actions change in-memory state through Riverpod notifiers, and every screen that shows that
   data updates immediately (e.g. closing a work order updates the list, badges and Home).
   State resets when the app restarts. That's fine for this demo.
6. DEMO CLOCK: "Now" is always DemoClock.now = Friday 25 Sep 2026, 10:30 AM (Asia/Dubai).
   All "5 mins ago", "Due in 1h 20m", "Overdue" etc. are computed from DemoClock, never DateTime.now().
7. STACK: Flutter stable, Dart 3, Material 3, flutter_riverpod (hand-written Notifier classes, no code
   generation), go_router, fl_chart, mobile_scanner, image_picker, file_picker, intl, shimmer.
   No freezed. build_runner for drift only (`dart run build_runner build --delete-conflicting-outputs --force-jit`).
   Add other packages only when a prompt names them (also: drift, drift_flutter, sqlite3_flutter_libs,
   path_provider, nfc_manager, shared_preferences, printing, pdf, share_plus, video_player).
   Scans, locations and tag links are stored in SQLite via drift (lib/data/db/). Screens read them through
   Riverpod StreamProviders using .watch(). Every scan from any source goes through ScanService.
8. QUALITY: `flutter analyze` must be clean after every prompt. Reuse shared widgets from
   lib/core/widgets/. Don't duplicate UI code.
9. After finishing each prompt: run `flutter analyze`, fix everything, then give me a short summary
   of what was built and a checklist of every button on the new screens and what it does.
10. The bottom bar with the centre Scan button is visible on every screen after login. Never create a screen
   or route that hides it. Every route is a child of the StatefulShellRoute (never push onto the root
   navigator); dialogs and pickers pass `useRootNavigator: false` so they open on the tab's navigator, under
   the bar. Only Splash, Login, Forgot Password, Authenticator, Authenticator Setup and Auth diagnostics (the
   pre-login copy; Settings opens the in-shell one) are outside the shell.

## Project map (kept up to date)
- `prompts/` — the build prompts, run in order (01 … 19). `design/` — the 16 design images.
- `lib/app/theme/` — `AppColors` (all colors, sampled from design/), `AppTheme`, text styles.
- `lib/app/router/` — `app_router.dart` (go_router + StatefulShellRoute), `routes.dart` (all path constants).
- `lib/core/widgets/` — shared widgets (AppHeader, PageTitle, chips, tiles, cards, sheets …).
- `lib/features/` — one folder per bottom-bar tab (matches the bar and `routes.dart`):
  ```
  lib/features/
    auth/                 splash, login, forgot password, authenticator
    home/                 home, my tasks, my approvals, quick actions
    assets/               asset list + Asset 360° detail
      scan/               scan, scan result, scan history, demo scan
    work/                 work_hub_screen.dart
      maintenance/  inspection/  issues/  wip/  movement/  audit/
    more/                 all_modules.dart
      registration/  tracking/  documents/  inventory/  alerts/  sync/
      insights/           reports, financial, contracts & warranty
      account/            profile, settings (+ data check, demo tags), help, admin
  ```
  Shared pickers (`asset_picker.dart`, `location_picker.dart`, `scan_capture.dart`) live in `lib/core/widgets/`
  and are exported from `widgets.dart`.
- RULE: New screens go in the folder of the bottom-bar tab their route lives under (see routes.dart). Use package imports only.
- Shell: 4 branches (Home, Assets, Work, More) with `branchKeys` in `app_router.dart`. The bar's Scan button
  pushes `Routes.scanFrom(location)` (scan routes exist under every tab, like notifications/profile, so Back
  returns to the origin); `Routes.scan` / `Routes.scanHistory` are markers resolved by `openRoute`. More opens
  the All Modules sheet (`features/more/all_modules.dart`: `allModules`, `moreModules`, `openModule`) on the
  current branch navigator; `/more` itself is the All Modules page. New modules: Audit & Compliance
  (`/work/audit`), Contracts & Warranty, Financial, Reports & Analytics, Administration (`/more/...`).
  `test/shell_test.dart` visits every route and checks the bar + Scan button.
- Design notes: the bottom bar is WHITE with a raised violet Scan button (the designs win over prompt
  text that says "purple bottom bar"). Screens are a white rounded sheet overlapping the purple header.
- `lib/data/` — models/, mock/ (seed per module), repositories/ (one Notifier each). Counts come from the
  query extensions in each repository (e.g. `wos.mine(userId)`, `inspections.dueToday`, `issues.open`) —
  use those, never re-implement a count in a screen. `lib/data/data_check.dart` runs every check
  (screen: More → Settings → Developer → Data check; test: test/data_check_test.dart).
- Count definitions: My Work Orders = active WOs assigned to OR coordinated by the user (Home "Work Orders"
  tile shows the same number). Inspections "Due Today" (hub + Home) = not completed & due today (incl. overdue);
  "Due" tab = not completed, not overdue, due within 7 days. Summary figures (12,458 assets, 124 inventory
  items, 124 WIP, 64 documents, tracking 178) live in summary objects; lists show "Showing X of Y".
- Assets (prompt 05): `features/assets/` — list, Asset 360° detail (+ `asset_tabs.dart`, `asset_iot_tab.dart`,
  `asset_overview_tab.dart`, `asset_actions.dart` sheets). Finance/age/warranty maths is the `AssetFinance` extension
  in `assets_repository.dart`; "My Assets" = `myAssetsProvider`. Forms opened for one asset use
  `Routes.withAsset(route, id)` (`?asset=`). `core/widgets/scan_capture.dart` = camera scan that returns a code.
  Shared widgets added: `Code39Barcode`, `IconFilterChip`, `TagLabel`.
- Registration (backend-aligned): `features/more/registration/` — hub (+ bulk CSV panel, `bulk_import.dart`, My Drafts),
  `register_asset_screen.dart` = web steps 1–5 (`step_basic/classification/location/purchase/additional.dart`) + mobile
  Review (`registration_review.dart`); field widgets in `registration_widgets.dart` / `registration_fields.dart` take an
  `error:` keyed by backend path. Model = `data/models/asset_registration.dart` (`AssetRegistration`, field-for-field the
  swagger DTOs in `docs/api_samples/swagger.json`, `toJson`/`fromJson`; app-only Parent Asset / IoT / Assess ratings in
  `local` = `RegistrationLocalExtras`, stored via `toStorageJson`, never sent). Asset ↔ registration mapping =
  `asset_registration_mapping.dart` (`toAsset`, `toRegistration`). Rules + messages = `data/validation/
  asset_registration_validator.dart` (Next = required + rules, Save as Draft = rules only, keys like "Purchase.PurchaseCost").
  Drafts = `registration_drafts_repository.dart` (shared_preferences, survive restart, `assetRegistrationId` DRAFT-0001,
  `currentStep`). Category / Sub Category / Asset Type / Criticality are entered in step 2 only; criticality is written to
  both basicInformation and classification. Location IDs = location codes (`locationCodeOf` in data/db/location_seed.dart).
  Value lists: ONLY `data/reference/asset_options.dart` (statuses = 4 values; any other raw value, e.g. Inactive / Retired,
  is grey and counts as Other via `AssetStatus.bucketOf`; TEMP lists until the Master Data API). Category tree, countries:
  `registration_options.dart`; spec templates: `technical_templates.dart`. Asset status chips: `AssetStatusChip`.
  Web screenshots: `design/web_registration/`. Report: `docs/registration_backend_report.md`. Tests: test/registration_test.dart
  (swagger field names, round trip, validator, drafts restart, end-to-end generator).
- RUN / BUILD (defaults = DEMO CLOUD; README "Run / build"): plain `flutter run` / `flutter build apk` = API mode against
  https://a360demo.purpleiq.ai (`kUseApi` defaults to true, every `k*BaseUrl` defaults to `kDemoCloudUrl`; "DEV/demo
  defaults — live builds use env/api_live.json"), no switcher, strict network config. `--dart-define-from-file=`
  env/api_demo.json = demo cloud + server switcher; env/api_live.json = https://a360.purpleiq.ai, no developer tools;
  env/api_dev.json / env/api_old_26.json = OFFICE SERVERS (office Wi-Fi only; 172.16.100.29 / .26, each service on its
  port 5401 / 5300 / 5018 / 5500 / 5470 / 5460 / 5490). `--dart-define=USE_API=false` = mock mode: `MockModeBanner`
  (core/widgets/mock_mode_banner.dart, MaterialApp `builder` in app/app.dart) = orange strip "MOCK MODE — demo data, not
  connected to a server" under the status bar on every screen incl. Login; never in API mode (test/mock_mode_banner_test.dart).
  Users sign in with the USERNAME (e.g. admin), not the email. Tests run in mock mode: flutter_test_config.dart sets
  `debugApiMode = false`; tests that switch API mode on reset it to `false` (never `null` = the API-mode default).
- Backend API (cloud: one https gateway, see CLOUD below; office servers: services called DIRECTLY on their ports): `lib/data/api/` — `api_config.dart` (`kUseApi` /
  `apiMode` (tests: `debugApiMode`), `kApiBaseUrl` = Asset service (office port 5401), `kMediaBaseUrl` = Media 5300, `kAuthBaseUrl` =
  login 5018, optional `kDevToken`; dart-defines only; `BackendService` enum = base URL + config problem per service),
  `api_client.dart` (`dioProvider` / `apiClientProvider` = Asset, `mediaDioProvider` / `mediaClientProvider` = Media;
  `AuthInterceptor` = session access token if any (never blocks), one shared refresh on 401 then retry),
  `media_api.dart` (`MediaApi.upload` → POST /api/media/upload, `resolveMediaUrl` localhost → MEDIA_BASE_URL,
  `mediaHeadersProvider`), `api_exception.dart` (400 →
  `fieldErrors`, server `message` first), `auth_api.dart` (login service, own Dio, every call recorded redacted in
  `auth_diagnostics.dart`), `auth_models.dart` (TOLERANT parsing: `LoginResult`, `TokenPair` (expiresIn / expiresAt /
  JWT exp / 30 min), `CurrentUser`, `AuthRole`, `redactSecrets`), `token_store.dart` (refresh token in
  flutter_secure_storage only with Remember me). Session: `data/repositories/auth_repository.dart` (`AuthNotifier`:
  signedOut → twoFactorPending → signedIn; `enterApp()` after the 1 s success animation flips `sessionProvider`, which
  the router reads; `restore()` on Splash). `currentUserProvider` shows the /me user in API mode (person record stays
  the demo user so mock modules keep working). Screens: `features/auth/authenticator_setup_screen.dart`,
  `auth_diagnostics_screen.dart` (`/auth-diagnostics`, `/more/settings/auth-diagnostics`); Login / Authenticator /
  Splash / confirmLogout / Profile branch on `apiMode`. Shared: `showContactAdminSheet`, `showSignInSuccess`
  (auth_widgets.dart). `connection_repository.dart` (Test connection = GET /health on AUTH / ASSET / MEDIA / MASTER DATA) + `backend_connection_card.dart` (Administration). Sources:
  `docs/api/useraccount_swagger.json` (requests only), `docs/api/openapi.json` (not downloaded yet); unknowns in
  `docs/questions_for_backend.md`. Tests: test/api_client_test.dart, test/auth_api_test.dart (fake adapters).
  Access (backend A360AccessGuard): every service's `/api/*` needs the Bearer token (401 → refresh → retry);
  POST/PUT/PATCH/DELETE also need the role's create / edit / delete on the service's module ("Assets", "Dashboard",
  "Master Data Management"; Media = token only) → 403 = `ApiException.isForbidden`, message "You don't have permission
  for this. <server reason>", `LoadErrorState` shows "No access"; never a sign-out. Guard 503 =
  `ApiErrorKind.permissionCheck` ("Permissions couldn't be checked — try again shortly"; `context.showApiError(e,
  onRetry:)` = SnackBar with Retry). ADMIN_BASE_URL (`kAdminBaseUrl`, office port 5460, `BackendService.admin`) and TRACKING_BASE_URL
  (`kTrackingBaseUrl`, office port 5490, `BackendService.tracking`) = 6th / 7th services in Diagnostics / Test connection. WebSocket: Bearer header on the
  upgrade. `/uploads/...` files are public. Login 2FA method "email" (older "otp") = `isEmailMethod`.
- CLOUD: env/api_demo.json (https://a360demo.purpleiq.ai, switcher on) / env/api_live.json (https://a360.purpleiq.ai,
  switcher off) = ONE https gateway as the base URL of all 7 services (`usesSingleGateway`; `isGatewayOrigin` = an https
  override is used as-is, no ports). Test connection through the gateway: `/health`, `/gateway/health`, then per
  service `gatewayHealthPaths`, else "via gateway" + `gatewayProbePaths` (HTML reply = the web app answered = not
  reachable; a360demo serves index.html for every */health). WebSocket = `/api/dashboards/network-status/gateways/live`,
  fallback `/live` on a 404 upgrade (`isNotFoundUpgrade`), token as Bearer header AND `?access_token=` (`withAccessToken`;
  never log it). Media: https URLs kept as returned; localhost / old http office-IP `/uploads/` → MEDIA_BASE_URL.
  Cleartext: `android/app/build.gradle.kts` picks `@xml/network_security_config_dev` (http only to .26 / .29) or
  `@xml/network_security_config` (none) from the dart-defines (dev config only for an `http://` URL or SHOW_SERVER_SWITCHER=true; a plain build = strict); `httpsOnlyBuild` → `HttpsOnlyInterceptor`. Route list for
  the backend team: `docs/api_routes_used.md` (keep it updated when adding calls).
- Server switcher (dev builds, `SHOW_SERVER_SWITCHER=true` in env/api_demo.json / env/api_dev.json; its "build default" = Demo cloud without an env file; `showServerSwitcher` /
  `debugShowServerSwitcher`): code reads the EFFECTIVE URLs (`apiBaseUrl`, `authBaseUrl` … / `BackendService.baseUrl`;
  `buildUrl` = the dart-define) — never the `k*BaseUrl` consts. `serverOverride` (scheme + host) replaces the host, ports
  stay (an https override = gateway, used as-is); presets `serverPresets` (Demo cloud / .29 / .26) + Custom (IP, host or https URL); `serverDisplayOf`. Saved by `ServerNotifier` (`serverProvider`,
  data/repositories/server_repository.dart, shared_preferences; `loadSavedServer()` in main before runApp; ignored when
  the flag is off). Every service Dio watches `serverProvider`. UI = `showServerSwitcherSheet` / `switchServer`
  (core/widgets/server_switcher.dart: sign-out via `signOutForServerSwitch`, clears drift CachedResponses + floor-plan
  disk cache + image cache, then `AppRestartScope.restart` (app/app_restart.dart, fresh ProviderScope → Splash → Login)).
  Entry points: Settings → Developer "Backend server", Login grey "Server: …" label, Auth diagnostics button.
  Tests: test/server_switcher_test.dart.
  API samples (same flag): Settings → Developer "API samples" = `/more/settings/api-samples`
  (`features/more/account/api_samples_screen.dart`; logic `data/api/api_samples.dart`: `apiSamples` presets, Custom
  row, `fetchSample` via the app's ApiClients (token + current server), `shortenSample` = lists → 3 items + secret keys
  token|password|secret|otp|qrcode|apiKey|privateKey (not plain "key") → 6 chars + "…", `prettySample` ≤ 4,000 chars, `copyText`). Tests:
  test/api_samples_test.dart.
- Assets live phase (apiMode = true: NO mock assets anywhere; apiMode = false unchanged): API `lib/data/api/assets/`
  (`assets_api.dart` `AssetsApi` / `assetsApiProvider`: list, filters, get, lookup, drafts + steps + submit, options,
  categories / types / models, images, documents, components tree, condition, criticality; `asset_api_models.dart`; full
  record = `AssetRegistration`). Providers: `live_assets_repository.dart` (`liveAssetListProvider(query)` paged 20,
  `assetSummaryProvider`, `recentLiveAssetsProvider`, `liveAssetProvider(id)` + images / documents / tree / condition /
  criticality, `liveAssetProviders(id)` to invalidate, dropdown providers, `liveFavoritesProvider` = device only,
  `myUserIdProvider`), `live_uploads.dart` (`AssetUploader`: `AssetFileRules.check` → Media upload → asset-images /
  asset-documents), `live_registration_repository.dart` (server drafts, `applyServerReply`). Screens branch on `apiMode`:
  `features/assets/live/` (list, filter/sort sheets, detail `live_detail_*`, upload, condition, more actions),
  registration `live_options.dart` (`RegLists`), Home `sections/live_home.dart` (`HomeNotAvailableCard`), scan
  `core/scanning/live_asset_lookup.dart` (GET /lookup, fallback search + exact match). No backend yet → `NotAvailableYet` /
  `showNotAvailableYet` (core/widgets/live_states.dart). Tests: `test/live/` (`FakeAssetBackend` (+ `addAssignment`,
  one-shot `failNext`), `no_mock_assets_test.dart`). Edit Asset Status: a server-set value not in /options = "(set by system)".
- Master Data (`MASTER_DATA_BASE_URL`, default demo cloud; office port 5500): `lib/data/api/master_data/` —
  `master_data_models.dart` (typed `Md*` models per contract, `MdEntry` id/name/code/status, `mdParseList` drops
  inactive rows), `master_data_api.dart` (paths; lists asked with `status=Active`), `master_data_repository.dart`
  (`MasterDataRepository.fetch`: drift `CachedResponses` copy used only on no network / timeout; session providers
  `mdCategoriesProvider`, `mdSubCategoriesProvider(categoryId)`, `mdAssetTypesProvider(categoryId)`,
  `mdAssetModelsProvider(assetTypeId)`, `mdEmployeesProvider`, `mdLocationTreeProvider` … ; `refreshMasterData`,
  `masterDataSessionProvider` = reload when the form is reopened), `location_index.dart` (`MdLocationIndex`,
  `MdLocationPath` levels by depth Country → Room, `writeTo(AssetLocation)` = ids + names). API-mode registration lists
  = `RegLists` (live_options.dart; values saved as NAMES; Cost Center still local; fixed lists from Asset `/options`).
  Locations: `MasterLocationField` / `MasterLocationSelector` (core/widgets/master_location_field.dart). People:
  API-mode `showPersonPicker` / `PersonField` = employees (`masterPersonProvider`, id = employee record id).
  `features/assets/live/live_assignment_screens.dart`: `LiveAssignCustodianScreen` / `LiveCheckInOutScreen`
  (`AssetsApi.createAssignment` = POST /api/asset-assignments, assignTo Employee; Check In (tab opens by itself when the
  asset has an Active assignment) and `LiveReturnAssetScreen` (`/work/movement/return`) end it: `activeAssignment` →
  POST /{id}/return {assetRegistrationIds, returnDate, remarks = condition + note}, mixin `_ReturnSubmit`;
  "Assignment History" card on the detail = `liveAssignmentsProvider`) and
  `LiveMoveScreen` (MasterLocationField → PUT locationAssignment, `movedTo`); routed from More Actions,
  the live asset grid and `/work/movement/{transfer,check-out,assign}` in API mode. AssignTo = `/api/asset-assignments/
  options` (`assignmentOptionsProvider`, `AssignmentOptions.employee`). Scans:
  `ScanService.findMasterLocation` (LOC:<code> via location code, tag links hold the Master Data id,
  `ScanResult.masterLocation`). Filter sheet merges Master Data values with `/filters`. Report:
  `docs/master_data_report.md`. Tests: `test/live/master_data_test.dart` (fake routes in `FakeAssetBackend.seedMasterData`).
- Edit / delete (API mode): `PUT /api/asset-registrations/{id}` REPLACES each section sent, so only changed sections
  are sent and each one COMPLETE: `UpdateAssetRegistrationRequest.changes(original, edited)` (asset_api_models.dart),
  `LiveAssetEditor.save / delete` (live_assets_repository.dart; refreshes asset + lists). Edit Asset =
  `/assets/detail/:id/edit` → `RegisterAssetScreen.edit` ("Save changes", no drafts); inline Key Information =
  `features/assets/live/live_key_information.dart`; Delete = detail ⋮ (soft delete, back to the list). Status chip
  colours = `AssetOptions.toneOf` (blue Assigned). Report: `docs/asset_edit_report.md`; tests:
  `test/live/asset_edit_live_test.dart` (the fake backend keeps `stored` and replaces sections on PUT).
- Home dashboard (API mode, Dashboard service, `DASHBOARD_BASE_URL`, default demo cloud; office port 5470,
  `BackendService.dashboard`, `dashboardClientProvider`): `lib/data/api/dashboard/` — `dashboard_models.dart` (`Dash*`
  per MobileDashboardContracts.cs, `NetworkStatusCounts`, `TagRecordCount`), `dashboard_api.dart` (`DashboardApi`: one
  method per endpoint, only the query params each endpoint reads; `liveUri`), `network_status_live.dart`
  (`NetworkStatusSocket`: backoff 2/5/10/30 s, injectable `LiveSocketConnector` / `LiveScheduler`). Providers:
  `data/repositories/dashboard_repository.dart` (`dash*Provider` per endpoint, paged `dashAlertsProvider` /
  `dashRecentAssetsProvider`, `dashMyTasksProvider(site)` (token required, 401 without), `dashSiteProvider` +
  `dashSitesProvider` = Home site selector in API mode (EVERY mobile endpoint takes `site=`; every card and
  drill-down follows it), `liveDevicesProvider` + `setActive`, `refreshDashboard`). My Tasks = `features/home/
  live_my_tasks.dart` (card + `/home/tasks` screen). Status colours by group key = `dashStatusTone` / `DashStatusChip`
  (dash_ui.dart). Dashboard ids: alert / task / activity `assetId` = ASSET TAG → `openAssetByTag` / `AssetTagLink`
  (lookup `type=assetTag`); tags open `assetRegistrationId`.
  UI: every Home card branches to `sections/live_dashboard_cards.dart` (each card = its own endpoint, `DashSection`
  = shimmer / error + Retry / empty message; /mobile/home = greeting + 4 counters only), `sections/live_devices_card.dart`
  (socket only while Home is visible (`TickerMode`) and the app is resumed), `features/home/devices_screen.dart`
  (`/home/devices`), drill-downs in `drilldowns/live/` (each mock drill-down returns its live screen in API mode;
  Recent Assets takes `?status=&type=&site=`, Recent Alerts `?severity=`), outdoor pins = `dash_map.dart` (flutter_map + OSM; only the Tracking Live Map outdoor view uses it now),
  ASSET LOCATION card + `/home/asset-location` drill-down (API mode) = the live INDOOR floor plan, NOT the GPS map and NOT
  the Dashboard `/mobile/asset-locations` call: `sections/live_floor_preview.dart` (`LiveFloorPreview`; floor plan with the most
  located assets = `homeFloorProvider` (data/repositories/home_floor_repository.dart: `busiestFloorPlan` over GET /overview),
  `RtlFloorMap(preview: true)` + `RtlAnimatedMarkerLayer`, header floor name / "N assets · M online" / Live dot, same `rtlProvider`
  = ONE tags socket (scope set while Home is on show; RealTimeLocationView only sets its scope while ITS tab is on show,
  `TickerMode`), `LivePollingScope` stops it when Home is hidden; tap / View Map = `openRealTimeLocation` =
  `Routes.trackingMap(view: 'rtl', floorPlan:)` → RTL opens on that floor; Tracking not licensed = lock tile, licence sheet,
  no Tracking call; nothing located = "No assets on the floor plans yet"). Tests `test/live/home_floor_test.dart`,
  shared bits `dash_ui.dart`. Tests: `test/live/dashboard_test.dart` (samples in
  `dashboard_samples.dart`; `flutter_test_config.dart` gives every test an idle fake socket). Report:
  `docs/home_dashboard_report.md`.
- Tracking & IoT live (API mode; TRACKING_BASE_URL 5490 = `BackendService.tracking`, `trackingClientProvider`;
  Administration maps via `adminClientProvider`): API `lib/data/api/tracking/` (`TrackingApi`, `Trk*` models, `jUtc` =
  unmarked times are UTC) and `lib/data/api/admin/` (`AdminMapsApi`, `MapFloorPlan` / `MapZone` / `MapPlot` / `MapLayer`,
  `MapLayerToggles.fromServer`, `PlanFrame` = plan % → `CrsSimple` LatLng, longer side 1 unit). Join + rules:
  `lib/data/tracking/tracked_assets.dart` (`buildTrackedAssets`, `TrackingSnapshot`, `staleAfter` 10 min, `TrackRange`
  1 h / 24 h / 7 d with `serverDays`). Providers: `tracking_live_repository.dart` (`trkLiveProvider` poller: 5 s devices +
  health + alert count, location events / tags / sensors every 6th round; `attach`/`detach` via `LivePollingScope`
  (TickerMode + lifecycle); `trkSensorsProvider`, `trkReadingsProvider`, `trkAlertsProvider`, `publishedPlanProvider`,
  `planZones/Plots/LayersProvider`, `geofenceZonesProvider`, `FloorPlanImageCache` memory + disk). Positions are
  ZONE-LEVEL (zone name of the newest location event); plot markers are admin placements — never invent x / y.
  UI `lib/features/more/tracking/live/` (hub + `Routes.trackingMap(view:, location:, zone:, geofence:)`,
  `FloorPlanMap`, `OutdoorMap`, `AssetZoneMap`, `LiveAssetTrackingScreen`, `/more/tracking/sensor/:sensorId`,
  `/more/tracking/alerts`); asset IoT tab `features/assets/live/live_detail_iot.dart`. The mock hub / asset tracking
  screens return the live ones when `apiMode`. Shared: `TrackingHubTabs`, `CounterTiles`, `MapRoundButton`.
  Asset List tab = ALL Asset service assets (`live_tracking_assets_tab.dart`: `liveAssetListProvider`, server search +
  `showLiveFilterSheet`, Load more; tracking facts via `TrackingSnapshot.forRegistered(id, tag)` /
  `TrackingRegistry.recordFor`, else "Not tracked"); records matching no registered asset = `trackingRegistryProvider`
  (data/repositories/tracking_registry.dart, GET /lookup per record) → "Unregistered tracking records: N" read-only sheet.
  Live Map + Geofencing tabs = `LiveLocationView` (`live_location_tree.dart`): LIVE LOCATION TREE Site → Building →
  Floor → Zone while no Master Data site / building / floor has coordinates, else the map (`LiveMapTab`) with a Tree / Map
  toggle; deep links open the map. Placement = pure `lib/data/tracking/live_locations.dart` (`buildLocationTree`: tag →
  latest `lastToGatewayId` → gateway's site; registered building / floor / zone only when in that site; unknown / missing
  gateways → Unplaced; online = `lastChangedAt` ≤ 10 min). Data: `live_locations_repository.dart` (`liveLocProvider`
  poller = location-updates every 10 s + gateways / network-status tags every 6th round, `LivePoller` via
  `LivePollingScope(poller:)`; `locationTreeProvider(query)`, `registeredPlacesProvider`). Map pins = live counts
  (`geoPlaces(liveCount:)`, floors too); a floor without a published plan but with a Master Data picture =
  `FloorPictureView` + `LiveZoneCounts`. Never invent coordinates; no zone drawing on mobile (`LiveGeofencingTab` unused).
  KEY RULE (wins over the gateways list): `lastToGatewayId` = a PLOTTED device (plot itemId / deviceId / code, case-
  insensitive) → `devicePlaces` (that device's map zone, zone `location` / plan floor → Master Data site / building /
  floor / zone). Plans: `visibleFloorPlansProvider` (`planVisible`: Published; Draft only when SHOW_SERVER_SWITCHER;
  Archived never), `floorPlanForProvider(floorId)`, `planDataProvider` (zones + plots of every visible plan). Floor plan
  view (`_PlanView` in live_map_tab.dart + `FloorPlanMap(live:)`): frame = image's real pixels (`frameFor`), zones 25 %
  fill (geofence dashed), live badge "N assets · M alerts", `buildFloorLive` → asset plot status / "moved" badge /
  device clusters (`FloorLive`), `showLiveZoneSheet`, `FloorPlanLegend`, `LiveUpdatedAgo`; markers keyed
  `plot-{kind}:{itemId}`. location-updates polled with `days=1`. Without coordinates the second toggle is "Floor plans"
  (Site → Building → Floor pickers, map icon on floors with a plan); the Outdoor view only with coordinates.
  OUTDOOR map whenever ANY source has coordinates (`geoAssetsProvider` in data/repositories/asset_map_repository.dart:
  Dashboard /mobile/asset-locations + Asset /api/asset-dashboard/locations pins, or Master Data): `OutdoorMap(assets:)`
  draws the Home `DashAssetPin`s; a pin's card offers "Floor plan". Toggle order Map → Floor plans → Tree (`LocationMode`;
  `LiveMapTab(view:, onViewChanged:)` is controlled). VIEW ON MAP = `openAssetOnMap(context, id)`
  (live/open_asset_on_map.dart → `resolveAssetMapTarget`: live zone via tag → plot → coordinates → SnackBar "This asset
  has no map location yet"); route `Routes.trackingMap(asset:, plot:)` zooms (`FloorPlanMap(focus:)`) / centres
  (`OutdoorMap(focusAssetId:)`). Used by the asset grids, More Actions, live scan result, IoT tab, Asset Tracking.
  Tests `test/live/live_location_tree_test.dart`.
  Report: `docs/tracking_iot_report.md`; tests `test/live/tracking_live_test.dart` (+ `tracking_samples.dart`).
- Real-Time Location + Locate (API mode; docs/api/MOBILE-API-HANDOFF.md 0–2): Tracking hub Live Map / Geofencing tabs =
  `RealTimeLocationView` (`features/more/tracking/live/rtl/rtl_view.dart`) with a "Real-time | Locations" toggle
  (Locations = the old `LiveLocationView` tree / floor plans / outdoor map; deep links with `view=locations|floor|outdoor`
  or a location / zone / geofence open it; `view=rtl&asset=` = View on Map focus). Data: `rtl_api.dart` / `rtl_models.dart`
  (`RtlOverview`, `RtlAsset`, `RtlEventPage`, `RtlTrail`, `LocateCommandRecord`), `rtl_repository.dart` (`rtlProvider` =
  tags/live WebSocket (`data/api/tracking/tag_live.dart`: `TagsLiveSocket` backoff 1 → 30 s + fresh token, `TagLiveList`,
  `overlayTags` lays tag rows over the overview: location / freshness / rssi / battery, Moving = gateway or zone change
  seen < 60 s else Stationary while Live, counters recomputed; the NEWER reading wins (a row older than the overview's
  `location.at` is ignored, so the 30 s refresh never moves a marker back); `RtlAsset.x/y/positionAt` = the row's gateway plot in % of
  the plan. PLACEMENT (`placeAssets(assets, plots, zones:, frame:)`): an asset whose `location.zoneId` is a zone of the
  shown plan sits at its ZONE SPOT = the web's `zoneSpots()` ported 1:1 (`zoneSpotsFor` in rtl_logic.dart: grid over the zone's
  box inset 10 %, cells outside a polygon / 92 % of a circle skipped, cell size sqrt(area / n) shrinking 15 % until n fit, assets
  sorted by id (`compareAssetIds`), so spots are stable and never overlap); else the plot of its gateway (`pointOf` = newest row
  x/y else the plot; fanned / count bubble); else "Not on this floor plan". A zone-level layout identical to the web's is
  allowed (it shows ZONE PRESENCE, not a precise position); exact positions are still never invented. Markers glide 1.2 s to a
  new spot and a Moving asset that changed zone leaves the web's fading trail (dashed green, 8 s) —
  `rtl_animated_markers.dart` `RtlAnimatedMarkerLayer`, keyed by asset id; LOCATE (target icon, asset card Show on map, View on Map = `_show` in rtl_view.dart) = fit the asset's ZONE (padding 40, like the
  web's `applyAssetFocus`; no zone on the plan → zoom 3 on its marker; no marker → nothing moves) and pulse the ASSET marker red
  ~5 s (`_FannedAsset`, `rtlLocateColor`), then a steady red outline while selected — never the gateway; "No location" +
  reason via SnackBar / lists (`rtlNoLocationReason`: no tag linked / tag not heard yet or offline / gateway not plotted on a
  floor plan; `rtlNoFloorPlanReason`; `rtlUnplacedReason` = not drawn on THIS plan); tests `test/live/rtl_locate_test.dart`; header "Live · N s ago" (last frame) / "Polling" /
  "Paused"; Auth diagnostics → "Live map socket" card = `rtlSocketDiagProvider`, URL without the token, errors via
  `redactTokens`) + overview every 30 s +
  GET /tags every 10 s while the socket is down, via `LivePollingScope(poller:)` (closed when hidden), `setScope(siteId, floorPlanId)`; `rtlAssetProvider(id)`,
  `rtlAllAssetsProvider(site)`, events / trail / floors / plans / zones / device plots, `locateSessionFactoryProvider`,
  `locateConnectorProvider`). Pure rules `data/tracking/rtl_logic.dart` (`chooseFloorPlan`, `placeAssets` = asset at its
  `location.gatewayId`'s DEVICE plot (itemId / code / deviceId, case-insensitive), `fanOffsets` / `rtlFanLimit` 6 then a
  count bubble, `rtlStatusOf`, `isRestrictedZone`, `rtlFloorOptions`). Never invent exact positions (zone spots = zone presence, see above): no zone and no plotted gateway → "Not on this
  floor plan". Map = `RtlFloorMap` (rtl_map.dart), card = `showRtlAssetSheet`, events = rtl_events.dart (+ `/more/tracking/
  location-events`), Locate = locate_panel.dart (`showLocateAssetSheet`, `showLocatePanel`). LED / buzzer rules + exact
  frames `data/tracking/locate_commands.dart`; socket `data/tracking/locate_session.dart` (`/ws/locate`, Bearer header,
  401 → fresh token → `?access_token=`; never log the token; NO MQTT). Tracking / Administration clients add `clientId` /
  `tenantId` (`tenantQuery` in api_client.dart; from `CurrentUser` / `TokenPair`). More Actions (API) shows "Locate (blink /
  beep)" and the API-mode asset detail grid a "Locate" tile (`_LocateTile`, after View on Map; inert "No tag linked"
  without a tag) when the overview knows the asset's tag (`rtlAssetProvider`, no auto-retry). Panel layout =
  docs/design/locate_asset_led_buzzer_panel_mockup.html (← back to the Locate Asset list, × closes both). Tests: `test/live/rtl_test.dart` (+ `rtl_samples.dart`).
- Mobile API changes 30 Nov (docs/api/MOBILE-API-CHANGES.md; report `docs/mobile_api_changes_report.md`; SUPERSEDES the older Real-Time
  Location numbers above): tags socket backoff 2, 4, 8, 16, then 30 s (reset after a successful open), closed with code 1000; NO `/tags`
  polling; overview every 60 s while the socket is open + once 2.5 s after a zone change or a `changed` row of an unknown asset
  (`RtlNotifier.reconcileDelay`), every 10 s while it is closed ("Polling", socket rows dropped); markers glide 0.5 s (`rtlGlide`).
  "No location" = server rule (`TagLocation.noLocation`: plotted false / zoneId null / `location-stale` / `gateway-not-plotted`;
  `RtlAsset.hasLocation`, `matchIssues`): no marker, no zone, reasons `rtlReasonNoTag/NotHeard/Offline/NotPlotted`,
  `rtlNoLocationMessage` = "No location yet for NAME: REASON", "Last seen" from `lastValidLocationAt`; a tag that left the socket state
  (`TagLiveList.gone`) has no location either. Zones are keyed by `zoneId` (`rtlZoneId`), the name is the latest message
  (`zoneDisplayName`: null name → id; never cached; Zone filter maps labels → ids). Status = `data/tracking/device_status.dart`
  (`deviceStatusOf` Online ≤ 2 min / Idle ≤ 10 / Offline from `timestamp`, never the socket's `connection`; `ServerClock` /
  `rtlServerClock` offset from the overview's `generatedAt`; `rtlNow()` = server time); gateways: `gatewayStateOf(g, now:)`, gateway
  sheet (`rtl_gateway_sheet.dart`: status + assets in range, `DashGatewayStatus` from GET /network-status/gateways). LOCATE (asset row,
  Locate sheet target, View on Map, deep link) = `_show` in rtl_view.dart: FULL plan fitted (`focusNonce`), the asset BLINKS
  (`rtlBlinkLoops` × 5 s then a steady outline), every other marker dimmed 30 % (not hidden, not clustered: `fanOffsets(spread:)`), "Locating ·
  Clear" chip; no location → full plan, nothing dimmed, note banner. LED panel: "Sending…" + spinner until the FINAL commandStatus /
  error frame, server `message` as is, `{"type":"off"}`, app wait `locateAnswerTimeout` 98 s, range note `locateRangeNote`. Location History:
  `location_history.dart` (visits → Zone In / Zone Out, `historyEvents`), `location_history_screen.dart`, route `Routes.locationHistory`
  (24 h / 7 d / 31 d, GET /api/tag-ids/asset-movement/{id}); entry points: asset screen tile, map asset card. Sub assets:
  `data/api/assets/asset_hierarchy.dart` (`SubAssetIndex.build` = the web's loadSubAssets), `data/repositories/sub_assets_repository.dart`
  (`subAssetIndexProvider`, `parentTagProvider` via `findTagForAsset` over all pages of GET /api/tag-ids), UI `features/assets/live/live_sub_assets.dart`
  (`SubAssetsCard` on the asset screen, expandable strip in `LiveAssetRow`, `openParentTracking`: Locate / LED / Live Tracking on the PARENT,
  "No tag linked" = map not opened). Locate sheet + Asset List rows: NAME = title (`assetTitle` in core/asset_labels.dart, fallback
  code → id), grey `assetIdLine` (id · code · tag); "N sub assets ▾" `SubAssetChip` + inline `SubAssetPanel` (core/widgets/sub_asset_panel.dart,
  the ONE shared panel: search, rows name / "code · type", LED + Locate on the PARENT, `SubAssetTagState.none` = disabled; Locate sheet
  auto-opens a parent whose sub asset the search hit; list checks the parent tag via `parentTagProvider` when opened). `trackingMap(note:)` →
  `RealTimeLocationView.focusNote` ("MLB is on Trolley_01"). Deep link `Routes.trackingMap(view:'rtl', asset:, tag:, action: live|signal)` → `RealTimeLocationView(focusAsset,
  focusTag, action)`: signal = LED panel, live = follow (re-focus on a zone change; /ws/locate subscribe loop every 4 s); not found = "No location yet:
  ASSET (tag TAG) has not been heard by a gateway." Alerts: `AlertFeedEngine` re-reads the Open list in full every 60 s (zone names come from MDM at read
  time). Tests: test/live/mobile_api_changes_test.dart, history_and_sub_assets_test.dart, rtl_locate_test.dart, rtl_tags_live_test.dart.
- Additive backend fields 30 Nov (docs/api/MOBILE-API-CHANGES.md 623f2af7 / 6c24f10a; report `docs/mobile_api_changes_report.md`, "Round 2"):
  server clock = `serverTime` of every tags/live frame (`ServerClock.observe(rank: rankFrame)`, refreshed per frame; overview `generatedAt`
  = rank 2, `Date` header = rank 1, a lower rank only when the better one has been quiet 90 s); `connection` is 2 / 10 min but the
  label is still re-derived from `timestamp` (`RtlNotifier.ageInterval` 15 s while open). Zone ids are GUIDs: `ZoneDirectory` /
  `zoneDirectoryProvider` (GET /api/real-time-location/zones, `ZoneDirectoryNotifier`: on first use, every 61 s, on an unknown id) maps
  every zoneId to its CURRENT name (`applyZoneNames` on the overview, `alertZoneText`, `LocationVisit.placeWith/movementWith`); fall back to the
  message's zoneName, then the id. Alerts store `FeedAlert.zoneId`; `AlertFeedEngine` full re-read only while a kept item has no zoneId.
  Location History = GET /api/tag-ids/zone-visits (all pages, newest first, `LocationVisit.fromZoneVisit`, `historyEvents`), fallback
  asset-movement/{id}. Sub assets by `assetRegistrationId` (`SubAssetIndex.forAsset`), tag text only for older servers. Tag lookup
  `getTagIds(assetRegistrationId:)`. Gateways: `DashGatewayStatus` name / type / assetsInRange, repeater icon on the map (`repeaterIds`), sheet.
- Scan (prompt 07): `features/assets/scan/` — `scan_screen.dart` (QR camera + simulated NFC/RFID/BLE, Manual Entry, Multi Scan,
  debug "Simulate scan" chip), `scan_result_screen.dart` (Asset Identified), `scan_history_screen.dart`. Every scan goes
  through `openScannedCode` (`scan_flow.dart`), which records history and routes. Code matching = `ScanHistoryNotifier.resolve`
  (asset ID/tag/barcode/serial, part number, `LOC:` location). Beacons/demo tags in `scans_mock.dart`. Shared action grid =
  `assetActions()` in `asset_actions.dart`. Developer → Print demo tags = `more/account/demo_tags_screen.dart`.
  Shared: `PulseRings`, `SheetTitle`/`sheetFrame` (dialogs.dart), `AppLauncher.openAppSettings`.
- Tracking (prompt 08): `features/more/tracking/` — hub (`tracking_hub_screen.dart`: Live Map / Asset List / Sensors /
  Geofencing), `asset_tracking_screen.dart` (5 tabs + route playback sheet), `telemetry_view.dart` (Telemetry tab +
  full-screen zoomable chart), `tracking_pages.dart` (activity log, Add Zone drawing), `tracking_map.dart` (`TrackingMap`:
  badge pins, callout, trail, geofences, 2D/3D, zoom). Data: `trackingProvider` (geofences, allowed zones, zone events),
  `trackingLiveProvider` (watch it to run the 3 s FL-012 simulation), `sensorsProvider`, `metricsFor` +
  `telemetryHistory` (deterministic per asset/metric/range), `routePlayback`. Shared: `TrendChart`, `Sparkline`
  (core/widgets/trend_chart.dart), `SignalBars` (tracking_widgets.dart). Home's floor-plan legend keeps the design-02
  colours (`trackedKindColor`); the tracking module uses `pinLook` (design 06).
- Movement (prompt 09): `features/work/movement/` — hub (`movement_hub_screen.dart`), 5-step `transfer_asset_screen.dart`
  (`?asset=` / `?assets=` → one request per asset), `custody_screen.dart` (Check Out / Check In / Assign Custodian /
  Return, enum `CustodyAction`), `movement_pages.dart` (request detail with Approve/Reject/Cancel/In Transit/Received,
  Movement History). Shared: `MovementSummary` (Review layout, read-only in detail), `MoveStatusTimeline`,
  `rejectMovement` (also used by My Approvals), `AssetChooser`, `SelectedAssetCard`. `MovePlace.party` = department /
  person destination (asset location unchanged); `MovePlace.assetLocation` = location written on completion.
  Core: `AttachmentTile` + `showAttachmentPreview`, `DateBox(firstDate:)`, read-only `PhotoStrip` (no `onAdd`).
- Maintenance (prompt 10): `features/work/maintenance/` — hub (`maintenance_hub_screen.dart`, `?tab=mine|pm|overdue|all`),
  `work_order_screen.dart` (Overview / Parts / History / Documents, `?tab=`), `wo_tasks_tab.dart`, `wo_actions.dart`
  (`changeWoStatus` = the status rules: On Hold asks a reason, Completed/Closed need every task done, Closed runs the
  close-out with resolution, labour, parts used and signature), `maintenance_lists.dart` (PM schedules, Breakdowns,
  Service History). The editable task is `WorkOrder.openTaskId` (in progress, else first unfinished). Shared:
  `SignaturePad` / `SignaturePainter` (eager pan: wins over scroll views), `DueCountdownChip`, `PersonLine`, `WoRow`.
  `ChipTone.forPriority`: Low is blue (prompt 10).
- Checklist engine (prompt 11): `lib/core/checklist/` — `checklist.dart` (`CheckItem` types tick / choice / yesNo /
  number (unit + range) / text / photo / signature; first option = good answer, others negative; `CheckSection`,
  `ChecklistX.updateItem`) and `checklist_widgets.dart` (`CheckItemView`, `CheckSectionHeader`, `ChecklistProgress`,
  `RadioChip`). Used by inspections and by WO tasks (`WoTask.checklist` is `List<CheckItem>` of tick items).
- Inspection (prompt 11): `features/work/inspection/` — hub (`InsView` mine/due/overdue/all + dueToday/completed tiles),
  `inspection_screen.dart` (Details / Checklist with auto "Add Finding" on negative answers, Summary & Submit with
  score + signature / Findings / Documents), `create_inspection_screen.dart` (templates = `inspectionTemplates` in
  inspections_mock.dart), Findings list + Finding detail (Create Work Order via `WoPrefill` route extra → finding
  becomes Action Taken / Close Finding). Home "Inspections Due Today" opens `?tab=dueToday`.
- Issues (prompt 12): `features/work/issues/` — `issues_screen.dart` (`?tab=all|mine|open|resolved`, In Progress tile list,
  swipe right = Mark Resolved on your own open issues, `IssueRow`), `report_issue_screen.dart` (`?asset=`; Critical
  issues raise an alert + notification in `IssuesNotifier.report`), `issue_detail_screen.dart` (Details with inline edit
  / Work Orders / Timeline with comments / Attachments; Close Issue needs resolution notes). Open = Open + In Progress
  + On Hold. Create Work Order uses `WoPrefill(issueId:, photos:)` → the WO links back to the issue.
  `PhotoStrip(allowVideo:, addLabel:)` / `pickPhoto(allowVideo:)` add "Record video".
- Alerts (prompt 13): `features/more/alerts/` — `alerts_screen.dart` (severity tiles → tabs, swipe left = acknowledge,
  long-press multi-select with bulk Acknowledge / Resolve, a live alert every `liveAlertEvery` (60 s) while on screen via
  `AlertsNotifier.raiseLive` + MaterialBanner), `alert_detail_screen.dart` (Details with trend to the alert time /
  History = `earlierOf` / Actions log / Related Assets = `relatedTo`; Acknowledge → Resolve; Create Work Order with
  `WoPrefill(alertId:)`), `notifications_screen.dart` (bell target under every tab; `notificationRoute` deep links,
  swipe delete + Undo, ⋮ Mark all as read / settings → `NotificationSettingsScreen`, `notificationSettingsProvider`).
  `AlertsNotifier.raise` always posts a notification, so other modules (critical issues) feed the bell.
  Bell badge = `unreadNotificationCountProvider`: 0 (no badge) in API mode until a notifications endpoint exists —
  never a mock count (tested in the Home API-mode no-mock test).
- Inventory (prompt 14): `features/more/inventory/` — hub (`?tab=all|low|reorder|reserved`, "Showing 20 of 124"),
  `part_detail_screen.dart` (+ `inventory_actions.dart`: edit levels, manage bin / transfer, ⋮ Issue to Work Order,
  Stock Count Adjustment, spec sheet), `stock_movement_screen.dart` (per part or all parts; History / Usage / Reserved
  / Purchase Orders), `procurement_screens.dart` (PO list / detail with Receive (GRN) / PO form, My Requests + Request
  Part form, Stock Reports, `showPartPicker`). Ledger rule: `StockTxn.balanceAfter` = stock on hand; reservations
  carry `reservedChange` and leave the balance unchanged (BR-6205: reserved 6 = WO-0138 4 + WO-0045 2, available 30,
  opening balance 1). Every change goes through `InventoryNotifier._updatePart`, which posts "Stock Level Low" when
  available drops to the reorder level. `WorkOrdersNotifier.issuePart` = Issue to Work Order. Shared:
  `BarSeriesChart` (trend_chart.dart).
- WIP (prompt 15): `features/work/wip/` — hub (`wip_hub_screen.dart`: KPI tiles → tabs, Scan to Move / Start / End
  Operation / Report Issue, `showEndOperationSheet`), `wip_unit_screen.dart` (WIP Tracking for a unit serial),
  `production_order_screen.dart` (titled "Production Order"; MO- numbers). `ProductionOrder.currentStation` is derived
  from the running / failed / next operation's `location`, so list and detail always agree; `locationPath` likewise.
  `WipNotifier`: `startOperation` (next in sequence only), `pause/resumeOperation`, `endOperation` (good/scrap, QC;
  a failed QC = red step + `QualityCheck` finding + Delayed), `moveToNext`, `rework`, `completeOrder` (all ops done),
  `issueComponent` (Inventory `TxnType.issuedToProduction`). `liveMinutes` = live actual duration (capped 2×).
  Report Issue accepts `IssuePrefill(reference:)` (route extra) for non-asset issues; issue type "Production".
- Documents (prompt 16): `features/more/documents/` — `documents_screen.dart` (`?tab=all|manuals|warranty|certificates|
  others` or a tile `expiring|compliant|pending`; tiles filter, tabs = `summary.byBucket`), `document_detail_screen.dart`
  (inline edit, Related Documents = other docs of the asset, Versions with Restore), `add_document_screen.dart`
  (`?asset=`; `AddDocumentScreen.debugPickFile` replaces file_picker in tests), `document_viewer_screen.dart` (pdfx for
  PDFs, zoomable images; `/view?version=`), `document_widgets.dart` (`DocRow`, `DocMenuButton` ⋮ actions, download via
  `FilePicker.saveFile`, `pickDocumentFile` 10 MB limit). Counts: `DocumentsState.expiringSoon/compliant/pending` =
  summary figures (undetailed docs) + `expiryState` of listed docs (Expiring Soon = expiry within 30 days of DemoClock).
  `DocType.expires` (Warranty, Certificate, Contract / AMC, Insurance) decides whether an expiry date is asked.
- Asset Audit (prompt 17): `features/work/audit/` — `asset_audit_screen.dart` (`/work/audit?tab=mine|assigned|completed`
  or tile `inProgress|pending`; tabs = tiles, all from `AuditQueries` on the user's audits), `audit_session_screen.dart`
  (mobile_scanner card, Search / Manual Entry, unknown code → `_UnregisteredSheet` → Register now, ⋮ Complete / Export
  Report / Pause), `audit_asset_screen.dart` (Asset Found; pops the saved result; Tag ID label = scan method),
  `audit_pages.dart` (Create Audit Campaign, result lists, report), `compliance_screen.dart` (`/work/audit/compliance`,
  linked from the audit list). Counts: `Audit.verified/…` are summary figures that include the sample `entries`;
  `AuditsNotifier.record` moves them (re-audit replaces), `updateLocation` adds a completed `MoveType.auditCorrection`
  movement; `complete` turns `remaining` into Not Found. Scope = `auditScope` (site + buildings + categories).
  Shared: `showLocationPicker` (core/widgets/location_picker.dart, "Building / Floor – Zone").
- Offline Sync (prompt 18): `networkProvider` (network_repository.dart: connectivity_plus + Developer "Simulate offline";
  `isOfflineProvider`). Every module's create / update calls `ref.queueOffline(kind, title, subtitle, refId:)`
  (sync_repository.dart) — offline only; changes to the same record collapse into one item, photos / files stay separate;
  WOs and inspections get `savedOffline` until synced. The upload engine lives in `SyncNotifier` (`startRun`,
  `cancelRun` = stop after the current item, `retry`, `dismissRun`; Timer-driven, 0.6–1.0 s per item, attachments
  1.2–1.5 s, 10% failures with Developer "Simulate sync failures"); going back online starts it when Automatic Sync
  allows the connection. `OfflineBanner` (core/widgets, inside `AppScaffold`) shows offline / background sync.
  Screens: `features/more/sync/` — `offline_sync_screen.dart`, `pending_sync_screen.dart` (`?tab=` = `SyncKind` name),
  `syncing_screen.dart`; `sync_widgets.dart` (`startSync` = offline "Try anyway (demo)", `syncItemRoute` = View Item).
- Profile / Settings / Help (prompt 19): `features/more/account/profile_screen.dart` (Edit Profile, Change Password =
  `passwordRules`, Switch Site, Logout via `confirmLogout` in core/session_actions.dart), `features/more/account/` (settings) (Appearance =
  `AppColors.dark`, Developer section only in `kDebugMode`, `resetDemoData`), `features/more/account/help_screen.dart` (`helpFaqs`,
  `ReportBugScreen`). Tests: `test/profile_settings_test.dart`.
- Home drill-downs: `features/home/drilldowns/` (one screen per file, frame = `DrilldownPage`: back arrow, title,
  pull-to-refresh shimmer) at `/home/asset-overview`, `maintenance-performance`, `activities?view=list|calendar`,
  `recent-alerts`, `asset-location`, `asset-health`, `cost-summary`, `recent-assets` (not in the client demo allow-list,
  so the Home links stay inert there). Home sections live in `features/home/sections/` (one widget per card); shared
  colours / icons in `features/home/home_style.dart`. Data: `home_mock.dart` + `home_repository.dart` —
  `assetBreakdownProvider` (by type / by site-building, each split Healthy ≥80 / Warning 60–79 / Critical <60; kept in
  step by `AssetsNotifier.add/delete`), `assetTypeGroup` / `assetLocationGroup` map a detailed asset to a breakdown row
  (Assets list `?type=` / `?location=`), `maintenanceMonthsProvider` (Oct 2025 – Sep 2026 per site × type; last 6 =
  236 / 24 / 11), `mttrPerMonth` / `mtbfPerMonth`, `costYearsProvider` (YTD 2026 = org costs, 2025; 3 cards = `CostGroup`),
  `plannedActivitiesProvider` (21 Sep – 4 Oct from WOs, inspections, audits, my approvals), `criticalHealthAssetsProvider`
  (`healthReasons`), `assetLastActivityProvider`, `mapPinsProvider` (`mapFloors` / `mapPins`, live for tracked assets).
  Shared: `core/widgets/insight_widgets.dart` (`DonutChart`, `DonutWithLegend`, `LegendRow`, `CountCard`, `ChangeChip`,
  `StackedMiniBar`, `WeekStrip`, `SeriesLegend`). Data check group "Home drill-downs"; tests in `test/drilldowns/`.
- Lists (prompt 19 QA): every list shows a shimmer first and has an `EmptyState`. Shared in `core/widgets/loading_list.dart`:
  `ListSkeleton`, `LoadingGate` (box lists; `LoadingGate.delay` = 350 ms), `SliverLoadingGate`, `SliverCardList` (rows of
  one card, lazy), `GatedSliverList` (gate + empty state + lazy rows) and `LazyListPage` (header widgets + lazy sliver list).
  Long or growing lists are lazy (`SliverList` / `ListView.builder`). `AssetListTile.titleTrailing` = chip after the title.
  The const lints (`prefer_const_*`) are on in analysis_options.yaml.
- Consistency: issues and alerts copy their asset's location (`seedLocationOf` in assets_mock.dart);
  `AssetsNotifier.setLocation` carries open issues / active alerts along (`followAsset`). Data check has the rule; tests in
  `test/data_check_test.dart`. Cross-module flows: `test/flows_test.dart`. QA report: `docs/QA_REPORT.md` + `docs/qa/`.
- More Actions: `features/assets/more_actions/` — `more_actions_screen.dart` (`/<tab>/more-actions?asset=`, under every
  tab like Scan; `Routes.moreActionsFrom` / `moreActionFrom(location, slug, id)`; `openMoreActions` / `openMoreAction` in
  asset_actions.dart; a `ScanTarget` selects the asset from any scan), one screen per action (`MoreAction` enum + shared
  `MoreActionPage`, `MoreActionAssetCard`, `SelectField`, `finishAction` in `more_action_widgets.dart`). Entry points:
  Home "More Actions" tile (inert in the client demo), Asset detail tile + ⋮, Scan result tile. Data:
  `Asset.conditionHistory` / `videos` / `favoriteGroup`, `favoriteGroupsProvider`, `AssetsNotifier.updateCondition` /
  `setFavorite` / `addVideo`, `disposalsProvider` (disposals_repository.dart; approver = signed-in user; counted in Home
  Approvals + My Approvals; approve → `AssetStatus.disposed`). Options in `data/mock/more_actions_mock.dart`. Print =
  `buildTagPdf` + printing; Share = share_plus; Email = `AppLauncher.openUrl` (mailto, platform channel). Shared:
  `showPersonPicker` / `PersonField` / `PersonAvatar` (core/widgets/person_picker.dart), `VideoPreview` (video_player),
  `showReasonDialog` (dialogs.dart), `FloorPlan(variant:, showLabels:)`, `DocumentUploadBox`. Tests: test/more_actions_test.dart.
- Transfer approver: the Transfer form's Details step has an Approver dropdown (Ahmed Ali by default; the signed-in user
  can pick themselves, "self-approve (demo)", so the request appears in My Approvals). Multi-step forms jump to the top on
  every step change (`_goTo`).
- SnackBars are shown by the shell's root Scaffold; `AppScaffold` marks routes with sticky `bottomActions`
  (`markStickyActions`) so `context.showSnack` lifts the SnackBar above them. Custom SnackBars should pass
  `margin: context.snackMargin`. `SignaturePad` / `SignaturePainter` now live in core/widgets/signature_pad.dart.
- Client demo: screen-level allow-list in `lib/app/client_demo.dart` (`kUseClientDemo`, `kDemoScreens` route patterns,
  `DemoAction` / `kDemoActions`, `demoCanOpen` / `demoCanDo`; README "Client demo"). `demoRoutes()` in app_router.dart
  registers only allowed screens; blocked controls go through `DemoGuard` (core/widgets/demo_guard.dart). New links to a
  screen should use `DemoGuard.push/go`, new sheets / dialogs / pickers on an allowed screen need a `DemoAction`.
  Screenshots: `design/client_demo/`. Tests turn the demo off in `test/flutter_test_config.dart`.
- WIP / Operations operator journey (UI-only demo, More → WIP / Operations, `/more/wip-ops`, module key `wip`, licensed only through
  `LICENSED_MODULES` in env/api_demo.json + env/api_dev.json (live / old_26 / no env file = locked); design `docs/design/wip_operations.jpg`): `lib/features/wip/` — `models/wip_models.dart` (`WipJob`, `WipData`,
  stages / tasks / checks / sub assets / issues), `data/wip_repository.dart` (`WipRepository` interface = the seam for a real API,
  `DemoWipRepository` in-memory seed + code lookup, `wipRepositoryProvider`), `data/wip_state.dart` (`wipProvider` /
  `WipNotifier` = every action, `matchSerial`, `wipOperatorProvider`), `screens/` (12 screens: workplace, jobs, scan, job,
  readiness, execute, material, quality, issue, progress, trace, handover; routes `Routes.wipOps*`), `widgets/wip_widgets.dart`
  (`WipPage`, `WipJobScope`, `wipResumeRoute`, `demoSnack` = "Demo – not saved to server") + `wip_scan.dart` (shared camera scanner
  `showScanCapture`, manual dialog; hardware / NFC scans arrive through `ScanTargetScope`). No network, no new API calls.
  The Work hub tile opens this module too; the older production-order screens (`features/work/wip/`) are kept but unreachable:
  `/work/wip…` redirects to `/more/wip-ops` (tests: `debugLegacyWipRoutes = true` in app_router.dart).
  Tests: `test/wip_ops_test.dart`.
  API layer (switchable): env key `WIP_DATA_MODE` = `demo` (default in EVERY env file) | `api` (`wipApiMode`, tests:
  `debugWipApiMode`), `WIP_BASE_URL` (office port 5440, `wipDioProvider` / `wipClientProvider` = same auth + clientId / tenantId
  as Tracking). `wipRepositoryProvider` picks `DemoWipRepository` or `ApiWipRepository` (`data/api_wip_repository.dart`: reads,
  commands, JSON → the SAME `WipJob` / `WipData` models; `WipJob.id` = job order no., `serverId` = Mongo id). `WipNotifier`
  in api mode: `refresh` (stations + station jobs + job-orders + alert feed), `selectStation` (saved `wip.station`), `loadDetail`
  (job opened → tasks / permits / events), actions = optimistic local change + POST, then the job is read again; a refused action
  → `actionError` SnackBar; 404 / 403 anywhere → `WipLoadStatus.unavailable` = every `WipPage` / `WipJobScope` shows
  `WipStatusView` "WIP service not available" (NEVER demo data). Map + gaps: `docs/api/wip_api_map.md`; routes:
  `docs/api_routes_used.md` §11. Tests: `test/wip_api_test.dart` (mocked dio).
- Licence gating: `lib/app/licence/` (`AppModule` + `moduleForLocation` route → module (null = always open),
  `licenceProvider` / `LicenceNotifier` (backend `LicenceApi` = TODO(licence-api) → `LICENSED_MODULES` dart-define →
  `defaultLicensedModules` = dashboard, assets, scan, movement, tracking, reports, administration (key alias `admin`), issues,
  alerts, documents, account; locked by default: maintenance, inspection, wip, audit, inventory, contracts, financial), `LicenceGate` (app_router `licenceRoutes()` wraps every module route: locked = blurred
  `LicenceLockScreen`, real screen never built, back / "Back to Dashboard" → Home; `MainShell` resets a tab left on a
  locked screen), `LicenceTileLook` (faded tile + lock badge: More sheet, Work hub), `LicenceGuard.push/go/open/tap` +
  `showLicenceSheet` for cross-links inside screens (use them, not `DemoGuard.push/go`, for new links), `AssetTabLicence`
  (asset-detail Maintenance / Inspection / Financial tabs). Backend API card also at `/more/settings/backend-api`
  (always open). Tests: `test/licence_test.dart`, `test/live/licence_live_test.dart`; `flutter_test_config.dart`
  licenses every module (`debugLicensedModules`).
- Password fields: the eye is `PasswordEyeButton` (core/widgets/password_eye_button.dart): hidden → crossed-out eye +
  "Show password", visible → open eye + "Hide password"; fields start hidden. Test: test/password_eye_test.dart.
- `DemoClock.now` starts at 25 Sep 2026 10:30 AM and runs forward; `DemoClock.frozen` pins it (tests).
- App size: bundled images in `assets/images/` are WebP (q80) — add new ones as `.webp`. Release builds use R8 code +
  resource shrinking (`android/app/proguard-rules.pro`), the unbundled ML Kit barcode model
  (`dev.steenbakker.mobile_scanner.useUnbundled=true` in android/gradle.properties) and
  `--obfuscate --split-debug-info=build/symbols` (keep build/symbols, see README).
- Local storage & scanning: `lib/data/db/` (drift `AppDatabase`: ScanLog, Locations (seeded from `locationTree`,
  codes like `BLD-A-F2`), TagLinks; `db_providers.dart` StreamProviders). `lib/core/scanning/`: `scan_service.dart`
  (`ScanService.submit` = 2 s duplicate guard + match order links → `LOC:` code → asset → part → none; `ScanTarget` /
  `ScanTargets`), `scan_dispatch.dart` (`handleScanEvent`, `deliverScan`, `ScanTargetScope`, unknown-tag / link /
  location sheets, `readNfcWithSheet`), `nfc_reader.dart` (nfc_manager, `nfcReaderProvider` — tests override it),
  `hht_scanner.dart` (presets, `scannerSettingsProvider` in shared_preferences, `KeyboardWedgeDetector`, broadcast
  channel), `hardware_scan_listener.dart` (wraps the shell; `ScanFieldScope` marks scan text fields). Kotlin
  receiver in MainActivity.kt. Shared: `LocationField` / `LocationSelector` / `LocationValue`
  (core/widgets/location_field.dart; used in Registration step 3, Transfer step 3, Audit Scanned Location, Report
  Issue, Check In / Return), `LocalDataBadge`. Screens: `features/more/local_data/` (`/more/local-data`),
  `features/more/account/scanner_settings_screen.dart` (`/more/scanner`). Tests use an in-memory database
  (test/flutter_test_config.dart); scans use real time (`DateTime.now`), demo data keeps DemoClock.
