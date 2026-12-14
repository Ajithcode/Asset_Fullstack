import { Injectable, WritableSignal, computed, signal } from '@angular/core';

/**
 * App-wide site scope: the Site selector in the header. When a site is chosen, every module shows only that site's
 * data (lists, KPIs, charts, maps); "All Sites" shows everything.
 *
 * The modules' data use different names for the same place ("Dubai HQ", "SITE-DXB-01", "Building A" ...), so each
 * common site lists the names that belong to it. Use siteIdOf() / SiteScopeService.matches() to test a record.
 */

export interface SiteScopeOption {
  id: string;
  name: string;
  city: string;
  /** Other names (and site codes) the modules use for this site, lower case. */
  aliases: string[];
}

export const ALL_SITES = 'all';

export const SITE_SCOPES: SiteScopeOption[] = [
  {
    id: 'head-office',
    name: 'Head Office',
    city: 'Dubai',
    aliases: ['head office', 'dubai hq', 'hq', 'dubai head office', 'building a', 'building b', 'building c', 'data center', 'dc-01', 'dubai branch', 'site a', 'site-chn-01', 'london office', 'main office', 'doha office', 'dubai office', 'data centre', 'main building', 'block a', 'block b', 'office tower', 'training room', 'finance dept'],
  },
  {
    id: 'dubai-plant',
    name: 'Dubai Plant',
    city: 'Dubai',
    aliases: ['dubai plant', 'main plant', 'plant a', 'plant b', 'dubai facility', 'workshop', 'site-blr-01', 'airport', 'dubai factory', 'metal park', 'riverside industrial campus', 'riverside', 'field operations'],
  },
  {
    id: 'main-substation',
    name: 'Main Substation',
    city: 'Dubai',
    aliases: ['main substation', 'substation', 'hospital'],
  },
  {
    id: 'warehouse',
    name: 'Warehouse',
    city: 'Jebel Ali',
    aliases: ['warehouse', 'jebel ali warehouse', 'jebel ali', 'yard', 'site b', 'site-dxb-01', 'dxb', 'jebel ali logistics hub', 'central warehouse', 'transport yard'],
  },
  {
    id: 'abu-dhabi-dc',
    name: 'Abu Dhabi DC',
    city: 'Abu Dhabi',
    aliases: ['abu dhabi dc', 'abu dhabi plant', 'abu dhabi office', 'abu dhabi branch', 'abu dhabi', 'al ain site', 'al ain depot', 'al ain', 'site-hyd-01', 'riyadh office', 'riyadh plant', 'riyadh'],
  },
  {
    id: 'sharjah-warehouse',
    name: 'Sharjah Warehouse',
    city: 'Sharjah',
    aliases: ['sharjah warehouse', 'sharjah facility', 'sharjah depot', 'sharjah', 'ras al khaimah facility', 'ras al khaimah', 'site-pun-01'],
  },
];

/** Every alias with its site, longest first, so "Sharjah Warehouse" wins over "Warehouse". */
const ALIASES: { alias: string; id: string }[] = SITE_SCOPES.flatMap((s) => [s.name.toLowerCase(), ...s.aliases].map((alias) => ({ alias, id: s.id }))).sort(
  (a, b) => b.alias.length - a.alias.length
);
const cache = new Map<string, string | null>();

/**
 * The common site a site name, code or location text belongs to ("Dubai HQ" -> head-office,
 * "Sharjah Warehouse - Bay 3" -> sharjah-warehouse), or null when it names none of them.
 */
export function siteIdOf(text: string | null | undefined): string | null {
  const t = (text ?? '').trim().toLowerCase();
  if (!t) return null;
  if (cache.has(t)) return cache.get(t)!;
  const exact = ALIASES.find((a) => a.alias === t);
  const hit =
    exact ??
    ALIASES.find((a) => {
      const i = t.indexOf(a.alias);
      if (i < 0) return false;
      // whole words only ("hq" must not match inside "hqx")
      const before = i === 0 || !/[a-z0-9]/.test(t[i - 1]);
      const after = i + a.alias.length === t.length || !/[a-z0-9]/.test(t[i + a.alias.length]);
      return before && after;
    });
  const id = hit?.id ?? null;
  cache.set(t, id);
  return id;
}

export function siteScopeName(id: string): string {
  return SITE_SCOPES.find((s) => s.id === id)?.name ?? 'All Sites';
}

const STORAGE_KEY = 'a360.siteScope';
const GLOBAL_KEY = '__a360SiteScope';

function readStored(): string {
  try {
    const v = localStorage.getItem(STORAGE_KEY);
    return v && SITE_SCOPES.some((s) => s.id === v) ? v : ALL_SITES;
  } catch {
    return ALL_SITES;
  }
}

/** One selection for the shell and every remote module, even if a remote has its own copy of this library. */
function sharedSelection(): WritableSignal<string> {
  const g = globalThis as unknown as Record<string, WritableSignal<string> | undefined>;
  return (g[GLOBAL_KEY] ??= signal(readStored()));
}

@Injectable({ providedIn: 'root' })
export class SiteScopeService {
  private readonly selection = sharedSelection();

  readonly sites = SITE_SCOPES;
  /** The chosen site id, or 'all'. */
  readonly selected = this.selection.asReadonly();
  readonly isAll = computed(() => this.selection() === ALL_SITES);
  /** The chosen site's name ("All Sites" when none). */
  readonly label = computed(() => siteScopeName(this.selection()));

  select(id: string): void {
    const v = SITE_SCOPES.some((s) => s.id === id) ? id : ALL_SITES;
    this.selection.set(v);
    try {
      localStorage.setItem(STORAGE_KEY, v);
    } catch {}
  }

  /** True when a record with this site / location text is in scope (always true for "All Sites"). */
  matches(site: string | null | undefined): boolean {
    const sel = this.selection();
    return sel === ALL_SITES || siteIdOf(site) === sel;
  }

  /** The rows in scope; `siteOf` gives a row's site name or location text. */
  filter<T>(rows: readonly T[], siteOf: (row: T) => string | null | undefined): T[] {
    const sel = this.selection();
    return sel === ALL_SITES ? [...rows] : rows.filter((r) => siteIdOf(siteOf(r)) === sel);
  }
}
