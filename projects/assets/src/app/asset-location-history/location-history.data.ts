import { AssetRecord, SAMPLE_ASSETS, SAMPLE_SITES, TODAY, mockOnly } from 'shared-ui';

/**
 * Static demo data shared by the Location History overview (every asset) and the single-asset history page.
 * DEMO MODE: kept in memory; recorded movements survive moving between the two pages.
 */

export type MovementType = 'In' | 'Out' | 'Move';

export interface Place {
  name: string;
  site: string;
  zone: string;
  type: string;
  lat: number;
  lng: number;
}

export interface Movement {
  id: number;
  /** Local time, "YYYY-MM-DDTHH:mm". */
  at: string;
  location: string;
  movement: MovementType;
  source: string;
  remarks: string;
  by: string;
}

export interface AssetHistory {
  serialNumber: string;
  assignedTo: string;
  custodian: string;
  movements: Movement[];
}

/** How a location change was captured (review 4.7: the full source list), with its short name for tables and charts. */
export const LOCATION_SOURCES: { value: string; short: string }[] = [
  { value: 'GPS Tag', short: 'GPS' },
  { value: 'BLE Tag', short: 'BLE' },
  { value: 'BLE AoA', short: 'BLE AoA' },
  { value: 'UWB Tag', short: 'UWB' },
  { value: 'RFID Gate', short: 'RFID' },
  { value: 'Wi-Fi Positioning', short: 'Wi-Fi' },
  { value: 'QR Scan', short: 'Barcode/QR' },
  { value: 'Manual Update', short: 'Manual Entry' },
  { value: 'ERP/MES Sync', short: 'ERP/MES' },
];

export function sourceShort(source: string): string {
  return LOCATION_SOURCES.find((s) => s.value === source)?.short ?? source;
}

export type SourceKind = 'device' | 'scan' | 'manual' | 'system';

/** Typical accuracy and base confidence per source (DEMO MODE: the Location Engine returns these per reading). */
export const SOURCE_META: Record<string, { kind: SourceKind; accuracy: string; confidence: number }> = {
  'GPS Tag': { kind: 'device', accuracy: '±5 m', confidence: 88 },
  'BLE Tag': { kind: 'device', accuracy: '±3 m', confidence: 82 },
  'BLE AoA': { kind: 'device', accuracy: '±0.5 m', confidence: 93 },
  'UWB Tag': { kind: 'device', accuracy: '±0.3 m', confidence: 96 },
  'RFID Gate': { kind: 'device', accuracy: 'Gate / zone (±2 m)', confidence: 90 },
  'Wi-Fi Positioning': { kind: 'device', accuracy: '±8 m', confidence: 70 },
  'QR Scan': { kind: 'scan', accuracy: 'Scan point (±1 m)', confidence: 98 },
  'Manual Update': { kind: 'manual', accuracy: 'Zone level (user-declared)', confidence: 0 },
  'ERP/MES Sync': { kind: 'system', accuracy: 'Site / work-centre level', confidence: 80 },
};

/** Device readings below this confidence are not trusted until a second read or a scan confirms them. */
export const MIN_CONFIDENCE = 75;
/** A tracker that has not reported for this long is offline: its asset shows a Last Known Location. */
export const OFFLINE_AFTER_HOURS = 24;
/** People allowed to set a location by hand (custodians are allowed for their own assets). DEMO MODE. */
export const AUTHORIZED_LOCATION_USERS = ['Demo Admin', 'Stores Team', 'Facility Supervisor', 'Location Manager'];

export type Verification = 'Verified' | 'Pending Review' | 'Unverified';

/** Confidence (%) of one accepted location change; null for manual entries (user-declared). */
export function confidenceOf(m: Movement): number | null {
  const meta = SOURCE_META[m.source];
  if (!meta || meta.kind === 'manual') return null;
  if (meta.kind !== 'device') return meta.confidence;
  return Math.min(99, meta.confidence + ((m.id * 7 + m.at.charCodeAt(m.at.length - 1)) % 11) - 5);
}

/**
 * Explicit verification rules (review 4.7 / §11: manual entries are NOT automatically unverified):
 * 1. Barcode/QR scan at the location → Verified.  2. ERP/MES transaction → Verified (system of record).
 * 3. Manual entry by the asset's custodian or an authorised location user → Verified; by anyone else → Pending Review (supervisor approval).
 * 4. Device reading (GPS, BLE, BLE AoA, UWB, RFID, Wi-Fi) with confidence ≥ 75% → Verified; below → Unverified until confirmed.
 */
export function verificationOf(m: Movement, custodian: string): { status: Verification; rule: string } {
  const meta = SOURCE_META[m.source];
  if (!meta) return { status: 'Unverified', rule: 'Unknown source' };
  if (meta.kind === 'scan') return { status: 'Verified', rule: 'Physical scan at the location' };
  if (meta.kind === 'system') return { status: 'Verified', rule: 'ERP/MES transaction (system of record)' };
  if (meta.kind === 'manual') {
    return m.by === custodian || AUTHORIZED_LOCATION_USERS.includes(m.by)
      ? { status: 'Verified', rule: `Manual entry by authorised user (${m.by})` }
      : { status: 'Pending Review', rule: `Manual entry by ${m.by}: awaiting supervisor approval` };
  }
  const c = confidenceOf(m) ?? 0;
  return c >= MIN_CONFIDENCE
    ? { status: 'Verified', rule: `Device reading, confidence ${c}% (≥ ${MIN_CONFIDENCE}%)` }
    : { status: 'Unverified', rule: `Low confidence ${c}% (< ${MIN_CONFIDENCE}%): awaiting a confirming read or scan` };
}

/** Building and floor of a place (the zone text carries them for office sites, e.g. "Building A - Level 2"). */
export function placeParts(p: Place): { building: string; floor: string } {
  const m = /^(Building \w+)\s*-\s*(.+)$/.exec(p.zone);
  if (m) return { building: m[1], floor: m[2] };
  if (p.site === '—') return { building: '—', floor: '—' };
  if (p.type === 'Deployment' || /yard|outdoor/i.test(`${p.zone} ${p.name}`)) return { building: 'Outdoor', floor: 'Ground' };
  const building = p.name.startsWith('Building') ? p.name : p.site.startsWith('Building') ? p.site : p.name;
  return { building, floor: /roof/i.test(p.zone) ? 'Roof' : /floor/i.test(p.zone) ? p.zone : 'Ground' };
}

/** A tag or tracker linked to the asset (owned by Tracking & IoT / Tag Management). */
export interface TagLink {
  tagId: string;
  tech: string;
  /** "YYYY-MM-DD" */
  from: string;
  /** "YYYY-MM-DD"; empty while still linked. */
  to: string;
  note: string;
}

export function tagHash(tag: string): number {
  let h = 0;
  for (const ch of tag) h = (h * 31 + ch.charCodeAt(0)) >>> 0;
  return h;
}

/** Tag association history (DEMO MODE: read-only copy of Tracking & IoT's device-association log). */
export function tagLinksOf(asset: AssetRecord): TagLink[] {
  if (asset.tag === SAMPLE_ASSETS.find((a) => a.typeKey === 'gen')?.tag) {
    return [
      { tagId: 'GPS-TRK-0451', tech: 'GPS Tag', from: '2025-03-12', to: '', note: `Replacement tracker on the ${asset.manufacturer} ${asset.model} enclosure` },
      { tagId: 'RFID-E200-0001', tech: 'RFID Gate', from: '2024-06-01', to: '', note: 'Fixed-asset UHF tag, read at plant gates' },
      { tagId: `QR-${asset.tag}`, tech: 'QR Scan', from: '2024-06-01', to: '', note: 'Asset label (Tag Management)' },
      { tagId: 'GPS-TRK-0219', tech: 'GPS Tag', from: '2024-06-01', to: '2025-03-12', note: 'Unlinked: battery failure, replaced' },
    ];
  }
  const h = tagHash(asset.tag);
  const counts = new Map<string, number>();
  for (const m of historyOf(asset).movements) if (SOURCE_META[m.source]?.kind === 'device') counts.set(m.source, (counts.get(m.source) ?? 0) + 1);
  const tech = [...counts.entries()].sort((a, b) => b[1] - a[1])[0]?.[0] ?? 'BLE Tag';
  const code = sourceShort(tech).replace(/\W/g, '').toUpperCase();
  const links: TagLink[] = [
    { tagId: `${code}-${String(h % 10_000).padStart(4, '0')}`, tech, from: `2025-0${1 + (h % 9)}-15`, to: '', note: 'Active tracker' },
    { tagId: `QR-${asset.tag}`, tech: 'QR Scan', from: '2024-05-20', to: '', note: 'Asset label (Tag Management)' },
  ];
  if (h % 3 === 0) links.push({ tagId: `${code}-${String((h >>> 4) % 10_000).padStart(4, '0')}`, tech, from: '2024-05-20', to: links[0].from, note: 'Unlinked: tag replaced' });
  return links;
}

/** Places of the shared sample sites: one per zone, plus a workshop and a store at each site and one external deployment site. */
function buildPlaces(): Place[] {
  const out: Place[] = [];
  SAMPLE_SITES.forEach((site) => {
    site.zones.forEach((zone, i) => {
      out.push({ name: `${site.name} - ${zone}`, site: site.name, zone: `${site.building} - ${zone}`, type: 'Operational', lat: site.lat + 0.0009 * (i % 2) - 0.0004, lng: site.lng + 0.0011 * Math.floor(i / 2) - 0.0005 });
    });
    out.push({ name: `${site.name} Workshop`, site: site.name, zone: 'Maintenance Area', type: 'Maintenance', lat: site.lat - 0.0012, lng: site.lng - 0.0010 });
    out.push({ name: `${site.name} Store`, site: site.name, zone: 'Central Store', type: 'Storage', lat: site.lat - 0.0010, lng: site.lng + 0.0012 });
  });
  const s0 = SAMPLE_SITES[0];
  if (s0) out.push({ name: 'Client Site - Project A', site: 'External Site', zone: 'Site Area', type: 'Deployment', lat: s0.lat + 0.0220, lng: s0.lng + 0.0350 });
  return out;
}

export const PLACES: Place[] = mockOnly(buildPlaces, [] as Place[]);
/** A rectangle around the first sample site. */
export const GEOFENCE: [number, number][] = mockOnly(
  () => {
    const s = SAMPLE_SITES[0];
    return [[s.lat + 0.0015, s.lng - 0.0030], [s.lat + 0.0015, s.lng + 0.0030], [s.lat - 0.0015, s.lng + 0.0030], [s.lat - 0.0015, s.lng - 0.0030]] as [number, number][];
  },
  [] as [number, number][],
);

const pad = (n: number) => String(n).padStart(2, '0');
export const stamp = (d: Date) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;

export function parseLocal(s: string): Date {
  const [date, time = '00:00'] = s.split('T');
  const [y, m, d] = date.split('-').map(Number);
  const [hh, mm] = time.split(':').map(Number);
  return new Date(y, m - 1, d, hh, mm);
}

export function findPlace(name: string): Place {
  return PLACES.find((p) => p.name === name) ?? { name, site: '—', zone: '—', type: '—', lat: 0, lng: 0 };
}

/**
 * Assets without recorded history get a plausible one built from their tag, so every asset in the register
 * has a history. Movements are within the asset's own site and the first site.
 */
function buildHistory(asset: AssetRecord): AssetHistory {
  let seed = 0;
  for (const ch of asset.tag) seed = (seed * 31 + ch.charCodeAt(0)) >>> 0;
  const rnd = () => {
    seed = (seed * 1664525 + 1013904223) >>> 0;
    return seed / 0x100000000;
  };
  const own = PLACES.filter((p) => p.site === asset.site);
  const plant = PLACES.filter((p) => p.site === SAMPLE_SITES[0]?.name);
  const inside = own.length ? [...own, ...own, ...plant] : plant;
  const remarks: Record<string, string> = {
    Operational: 'Moved to operating area', Maintenance: 'Sent for preventive maintenance', Storage: 'Moved to storage', Deployment: 'Deployed to client site',
  };
  // Weighted like a site that is mostly tag-tracked: BLE, then manual entries, scans, GPS, RFID gates, AoA / UWB anchors, Wi-Fi and ERP/MES
  const sources = ['BLE Tag', 'BLE Tag', 'BLE Tag', 'BLE AoA', 'Manual Update', 'Manual Update', 'QR Scan', 'GPS Tag', 'RFID Gate', 'UWB Tag', 'Wi-Fi Positioning', 'Wi-Fi Positioning', 'ERP/MES Sync'];
  const movements: Movement[] = [];
  // Latest movement within the four days before the demo's base day (then shifted to end today)
  let t = parseLocal('2026-10-15T08:00').getTime() - Math.floor(rnd() * 4 * 24 * 4) * 15 * 60_000;
  let last = '';
  const count = 9 + Math.floor(rnd() * 7);
  for (let i = 0; i < count; i++) {
    let place = inside[Math.floor(rnd() * inside.length)];
    if (place.name === last) place = inside.find((p) => p.name !== last) ?? place;
    last = place.name;
    const source = sources[Math.floor(rnd() * sources.length)];
    movements.push({
      id: count - i, at: stamp(new Date(t)), location: place.name, movement: i === count - 1 ? 'Move' : 'In', source,
      remarks: remarks[place.type] ?? 'Internal movement', by: source === 'Manual Update' ? (i % 3 === 1 ? 'Shift Operator' : asset.custodian) : source === 'ERP/MES Sync' ? 'ERP Interface' : 'System',
    });
    t -= (24 + Math.floor(rnd() * 140)) * 3_600_000 + Math.floor(rnd() * 4) * 15 * 60_000;
  }
  return {
    serialNumber: asset.serialNumber ?? `${asset.model.replace(/\W/g, '').toUpperCase().slice(0, 6)}${asset.id.toString().padStart(4, '0')}`,
    assignedTo: `${asset.department} Dept.`,
    custodian: asset.custodian,
    movements,
  };
}

/** The demo data is written as of 15 Oct 2026; it is moved forward so its last day is today. */
const BASE_DAY = new Date(2026, 9, 15);
const SHIFT_DAYS = Math.round((TODAY.getTime() - BASE_DAY.getTime()) / 86_400_000);

function shiftAt(at: string): string {
  const d = parseLocal(at);
  d.setDate(d.getDate() + SHIFT_DAYS);
  return stamp(d);
}

const HISTORIES = new Map<string, AssetHistory>();

/** The asset's location history (built once per page load, then kept in memory). */
export function historyOf(asset: AssetRecord): AssetHistory {
  let h = HISTORIES.get(asset.tag);
  if (!h) {
    h = buildHistory(asset);
    h.movements = h.movements.map((m) => ({ ...m, at: shiftAt(m.at) }));
    HISTORIES.set(asset.tag, h);
  }
  return h;
}

/** Adds a movement to the asset's history; returns an error message when it can't be recorded. */
export function recordMovement(asset: AssetRecord, m: Omit<Movement, 'id'>): string {
  const h = historyOf(asset);
  if (!m.location || !m.at) return 'Choose the location and the date and time.';
  const cur = [...h.movements].sort((a, b) => b.at.localeCompare(a.at))[0];
  if (cur && m.at <= cur.at) return `The movement must be after the current location's arrival (${cur.at.replace('T', ' ')}).`;
  if (cur && m.location === cur.location) return `${asset.tag} is already at ${m.location}.`;
  const id = Math.max(0, ...h.movements.map((x) => x.id)) + 1;
  h.movements = [...h.movements, { ...m, id }];
  return '';
}
