# Runtime config (per-site `config.json`)

One build can serve several sites. What differs per site is `/config.json`, fetched in `src/main.ts` **before**
`initFederation` and Angular start (`no-store`). It is not compiled in. If it is missing or invalid the app shows a plain
"configuration could not be loaded" page and does not start (no silent defaults).

`public/config.json` is the default for local development and for deployments that do not mount their own file
(mock data, the app's own sign-in, every module on, i.e. the behaviour before this file existed).

```json
{
  "dataMode": "mock",            // "mock" | "api"  (api = backend data only, empty states, no mock fallback)
  "apiBaseUrl": "",              // gateway URL for every service; "" = the per-service localhost defaults in environment.ts
  "authMode": "backend",         // "backend" | "overlay"  (read via environment.authMode)
  "modulesDefault": true,        // what a module that is not listed below does
  "modules": {
    "Inspection": false,                                   // module off: hidden in the sidebar, its URLs show "Module not activated"
    "Assets": { "sub": { "custom-fields": false } },       // single page off (path below the module; covers sub-paths)
    "Tracking & IoT": { "enabled": true }
  }
}
```

Module keys are the sidebar labels (same names as the role permission matrix). Sub keys are the page path below the
module (`custom-fields` for `/assets/custom-fields`); the longest matching key wins.

## How it reaches the code
- `src/app/runtime-config/runtime-config.ts` validates the file and publishes it on `globalThis` (`__A360_CONFIG__`, `__A360_MODULES__`). The shell and every remote are separate bundles, so a global is the one place all of them can read.
- `src/environments/environment*.ts` and `library-environment.ts` read `__A360_CONFIG__` when first evaluated: `dataMode`, `authMode`, and `apiBaseUrl` (replaces every service URL). The existing `environment.xxx` call sites are unchanged.
- Module map: `ModuleMapProvider` (`createModuleMapProvider()` in runtime-config.ts) is the only place that decides where the switches come from. Today `ConfigModuleMapProvider` reads config.json; a licence panel adds another provider returning the same `ModuleMap`. Guards, menu and routes only call `isModuleLicensed` / `isPageLicensed` (`licence/licence.config.ts`).
- Menu: `sidebar.ts` drops switched-off modules and pages. Routes: `licensed()` (`licence.guard.ts`) keeps the module's route from matching (its remote bundle is never loaded; `ModuleLocked` page instead) and adds a `canActivateChild` guard that sends a switched-off page to `/module-locked`.
- Sites serve their own file at `/config.json` (e.g. nginx `location = /config.json`), so changing it needs no rebuild.
