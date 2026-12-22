/**
 * Extra sample data and helpers for the shell pages (Movement & Custody, Contracts & Warranty, Asset 360, Events).
 * Additive; every read of mock data must go through mockOnly().
 */
import { SAMPLE_ASSETS, SAMPLE_PEOPLE, SAMPLE_SITES, SAMPLE_VENDORS, SampleAsset, sampleNoise } from './sample-data';

// ---------------------------------------------------------------- dates: hand-typed demo dates follow "today"

/** The day the hand-typed shell demo rows were written for. shellDates() moves every date in them by (today - anchor). */
const SHELL_ANCHOR = new Date(2026, 10, 26);
const DAY_MS = 86_400_000;
const MONTH_NAMES = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const LONG_MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
const p2 = (n: number) => String(n).padStart(2, '0');

/** Anchor day of a page's rows: default 26 Nov 2026, or an ISO day when a page was written for another one. */
function anchorOf(iso?: string): Date {
  return iso ? new Date(+iso.slice(0, 4), +iso.slice(5, 7) - 1, +iso.slice(8, 10)) : SHELL_ANCHOR;
}

function dayDelta(anchor?: string): number {
  const t = new Date();
  return Math.round((new Date(t.getFullYear(), t.getMonth(), t.getDate()).getTime() - anchorOf(anchor).getTime()) / DAY_MS);
}

function monthDelta(anchor?: string): number {
  const t = new Date();
  const a = anchorOf(anchor);
  return t.getFullYear() * 12 + t.getMonth() - (a.getFullYear() * 12 + a.getMonth());
}

function plusDays(y: number, m: number, d: number, delta: number): Date {
  return new Date(y, m, d + delta);
}

/** Shifts every date written in a text (2026-11-20, 20 Nov 2026, 20 Nov, Nov 2026, November 2026) by today minus the anchor. */
export function shellDateText(text: string, anchor?: string): string {
  const dd = dayDelta(anchor);
  const md = monthDelta(anchor);
  const monAlt = MONTH_NAMES.join('|');
  const longAlt = LONG_MONTHS.join('|');
  return text
    .replace(/\b(20\d\d)-(\d\d)-(\d\d)\b/g, (_m, y, mo, d) => {
      const r = plusDays(+y, +mo - 1, +d, dd);
      return `${r.getFullYear()}-${p2(r.getMonth() + 1)}-${p2(r.getDate())}`;
    })
    .replace(new RegExp(`\\b(\\d{1,2}) (${monAlt}) (20\\d\\d)\\b`, 'g'), (_m, d, mo, y) => {
      const r = plusDays(+y, MONTH_NAMES.indexOf(mo), +d, dd);
      return `${p2(r.getDate())} ${MONTH_NAMES[r.getMonth()]} ${r.getFullYear()}`;
    })
    .replace(new RegExp(`\\b(\\d{1,2}) (${monAlt})\\b(?! 20\\d\\d)`, 'g'), (_m, d, mo) => {
      const r = plusDays(anchorOf(anchor).getFullYear(), MONTH_NAMES.indexOf(mo), +d, dd);
      return `${p2(r.getDate())} ${MONTH_NAMES[r.getMonth()]}`;
    })
    .replace(new RegExp(`\\b(${longAlt}) (20\\d\\d)\\b`, 'g'), (_m, mo, y) => {
      const i = LONG_MONTHS.indexOf(mo) + md;
      return `${LONG_MONTHS[((i % 12) + 12) % 12]} ${+y + Math.floor(i / 12)}`;
    })
    .replace(new RegExp(`\\b(${monAlt}) (20\\d\\d)\\b`, 'g'), (_m, mo, y) => {
      const i = MONTH_NAMES.indexOf(mo) + md;
      return `${MONTH_NAMES[((i % 12) + 12) % 12]} ${+y + Math.floor(i / 12)}`;
    });
}

/** Deep copy of rows with every date in every string shifted to "today" (numbers, booleans and keys are untouched). */
export function shellDates<T>(value: T, anchor?: string): T {
  if (typeof value === 'string') return shellDateText(value, anchor) as unknown as T;
  if (Array.isArray(value)) return value.map((v) => shellDates(v, anchor)) as unknown as T;
  if (value && typeof value === 'object') {
    const out: Record<string, unknown> = {};
    for (const [k, v] of Object.entries(value as Record<string, unknown>)) out[k] = shellDates(v, anchor);
    return out as T;
  }
  return value;
}

// ---------------------------------------------------------------- locations, people and assets for the shell pages

/** "Riverside Plant › Production Block 1 › Zone A" */
export function shellLocation(a: SampleAsset): string {
  return `${a.siteName} › ${a.building} › ${a.zone}`;
}

/** The site's store location, e.g. "Central Warehouse › Store". */
export function shellStore(siteIndex: number): string {
  return `${SAMPLE_SITES[siteIndex % SAMPLE_SITES.length].name} › Store`;
}

/** Sample people names, optionally of one department. */
export function shellPeople(department?: string): string[] {
  return SAMPLE_PEOPLE.filter((p) => !department || p.department === department).map((p) => p.name);
}

/** Assets of the given type keys (see SAMPLE_TYPES), optionally only in the given statuses. */
export function shellAssets(typeKeys: string[], statuses?: string[]): SampleAsset[] {
  return SAMPLE_ASSETS.filter((a) => typeKeys.includes(a.typeKey) && (!statuses || statuses.includes(a.status)));
}

/** India-based contact details for a sample vendor. */
export function shellVendorContact(vendor: string, i: number): { contact: string; phone: string; email: string; address: string } {
  const contact = SAMPLE_PEOPLE[(i % (SAMPLE_PEOPLE.length - 1)) + 1].name;
  const host = vendor.split(' ')[0].toLowerCase().replace(/[^a-z]/g, '');
  const city = ['Pune', 'Bhiwandi', 'Bengaluru'][i % 3];
  return {
    contact,
    phone: `+91 98${20 + i}0 ${String(10000 + Math.floor(sampleNoise(i, 21) * 89999)).slice(0, 5)}`,
    email: `${contact.split(' ')[0].toLowerCase()}@${host}.example`,
    address: `Industrial Area, ${city}, India`,
  };
}

export const SHELL_VENDORS: string[] = SAMPLE_VENDORS;

// ---------------------------------------------------------------- one asset's facts, as the shell pages show them

const MON_TXT = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

/** '2026-12-12' → '12 Dec 2026' ('—' when empty). */
export function shellDayText(iso: string): string {
  return iso ? `${iso.slice(8, 10)} ${MON_TXT[+iso.slice(5, 7) - 1]} ${iso.slice(0, 4)}` : '—';
}

/** Today + offset days as '12 Dec 2026, 09:30 AM' (time as 'HH:MM', 24 h). */
export function shellStamp(offsetDays: number, time = '09:30'): string {
  const t = new Date();
  const d = new Date(t.getFullYear(), t.getMonth(), t.getDate() + offsetDays);
  const [h, m] = time.split(':').map(Number);
  return `${p2(d.getDate())} ${MON_TXT[d.getMonth()]} ${d.getFullYear()}, ${p2(h % 12 || 12)}:${p2(m)} ${h < 12 ? 'AM' : 'PM'}`;
}

/** Today + offset days as '2026-12-12'. */
export function shellIso(offsetDays: number): string {
  const t = new Date();
  const d = new Date(t.getFullYear(), t.getMonth(), t.getDate() + offsetDays);
  return `${d.getFullYear()}-${p2(d.getMonth() + 1)}-${p2(d.getDate())}`;
}

/** Name, category, model, serial, location, owner department and warranty end of a sample asset, by tag. */
export function shellAssetFacts(tag: string): {
  tag: string; name: string; category: string; model: string; serial: string; location: string; site: string; zone: string;
  owner: string; custodian: string; warranty: string; status: string; cost: number;
} {
  const a = SAMPLE_ASSETS.find((x) => x.tag === tag) ?? SAMPLE_ASSETS[0];
  return {
    tag: a.tag, name: a.name.replace(/ 14"$/, ''), category: a.category, model: a.model, serial: a.serial, location: `${a.siteName} › ${a.zone}`,
    site: a.siteName, zone: a.zone, owner: `${a.department} Dept.`, custodian: a.custodian || '—', warranty: shellDayText(a.warrantyEnd), status: a.status, cost: a.cost,
  };
}

/** Tags of the sample assets in one status, e.g. shellTagsByStatus('Checked Out') → 3 tags. */
export function shellTagsByStatus(status: string): string[] {
  return SAMPLE_ASSETS.filter((a) => a.status === status).map((a) => a.tag);
}

/**
 * Makes hand-typed rows agree with the register: for every row, the fields named in `map` are overwritten from the sample asset
 * whose tag is in the row's `idKey`. map: facts property → row key, e.g. { name: 'name', model: 'model', serial: 'serial' }.
 */
export function shellAlign<T>(rows: T[], idKey: keyof T & string, map: Partial<Record<'name' | 'category' | 'model' | 'serial' | 'location' | 'site' | 'zone' | 'owner' | 'custodian' | 'warranty', keyof T & string>>): T[] {
  return rows.map((r) => {
    const tag = String((r as Record<string, unknown>)[idKey] ?? '');
    if (!SAMPLE_ASSETS.some((a) => a.tag === tag)) return r;
    const f = shellAssetFacts(tag) as unknown as Record<string, string>;
    const out = { ...r } as Record<string, unknown>;
    for (const [src, key] of Object.entries(map)) if (key) out[key] = f[src];
    return out as T;
  });
}

/** Tags of movable (not disposed) assets: forklifts, pallet jacks, trolleys and laptops; used for movement lines. */
export function shellMovableTags(): string[] {
  return SAMPLE_ASSETS.filter((a) => a.status !== 'Disposed' && ['flt', 'pjk', 'trl', 'lap'].includes(a.typeKey)).map((a) => a.tag);
}

/** The current month as page period labels: name 'December 2026', range '01–31 Dec 2026', match 'Dec 2026', and the 'DD Mon YYYY' bounds. */
export function shellMonthPeriod(): { name: string; range: string; match: string; first: string; last: string; today: string } {
  const t = new Date();
  const y = t.getFullYear(), m = t.getMonth();
  const lastDay = new Date(y, m + 1, 0).getDate();
  return {
    name: `${LONG_MONTHS[m]} ${y}`, range: `01–${p2(lastDay)} ${MON_TXT[m]} ${y}`, match: `${MON_TXT[m]} ${y}`,
    first: `01 ${MON_TXT[m]} ${y}`, last: `${p2(lastDay)} ${MON_TXT[m]} ${y}`, today: `${p2(t.getDate())} ${MON_TXT[m]} ${y}`,
  };
}
