import { Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { DateScopeService } from 'shared-ui';
import { McBreadcrumb } from '../mc-breadcrumb/mc-breadcrumb';
import { FormsModule } from '@angular/forms';

type EventType = 'Stationary' | 'Movement' | 'Transfer In' | 'Transfer Out' | 'Check-In';
type EventSource = 'BLE' | 'BLE AoA' | 'RFID' | 'GPS' | 'UWB' | 'Barcode' | 'Manual' | 'API' | 'Custody System' | 'Movement Request';
type NormType = 'Observation' | 'Entry' | 'Exit' | 'Movement' | 'Scan';

/** Per-event telemetry from the position engine (FD/BE): confidence, distance and raw device fields. */
interface EventExtra {
  confidence: number;
  /** Metres travelled, null when the technology only reports zones. */
  distance: number | null;
  rssi: number | null;
  battery: number | null;
  received: string;
  xyz: string;
  latLong: string;
}

const EXTRA: Record<string, EventExtra> = {
  'EVT-24-118207': { confidence: 96, distance: null, rssi: -61, battery: 82, received: '18 Nov 2026, 01:16 PM (+2 s)', xyz: '41.2, 18.6, 1.1', latLong: '25.20481, 55.27106' },
  'EVT-24-118154': { confidence: 88, distance: 46, rssi: -67, battery: 82, received: '18 Nov 2026, 01:04 PM (+3 s)', xyz: '28.4, 11.0, 1.1', latLong: '25.20476, 55.27091' },
  'EVT-24-117630': { confidence: 94, distance: null, rssi: -63, battery: 83, received: '16 Nov 2026, 03:48 PM (+2 s)', xyz: '27.9, 10.4, 1.1', latLong: '25.20474, 55.27089' },
  'EVT-24-117588': { confidence: 71, distance: 64, rssi: -78, battery: 83, received: '16 Nov 2026, 03:41 PM (+41 s)', xyz: '9.6, 30.2, 1.0', latLong: '25.20459, 55.27072' },
  'EVT-24-117402': { confidence: 100, distance: null, rssi: null, battery: null, received: '16 Nov 2026, 10:20 AM (+0 s)', xyz: '—', latLong: '—' },
  'EVT-24-115219': { confidence: 100, distance: null, rssi: null, battery: null, received: '12 Nov 2026, 04:05 PM (+0 s)', xyz: '—', latLong: '—' },
  'EVT-24-114077': { confidence: 92, distance: null, rssi: -64, battery: 85, received: '10 Nov 2026, 09:30 AM (+2 s)', xyz: '62.0, 15.3, 1.1', latLong: '25.20493, 55.27140' },
  'EVT-24-112930': { confidence: 79, distance: null, rssi: -58, battery: null, received: '05 Nov 2026, 02:05 PM (+5 s)', xyz: '—', latLong: '—' },
  'EVT-24-111508': { confidence: 90, distance: null, rssi: -55, battery: null, received: '02 Nov 2026, 11:00 AM (+4 s)', xyz: '—', latLong: '—' },
  'EVT-24-110021': { confidence: 100, distance: null, rssi: null, battery: null, received: '01 Nov 2026, 09:15 AM (+0 s)', xyz: '—', latLong: '—' }
};

/** Location master ids (LM – Locations). */
const LOC_IDS: [string, string][] = [
  ['Line-01', 'LOC-PA-SF-L01'], ['Line-02', 'LOC-PA-SF-L02'], ['Line-03', 'LOC-PA-SF-L03'],
  ['Maintenance Store', 'LOC-PA-MS'], ['Assembly', 'LOC-PA-ASM'], ['Receiving Bay', 'LOC-PA-RCV']
];
const locId = (s: string | undefined): string => (s ? LOC_IDS.find(([k]) => s.includes(k))?.[1] ?? '—' : '—');

/** Minimum observation gap shown as a data gap in the timeline. */
const GAP_MIN = 60;
/** Observed = detected by a tracking device; Authorized Transfer = business transaction (request / custody / receipt). */
type RecordKind = 'Observed' | 'Authorized Transfer';
type Authorization = 'Authorized' | 'Unauthorized';

interface HistoryRow {
  eventId: string;
  date: string;
  from: string;
  to?: string;
  type: EventType;
  /** Historical custodian at the time of the event. */
  custodian: string;
  dwell: string;
  minutes: number;
  source: EventSource;
  /** Arrival at the location (stationary) or at the destination (movement). */
  arrival: string;
  /** Departure from the location / origin; null while the asset is still there. */
  departure: string | null;
  movementDuration: string;
  movementRef: string | null;
  /** Only movements / transfers carry an authorization status. */
  authorization: Authorization | null;
  kind: RecordKind;
  geofence: string;
  /** BLE / RFID zone tracking: the displayed route is inferred, not an exact path. */
  inferred: boolean;
}

type RawRow = Omit<HistoryRow, 'dwell' | 'minutes' | 'movementDuration'>;

const MONTHS: Record<string, number> = { Jan: 0, Feb: 1, Mar: 2, Apr: 3, May: 4, Jun: 5, Jul: 6, Aug: 7, Sep: 8, Oct: 9, Nov: 10, Dec: 11 };

/** Parses "18 Nov 2026, 05:28 PM" into epoch minutes. */
function toMinutes(s: string): number {
  const m = /^(\d{1,2}) (\w{3}) (\d{4}), (\d{1,2}):(\d{2}) (AM|PM)$/.exec(s.trim());
  if (!m) return NaN;
  let h = +m[4] % 12;
  if (m[6] === 'PM') h += 12;
  return Math.round(Date.UTC(+m[3], MONTHS[m[2]] ?? 0, +m[1], h, +m[5]) / 60000);
}

/** Formats a minute count as "17d 8h 13m". */
function fmtDuration(mins: number): string {
  if (!isFinite(mins) || mins < 0) return '—';
  const d = Math.floor(mins / 1440), h = Math.floor((mins % 1440) / 60), m = mins % 60;
  return [d ? d + 'd' : '', h ? h + 'h' : '', m ? m + 'm' : ''].filter(Boolean).join(' ') || '0m';
}

/** Approximate centre of each zone on the floor plan (percent), used by map playback. */
const ZONE_POS: [string, number, number][] = [
  ['Line-01', 44, 14], ['Line-02', 53, 52], ['Line-03', 85, 40],
  ['Maintenance', 15, 77], ['Assembly', 52, 89], ['Receiving', 11, 27], ['Store', 11, 27]
];

@Component({
  selector: 'app-location-history',
  standalone: true,
  imports: [McBreadcrumb, FormsModule, NgTemplateOutlet],
  templateUrl: './location-history.html',
  styleUrls: ['./location-history.css', './location-history-ext.css']
})
export class LocationHistory {
  readonly firstSeen = '01 Nov 2026, 09:15 AM';
  readonly lastSeen = '18 Nov 2026, 05:28 PM';

  private readonly raw: RawRow[] = [
    { eventId: 'EVT-24-118207', date: '18 Nov 2026, 01:16 PM', from: 'Plant A › Shop Floor › Line-02', type: 'Stationary', custodian: 'Rohan Desai', source: 'BLE', arrival: '18 Nov 2026, 01:16 PM', departure: null, movementRef: null, authorization: null, kind: 'Observed', geofence: 'Entry: Line-02', inferred: false },
    { eventId: 'EVT-24-118154', date: '18 Nov 2026, 01:04 PM', from: 'Line-01', to: 'Line-02', type: 'Movement', custodian: 'Rohan Desai', source: 'BLE', arrival: '18 Nov 2026, 01:16 PM', departure: '18 Nov 2026, 01:04 PM', movementRef: 'MR-2026-01477', authorization: 'Authorized', kind: 'Observed', geofence: 'Exit: Line-01 → Entry: Line-02', inferred: true },
    { eventId: 'EVT-24-117630', date: '16 Nov 2026, 03:48 PM', from: 'Plant A › Shop Floor › Line-01', type: 'Stationary', custodian: 'Rohan Desai', source: 'BLE', arrival: '16 Nov 2026, 03:48 PM', departure: '18 Nov 2026, 01:04 PM', movementRef: null, authorization: null, kind: 'Observed', geofence: 'Entry: Line-01', inferred: false },
    { eventId: 'EVT-24-117588', date: '16 Nov 2026, 03:40 PM', from: 'Maintenance Store', to: 'Line-01', type: 'Movement', custodian: 'Maintenance Team', source: 'BLE', arrival: '16 Nov 2026, 03:48 PM', departure: '16 Nov 2026, 03:40 PM', movementRef: null, authorization: 'Unauthorized', kind: 'Observed', geofence: 'Exit: Maintenance Store → Entry: Line-01', inferred: true },
    { eventId: 'EVT-24-117402', date: '16 Nov 2026, 10:20 AM', from: 'Plant A › Maintenance Store', type: 'Transfer In', custodian: 'Maintenance Team', source: 'Custody System', arrival: '16 Nov 2026, 10:20 AM', departure: '16 Nov 2026, 03:40 PM', movementRef: 'TRF-2026-00418', authorization: 'Authorized', kind: 'Authorized Transfer', geofence: 'Inside: Maintenance Store', inferred: false },
    { eventId: 'EVT-24-115219', date: '12 Nov 2026, 04:05 PM', from: 'Line-03', to: 'Maintenance Store', type: 'Transfer Out', custodian: 'Rohan Desai', source: 'Movement Request', arrival: '12 Nov 2026, 04:20 PM', departure: '12 Nov 2026, 04:05 PM', movementRef: 'TRF-2026-00418', authorization: 'Authorized', kind: 'Authorized Transfer', geofence: 'Exit: Line-03 → Entry: Maintenance Store', inferred: true },
    { eventId: 'EVT-24-114077', date: '10 Nov 2026, 09:30 AM', from: 'Plant A › Shop Floor › Line-03', type: 'Stationary', custodian: 'Rohan Desai', source: 'BLE', arrival: '10 Nov 2026, 09:30 AM', departure: '12 Nov 2026, 04:05 PM', movementRef: null, authorization: null, kind: 'Observed', geofence: 'Inside: Line-03', inferred: false },
    { eventId: 'EVT-24-112930', date: '05 Nov 2026, 02:05 PM', from: 'Assembly', to: 'Line-03', type: 'Movement', custodian: 'Production Team', source: 'RFID', arrival: '05 Nov 2026, 02:15 PM', departure: '05 Nov 2026, 02:05 PM', movementRef: 'MR-2026-01311', authorization: 'Authorized', kind: 'Observed', geofence: 'Exit: Assembly → Entry: Line-03', inferred: true },
    { eventId: 'EVT-24-111508', date: '02 Nov 2026, 11:00 AM', from: 'Plant A › Assembly', type: 'Stationary', custodian: 'Production Team', source: 'RFID', arrival: '02 Nov 2026, 11:00 AM', departure: '05 Nov 2026, 02:05 PM', movementRef: null, authorization: null, kind: 'Observed', geofence: 'Inside: Assembly', inferred: false },
    { eventId: 'EVT-24-110021', date: '01 Nov 2026, 09:15 AM', from: 'Plant A › Receiving Bay', type: 'Check-In', custodian: 'Stores Team', source: 'Manual', arrival: '01 Nov 2026, 09:15 AM', departure: '02 Nov 2026, 06:00 AM', movementRef: 'GRN-2026-08812', authorization: 'Authorized', kind: 'Authorized Transfer', geofence: 'Entry: Receiving Bay', inferred: false }
  ];

  /** Dwell time and movement duration are computed from the arrival / departure timestamps. */
  readonly rows: HistoryRow[] = this.raw.map((r) => {
    const isMove = !!r.to;
    const minutes = isMove
      ? toMinutes(r.arrival) - toMinutes(r.departure ?? r.arrival)
      : toMinutes(r.departure ?? this.lastSeen) - toMinutes(r.arrival);
    return { ...r, minutes, dwell: isMove ? '—' : fmtDuration(minutes), movementDuration: isMove ? fmtDuration(minutes) : '—' };
  });

  /** Total duration = Last Seen − First Seen (computed, not typed in). */
  readonly totalDuration = fmtDuration(toMinutes(this.lastSeen) - toMinutes(this.firstSeen));

  readonly kpis = [
    { label: 'Asset', value: 'CNC-00123', sub: 'CNC Machine', tone: 'purple' },
    { label: 'Total Locations', value: '12', tone: 'green' },
    { label: 'Total Movements', value: '26', tone: 'blue' },
    { label: 'Total Duration', value: this.totalDuration, sub: 'Last Seen − First Seen', tone: 'violet' },
    { label: 'First Seen', value: this.firstSeen, tone: 'amber', small: true },
    { label: 'Last Seen', value: this.lastSeen, tone: 'lilac', small: true }
  ];

  readonly types = ['Stationary', 'Movement', 'Transfer In', 'Transfer Out', 'Check-In'];
  readonly custodians = [...new Set(this.rows.map((r) => r.custodian))];
  readonly auths: Authorization[] = ['Authorized', 'Unauthorized'];

  // draft filter values (bound to the selects) and the ones applied on "Apply"
  fLocation = signal('');
  fType = signal('');
  fCustodian = signal('');
  fEvent = signal('');
  fKind = signal('');
  fAuth = signal('');
  applied = signal({ location: '', type: '', custodian: '', event: '', kind: '', auth: '' });

  tab = signal<'timeline' | 'route' | 'analytics'>('timeline');
  panel = signal<'details' | 'event' | 'summary'>('details');
  pageSize = signal(10);
  page = signal(1);
  selectedEventId = signal('EVT-24-118207');

  // map playback (UI only)
  playIndex = signal(0);
  playing = signal(false);
  private timer: ReturnType<typeof setInterval> | null = null;

  /** Date range chosen in the header: location events in it. */
  private readonly dateScope = inject(DateScopeService);

  constructor() {
    effect(() => { this.dateScope.value(); untracked(() => this.page.set(1)); });
    effect(() => {
      const n = this.playback().length;
      untracked(() => { if (this.playIndex() > Math.max(0, n - 1)) this.playIndex.set(0); });
    });
    inject(DestroyRef).onDestroy(() => this.stop());
  }

  readonly filtered = computed(() => {
    const f = this.applied();
    return this.rows.filter(
      (r) =>
        this.dateScope.matches(r.date) &&
        (!f.location || (r.from + (r.to ?? '')).includes(f.location)) &&
        (!f.type || r.type === f.type) &&
        (!f.event || r.type === f.event) &&
        (!f.custodian || r.custodian === f.custodian) &&
        (!f.kind || r.kind === f.kind) &&
        (!f.auth || r.authorization === f.auth)
    );
  });
  readonly pages = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  readonly visible = computed(() => {
    const start = (this.page() - 1) * this.pageSize();
    return this.filtered().slice(start, start + this.pageSize()).map((r, i) => ({ ...r, n: start + i + 1 }));
  });
  readonly selectedEvent = computed(() => this.rows.find((r) => r.eventId === this.selectedEventId()) ?? this.rows[0]);

  readonly byCustodian = computed(() => {
    const m = new Map<string, number>();
    this.filtered().forEach((r) => m.set(r.custodian, (m.get(r.custodian) ?? 0) + r.minutes));
    const max = Math.max(1, ...m.values());
    return [...m].map(([name, mins]) => ({ name, pct: Math.round((mins / max) * 100), label: this.fmt(mins) }));
  });
  /** Dwell time per location (stationary records only). */
  readonly byLocation = computed(() => {
    const m = new Map<string, number>();
    this.filtered().filter((r) => !r.to).forEach((r) => {
      const loc = r.from.split(' › ').pop() ?? r.from;
      m.set(loc, (m.get(loc) ?? 0) + r.minutes);
    });
    const max = Math.max(1, ...m.values());
    return [...m].map(([name, mins]) => ({ name, pct: Math.round((mins / max) * 100), label: fmtDuration(mins) }));
  });
  readonly analytics = computed(() => {
    const rows = this.filtered();
    const moves = rows.filter((r) => !!r.to);
    const avg = moves.length ? Math.round(moves.reduce((s, r) => s + r.minutes, 0) / moves.length) : 0;
    const longest = rows.filter((r) => !r.to).reduce<HistoryRow | null>((a, r) => (!a || r.minutes > a.minutes ? r : a), null);
    return [
      { label: 'Observed movements', value: String(rows.filter((r) => r.kind === 'Observed' && !!r.to).length), tone: 'blue' },
      { label: 'Authorized transfers', value: String(rows.filter((r) => r.kind === 'Authorized Transfer').length), tone: 'green' },
      { label: 'Unauthorized movements', value: String(rows.filter((r) => r.authorization === 'Unauthorized').length), tone: 'amber' },
      { label: 'Avg movement duration', value: moves.length ? fmtDuration(avg) : '—', tone: 'violet' },
      { label: 'Geofence entries / exits', value: this.geofenceCount(rows), tone: 'lilac' },
      { label: 'Longest dwell', value: longest ? fmtDuration(longest.minutes) + ' (' + (longest.from.split(' › ').pop() ?? '') + ')' : '—', tone: 'purple' }
    ];
  });
  readonly bySource = computed(() => {
    const m = new Map<string, number>();
    this.filtered().forEach((r) => m.set(r.source, (m.get(r.source) ?? 0) + 1));
    const max = Math.max(1, ...m.values());
    return [...m].map(([name, n]) => ({ name, pct: Math.round((n / max) * 100), label: n + (n === 1 ? ' event' : ' events') }));
  });

  /** Backend processing pipeline that turns raw device reads into historical movement events. */
  readonly pipeline = [
    'Raw device observations',
    'Resolve tag to asset / position',
    'Remove duplicates, noise & unstable zone changes',
    'Validate transition & dwell threshold',
    'Correlate with authorized movement & custody',
    'Generate historical movement event'
  ];

  /** Event whose normalized record is shown in the drawer (null = closed). */
  drawerId = signal<string | null>(null);
  readonly drawerEvent = computed(() => {
    const id = this.drawerId();
    const r = id ? this.rows.find((x) => x.eventId === id) : undefined;
    return r ? this.normalized(r) : null;
  });

  /**
   * Data gaps: periods with no observation between one record ending and the next one starting.
   * Keyed by the newer event id so the gap row renders directly below it (timeline is newest first).
   */
  readonly gaps = computed(() => {
    const asc = [...this.filtered()].sort((a, b) => toMinutes(a.date) - toMinutes(b.date));
    const out: Record<string, string> = {};
    for (let i = 1; i < asc.length; i++) {
      const prev = asc[i - 1], next = asc[i];
      const prevEnd = toMinutes(prev.to ? prev.arrival : prev.departure ?? prev.arrival);
      const nextStart = toMinutes(next.to ? next.departure ?? next.date : next.arrival);
      const gap = nextStart - prevEnd;
      if (gap >= GAP_MIN) out[next.eventId] = fmtDuration(gap) + ' without observations (' + prev.eventId + ' → ' + next.eventId + ')';
    }
    return out;
  });

  /** Geofence entry / exit events derived from the zone transitions (BE). */
  readonly geofenceEvents = computed(() =>
    this.filtered().flatMap((r) =>
      r.geofence.split(' → ').filter((g) => g.startsWith('Entry') || g.startsWith('Exit')).map((g) => ({
        key: r.eventId + g,
        kind: g.startsWith('Entry') ? 'Entry' : 'Exit',
        zone: g.replace(/^(Entry|Exit): /, ''),
        at: g.startsWith('Exit') ? r.departure ?? r.date : r.arrival,
        eventId: r.eventId
      }))
    )
  );

  /** Location heatmap – visits (arrivals) per zone, darker = more frequently visited. */
  readonly heatmap = computed(() => {
    const zones = LOC_IDS.map(([k]) => k);
    const counts = zones.map((z) => ({ zone: z, visits: this.filtered().filter((r) => (r.to ?? r.from).includes(z)).length, mins: 0 }));
    this.filtered().filter((r) => !r.to).forEach((r) => {
      const c = counts.find((x) => r.from.includes(x.zone));
      if (c) c.mins += r.minutes;
    });
    const max = Math.max(1, ...counts.map((c) => c.visits));
    return counts.map((c) => ({ ...c, level: c.visits / max, dwell: fmtDuration(c.mins) }));
  });

  readonly totalDistance = computed(() => this.filtered().reduce((s, r) => s + (this.extra(r).distance ?? 0), 0));

  extra(r: HistoryRow): EventExtra {
    return EXTRA[r.eventId] ?? { confidence: 0, distance: null, rssi: null, battery: null, received: r.date, xyz: '—', latLong: '—' };
  }
  confClass(c: number): string {
    return c >= 85 ? 'ok' : c >= 60 ? 'warn' : 'bad';
  }
  distanceLabel(r: HistoryRow): string {
    if (!r.to) return '—';
    const d = this.extra(r).distance;
    return d === null ? 'n/a (zone-level)' : d + ' m';
  }
  isAutoSource(r: HistoryRow): boolean {
    return r.source !== 'Manual' && r.source !== 'Custody System' && r.source !== 'Movement Request' && r.source !== 'API';
  }
  normType(r: HistoryRow): NormType {
    if (r.to) return 'Movement';
    if (r.source === 'Manual' || r.source === 'Barcode') return 'Scan';
    if (r.geofence.startsWith('Entry')) return 'Entry';
    if (r.geofence.startsWith('Exit')) return 'Exit';
    return 'Observation';
  }
  /** Normalized location event as stored by the location service. */
  normalized(r: HistoryRow): { label: string; value: string; src: string }[] {
    const x = this.extra(r);
    const auto = this.isAutoSource(r);
    const tag = auto ? 'BLE-9F3A21' : '—';
    return [
      { label: 'Event ID', value: r.eventId, src: 'BE' },
      { label: 'Tenant ID', value: 'TEN-0007 (Assets360 Demo)', src: 'BE' },
      { label: 'Asset ID', value: 'CNC-00123', src: 'LM' },
      { label: 'Tag ID', value: tag, src: 'FD' },
      { label: 'Device ID', value: auto ? (r.source === 'RFID' ? 'RDR-PA-ASM-02' : 'GW-PA-SF-07') : '—', src: 'FD' },
      { label: 'Technology', value: r.source, src: 'FD' },
      { label: 'Event Type', value: this.normType(r), src: 'BE' },
      { label: 'Event Timestamp', value: r.date, src: 'FD' },
      { label: 'Received Timestamp', value: x.received, src: 'BE' },
      { label: 'Location ID', value: locId(r.to ?? r.from), src: 'LM' },
      { label: 'Previous Location ID', value: r.to ? locId(r.from) : '—', src: 'BE' },
      { label: 'Latitude / Longitude', value: x.latLong, src: 'FD' },
      { label: 'X / Y / Z', value: x.xyz, src: 'FD' },
      { label: 'Floor ID', value: 'FLR-PA-G', src: 'LM' },
      { label: 'Accuracy', value: r.source === 'RFID' ? 'Zone level' : auto ? '±1 m' : 'Manual', src: 'FD' },
      { label: 'Confidence', value: x.confidence + '%', src: 'BE' },
      { label: 'RSSI', value: x.rssi === null ? '—' : x.rssi + ' dBm', src: 'FD' },
      { label: 'Battery', value: x.battery === null ? '—' : x.battery + '%', src: 'FD' },
      { label: 'Motion Status', value: r.to ? 'Moving' : 'Stationary', src: 'FD' },
      { label: 'Source', value: r.source === 'Manual' ? 'Manual' : auto ? 'Automatic' : 'API', src: 'BE' },
      { label: 'Transaction Reference', value: r.movementRef ?? '—', src: 'LM' }
    ];
  }

  /** Playback events in chronological order. */
  readonly playback = computed(() => [...this.filtered()].sort((a, b) => toMinutes(a.date) - toMinutes(b.date)));
  readonly playEvent = computed(() => this.playback()[Math.min(this.playIndex(), Math.max(0, this.playback().length - 1))] ?? null);
  readonly playPos = computed(() => {
    const e = this.playEvent();
    const loc = e ? e.to ?? e.from : '';
    const hit = ZONE_POS.find(([k]) => loc.includes(k));
    return { x: hit ? hit[1] : 50, y: hit ? hit[2] : 50 };
  });

  apply(): void {
    this.applied.set({ location: this.fLocation(), type: this.fType(), custodian: this.fCustodian(), event: this.fEvent(), kind: this.fKind(), auth: this.fAuth() });
    this.page.set(1);
  }
  reset(): void {
    this.fLocation.set(''); this.fType.set(''); this.fCustodian.set(''); this.fEvent.set(''); this.fKind.set(''); this.fAuth.set('');
    this.apply();
  }
  setPageSize(n: number | string): void {
    this.pageSize.set(+n);
    this.page.set(1);
  }
  go(p: number): void {
    this.page.set(Math.min(this.pages(), Math.max(1, p)));
  }
  pageNumbers(): number[] {
    return Array.from({ length: this.pages() }, (_, i) => i + 1);
  }
  typeClass(t: EventType): string {
    return t === 'Stationary' ? 'stat' : t === 'Movement' ? 'move' : t === 'Check-In' ? 'in' : t === 'Transfer In' ? 'tin' : 'tout';
  }
  selectEvent(id: string): void {
    this.selectedEventId.set(id);
    this.panel.set('event');
  }

  togglePlay(): void {
    if (this.playing()) { this.stop(); return; }
    if (this.playIndex() >= this.playback().length - 1) this.playIndex.set(0);
    this.playing.set(true);
    this.timer = setInterval(() => {
      if (this.playIndex() >= this.playback().length - 1) { this.stop(); return; }
      this.playIndex.update((i) => i + 1);
    }, 1200);
  }
  seek(v: number | string): void {
    this.playIndex.set(+v);
  }
  stop(): void {
    if (this.timer) clearInterval(this.timer);
    this.timer = null;
    this.playing.set(false);
  }

  private geofenceCount(rows: HistoryRow[]): string {
    const all = rows.flatMap((r) => r.geofence.split(' → '));
    return all.filter((g) => g.startsWith('Entry')).length + ' / ' + all.filter((g) => g.startsWith('Exit')).length;
  }
  private fmt(mins: number): string {
    const d = Math.floor(mins / 1440), h = Math.floor((mins % 1440) / 60), m = mins % 60;
    return [d ? d + 'd' : '', h ? h + 'h' : '', !d && m ? m + 'm' : ''].filter(Boolean).join(' ') || '0m';
  }
}
