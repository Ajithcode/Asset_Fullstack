/**
 * Per-site runtime configuration. Loaded from /config.json BEFORE Angular and the federated remotes start (see main.ts),
 * so one build can serve several sites that differ only in this file. Nothing here may import Angular or the
 * environment: it runs first.
 *
 * The values are published on globalThis (__A360_CONFIG__ / __A360_MODULES__) because the shell and every remote are
 * separate bundles with their own copy of this code; src/environments/environment.ts reads __A360_CONFIG__ when it is
 * first evaluated, so the existing `environment.xxx` call sites keep working unchanged.
 */

export type DataMode = 'mock' | 'api';
export type AuthMode = 'overlay' | 'backend';

/** true/false for a whole module, or an object that can also switch single pages (sub-modules) off. */
export type ModuleEntry = boolean | { enabled?: boolean; sub?: Record<string, boolean> };

export interface RuntimeConfig {
  /** 'mock' = shared sample dataset; 'api' = backend data only, empty states, no mock fallback. */
  dataMode: DataMode;
  /** Gateway URL for every backend call ('' = the built-in per-service defaults of environment.ts). */
  apiBaseUrl: string;
  /** 'backend' = the app's own sign-in (username + password + authenticator code); 'overlay' = a site-specific sign-in layered on top. */
  authMode: AuthMode;
  /** Key = sidebar label of the module ('Assets', 'Tracking & IoT', ...). A module that is not listed follows modulesDefault. */
  modules: Record<string, ModuleEntry>;
  /** What a module that is not listed in `modules` does: true (default) = on. */
  modulesDefault: boolean;
}

/** The resolved module/sub-module switches the guards and the menu read. */
export interface ModuleMap {
  modulesDefault: boolean;
  modules: Record<string, ModuleEntry>;
}

/**
 * Where the module map comes from. Today: the site's config.json. Later a licence panel can provide it per customer:
 * add another provider and return it from createModuleMapProvider(); guards, menu and routes only see the ModuleMap.
 */
export interface ModuleMapProvider {
  load(): Promise<ModuleMap>;
}

export class ConfigModuleMapProvider implements ModuleMapProvider {
  constructor(private readonly config: RuntimeConfig) {}
  load(): Promise<ModuleMap> {
    return Promise.resolve({ modulesDefault: this.config.modulesDefault, modules: this.config.modules });
  }
}

/** Single place that decides the source of the module map (config.json today). */
export function createModuleMapProvider(config: RuntimeConfig): ModuleMapProvider {
  return new ConfigModuleMapProvider(config);
}

type Globals = { __A360_CONFIG__?: RuntimeConfig; __A360_MODULES__?: ModuleMap };
const g = globalThis as unknown as Globals;

function isRecord(v: unknown): v is Record<string, unknown> {
  return typeof v === 'object' && v !== null && !Array.isArray(v);
}

/** Validates the parsed config.json. Throws a readable message; never falls back to defaults silently. */
export function parseRuntimeConfig(raw: unknown): RuntimeConfig {
  if (!isRecord(raw)) throw new Error('config.json must be a JSON object');
  const { dataMode, apiBaseUrl, authMode, modules, modulesDefault } = raw;
  if (dataMode !== 'mock' && dataMode !== 'api') throw new Error(`config.json: dataMode must be "mock" or "api"`);
  if (apiBaseUrl !== undefined && typeof apiBaseUrl !== 'string') throw new Error('config.json: apiBaseUrl must be a string');
  if (authMode !== 'overlay' && authMode !== 'backend') throw new Error(`config.json: authMode must be "overlay" or "backend"`);
  if (modulesDefault !== undefined && typeof modulesDefault !== 'boolean') throw new Error('config.json: modulesDefault must be true or false');
  if (modules !== undefined && !isRecord(modules)) throw new Error('config.json: modules must be an object');
  const map: Record<string, ModuleEntry> = {};
  for (const [name, entry] of Object.entries(modules ?? {})) {
    if (typeof entry === 'boolean') {
      map[name] = entry;
    } else if (isRecord(entry) && (entry['enabled'] === undefined || typeof entry['enabled'] === 'boolean')) {
      const sub = entry['sub'];
      if (sub !== undefined && (!isRecord(sub) || Object.values(sub).some((v) => typeof v !== 'boolean'))) {
        throw new Error(`config.json: modules["${name}"].sub must map page paths to true/false`);
      }
      map[name] = { enabled: entry['enabled'] as boolean | undefined, sub: sub as Record<string, boolean> | undefined };
    } else {
      throw new Error(`config.json: modules["${name}"] must be true/false or { enabled, sub }`);
    }
  }
  return { dataMode, apiBaseUrl: (apiBaseUrl as string | undefined) ?? '', authMode, modules: map, modulesDefault: (modulesDefault as boolean | undefined) ?? true };
}

/** Fetches /config.json (never cached), validates it, builds the module map and publishes both. */
export async function loadRuntime(url = 'config.json'): Promise<RuntimeConfig> {
  const res = await fetch(url, { cache: 'no-store' });
  if (!res.ok) throw new Error(`${url} could not be loaded (HTTP ${res.status})`);
  let raw: unknown;
  try {
    raw = await res.json();
  } catch {
    throw new Error(`${url} is not valid JSON`);
  }
  const config = parseRuntimeConfig(raw);
  const modules = await createModuleMapProvider(config).load();
  g.__A360_CONFIG__ = config;
  g.__A360_MODULES__ = modules;
  return config;
}

/** Plain page shown when the site configuration is missing or invalid (the app does not start with guessed defaults). */
export function showConfigError(err: unknown): void {
  console.error('Runtime configuration error:', err);
  const el = document.createElement('div');
  el.setAttribute('role', 'alert');
  el.style.cssText = 'font:16px system-ui,sans-serif;max-width:520px;margin:15vh auto;padding:24px;text-align:center;color:#3b0764';
  el.textContent = 'The site configuration could not be loaded. Please contact the administrator.';
  document.body.replaceChildren(el);
}

function entryOf(module: string): ModuleEntry {
  const map = g.__A360_MODULES__;
  return map?.modules[module] ?? map?.modulesDefault ?? true;
}

/** Whether a module is switched on for this site. */
export function isModuleEnabled(module: string): boolean {
  const e = entryOf(module);
  return typeof e === 'boolean' ? e : e.enabled !== false;
}

/**
 * Whether one page of a module is switched on. `subPath` is the path below the module, e.g. 'custom-fields' for
 * /assets/custom-fields; a key switches that page and everything below it off ('asset-movement' covers
 * 'asset-movement/gate-pass'); the longest matching key wins.
 */
export function isSubModuleEnabled(module: string, subPath: string): boolean {
  if (!isModuleEnabled(module)) return false;
  const e = entryOf(module);
  if (typeof e === 'boolean' || !e.sub) return true;
  const path = subPath.replace(/^\/+|\/+$/g, '');
  let best = -1;
  let value = true;
  for (const [key, on] of Object.entries(e.sub)) {
    const k = key.replace(/^\/+|\/+$/g, '');
    if ((path === k || path.startsWith(k + '/')) && k.length > best) {
      best = k.length;
      value = on;
    }
  }
  return value;
}
