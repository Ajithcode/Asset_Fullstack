import { AssetRecord, TODAY, assetCondition, sampleAssetByTag } from 'shared-ui';
import { A360Item, A360Section, BASE_COST, addDays, inr, buildAsset360, fmt, healthOf, rng } from '../../shared/asset-quick-panel/asset-360.data';
import { categoryPath, healthInputs, lifecycleStage, normalizeAsset, operationalStatus } from './asset-360-extra.data';

export type Tone = NonNullable<A360Item['tone']>;

export interface KeyRow {
  label: string;
  value: string;
  tone?: Tone;
  /** Shown in red after the value, e.g. "(145 days)" */
  note?: string;
}

export interface IotRow {
  label: string;
  value: string;
  tone?: Tone;
  /** Sparkline points (0-100) */
  series: number[];
  color: string;
}

export interface PendingRow {
  title: string;
  sub: string;
  badge: string;
  tone: Tone;
  kind: 'pm' | 'inspection' | 'warranty' | 'wo' | 'finding' | 'calibration';
  link: string;
}

export interface WorkOrderRow {
  no: string;
  type: 'PM' | 'Corrective' | 'Breakdown';
  description: string;
  status: 'In Progress' | 'Open' | 'Closed';
  start: string;
}

export interface InspectionRow {
  date: string;
  type: string;
  result: 'Pass' | 'Fail';
  findings: number;
  next: string;
}

export interface DocRow {
  name: string;
  type: string;
  size: string;
}

export interface LifecycleStep {
  stage: string;
  date: string;
  state: 'done' | 'current' | 'todo';
}

/** Everything the full Asset 360° View page shows for one asset (sample values, the same for the same asset). */
export interface Asset360Page {
  asset: AssetRecord;
  sections: A360Section[];
  tag: string;
  name: string;
  status: string;
  statusTone: Tone;
  image: string | null;
  health: number;
  healthTone: Tone;
  healthLabel: string;
  healthParts: { label: string; value: number; color: string }[];
  header: KeyRow[][];
  barcode: string;
  keyInfo: KeyRow[];
  locationPath: string[];
  locationZone: string;
  locationUpdated: string;
  locationSource: string;
  online: boolean;
  signal: number;
  iotUpdated: string;
  iot: IotRow[];
  utilization: { label: string; value: number; color: string }[];
  hours: { label: string; value: number; tone: 'dark' | 'green' | 'red' | 'purple' }[];
  pending: PendingRow[];
  workOrders: WorkOrderRow[];
  inspections: InspectionRow[];
  financial: KeyRow[];
  warranty: KeyRow[];
  documents: DocRow[];
  lifecycle: LifecycleStep[];
  /** Raw figures behind the financial summary (INR) */
  /** Warranty / AMC dates behind the warranty summary */
  contract: { warrantyEnd: Date; amcStart: Date; amcEnd: Date; vendor: string };
  money: { cost: number; depreciated: number; book: number; maintYtd: number; tco: number; usefulLife: number; purchase: Date; ageYears: number };
}

function series(next: (min: number, max: number) => number, base: number, spread: number): number[] {
  return Array.from({ length: 12 }, () => Math.max(4, Math.min(96, base + next(-spread, spread))));
}

export function buildAsset360Page(source: AssetRecord): Asset360Page {
  // Model Master applied once, so every tab shows the same model (single source of truth)
  const asset = normalizeAsset(source);
  const view = buildAsset360(asset);
  const r = rng(asset.tag + ':page');
  const disposed = asset.status === 'Disposed';
  const health = healthOf(asset);
  const healthTone: Tone = health >= 80 ? 'green' : health >= 60 ? 'amber' : 'red';

  const purchase = asset.purchaseDate ? new Date(asset.purchaseDate) : addDays(TODAY, -r(400, 2600));
  const commissioned = addDays(purchase, r(20, 60));
  const ageYears = Math.max(0, (TODAY.getTime() - purchase.getTime()) / (365.25 * 86400000));
  const sampleWarranty = sampleAssetByTag(asset.tag)?.warrantyEnd;
  const warrantyEnd = sampleWarranty ? new Date(sampleWarranty) : addDays(purchase, 365 * r(2, 5));
  const warrantyDays = Math.round((warrantyEnd.getTime() - TODAY.getTime()) / 86400000);
  const amcStart = addDays(TODAY, -r(100, 500));
  const amcEnd = addDays(amcStart, 365 * 3);
  const vendor = `${asset.manufacturer.split(' ')[0]} Service Partners`;

  const cost = sampleAssetByTag(asset.tag)?.cost ?? Math.round((BASE_COST[asset.type] ?? 50000) * (0.9 + r(0, 20) / 100));
  const usefulLife = asset.type === 'Laptop' || asset.type === 'CCTV' ? 5 : asset.type === 'Solar Panel' ? 25 : 15;
  const depreciated = Math.min(cost, Math.round((cost / usefulLife) * ageYears));
  const book = disposed ? 0 : cost - depreciated;
  const maintYtd = Math.round(cost * (r(3, 8) / 100));
  const tco = cost + Math.round(maintYtd * Math.max(1, ageYears) * 1.6);

  const running = disposed ? 0 : r(55, 82);
  const idle = disposed ? 100 : r(8, 18);
  const setup = disposed ? 0 : r(3, 8);
  const maint = Math.max(0, 100 - running - idle - setup);
  const totalHours = 720;

  const condition = assetCondition(asset);
  // Header ring legend = the five Health Score inputs (Health Calculation Engine); missing inputs are left out
  const hasIotFeed = !['Laptop', 'Solar Panel'].includes(asset.type) && !disposed;
  const parts = healthInputs(asset, health, hasIotFeed)
    .filter((h) => h.score !== null)
    .map((h) => ({ label: h.label, value: h.score ?? 0, color: h.color }));

  const wos: WorkOrderRow[] = [];
  const woTypes: WorkOrderRow['type'][] = ['PM', 'Corrective', 'Breakdown', 'PM', 'Corrective'];
  const woDesc: Record<WorkOrderRow['type'], string[]> = {
    PM: ['Quarterly maintenance', 'Monthly PM', 'Annual service'],
    Corrective: ['Coolant leakage', 'Sensor replacement', 'Belt adjustment'],
    Breakdown: ['Unexpected vibration', 'Power trip', 'Motor overheating']
  };
  for (let i = 0; i < 5; i++) {
    const type = woTypes[i];
    wos.push({
      no: `WO-${TODAY.getFullYear()}-${String(45 - i * r(4, 8)).padStart(4, '0')}`,
      type,
      description: woDesc[type][r(0, 2)],
      status: i === 0 && !disposed ? 'In Progress' : i === 1 && !disposed ? 'Open' : 'Closed',
      start: fmt(addDays(TODAY, -(i * r(14, 30) + r(1, 6))))
    });
  }

  const inspTypes = ['Safety Inspection', 'Quality Inspection', 'Routine Inspection', 'Electrical Inspection', 'Calibration'];
  const inspections: InspectionRow[] = inspTypes.map((type, i) => {
    const d = addDays(TODAY, -(i * 90 + r(5, 30)));
    const findings = r(0, i === 0 ? 2 : 1);
    return { date: fmt(d), type, result: findings > 1 ? 'Fail' : 'Pass', findings, next: fmt(addDays(d, 90 * (i + 1))) };
  });

  const docs: DocRow[] = [
    { name: `User Manual - ${asset.manufacturer} ${asset.model}.pdf`, type: 'PDF', size: `${(r(12, 40) / 10).toFixed(1)} MB` },
    { name: 'Electrical Diagram.pdf', type: 'PDF', size: `${(r(8, 25) / 10).toFixed(1)} MB` },
    { name: 'Maintenance Checklist.pdf', type: 'PDF', size: `${r(200, 600)} KB` },
    { name: 'Warranty Certificate.pdf', type: 'PDF', size: `${r(150, 450)} KB` },
    { name: 'Commissioning Report.pdf', type: 'PDF', size: `${(r(8, 18) / 10).toFixed(1)} MB` }
  ];

  // Lifecycle stages only - maintenance / repair belong to Operational Status, not the lifecycle (review 4.13)
  const stages = ['Procured', 'Received', 'Installed', 'Commissioned', 'In Service', 'Retired', 'Disposed'];
  // Index of the stage the asset is in now; earlier stages are done
  const current = disposed ? 6 : asset.status === 'In Storage' ? 2 : 4;
  const stageDates: (Date | null)[] = [purchase, addDays(purchase, r(3, 10)), addDays(purchase, r(12, 20)), commissioned, commissioned, null, null];
  if (disposed) stageDates[5] = stageDates[6] = addDays(TODAY, -r(10, 120));
  const lifecycle: LifecycleStep[] = stages.map((stage, i) => ({
    stage,
    date: stageDates[i] && i <= current ? fmt(stageDates[i]!) : '-',
    state: i < current ? 'done' : i === current ? 'current' : 'todo'
  }));

  const pending: PendingRow[] = [
    { title: 'Overdue PM', sub: `${r(2, 14)} days overdue`, badge: 'Overdue', tone: 'red', kind: 'pm', link: '/assets/maintenance-details' },
    { title: 'Inspection Due', sub: `Safety inspection due in ${r(3, 9)} days`, badge: 'Due Soon', tone: 'amber', kind: 'inspection', link: '/inspection/overview' },
    {
      title: 'Warranty Expiry',
      sub: warrantyDays > 0 ? `${warrantyDays} days remaining` : 'Expired',
      badge: warrantyDays > 0 ? 'Info' : 'Expired',
      tone: warrantyDays > 0 ? 'blue' : 'red',
      kind: 'warranty',
      link: '/contracts-warranty/warranty-management'
    },
    { title: 'Open Work Orders', sub: `${wos.filter((w) => w.status !== 'Closed').length} open work orders`, badge: 'Open', tone: 'blue', kind: 'wo', link: '/maintenance/work-order' },
    { title: 'Open Findings', sub: `${r(0, 2)} critical finding`, badge: 'Critical', tone: 'red', kind: 'finding', link: '/inspection/findings' },
    { title: 'Calibration Due', sub: `Due in ${r(15, 45)} days`, badge: 'Due Soon', tone: 'amber', kind: 'calibration', link: '/inspection/overview' }
  ];

  const hasIot = !['Laptop', 'Solar Panel'].includes(asset.type);
  const iot: IotRow[] = hasIot && !disposed
    ? [
        { label: 'Machine Status', value: 'Running', tone: 'green', series: series(r, 70, 18), color: '#2563eb' },
        { label: 'Runtime Hours', value: `${r(1200, 9800).toLocaleString('en-US')} hrs`, series: series(r, 55, 25), color: '#16a34a' },
        { label: 'Speed', value: `${r(900, 1800).toLocaleString('en-US')} rpm`, series: series(r, 60, 20), color: '#f59e0b' },
        { label: 'Temperature', value: `${r(32, 58)} °C`, series: series(r, 50, 25), color: '#ef4444' },
        { label: 'Vibration (RMS)', value: `${(r(8, 40) / 10).toFixed(1)} mm/s`, series: series(r, 50, 25), color: '#2563eb' },
        { label: 'Energy Consumption', value: `${(r(40, 250) / 10).toFixed(1)} kW`, series: series(r, 55, 22), color: '#16a34a' },
        { label: 'Power', value: `${(r(40, 200) / 10).toFixed(1)} kW`, series: series(r, 50, 22), color: '#2563eb' }
      ]
    : [];

  return {
    asset,
    sections: view.sections,
    tag: asset.tag,
    name: asset.name,
    status: asset.status,
    statusTone: (view.statusTone ?? 'grey') as Tone,
    image: view.image,
    health,
    healthTone,
    healthLabel: health >= 80 ? 'Good' : health >= 60 ? 'Fair' : 'Poor',
    healthParts: parts,
    header: [
      [
        { label: 'Asset Type', value: asset.type },
        { label: 'Category', value: categoryPath(asset).slice(0, 2).join(' › ') },
        { label: 'Model', value: asset.model },
        { label: 'Manufacturer', value: asset.manufacturer }
      ],
      [
        { label: 'Serial Number', value: asset.serialNumber ?? `${asset.model.replace(/\s+/g, '')}-${TODAY.getFullYear() - Math.floor(ageYears)}-${r(1000, 9999)}` },
        { label: 'Tag ID (RFID)', value: `RFID-A360-${String(asset.id).padStart(6, '0')}` },
        { label: 'Department', value: asset.department }
      ],
      [
        { label: 'Location', value: asset.area },
        { label: 'Ownership', value: 'Company Owned' },
        { label: 'Criticality', value: asset.criticality, tone: asset.criticality === 'Critical' || asset.criticality === 'High' ? 'red' : asset.criticality === 'Medium' ? 'amber' : 'green' }
      ]
    ],
    barcode: asset.tag,
    keyInfo: [
      { label: 'Lifecycle Stage', value: lifecycleStage(asset), tone: disposed ? 'grey' : asset.status === 'In Storage' ? 'blue' : 'green' },
      { label: 'Operational Status', value: operationalStatus(asset), tone: disposed ? 'red' : asset.status === 'Active' || asset.status === 'Checked Out' ? 'green' : asset.status === 'In Storage' ? 'blue' : 'amber' },
      { label: 'Physical Condition', value: condition, tone: condition === 'Good' ? 'green' : condition === 'Fair' ? 'amber' : 'red' },
      { label: 'Criticality', value: asset.criticality, tone: asset.criticality === 'Critical' || asset.criticality === 'High' ? 'red' : asset.criticality === 'Medium' ? 'amber' : 'green' },
      { label: 'Age', value: `${ageYears.toFixed(1)} Years` },
      { label: 'Purchase Date', value: fmt(purchase) },
      { label: 'Installation Date', value: fmt(addDays(purchase, 14)) },
      { label: 'Commissioned Date', value: fmt(commissioned) },
      { label: 'Warranty Expiry', value: fmt(warrantyEnd), note: warrantyDays > 0 ? `(${warrantyDays} days)` : '(expired)', tone: warrantyDays > 90 ? undefined : 'red' },
      { label: 'AMC', value: `Yes (${vendor})` }
    ],
    locationPath: [asset.site, ...asset.area.split(/\s+-\s+/)],
    locationZone: asset.area,
    locationUpdated: `${fmt(addDays(TODAY, -r(0, 2)))} ${String(r(7, 18)).padStart(2, '0')}:${String(r(0, 59)).padStart(2, '0')}`,
    locationSource: hasIot ? 'BLE Gateway' : 'Manual Update',
    online: hasIot && !disposed,
    signal: -r(48, 78),
    iotUpdated: `${fmt(TODAY)} ${String(r(8, 17)).padStart(2, '0')}:${String(r(0, 59)).padStart(2, '0')}`,
    iot,
    utilization: [
      { label: 'Running', value: running, color: '#22c55e' },
      { label: 'Idle', value: idle, color: '#facc15' },
      { label: 'Setup', value: setup, color: '#3b82f6' },
      { label: 'Maintenance', value: maint, color: '#f97316' }
    ],
    hours: [
      { label: 'Total Time', value: totalHours, tone: 'dark' },
      { label: 'Running', value: Math.round((totalHours * running) / 100), tone: 'green' },
      { label: 'Idle', value: Math.round((totalHours * idle) / 100), tone: 'red' },
      { label: 'Maintenance', value: Math.round((totalHours * maint) / 100), tone: 'purple' }
    ],
    pending,
    workOrders: wos,
    inspections,
    financial: [
      { label: 'Acquisition Cost', value: inr(cost) },
      { label: 'Accumulated Depreciation', value: inr(depreciated) },
      { label: 'Net Book Value', value: inr(book) },
      { label: 'Maintenance Cost (YTD)', value: inr(maintYtd) },
      { label: 'Total Cost of Ownership (TCO)', value: inr(tco) }
    ],
    warranty: [
      { label: 'Warranty Status', value: warrantyDays > 0 ? 'Active' : 'Expired', tone: warrantyDays > 0 ? 'green' : 'red' },
      { label: 'Warranty Expiry', value: fmt(warrantyEnd), note: warrantyDays > 0 ? `(${warrantyDays} days)` : '', tone: warrantyDays > 90 ? undefined : 'red' },
      { label: 'AMC Status', value: 'Active', tone: 'green' },
      { label: 'AMC Vendor', value: vendor },
      { label: 'Contract Period', value: `${fmt(amcStart)} - ${fmt(amcEnd)}` },
      { label: 'Response Time (SLA)', value: `${r(2, 8)} Hours` },
      { label: 'Coverage', value: 'Parts + Labor (Excluding Consumables)' }
    ],
    documents: docs,
    lifecycle,
    money: { cost, depreciated, book, maintYtd, tco, usefulLife, purchase, ageYears },
    contract: { warrantyEnd, amcStart, amcEnd, vendor }
  };
}

/* ===== Location tab ===== */

export interface MoveRow {
  when: string;
  from: string;
  to: string;
  by: string;
  method: 'RFID' | 'BLE' | 'GPS' | 'Manual' | 'Transfer';
  duration: string;
}

export interface GeofenceRow {
  name: string;
  type: 'Allowed' | 'Restricted';
  inside: boolean;
}

export interface Asset360Location {
  kpis: { label: string; value: string; sub: string; tone: Tone | 'purple' }[];
  details: KeyRow[];
  moves: MoveRow[];
  geofences: GeofenceRow[];
  /** Share of the last 30 days spent per location (percent, adds up to 100) */
  timeByZone: { label: string; value: number; color: string }[];
  /** Pin position on the floor plan, percent of width / height */
  pin: { x: number; y: number };
  trail: { x: number; y: number }[];
}

/** Sample location data for the Location tab of the Asset 360° View (the same for the same asset). */
export function buildAsset360Location(asset: AssetRecord, page: Asset360Page): Asset360Location {
  const r = rng(asset.tag + ':location');
  const disposed = asset.status === 'Disposed';
  const parts = asset.area.split(/\s+-\s+/);
  const building = parts.length > 1 ? parts[0] : asset.site;
  const zone = parts[parts.length - 1];
  const floor = /roof/i.test(zone) ? 'Roof' : /basement/i.test(zone) ? 'Basement' : /floor/i.test(zone) ? zone : `Level ${r(0, 3) === 0 ? 'G' : r(1, 4)}`;
  const others = ['Zone A', 'Zone B', 'Zone C', 'Zone D', 'Loading Bay', 'Store Room'].filter((z) => z !== zone);
  const pick = () => others[r(0, others.length - 1)];
  const people = [asset.custodian, 'Facility Team', 'Isha Verma', 'Kabir Shah', 'System'];
  const methods: MoveRow['method'][] = page.online ? ['BLE', 'RFID', 'BLE', 'Transfer', 'Manual'] : ['Manual', 'Transfer', 'RFID', 'Manual', 'Manual'];

  const daysHere = r(3, 40);
  const moves: MoveRow[] = [];
  let to = zone;
  let at = addDays(TODAY, -daysHere);
  let stay = daysHere;
  for (let i = 0; i < 6; i++) {
    const from = i === 5 ? 'Receiving Store' : pick();
    const method = methods[i % methods.length];
    moves.push({
      when: `${fmt(at)} ${String(r(7, 18)).padStart(2, '0')}:${String(r(0, 59)).padStart(2, '0')}`,
      from,
      to,
      by: method === 'BLE' || method === 'RFID' ? 'System' : people[r(0, people.length - 2)],
      method,
      duration: i === 0 ? `${stay} days (current)` : `${stay} days`
    });
    to = from;
    stay = r(2, 45);
    at = addDays(at, -stay);
  }

  const here = disposed ? 0 : Math.min(80, Math.round((Math.min(daysHere, 30) / 30) * 100));
  const rest = 100 - here;
  const a = Math.round(rest * 0.5);
  const b = Math.round(rest * 0.3);
  const timeByZone = [
    { label: zone, value: here, color: '#4f2bd8' },
    { label: moves[1]?.to ?? 'Store Room', value: a, color: '#22c55e' },
    { label: moves[2]?.to ?? 'Loading Bay', value: b, color: '#f59e0b' },
    { label: 'In Transit', value: Math.max(0, rest - a - b), color: '#94a3b8' }
  ].filter((z) => z.value > 0);

  const restricted = r(0, 4) === 0 && !disposed;
  const pin = { x: r(25, 75), y: r(30, 70) };

  return {
    kpis: [
      { label: 'Current Zone', value: zone, sub: `${asset.site} · ${floor}`, tone: 'purple' },
      { label: 'Time at Location', value: `${daysHere} days`, sub: `Since ${fmt(addDays(TODAY, -daysHere))}`, tone: 'blue' },
      { label: 'Movements (30 Days)', value: String(moves.filter((m, i) => i === 0 || r(0, 1) === 1).length), sub: 'Zone changes recorded', tone: 'amber' },
      { label: 'Geofence Status', value: restricted ? 'Breach' : 'Within Zone', sub: restricted ? 'Inside a restricted area' : 'No alerts', tone: restricted ? 'red' : 'green' }
    ],
    details: [
      { label: 'Site', value: asset.site },
      { label: 'Building', value: building },
      { label: 'Floor', value: floor },
      { label: 'Zone / Room', value: zone },
      { label: 'Coordinates (X, Y)', value: `${(pin.x * 0.6).toFixed(1)} m, ${(pin.y * 0.4).toFixed(1)} m` },
      { label: 'Latitude / Longitude', value: `25.${r(1000, 2999)}, 55.${r(2000, 3999)}` },
      { label: 'Custodian', value: asset.custodian },
      { label: 'Department', value: asset.department },
      { label: 'Tracking Source', value: page.locationSource },
      { label: 'Accuracy', value: page.online ? `± ${r(1, 3)} m` : 'Manual entry' },
      { label: 'Last Updated', value: page.locationUpdated }
    ],
    moves,
    geofences: [
      { name: `${building} Perimeter`, type: 'Allowed', inside: !disposed },
      { name: `${zone} Zone`, type: 'Allowed', inside: !disposed && !restricted },
      { name: 'Hazardous Storage', type: 'Restricted', inside: restricted },
      { name: 'Site Exit Gates', type: 'Restricted', inside: false }
    ],
    timeByZone,
    pin,
    trail: [
      { x: r(8, 30), y: r(70, 90) },
      { x: r(30, 50), y: r(55, 80) },
      { x: r(40, 60), y: r(20, 50) },
      pin
    ]
  };
}

/* ===== IoT & Telemetry tab ===== */

export interface TelemetryMetric {
  key: string;
  label: string;
  unit: string;
  color: string;
  current: number;
  min: number;
  max: number;
  avg: number;
  /** Alert above this value */
  threshold: number;
  /** Last 24 hours, one reading per hour (oldest first) */
  series: number[];
  tone: Tone;
  status: string;
}

export interface IotDeviceRow {
  name: string;
  id: string;
  kind: string;
  battery: number | null;
  signal: number;
  online: boolean;
  lastSeen: string;
}

export interface IotAlertRow {
  title: string;
  metric: string;
  when: string;
  severity: 'Critical' | 'Warning' | 'Info';
  tone: Tone;
  open: boolean;
}

export interface Asset360Iot {
  connected: boolean;
  kpis: { label: string; value: string; sub: string; tone: Tone | 'purple' }[];
  metrics: TelemetryMetric[];
  devices: IotDeviceRow[];
  alerts: IotAlertRow[];
  /** Hour labels for the chart x axis (24 entries) */
  hours: string[];
}

/** Sample telemetry for the IoT & Telemetry tab of the Asset 360° View (the same for the same asset). */
export function buildAsset360Iot(asset: AssetRecord, page: Asset360Page): Asset360Iot {
  const r = rng(asset.tag + ':iot');
  const connected = page.online;
  const nowHour = r(9, 17);
  const hours = Array.from({ length: 24 }, (_, i) => `${String((nowHour - 23 + i + 24) % 24).padStart(2, '0')}:00`);
  const stamp = (minsAgo: number) => {
    const d = new Date(TODAY.getTime());
    d.setHours(nowHour, r(0, 59) - minsAgo, 0, 0);
    return `${fmt(d)} ${String(d.getHours()).padStart(2, '0')}:${String(d.getMinutes()).padStart(2, '0')}`;
  };

  const defs = [
    { key: 'temp', label: 'Temperature', unit: '°C', color: '#ef4444', base: r(36, 52), spread: 6, threshold: 60, dec: 1 },
    { key: 'vib', label: 'Vibration (RMS)', unit: 'mm/s', color: '#2563eb', base: r(18, 34) / 10, spread: 0.9, threshold: 4.5, dec: 1 },
    { key: 'power', label: 'Power', unit: 'kW', color: '#16a34a', base: r(60, 160) / 10, spread: 3, threshold: 20, dec: 1 },
    { key: 'speed', label: 'Speed', unit: 'rpm', color: '#f59e0b', base: r(1000, 1600), spread: 180, threshold: 1900, dec: 0 },
    { key: 'humidity', label: 'Humidity', unit: '%RH', color: '#8b5cf6', base: r(35, 55), spread: 8, threshold: 70, dec: 0 }
  ];
  const spike = r(0, defs.length - 1);
  const metrics: TelemetryMetric[] = defs.map((d, i) => {
    const round = (v: number) => Number(v.toFixed(d.dec));
    const series = Array.from({ length: 24 }, (_, h) => {
      const wave = Math.sin((h / 24) * Math.PI * 2) * d.spread * 0.5;
      const noise = (r(-100, 100) / 100) * d.spread * 0.5;
      return round(Math.max(0, d.base + wave + noise));
    });
    // One metric gets a recent spike close to its threshold
    if (i === spike) series[20] = round(d.threshold * 0.97);
    const current = series[series.length - 1];
    const min = Math.min(...series);
    const max = Math.max(...series);
    const avg = round(series.reduce((a, b) => a + b, 0) / series.length);
    const near = max >= d.threshold * 0.9;
    return {
      key: d.key, label: d.label, unit: d.unit, color: d.color, threshold: d.threshold, series,
      current, min, max, avg,
      tone: near ? 'amber' : 'green',
      status: near ? 'Near Limit' : 'Normal'
    };
  });

  const devices: IotDeviceRow[] = [
    { name: 'BLE Gateway', id: `GW-${r(100, 999)}`, kind: 'Gateway', battery: null, signal: page.signal, online: connected, lastSeen: stamp(1) },
    { name: 'Temperature Sensor', id: `TS-${r(1000, 9999)}`, kind: 'Sensor', battery: r(55, 98), signal: -r(50, 75), online: connected, lastSeen: stamp(2) },
    { name: 'Vibration Sensor', id: `VS-${r(1000, 9999)}`, kind: 'Sensor', battery: r(15, 90), signal: -r(55, 80), online: connected, lastSeen: stamp(3) },
    { name: 'Energy Meter', id: `EM-${r(1000, 9999)}`, kind: 'Meter', battery: null, signal: -r(45, 70), online: connected, lastSeen: stamp(1) },
    { name: 'RFID Tag', id: `RFID-A360-${String(asset.id).padStart(6, '0')}`, kind: 'Tag', battery: r(40, 95), signal: -r(60, 85), online: connected && r(0, 3) > 0, lastSeen: stamp(r(5, 40)) }
  ];

  const s = metrics[spike];
  const alerts: IotAlertRow[] = [
    { title: `${s.label} near threshold`, metric: `${s.max} ${s.unit} (limit ${s.threshold} ${s.unit})`, when: stamp(r(60, 240)), severity: 'Warning', tone: 'amber', open: true },
    ...devices.filter((d) => d.battery !== null && d.battery < 30).map((d) => ({ title: `${d.name} battery low`, metric: `${d.battery}% remaining`, when: stamp(r(120, 600)), severity: 'Warning' as const, tone: 'amber' as Tone, open: true })),
    { title: 'Gateway reconnected', metric: 'Connection restored after 4 min', when: `${fmt(addDays(TODAY, -r(1, 4)))} ${String(r(8, 18)).padStart(2, '0')}:${String(r(10, 59))}`, severity: 'Info', tone: 'blue', open: false },
    { title: 'Temperature above limit', metric: `${defs[0].threshold + r(1, 4)} °C for ${r(5, 20)} min`, when: `${fmt(addDays(TODAY, -r(6, 20)))} ${String(r(8, 18)).padStart(2, '0')}:${String(r(10, 59))}`, severity: 'Critical', tone: 'red', open: false }
  ];
  const openAlerts = alerts.filter((a) => a.open).length;
  const onlineDevices = devices.filter((d) => d.online).length;

  return {
    connected,
    hours,
    metrics: connected ? metrics : [],
    devices,
    alerts: connected ? alerts : [],
    kpis: [
      { label: 'Connection', value: connected ? 'Online' : 'Offline', sub: connected ? `Signal ${page.signal} dBm` : 'No data received', tone: connected ? 'green' : 'red' },
      { label: 'Connected Devices', value: `${connected ? onlineDevices : 0} / ${devices.length}`, sub: 'Gateway, sensors and tags', tone: 'purple' },
      { label: 'Active Alerts', value: String(connected ? openAlerts : 0), sub: connected && openAlerts ? 'Need attention' : 'All clear', tone: connected && openAlerts ? 'amber' : 'green' },
      { label: 'Last Reading', value: connected ? page.iotUpdated.split(' ').pop() ?? '' : '-', sub: connected ? 'Every 5 min' : 'Not reporting', tone: 'blue' }
    ]
  };
}

/* ===== Maintenance tab ===== */

export interface PmTaskRow {
  task: string;
  frequency: string;
  lastDone: string;
  nextDue: string;
  assignee: string;
  status: 'Overdue' | 'Due Soon' | 'Scheduled';
  tone: Tone;
}

export interface WoHistoryRow extends WorkOrderRow {
  priority: 'High' | 'Medium' | 'Low';
  assignee: string;
  completed: string;
  cost: string;
}

export interface Asset360Maintenance {
  kpis: { label: string; value: string; sub: string; tone: Tone | 'purple' }[];
  pm: PmTaskRow[];
  workOrders: WoHistoryRow[];
  /** Work orders per type, percent of the ring */
  byType: { label: string; value: number; count: number; color: string }[];
  byStatus: { label: string; count: number; tone: Tone | 'purple' }[];
  /** Cost per month, oldest first */
  costs: { month: string; value: number; label: string }[];
  costTotal: string;
  parts: { name: string; qty: number; date: string; cost: string }[];
}

/** Sample maintenance data for the Maintenance tab of the Asset 360° View (the same for the same asset). */
export function buildAsset360Maintenance(asset: AssetRecord, page: Asset360Page): Asset360Maintenance {
  const r = rng(asset.tag + ':maint');
  const disposed = asset.status === 'Disposed';
  const techs = ['Isha Verma', 'Kabir Shah', 'Rohan Desai', 'Meera Iyer', `${asset.manufacturer.split(' ')[0]} Services`];
  const tech = () => techs[r(0, techs.length - 1)];
  const day = 86400000;

  const nextPm = asset.nextMaintenance ? new Date(asset.nextMaintenance) : addDays(TODAY, r(-5, 40));
  const taskDefs: [string, string, number][] = [
    ['General inspection & cleaning', 'Monthly', 30],
    ['Lubrication', 'Monthly', 30],
    ['Filter replacement', 'Quarterly', 90],
    ['Electrical connection check', 'Quarterly', 90],
    ['Calibration', 'Half-Yearly', 182],
    ['Annual overhaul', 'Yearly', 365]
  ];
  const pm: PmTaskRow[] = taskDefs.map(([task, frequency, every], i) => {
    const next = i === 0 ? nextPm : addDays(TODAY, r(-10, every));
    const left = Math.round((next.getTime() - TODAY.getTime()) / day);
    const status: PmTaskRow['status'] = disposed ? 'Scheduled' : left < 0 ? 'Overdue' : left <= 14 ? 'Due Soon' : 'Scheduled';
    return {
      task, frequency,
      lastDone: fmt(addDays(next, -every)),
      nextDue: disposed ? '-' : fmt(next),
      assignee: tech(),
      status,
      tone: status === 'Overdue' ? 'red' : status === 'Due Soon' ? 'amber' : 'green'
    };
  });

  const extra: WorkOrderRow[] = [
    { no: `WO-${TODAY.getFullYear() - 1}-${String(r(100, 400)).padStart(4, '0')}`, type: 'PM', description: 'Annual service', status: 'Closed', start: fmt(addDays(TODAY, -r(200, 260))) },
    { no: `WO-${TODAY.getFullYear() - 1}-${String(r(100, 400)).padStart(4, '0')}`, type: 'Corrective', description: 'Bearing replacement', status: 'Closed', start: fmt(addDays(TODAY, -r(270, 330))) },
    { no: `WO-${TODAY.getFullYear() - 1}-${String(r(100, 400)).padStart(4, '0')}`, type: 'PM', description: 'Quarterly maintenance', status: 'Closed', start: fmt(addDays(TODAY, -r(340, 380))) }
  ];
  const workOrders: WoHistoryRow[] = [...page.workOrders, ...extra].map((w) => {
    const closed = w.status === 'Closed';
    const start = new Date(w.start);
    return {
      ...w,
      priority: w.type === 'Breakdown' ? 'High' : w.type === 'Corrective' ? 'Medium' : 'Low',
      assignee: tech(),
      completed: closed ? fmt(addDays(start, r(0, 3))) : '-',
      cost: closed ? inr(r(4, 60) * 100) : '-'
    };
  });

  const count = (t: WorkOrderRow['type']) => workOrders.filter((w) => w.type === t).length;
  const total = workOrders.length;
  const types: [WorkOrderRow['type'], string][] = [['PM', '#4f2bd8'], ['Corrective', '#f59e0b'], ['Breakdown', '#ef4444']];
  const byType = types.map(([label, color]) => ({ label, count: count(label), value: Math.round((count(label) / total) * 100), color }));
  const open = workOrders.filter((w) => w.status === 'Open').length;
  const inProgress = workOrders.filter((w) => w.status === 'In Progress').length;
  const overdue = pm.filter((t) => t.status === 'Overdue').length;

  const months = Array.from({ length: 6 }, (_, i) => {
    const d = new Date(TODAY.getFullYear(), TODAY.getMonth() - 5 + i, 1);
    const value = disposed ? 0 : r(8, 60) * 100;
    return { month: d.toLocaleString('en-US', { month: 'short' }), value, label: inr(value) };
  });
  const costTotal = months.reduce((a, m) => a + m.value, 0);

  const breakdowns = count('Breakdown');
  const mtbf = Math.round((365 * 24) / Math.max(1, breakdowns + 1));
  const mttr = (r(15, 60) / 10).toFixed(1);
  const nextLeft = Math.round((nextPm.getTime() - TODAY.getTime()) / day);

  return {
    kpis: [
      {
        label: 'Next PM Due',
        value: disposed ? '-' : fmt(nextPm),
        sub: disposed ? 'Asset disposed' : nextLeft < 0 ? `Overdue by ${-nextLeft} days` : `In ${nextLeft} days`,
        tone: disposed ? 'grey' : nextLeft < 0 ? 'red' : nextLeft <= 14 ? 'amber' : 'purple'
      },
      { label: 'Open Work Orders', value: String(open + inProgress), sub: `${open} open · ${inProgress} in progress`, tone: open + inProgress ? 'amber' : 'green' },
      { label: 'MTBF / MTTR', value: `${mtbf.toLocaleString('en-US')} h / ${mttr} h`, sub: 'Mean time between failures / to repair', tone: 'blue' },
      { label: 'Maintenance Cost (6 Months)', value: inr(costTotal), sub: `${overdue} PM task${overdue === 1 ? '' : 's'} overdue`, tone: overdue ? 'red' : 'green' }
    ],
    pm,
    workOrders,
    byType,
    byStatus: [
      { label: 'Open', count: open, tone: 'red' },
      { label: 'In Progress', count: inProgress, tone: 'purple' },
      { label: 'Closed', count: workOrders.filter((w) => w.status === 'Closed').length, tone: 'green' }
    ],
    costs: months,
    costTotal: inr(costTotal),
    parts: [
      { name: 'Bearing 6205-2RS', qty: r(1, 4), date: fmt(addDays(TODAY, -r(10, 60))), cost: inr(r(2, 9) * 100) },
      { name: 'Air Filter', qty: r(1, 3), date: fmt(addDays(TODAY, -r(20, 90))), cost: inr(r(1, 4) * 100) },
      { name: 'Lubricant (5 L)', qty: r(1, 3), date: fmt(addDays(TODAY, -r(5, 40))), cost: inr(r(1, 3) * 100) },
      { name: 'Drive Belt', qty: 1, date: fmt(addDays(TODAY, -r(60, 200))), cost: inr(r(3, 8) * 100) }
    ]
  };
}

/* ===== Inspection tab ===== */

export interface InspScheduleRow {
  type: string;
  checklist: string;
  frequency: string;
  lastDone: string;
  nextDue: string;
  inspector: string;
  status: 'Overdue' | 'Due Soon' | 'Scheduled';
  tone: Tone;
}

export interface InspHistoryRow {
  no: string;
  date: string;
  type: string;
  inspector: string;
  score: number;
  result: 'Pass' | 'Fail';
  findings: number;
}

export interface FindingRow {
  title: string;
  ref: string;
  severity: 'High' | 'Medium' | 'Low';
  tone: Tone;
  due: string;
  status: 'Open' | 'In Progress';
}

export interface Asset360Inspection {
  kpis: { label: string; value: string; sub: string; tone: Tone | 'purple' }[];
  schedule: InspScheduleRow[];
  history: InspHistoryRow[];
  results: { label: string; value: number; count: number; color: string }[];
  avgScore: number;
  findings: FindingRow[];
  checklist: { item: string; ok: boolean }[];
  lastType: string;
  lastDate: string;
}

/** Sample inspection data for the Inspection tab of the Asset 360° View (the same for the same asset). */
export function buildAsset360Inspection(asset: AssetRecord, page: Asset360Page): Asset360Inspection {
  const r = rng(asset.tag + ':insp');
  const disposed = asset.status === 'Disposed';
  const day = 86400000;
  const inspectors = ['Isha Verma', 'Kabir Shah', 'Rohan Desai', 'Meera Iyer', 'Safety Team'];
  const who = () => inspectors[r(0, inspectors.length - 1)];

  const defs: [string, string, string, number][] = [
    ['Safety Inspection', 'Safety Checklist v3', 'Monthly', 30],
    ['Quality Inspection', 'Quality Audit Form', 'Quarterly', 90],
    ['Routine Inspection', 'Weekly Walkdown', 'Weekly', 7],
    ['Electrical Inspection', 'Electrical Safety', 'Half-Yearly', 182],
    ['Calibration', 'Calibration Record', 'Yearly', 365]
  ];
  const schedule: InspScheduleRow[] = defs.map(([type, checklist, frequency, every]) => {
    const next = addDays(TODAY, r(-6, Math.min(every, 60)));
    const left = Math.round((next.getTime() - TODAY.getTime()) / day);
    const status: InspScheduleRow['status'] = disposed ? 'Scheduled' : left < 0 ? 'Overdue' : left <= 7 ? 'Due Soon' : 'Scheduled';
    return {
      type,
      checklist,
      frequency,
      lastDone: fmt(addDays(next, -every)),
      nextDue: disposed ? '-' : fmt(next),
      inspector: who(),
      status,
      tone: status === 'Overdue' ? 'red' : status === 'Due Soon' ? 'amber' : 'green'
    };
  });

  const types = defs.map((d) => d[0]);
  // Newest first: the five recent results from the Overview, then older ones
  const history: InspHistoryRow[] = Array.from({ length: 8 }, (_, i) => {
    const base = page.inspections[i];
    const findings = base ? base.findings : r(0, 2);
    const score = Math.max(55, Math.min(100, 100 - findings * r(6, 14) - r(0, 6)));
    const when = base ? new Date(base.date) : addDays(TODAY, -(400 + i * 45 + r(5, 30)));
    return {
      no: `INS-${when.getFullYear()}-${String(r(100, 999)).padStart(4, '0')}`,
      date: fmt(when),
      type: base ? base.type : types[r(0, types.length - 1)],
      inspector: who(),
      score,
      result: base ? base.result : findings > 1 ? 'Fail' : 'Pass',
      findings,
      _t: when.getTime()
    };
  })
    .sort((a, b) => b._t - a._t)
    .map(({ _t, ...row }) => row);

  const pass = history.filter((h) => h.result === 'Pass').length;
  const fail = history.length - pass;
  const pending = schedule.filter((s) => s.status !== 'Scheduled').length;
  const all = pass + fail + pending;
  const results = [
    { label: 'Pass', count: pass, value: Math.round((pass / all) * 100), color: '#22c55e' },
    { label: 'Fail', count: fail, value: Math.round((fail / all) * 100), color: '#ef4444' },
    { label: 'Pending', count: pending, value: Math.round((pending / all) * 100), color: '#f59e0b' }
  ];
  const avgScore = Math.round(history.reduce((a, h) => a + h.score, 0) / history.length);

  const findingTitles = ['Guard cover loose', 'Warning label faded', 'Oil leak near pump', 'Earthing cable damaged', 'Emergency stop test delayed', 'Calibration sticker missing'];
  const nFindings = disposed ? 0 : r(1, 4);
  const start = r(0, findingTitles.length - 1);
  const findings: FindingRow[] = Array.from({ length: nFindings }, (_, i) => {
    const severity: FindingRow['severity'] = i === 0 ? 'High' : r(0, 1) ? 'Medium' : 'Low';
    return {
      title: findingTitles[(start + i) % findingTitles.length],
      ref: history[Math.min(i, history.length - 1)].no,
      severity,
      tone: severity === 'High' ? 'red' : severity === 'Medium' ? 'amber' : 'blue',
      due: fmt(addDays(TODAY, r(-3, 20))),
      status: r(0, 1) ? 'Open' : 'In Progress'
    };
  });

  const last = history[0];
  const items = ['Visual condition', 'Guards & covers in place', 'Warning labels visible', 'No leaks', 'Electrical connections secure', 'Emergency stop working', 'Area clean & clear', 'Noise / vibration normal'];
  const failAt = new Set(Array.from({ length: last.findings }, () => r(0, items.length - 1)));
  const checklist = items.map((item, i) => ({ item, ok: !failAt.has(i) }));

  const due = schedule
    .filter((s) => s.nextDue !== '-')
    .sort((a, b) => new Date(a.nextDue).getTime() - new Date(b.nextDue).getTime())[0];
  const passRate = Math.round((pass / history.length) * 100);
  const high = findings.filter((f) => f.severity === 'High').length;

  return {
    kpis: [
      { label: 'Last Inspection', value: last.date, sub: `${last.type} · ${last.result}`, tone: last.result === 'Pass' ? 'green' : 'red' },
      {
        label: 'Next Inspection Due',
        value: due ? due.nextDue : '-',
        sub: due ? `${due.type} · ${due.status}` : 'Nothing scheduled',
        tone: !due ? 'grey' : due.tone === 'green' ? 'purple' : due.tone
      },
      { label: 'Pass Rate', value: `${passRate}%`, sub: `${pass} of ${history.length} inspections passed`, tone: passRate >= 80 ? 'green' : passRate >= 60 ? 'amber' : 'red' },
      { label: 'Open Findings', value: String(findings.length), sub: findings.length ? `${high} high severity` : 'All closed', tone: findings.length ? 'amber' : 'green' }
    ],
    schedule,
    history,
    results,
    avgScore,
    findings,
    checklist,
    lastType: last.type,
    lastDate: last.date
  };
}

/* ===== Utilization tab ===== */

export interface DayUse {
  label: string;
  /** Percent of the day per state; adds up to 100 */
  running: number;
  idle: number;
  maintenance: number;
  off: number;
}

export interface DowntimeRow {
  date: string;
  reason: string;
  category: 'Planned' | 'Unplanned';
  duration: string;
  impact: 'High' | 'Medium' | 'Low';
  tone: Tone;
}

export interface Asset360Utilization {
  kpis: { label: string; value: string; sub: string; tone: Tone | 'purple' }[];
  /** Last 30 days, oldest first */
  days: DayUse[];
  target: number;
  avg: number;
  /** 7 rows (days) × 24 columns (hours), 0-100 */
  heat: { day: string; hours: number[] }[];
  oee: { label: string; value: number; color: string }[];
  oeeScore: number;
  shifts: { label: string; time: string; value: number }[];
  downtime: DowntimeRow[];
}

/** Sample usage data for the Utilization tab of the Asset 360° View (the same for the same asset). */
export function buildAsset360Utilization(asset: AssetRecord, page: Asset360Page): Asset360Utilization {
  const r = rng(asset.tag + ':util');
  const disposed = asset.status === 'Disposed';
  const runShare = page.utilization[0].value;

  const days: DayUse[] = Array.from({ length: 30 }, (_, i) => {
    const d = addDays(TODAY, -29 + i);
    const weekend = d.getDay() === 0 || d.getDay() === 6;
    if (disposed) return { label: fmt(d), running: 0, idle: 0, maintenance: 0, off: 100 };
    const maintenance = r(0, 9) === 0 ? r(15, 40) : r(0, 4);
    const running = Math.max(5, Math.min(95 - maintenance, runShare + r(-14, 12) - (weekend ? r(20, 35) : 0)));
    const idle = Math.max(0, Math.min(100 - running - maintenance, r(6, 20)));
    return { label: fmt(d), running, idle, maintenance, off: 100 - running - idle - maintenance };
  });
  const avg = Math.round(days.reduce((a, d) => a + d.running, 0) / days.length);

  const names = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'];
  const heat = names.map((day, di) => ({
    day,
    hours: Array.from({ length: 24 }, (_, h) => {
      if (disposed) return 0;
      const work = h >= 7 && h < 19 ? 1 : h >= 19 && h < 23 ? 0.55 : 0.15;
      const weekend = di >= 5 ? 0.45 : 1;
      return Math.max(0, Math.min(100, Math.round(work * weekend * (runShare + 15) + r(-15, 10))));
    })
  }));

  const availability = disposed ? 0 : Math.min(99, 100 - page.utilization[3].value - r(2, 6));
  const performance = disposed ? 0 : r(78, 96);
  const quality = disposed ? 0 : r(92, 99);
  const oeeScore = Math.round((availability * performance * quality) / 10000);

  const avgOf = (from: number, to: number) => {
    const vals = heat.flatMap((row) => row.hours.slice(from, to));
    return Math.round(vals.reduce((a, v) => a + v, 0) / vals.length);
  };

  const reasons: [string, DowntimeRow['category']][] = [
    ['Preventive maintenance', 'Planned'],
    ['Waiting for material', 'Unplanned'],
    ['Power trip', 'Unplanned'],
    ['Tool / setup change', 'Planned'],
    ['Sensor fault', 'Unplanned'],
    ['Operator not available', 'Unplanned']
  ];
  const downtime: DowntimeRow[] = disposed
    ? []
    : Array.from({ length: 6 }, (_, i) => {
        const [reason, category] = reasons[(i + r(0, 5)) % reasons.length];
        const mins = category === 'Planned' ? r(60, 240) : r(15, 180);
        const impact: DowntimeRow['impact'] = mins >= 150 ? 'High' : mins >= 60 ? 'Medium' : 'Low';
        return {
          date: `${fmt(addDays(TODAY, -(i * r(3, 6) + r(0, 2))))} ${String(r(6, 20)).padStart(2, '0')}:${String(r(0, 59)).padStart(2, '0')}`,
          reason,
          category,
          duration: mins >= 60 ? `${Math.floor(mins / 60)} h ${mins % 60} min` : `${mins} min`,
          impact,
          tone: impact === 'High' ? 'red' : impact === 'Medium' ? 'amber' : 'blue'
        };
      });
  const downMins = Math.round((720 * page.utilization[3].value) / 100);

  return {
    kpis: [
      { label: 'Utilization (30 Days)', value: `${avg}%`, sub: avg >= 75 ? 'Above 75% target' : 'Below 75% target', tone: avg >= 75 ? 'green' : avg >= 50 ? 'amber' : 'red' },
      { label: 'Running Hours', value: `${page.hours[1].value} hrs`, sub: `of ${page.hours[0].value} hrs in 30 days`, tone: 'purple' },
      { label: 'Idle Hours', value: `${page.hours[2].value} hrs`, sub: `${page.utilization[1].value}% of the time`, tone: 'amber' },
      { label: 'OEE', value: `${oeeScore}%`, sub: `Downtime ${downMins} hrs (maintenance)`, tone: oeeScore >= 75 ? 'green' : oeeScore >= 55 ? 'amber' : 'red' }
    ],
    days,
    target: 75,
    avg,
    heat,
    oee: [
      { label: 'Availability', value: availability, color: '#4f2bd8' },
      { label: 'Performance', value: performance, color: '#2563eb' },
      { label: 'Quality', value: quality, color: '#16a34a' }
    ],
    oeeScore,
    shifts: [
      { label: 'Morning Shift', time: '06:00 - 14:00', value: avgOf(6, 14) },
      { label: 'Evening Shift', time: '14:00 - 22:00', value: avgOf(14, 22) },
      { label: 'Night Shift', time: '22:00 - 06:00', value: Math.round((avgOf(22, 24) * 2 + avgOf(0, 6) * 6) / 8) }
    ],
    downtime
  };
}

/* ===== Financial tab ===== */

export interface DepreciationRow {
  year: string;
  opening: string;
  depreciation: string;
  closing: string;
  accumulated: string;
  state: 'past' | 'current' | 'future';
}

export interface ExpenseRow {
  date: string;
  ref: string;
  category: 'Maintenance' | 'Spare Parts' | 'Energy' | 'Insurance' | 'Inspection';
  description: string;
  amount: string;
}

export interface Asset360Financial {
  kpis: { label: string; value: string; sub: string; tone: Tone | 'purple' }[];
  /** Book value at the end of each year of the useful life (first entry = purchase) */
  curve: { year: number; value: number; current: boolean }[];
  curveMax: number;
  schedule: DepreciationRow[];
  tco: { label: string; value: number; amount: string; color: string }[];
  tcoTotal: string;
  details: KeyRow[];
  expenses: ExpenseRow[];
  budget: { label: string; budget: number; actual: number; budgetText: string; actualText: string }[];
}

/** Sample financial data for the Financial tab of the Asset 360° View (the same for the same asset). */
export function buildAsset360Financial(asset: AssetRecord, page: Asset360Page): Asset360Financial {
  const r = rng(asset.tag + ':fin');
  const m = page.money;
  const disposed = asset.status === 'Disposed';
  const salvage = Math.round(m.cost * 0.05);
  const yearly = Math.round((m.cost - salvage) / m.usefulLife);
  const startYear = m.purchase.getFullYear();
  const thisYear = TODAY.getFullYear();

  const curve: Asset360Financial['curve'] = [];
  const schedule: DepreciationRow[] = [];
  let value = m.cost;
  let acc = 0;
  curve.push({ year: startYear, value, current: startYear === thisYear });
  for (let i = 0; i < m.usefulLife; i++) {
    const year = startYear + i;
    const dep = Math.min(yearly, value - salvage);
    const opening = value;
    value -= dep;
    acc += dep;
    curve.push({ year: year + 1, value, current: year + 1 === thisYear });
    schedule.push({
      year: String(year),
      opening: inr(opening),
      depreciation: inr(dep),
      closing: inr(value),
      accumulated: inr(acc),
      state: year < thisYear ? 'past' : year === thisYear ? 'current' : 'future'
    });
  }
  // Show the years around today, not the whole life of long-lived assets
  const at = Math.max(0, schedule.findIndex((s) => s.state === 'current'));
  const from = Math.max(0, Math.min(at - 3, schedule.length - 8));

  const energy = Math.round(m.cost * (r(2, 6) / 100) * Math.max(1, m.ageYears));
  const insurance = Math.round(m.cost * 0.008 * Math.max(1, m.ageYears));
  const maintenance = Math.max(0, m.tco - m.cost);
  const other = Math.round(m.cost * 0.01);
  const tcoSum = m.cost + maintenance + energy + insurance + other;
  const parts = [
    { label: 'Acquisition', amount: m.cost, color: '#4f2bd8' },
    { label: 'Maintenance', amount: maintenance, color: '#f59e0b' },
    { label: 'Energy', amount: energy, color: '#22c55e' },
    { label: 'Insurance', amount: insurance, color: '#3b82f6' },
    { label: 'Other', amount: other, color: '#94a3b8' }
  ];
  const tco = parts.map((p) => ({ label: p.label, amount: inr(p.amount), color: p.color, value: Math.round((p.amount / tcoSum) * 100) }));

  const vendor = `${asset.manufacturer.split(' ')[0]} Industrial Supplies`;
  const cats: [ExpenseRow['category'], string, number, number][] = [
    ['Maintenance', 'Quarterly PM service', 8, 40],
    ['Spare Parts', 'Bearing and filter set', 3, 20],
    ['Energy', 'Monthly electricity share', 5, 30],
    ['Inspection', 'Safety inspection fee', 2, 8],
    ['Maintenance', 'Corrective repair', 10, 60],
    ['Insurance', 'Annual premium', 15, 50]
  ];
  const expenses: ExpenseRow[] = disposed
    ? []
    : cats.map(([category, description, lo, hi], i) => ({
        date: fmt(addDays(TODAY, -(i * r(12, 30) + r(1, 8)))),
        ref: `${category === 'Spare Parts' ? 'PO' : 'INV'}-${thisYear}-${String(r(100, 999)).padStart(4, '0')}`,
        category,
        description,
        amount: inr(r(lo, hi) * 100)
      }));

  const budgetMaint = Math.round(m.maintYtd * (1 + r(-10, 25) / 100));
  const budgetEnergy = Math.round(energy / Math.max(1, m.ageYears));
  const actualEnergy = Math.round(budgetEnergy * (0.6 + r(0, 50) / 100));

  return {
    kpis: [
      { label: 'Acquisition Cost', value: inr(m.cost), sub: `Purchased ${fmt(m.purchase)}`, tone: 'purple' },
      { label: 'Net Book Value', value: inr(m.book), sub: `${Math.round((m.book / m.cost) * 100)}% of cost remaining`, tone: 'green' },
      { label: 'Accumulated Depreciation', value: inr(m.depreciated), sub: `${inr(yearly)} per year`, tone: 'amber' },
      { label: 'Total Cost of Ownership', value: inr(tcoSum), sub: `Over ${m.ageYears.toFixed(1)} years`, tone: 'blue' }
    ],
    curve,
    curveMax: m.cost,
    schedule: schedule.slice(from, from + 8),
    tco,
    tcoTotal: inr(tcoSum),
    details: [
      { label: 'Purchase Order', value: `PO-${startYear}-${String(r(1000, 9999))}` },
      { label: 'Invoice No.', value: `INV-${startYear}-${String(r(1000, 9999))}` },
      { label: 'Vendor', value: vendor },
      { label: 'Purchase Date', value: fmt(m.purchase) },
      { label: 'Cost Center', value: `CC-${asset.department.slice(0, 3).toUpperCase()}-${r(10, 99)}` },
      { label: 'GL Account', value: `1${r(5100, 5999)} - Fixed Assets` },
      { label: 'Depreciation Method', value: 'Straight Line' },
      { label: 'Useful Life', value: `${m.usefulLife} Years` },
      { label: 'Salvage Value', value: inr(salvage) },
      { label: 'Insured Value', value: inr(Math.round(m.cost * 0.9)) },
      { label: 'Currency', value: 'INR' }
    ],
    expenses,
    budget: [
      { label: 'Maintenance (YTD)', budget: budgetMaint, actual: m.maintYtd, budgetText: inr(budgetMaint), actualText: inr(m.maintYtd) },
      { label: 'Energy (YTD)', budget: budgetEnergy, actual: actualEnergy, budgetText: inr(budgetEnergy), actualText: inr(actualEnergy) }
    ]
  };
}

/* ===== Warranty & Contracts tab ===== */

export interface CoverageBar {
  label: string;
  provider: string;
  start: Date;
  end: Date;
  startText: string;
  endText: string;
  color: string;
  /** Position on the timeline, percent */
  left: number;
  width: number;
  active: boolean;
}

export interface ContractRow {
  no: string;
  type: string;
  vendor: string;
  start: string;
  end: string;
  value: string;
  sla: string;
  status: 'Active' | 'Expiring Soon' | 'Expired';
  tone: Tone;
}

export interface ClaimRow {
  no: string;
  title: string;
  date: string;
  amount: string;
  status: 'Approved' | 'In Review' | 'Rejected';
  tone: Tone;
}

export interface Asset360Warranty {
  kpis: { label: string; value: string; sub: string; tone: Tone | 'purple' }[];
  bars: CoverageBar[];
  /** Year ticks on the timeline */
  ticks: { label: string; left: number }[];
  today: number;
  contracts: ContractRow[];
  claims: ClaimRow[];
  covered: string[];
  excluded: string[];
  contact: KeyRow[];
}

/** Sample warranty and contract data for the Warranty & Contracts tab of the Asset 360° View (the same for the same asset). */
export function buildAsset360Warranty(asset: AssetRecord, page: Asset360Page): Asset360Warranty {
  const r = rng(asset.tag + ':warranty');
  const c = page.contract;
  const day = 86400000;
  const purchase = page.money.purchase;
  const daysTo = (d: Date) => Math.round((d.getTime() - TODAY.getTime()) / day);

  const extEnd = addDays(c.warrantyEnd, 365 * r(1, 2));
  const insStart = new Date(TODAY.getFullYear(), r(0, 11), 1);
  const insStartFixed = insStart > TODAY ? addDays(insStart, -365) : insStart;
  const insEnd = addDays(insStartFixed, 365);
  const items = [
    { label: 'Manufacturer Warranty', provider: asset.manufacturer, start: purchase, end: c.warrantyEnd, color: '#4f2bd8' },
    { label: 'Extended Warranty', provider: asset.manufacturer, start: c.warrantyEnd, end: extEnd, color: '#8b5cf6' },
    { label: 'AMC', provider: c.vendor, start: c.amcStart, end: c.amcEnd, color: '#16a34a' },
    { label: 'Insurance', provider: 'Apex Insurance Co.', start: insStartFixed, end: insEnd, color: '#2563eb' }
  ];

  const min = Math.min(...items.map((i) => i.start.getTime()));
  const max = Math.max(...items.map((i) => i.end.getTime()), TODAY.getTime());
  const span = Math.max(day, max - min);
  const pos = (d: Date) => ((d.getTime() - min) / span) * 100;
  const bars: CoverageBar[] = items.map((i) => ({
    ...i,
    startText: fmt(i.start),
    endText: fmt(i.end),
    left: pos(i.start),
    width: Math.max(1, pos(i.end) - pos(i.start)),
    active: i.start <= TODAY && i.end >= TODAY
  }));
  const ticks: Asset360Warranty['ticks'] = [];
  for (let y = new Date(min).getFullYear() + 1; y <= new Date(max).getFullYear(); y++) {
    ticks.push({ label: String(y), left: pos(new Date(y, 0, 1)) });
  }

  const statusOf = (end: Date): { status: ContractRow['status']; tone: Tone } => {
    const left = daysTo(end);
    return left < 0 ? { status: 'Expired', tone: 'red' } : left <= 90 ? { status: 'Expiring Soon', tone: 'amber' } : { status: 'Active', tone: 'green' };
  };
  const sla = page.warranty.find((w) => w.label === 'Response Time (SLA)')?.value ?? '4 Hours';
  const cost = page.money.cost;
  const amcValue = Math.round(cost * (r(4, 8) / 100));
  const contracts: ContractRow[] = [
    { no: `WAR-${purchase.getFullYear()}-${r(100, 999)}`, type: 'Manufacturer Warranty', vendor: asset.manufacturer, start: fmt(purchase), end: fmt(c.warrantyEnd), value: 'Included', sla: '48 Hours', ...statusOf(c.warrantyEnd) },
    { no: `EXT-${c.warrantyEnd.getFullYear()}-${r(100, 999)}`, type: 'Extended Warranty', vendor: asset.manufacturer, start: fmt(c.warrantyEnd), end: fmt(extEnd), value: inr(Math.round(cost * 0.03)), sla: '24 Hours', ...statusOf(extEnd) },
    { no: `AMC-${c.amcStart.getFullYear()}-${r(100, 999)}`, type: 'Annual Maintenance (AMC)', vendor: c.vendor, start: fmt(c.amcStart), end: fmt(c.amcEnd), value: `${inr(amcValue)} / yr`, sla, ...statusOf(c.amcEnd) },
    { no: `INS-${insStartFixed.getFullYear()}-${r(100, 999)}`, type: 'Insurance Policy', vendor: 'Apex Insurance Co.', start: fmt(insStartFixed), end: fmt(insEnd), value: `${inr(Math.round(cost * 0.008))} / yr`, sla: '-', ...statusOf(insEnd) }
  ];

  const claimTitles = ['Compressor replaced under warranty', 'Control board fault', 'Motor bearing failure', 'Display panel defect', 'Sensor replacement'];
  const nClaims = r(2, 4);
  const claims: ClaimRow[] = Array.from({ length: nClaims }, (_, i) => {
    const status: ClaimRow['status'] = i === 0 ? 'In Review' : r(0, 4) === 0 ? 'Rejected' : 'Approved';
    return {
      no: `CLM-${TODAY.getFullYear() - (i > 1 ? 1 : 0)}-${String(r(10, 99)).padStart(3, '0')}`,
      title: claimTitles[(i + r(0, 4)) % claimTitles.length],
      date: fmt(addDays(TODAY, -(i * r(60, 150) + r(3, 20)))),
      amount: inr(r(5, 80) * 100),
      status,
      tone: status === 'Approved' ? 'green' : status === 'In Review' ? 'amber' : 'red'
    };
  });

  const wLeft = daysTo(c.warrantyEnd);
  const amcLeft = daysTo(c.amcEnd);
  const openClaims = claims.filter((x) => x.status === 'In Review').length;
  const activeCount = bars.filter((b) => b.active).length;

  return {
    kpis: [
      {
        label: 'Warranty Status',
        value: wLeft > 0 ? 'Active' : 'Expired',
        sub: wLeft > 0 ? `${wLeft} days left · ends ${fmt(c.warrantyEnd)}` : `Ended ${fmt(c.warrantyEnd)}`,
        tone: wLeft > 90 ? 'green' : wLeft > 0 ? 'amber' : 'red'
      },
      {
        label: 'AMC Status',
        value: amcLeft > 0 ? 'Active' : 'Expired',
        sub: `${c.vendor} · ${amcLeft > 0 ? `${amcLeft} days left` : 'renew now'}`,
        tone: amcLeft > 90 ? 'green' : amcLeft > 0 ? 'amber' : 'red'
      },
      { label: 'Active Coverage', value: `${activeCount} of ${bars.length}`, sub: 'Warranty, AMC and insurance', tone: 'purple' },
      { label: 'Warranty Claims', value: String(claims.length), sub: openClaims ? `${openClaims} in review` : 'None open', tone: openClaims ? 'amber' : 'blue' }
    ],
    bars,
    ticks,
    today: pos(TODAY),
    contracts,
    claims,
    covered: ['Parts replacement', 'Labour & call-out', 'Preventive maintenance visits', 'Software / firmware updates', 'Emergency breakdown support'],
    excluded: ['Consumables (filters, oils, belts)', 'Damage from misuse or accident', 'Unauthorised repairs', 'Normal wear of cosmetic parts'],
    contact: [
      { label: 'Vendor', value: c.vendor },
      { label: 'Account Manager', value: ['Rohan Desaiaddad', 'Priya Patil', 'Daniel Smith'][r(0, 2)] },
      { label: 'Phone', value: `+91 20 ${r(2000, 8999)} ${r(1000, 9999)}` },
      { label: 'Email', value: `service@${c.vendor.split(' ')[0].toLowerCase()}.example` },
      { label: 'Response Time (SLA)', value: sla },
      { label: 'Support Hours', value: '24 × 7' }
    ]
  };
}

/* ===== Documents tab ===== */

export type DocCategory = 'Manuals' | 'Drawings' | 'Certificates' | 'Warranty' | 'Reports' | 'Photos';

export interface DocFile {
  id: string;
  name: string;
  ext: 'PDF' | 'DWG' | 'XLSX' | 'DOCX' | 'JPG';
  category: DocCategory;
  version: string;
  uploadedBy: string;
  uploaded: string;
  size: string;
  /** Certificates and warranty papers expire */
  expiry: string | null;
  expiryTone: Tone | null;
  tags: string[];
  history: { version: string; date: string; by: string; note: string }[];
}

export interface Asset360Documents {
  kpis: { label: string; value: string; sub: string; tone: Tone | 'purple' }[];
  categories: { key: DocCategory; count: number; color: string }[];
  files: DocFile[];
  expiring: DocFile[];
  activity: { text: string; by: string; when: string }[];
}

/** Sample document data for the Documents tab of the Asset 360° View (the same for the same asset). */
export function buildAsset360Documents(asset: AssetRecord, page: Asset360Page): Asset360Documents {
  const r = rng(asset.tag + ':docs');
  const people = [asset.custodian, 'Isha Verma', 'Kabir Shah', 'Document Control'];
  const who = () => people[r(0, people.length - 1)];
  const day = 86400000;
  const make = asset.manufacturer;

  const defs: [string, DocFile['ext'], DocCategory, number, number | null, string[]][] = [
    [page.documents[0]?.name ?? `User Manual - ${make} ${asset.model}.pdf`, 'PDF', 'Manuals', 3200, null, ['Manual', 'OEM']],
    ['Maintenance Checklist.pdf', 'PDF', 'Manuals', 420, null, ['Checklist', 'PM']],
    ['Spare Parts Catalogue.xlsx', 'XLSX', 'Manuals', 260, null, ['Spares']],
    ['Electrical Diagram.pdf', 'PDF', 'Drawings', 1800, null, ['Electrical']],
    [`General Arrangement - ${asset.model}.dwg`, 'DWG', 'Drawings', 5400, null, ['Layout', 'CAD']],
    ['Calibration Certificate.pdf', 'PDF', 'Certificates', 310, r(-10, 60), ['Calibration']],
    ['Safety Compliance Certificate.pdf', 'PDF', 'Certificates', 280, r(20, 200), ['Safety', 'Compliance']],
    ['Warranty Certificate.pdf', 'PDF', 'Warranty', 300, Math.round((page.contract.warrantyEnd.getTime() - TODAY.getTime()) / day), ['Warranty']],
    [`AMC Agreement - ${page.contract.vendor}.pdf`, 'PDF', 'Warranty', 950, Math.round((page.contract.amcEnd.getTime() - TODAY.getTime()) / day), ['AMC', 'Contract']],
    ['Commissioning Report.pdf', 'PDF', 'Reports', 1400, null, ['Commissioning']],
    ['Last Inspection Report.docx', 'DOCX', 'Reports', 640, null, ['Inspection']],
    ['Installation Photo.jpg', 'JPG', 'Photos', 2100, null, ['Site']],
    ['Nameplate Photo.jpg', 'JPG', 'Photos', 1600, null, ['Nameplate']]
  ];

  const files: DocFile[] = defs.map(([name, ext, category, kb, expiresIn, tags], i) => {
    const uploaded = addDays(TODAY, -r(5, 700));
    const versions = r(1, 3);
    const history = Array.from({ length: versions }, (_, v) => ({
      version: `v${versions - v}.0`,
      date: fmt(addDays(uploaded, -v * r(60, 200))),
      by: who(),
      note: v === versions - 1 ? 'First upload' : ['Updated to latest revision', 'Corrected details', 'Re-scanned copy'][r(0, 2)]
    }));
    const size = Math.round(kb * (0.8 + r(0, 40) / 100));
    return {
      id: `DOC-${String(asset.id).padStart(3, '0')}-${String(i + 1).padStart(2, '0')}`,
      name,
      ext,
      category,
      version: history[0].version,
      uploadedBy: history[0].by,
      uploaded: fmt(uploaded),
      size: size >= 1000 ? `${(size / 1000).toFixed(1)} MB` : `${size} KB`,
      expiry: expiresIn === null ? null : fmt(addDays(TODAY, expiresIn)),
      expiryTone: expiresIn === null ? null : expiresIn < 0 ? 'red' : expiresIn <= 60 ? 'amber' : 'green',
      tags,
      history
    };
  });

  const colors: Record<DocCategory, string> = {
    Manuals: '#4f2bd8',
    Drawings: '#2563eb',
    Certificates: '#16a34a',
    Warranty: '#f59e0b',
    Reports: '#8b5cf6',
    Photos: '#ec4899'
  };
  const categories = (Object.keys(colors) as DocCategory[]).map((key) => ({ key, color: colors[key], count: files.filter((f) => f.category === key).length }));

  const expiring = files.filter((f) => f.expiryTone === 'red' || f.expiryTone === 'amber');
  const totalKb = files.reduce((a, f) => a + (f.size.endsWith('MB') ? parseFloat(f.size) * 1000 : parseFloat(f.size)), 0);
  const latest = [...files].sort((a, b) => new Date(b.uploaded).getTime() - new Date(a.uploaded).getTime());

  return {
    kpis: [
      { label: 'Total Documents', value: String(files.length), sub: `${categories.filter((c) => c.count).length} categories`, tone: 'purple' },
      { label: 'Storage Used', value: `${(totalKb / 1000).toFixed(1)} MB`, sub: 'of 500 MB for this asset', tone: 'blue' },
      { label: 'Expiring / Expired', value: String(expiring.length), sub: expiring.length ? 'Certificates and contracts' : 'All valid', tone: expiring.length ? 'amber' : 'green' },
      { label: 'Last Uploaded', value: latest[0].uploaded, sub: latest[0].name, tone: 'green' }
    ],
    categories,
    files,
    expiring,
    activity: latest.slice(0, 5).map((f) => ({ text: `${f.version === 'v1.0' ? 'Uploaded' : `Updated to ${f.version}`} ${f.name}`, by: f.uploadedBy, when: f.uploaded }))
  };
}

/* ===== Compliance tab ===== */

export interface RequirementRow {
  name: string;
  standard: string;
  authority: string;
  lastCheck: string;
  nextDue: string;
  evidence: string;
  status: 'Compliant' | 'Due Soon' | 'Non-Compliant';
  tone: Tone;
}

export interface CertificationRow {
  name: string;
  issuer: string;
  no: string;
  issued: string;
  expiry: string;
  daysLeft: number;
  status: 'Valid' | 'Expiring' | 'Expired';
  tone: Tone;
}

export interface NonConformanceRow {
  no: string;
  title: string;
  severity: 'Major' | 'Minor' | 'Observation';
  tone: Tone;
  owner: string;
  due: string;
  status: 'Open' | 'In Progress';
}

export interface AuditRow {
  date: string;
  type: string;
  auditor: string;
  score: number;
  findings: number;
  result: 'Passed' | 'Passed with Findings' | 'Failed';
  tone: Tone;
}

export interface Asset360Compliance {
  kpis: { label: string; value: string; sub: string; tone: Tone | 'purple' }[];
  score: number;
  scoreTone: Tone;
  areas: { label: string; value: number }[];
  requirements: RequirementRow[];
  certifications: CertificationRow[];
  nonConformances: NonConformanceRow[];
  audits: AuditRow[];
  upcoming: { title: string; date: string; days: number; tone: Tone }[];
}

/** Sample compliance data for the Compliance tab of the Asset 360° View (the same for the same asset). */
export function buildAsset360Compliance(asset: AssetRecord, page: Asset360Page): Asset360Compliance {
  const r = rng(asset.tag + ':compliance');
  const disposed = asset.status === 'Disposed';
  const day = 86400000;
  const daysTo = (d: Date) => Math.round((d.getTime() - TODAY.getTime()) / day);
  const people = [asset.custodian, 'HSE Team', 'Isha Verma', 'Kabir Shah', 'Quality Team'];
  const who = () => people[r(0, people.length - 1)];

  const reqDefs: [string, string, string, number][] = [
    ['Occupational health & safety', 'ISO 45001', 'Internal HSE', 180],
    ['Fire & life safety', 'Fire Safety Authority Code', 'Fire Safety Authority', 365],
    ['Electrical safety', 'IEC 60364', 'Electricity Authority', 365],
    ['Environmental emissions', 'ISO 14001', 'Environment Agency', 180],
    ['Maintenance as per OEM', `${asset.manufacturer} OEM Manual`, 'Manufacturer', 90],
    ['Asset register & tagging', 'ISO 55001', 'Internal Audit', 365]
  ];
  const requirements: RequirementRow[] = reqDefs.map(([name, standard, authority, every], i) => {
    const next = addDays(TODAY, i === 0 ? r(-8, 20) : r(-5, every));
    const left = daysTo(next);
    const status: RequirementRow['status'] = left < 0 ? 'Non-Compliant' : left <= 30 ? 'Due Soon' : 'Compliant';
    return {
      name,
      standard,
      authority,
      lastCheck: fmt(addDays(next, -every)),
      nextDue: fmt(next),
      evidence: ['Inspection report', 'Certificate', 'Test record', 'Audit report', 'Work order log', 'Register extract'][i],
      status,
      tone: status === 'Compliant' ? 'green' : status === 'Due Soon' ? 'amber' : 'red'
    };
  });

  const certDefs: [string, string, number][] = [
    ['Safety Compliance Certificate', 'Fire Safety Authority', 365],
    ['Electrical Test Certificate', 'Electricity Authority', 365],
    ['Calibration Certificate', 'Accredited Lab', 182],
    ['Environmental Permit', 'Environment Agency', 730],
    ['Pressure / Load Test Certificate', 'Third-Party Inspector', 365]
  ];
  const certifications: CertificationRow[] = certDefs.map(([name, issuer, valid]) => {
    const expiry = addDays(TODAY, r(-20, valid));
    const daysLeft = daysTo(expiry);
    const status: CertificationRow['status'] = daysLeft < 0 ? 'Expired' : daysLeft <= 60 ? 'Expiring' : 'Valid';
    return {
      name,
      issuer,
      no: `CRT-${expiry.getFullYear()}-${r(1000, 9999)}`,
      issued: fmt(addDays(expiry, -valid)),
      expiry: fmt(expiry),
      daysLeft,
      status,
      tone: status === 'Valid' ? 'green' : status === 'Expiring' ? 'amber' : 'red'
    };
  });

  const ncTitles = ['Fire extinguisher tag out of date', 'Missing lock-out / tag-out label', 'Earthing test record not on file', 'Spill kit not available near asset', 'Operator training record expired', 'Guard interlock not tested'];
  const nNc = disposed ? 0 : r(1, 4);
  const startNc = r(0, ncTitles.length - 1);
  const nonConformances: NonConformanceRow[] = Array.from({ length: nNc }, (_, i) => {
    const severity: NonConformanceRow['severity'] = i === 0 ? 'Major' : r(0, 1) ? 'Minor' : 'Observation';
    return {
      no: `NC-${TODAY.getFullYear()}-${String(r(10, 99)).padStart(3, '0')}`,
      title: ncTitles[(startNc + i) % ncTitles.length],
      severity,
      tone: severity === 'Major' ? 'red' : severity === 'Minor' ? 'amber' : 'blue',
      owner: who(),
      due: fmt(addDays(TODAY, r(-5, 30))),
      status: r(0, 1) ? 'Open' : 'In Progress'
    };
  });

  const auditTypes = ['Internal HSE Audit', 'ISO 45001 Surveillance', 'Fire Safety Authority Inspection', 'Asset Register Audit', 'Environmental Audit', 'Internal Quality Audit'];
  const audits: AuditRow[] = auditTypes.map((type, i) => {
    const findings = r(0, i === 0 ? 3 : 2);
    const score = Math.max(60, 100 - findings * r(5, 9) - r(0, 5));
    const result: AuditRow['result'] = score < 70 ? 'Failed' : findings ? 'Passed with Findings' : 'Passed';
    return {
      date: fmt(addDays(TODAY, -(i * r(50, 80) + r(5, 25)))),
      type,
      auditor: ['Internal Audit', 'Bureau Veritas', 'Fire Safety Authority', 'SGS', 'Intertek'][r(0, 4)],
      score,
      findings,
      result,
      tone: result === 'Passed' ? 'green' : result === 'Failed' ? 'red' : 'amber'
    };
  });

  const areas = [
    { label: 'Safety', value: r(72, 98) },
    { label: 'Environmental', value: r(70, 99) },
    { label: 'Electrical', value: r(68, 98) },
    { label: 'Quality', value: r(75, 99) },
    { label: 'Documentation', value: r(65, 97) }
  ];
  const compliant = requirements.filter((x) => x.status !== 'Non-Compliant').length;
  const score = disposed
    ? 0
    : Math.round((areas.reduce((a, x) => a + x.value, 0) / areas.length) * 0.6 + (compliant / requirements.length) * 100 * 0.4 - nNc * 2);
  const scoreTone: Tone = score >= 85 ? 'green' : score >= 70 ? 'amber' : 'red';

  const upcoming = [
    ...certifications.filter((c) => c.daysLeft >= 0).map((c) => ({ title: `${c.name} renewal`, days: c.daysLeft, dateObj: addDays(TODAY, c.daysLeft) })),
    ...requirements.filter((x) => x.status !== 'Non-Compliant').map((x) => ({ title: `${x.standard} check`, days: daysTo(new Date(x.nextDue)), dateObj: new Date(x.nextDue) })),
    { title: 'Next external audit', days: r(20, 120), dateObj: new Date(0) }
  ]
    .map((u) => ({ ...u, dateObj: u.dateObj.getTime() ? u.dateObj : addDays(TODAY, u.days) }))
    .sort((a, b) => a.days - b.days)
    .slice(0, 5)
    .map((u) => ({ title: u.title, date: fmt(u.dateObj), days: u.days, tone: (u.days <= 14 ? 'red' : u.days <= 45 ? 'amber' : 'green') as Tone }));

  const valid = certifications.filter((c) => c.status !== 'Expired').length;
  const major = nonConformances.filter((n) => n.severity === 'Major').length;
  const nextAudit = upcoming.find((u) => u.title === 'Next external audit') ?? upcoming[upcoming.length - 1];

  return {
    kpis: [
      { label: 'Compliance Score', value: `${score}%`, sub: score >= 85 ? 'Good standing' : score >= 70 ? 'Needs attention' : 'At risk', tone: scoreTone },
      { label: 'Certifications', value: `${valid} / ${certifications.length}`, sub: `${certifications.filter((c) => c.status === 'Expiring').length} expiring in 60 days`, tone: valid === certifications.length ? 'green' : 'amber' },
      { label: 'Open Non-Conformances', value: String(nNc), sub: nNc ? `${major} major` : 'None open', tone: major ? 'red' : nNc ? 'amber' : 'green' },
      { label: 'Next Audit', value: nextAudit ? nextAudit.date : '-', sub: nextAudit ? `In ${nextAudit.days} days` : 'Not scheduled', tone: 'purple' }
    ],
    score,
    scoreTone,
    areas,
    requirements,
    certifications,
    nonConformances,
    audits,
    upcoming
  };
}

/* ===== Movement tab ===== */

export interface TransferRow {
  no: string;
  date: string;
  from: string;
  to: string;
  type: 'Internal' | 'Inter-Site' | 'Loan' | 'Repair Out';
  requestedBy: string;
  approvedBy: string;
  status: 'Completed' | 'In Transit' | 'Pending Approval';
  tone: Tone;
}

export interface CustodyStep {
  name: string;
  department: string;
  from: string;
  to: string;
  current: boolean;
}

export interface CheckoutRow {
  out: string;
  back: string;
  person: string;
  purpose: string;
  conditionOut: string;
  conditionIn: string;
  status: 'Returned' | 'Checked Out' | 'Overdue';
  tone: Tone;
}

export interface MoveRequest {
  no: string;
  title: string;
  by: string;
  date: string;
  status: 'Awaiting Approval' | 'Approved' | 'Scheduled';
  tone: Tone;
}

export interface Asset360Movement {
  kpis: { label: string; value: string; sub: string; tone: Tone | 'purple' }[];
  transfers: TransferRow[];
  custody: CustodyStep[];
  checkouts: CheckoutRow[];
  requests: MoveRequest[];
  /** Moves per month, last 12 months (oldest first) */
  monthly: { month: string; value: number }[];
  monthlyMax: number;
}

/** Sample transfer and custody data for the Movement tab of the Asset 360° View (the same for the same asset). */
export function buildAsset360Movement(asset: AssetRecord, page: Asset360Page): Asset360Movement {
  const r = rng(asset.tag + ':movement');
  const disposed = asset.status === 'Disposed';
  const people = ['Isha Verma', 'Kabir Shah', 'Rohan Desai', 'Meera Iyer', 'Rohan Desaiaddad', 'Priya Patil'];
  const who = () => people[r(0, people.length - 1)];
  const managers = ['Facility Manager', 'Asset Manager', 'Operations Head'];
  const sites = ['Riverside Plant', 'Central Warehouse', 'Tech Park Office'].filter((x) => x !== asset.site);
  const depts = ['Operations', 'Facilities', 'IT', 'Maintenance', 'Logistics'].filter((x) => x !== asset.department);
  const here = `${asset.site} · ${asset.department}`;

  // Newest first: the last transfer brought the asset to where it is now
  const types: TransferRow['type'][] = ['Internal', 'Inter-Site', 'Repair Out', 'Internal', 'Loan', 'Inter-Site'];
  const transfers: TransferRow[] = [];
  let to = here;
  let at = addDays(TODAY, -r(10, 60));
  for (let i = 0; i < 6; i++) {
    const type = types[i];
    const from = type === 'Repair Out' ? `${asset.manufacturer.split(' ')[0]} Service Centre` : `${sites[r(0, sites.length - 1)]} · ${depts[r(0, depts.length - 1)]}`;
    transfers.push({
      no: `TRF-${at.getFullYear()}-${String(r(100, 999)).padStart(4, '0')}`,
      date: fmt(at),
      from,
      to,
      type,
      requestedBy: who(),
      approvedBy: managers[r(0, managers.length - 1)],
      status: 'Completed',
      tone: 'green'
    });
    to = from;
    at = addDays(at, -r(40, 160));
  }
  if (!disposed && r(0, 2) === 0) {
    transfers.unshift({
      no: `TRF-${TODAY.getFullYear()}-${String(r(100, 999)).padStart(4, '0')}`,
      date: fmt(addDays(TODAY, -r(0, 3))),
      from: here,
      to: `${sites[0]} · ${depts[0]}`,
      type: 'Inter-Site',
      requestedBy: who(),
      approvedBy: '-',
      status: 'Pending Approval',
      tone: 'amber'
    });
  }

  const custodians = [asset.custodian, ...people.filter((p) => p !== asset.custodian).slice(r(0, 2), r(0, 2) + 3)];
  let until = TODAY;
  const custody: CustodyStep[] = custodians.slice(0, 4).map((name, i) => {
    const from = addDays(until, -r(120, 420));
    const step = {
      name,
      department: i === 0 ? asset.department : depts[(i + r(0, 3)) % depts.length],
      from: fmt(from),
      to: i === 0 ? 'Present' : fmt(until),
      current: i === 0
    };
    until = from;
    return step;
  });

  const purposes = ['Site maintenance job', 'Shutdown support', 'Event setup', 'Calibration at lab', 'Temporary replacement'];
  const conditions = ['Good', 'Good', 'Fair'];
  const checkouts: CheckoutRow[] = Array.from({ length: 5 }, (_, i) => {
    const out = addDays(TODAY, -(i * r(20, 50) + r(1, 6)));
    const days = r(1, 7);
    const openNow = i === 0 && !disposed && r(0, 1) === 1;
    const overdue = openNow && days < Math.round((TODAY.getTime() - out.getTime()) / 86400000);
    const status: CheckoutRow['status'] = openNow ? (overdue ? 'Overdue' : 'Checked Out') : 'Returned';
    return {
      out: fmt(out),
      back: openNow ? `Due ${fmt(addDays(out, days))}` : fmt(addDays(out, days)),
      person: who(),
      purpose: purposes[(i + r(0, 4)) % purposes.length],
      conditionOut: 'Good',
      conditionIn: openNow ? '-' : conditions[r(0, 2)],
      status,
      tone: status === 'Returned' ? 'green' : status === 'Overdue' ? 'red' : 'blue'
    };
  });

  const requests: MoveRequest[] = disposed
    ? []
    : [
        { no: `REQ-${TODAY.getFullYear()}-${r(100, 999)}`, title: `Transfer to ${sites[0]}`, by: who(), date: fmt(addDays(TODAY, -r(0, 4))), status: 'Awaiting Approval', tone: 'amber' },
        { no: `REQ-${TODAY.getFullYear()}-${r(100, 999)}`, title: 'Check-out for shutdown work', by: who(), date: fmt(addDays(TODAY, r(3, 15))), status: 'Scheduled', tone: 'blue' },
        { no: `REQ-${TODAY.getFullYear()}-${r(100, 999)}`, title: `Custody change to ${people[r(0, people.length - 1)]}`, by: asset.custodian, date: fmt(addDays(TODAY, -r(2, 8))), status: 'Approved', tone: 'green' }
      ].slice(0, r(1, 3)) as MoveRequest[];

  const monthly = Array.from({ length: 12 }, (_, i) => {
    const d = new Date(TODAY.getFullYear(), TODAY.getMonth() - 11 + i, 1);
    return { month: d.toLocaleString('en-US', { month: 'short' }), value: disposed ? 0 : r(0, 5) };
  });
  const total = monthly.reduce((a, m) => a + m.value, 0);
  const out = checkouts.find((c) => c.status !== 'Returned');
  const pending = requests.filter((q) => q.status === 'Awaiting Approval').length + transfers.filter((t) => t.status === 'Pending Approval').length;

  return {
    kpis: [
      { label: 'Current Custodian', value: asset.custodian, sub: `${asset.department} · since ${custody[0].from}`, tone: 'purple' },
      { label: 'Moves (12 Months)', value: String(total), sub: `${transfers.filter((t) => t.status === 'Completed').length} formal transfers on record`, tone: 'blue' },
      {
        label: 'Check-out Status',
        value: out ? out.status : disposed ? 'Disposed' : 'Available',
        sub: out ? `${out.person} · ${out.back}` : page.locationZone,
        tone: out ? (out.status === 'Overdue' ? 'red' : 'amber') : 'green'
      },
      { label: 'Pending Requests', value: String(pending), sub: pending ? 'Waiting for approval' : 'Nothing pending', tone: pending ? 'amber' : 'green' }
    ],
    transfers,
    custody,
    checkouts,
    requests,
    monthly,
    monthlyMax: Math.max(1, ...monthly.map((m) => m.value))
  };
}

/* ===== Audit tab ===== */

export type AuditAction = 'Created' | 'Updated' | 'Status Change' | 'Transferred' | 'Document Added' | 'Verified';

export interface AuditTrailRow {
  when: string;
  user: string;
  action: AuditAction;
  field: string;
  oldValue: string;
  newValue: string;
  source: 'Web' | 'Mobile App' | 'RFID Reader' | 'API';
}

export interface VerificationRow {
  cycle: string;
  date: string;
  method: 'RFID Scan' | 'Barcode Scan' | 'Manual Count';
  by: string;
  result: 'Found' | 'Location Mismatch' | 'Not Found';
  tone: Tone;
}

export interface DiscrepancyRow {
  no: string;
  issue: string;
  cycle: string;
  expected: string;
  actual: string;
  status: 'Open' | 'Resolved';
  tone: Tone;
}

export interface Asset360Audit {
  kpis: { label: string; value: string; sub: string; tone: Tone | 'purple' }[];
  trail: AuditTrailRow[];
  verifications: VerificationRow[];
  discrepancies: DiscrepancyRow[];
  byUser: { user: string; count: number }[];
  byUserMax: number;
}

/** Sample audit trail and verification data for the Audit tab of the Asset 360° View (the same for the same asset). */
export function buildAsset360Audit(asset: AssetRecord, page: Asset360Page): Asset360Audit {
  const r = rng(asset.tag + ':audit');
  const users = ['Isha Verma', 'Kabir Shah', 'Rohan Desai', 'Meera Iyer', 'System'];
  const who = () => users[r(0, users.length - 2)];
  const stamp = (d: Date) => `${fmt(d)} ${String(r(7, 19)).padStart(2, '0')}:${String(r(0, 59)).padStart(2, '0')}`;
  const purchase = page.money.purchase;

  // Newest first
  const events: [AuditAction, string, string, string, AuditTrailRow['source']][] = [
    ['Verified', 'Physical Verification', 'Pending', 'Found', 'RFID Reader'],
    ['Updated', 'Location', page.locationPath.length > 1 ? 'Store Room' : 'Loading Bay', asset.area, 'Mobile App'],
    ['Status Change', 'Status', 'Under Maintenance', asset.status, 'Web'],
    ['Document Added', 'Documents', '-', 'Calibration Certificate.pdf', 'Web'],
    ['Updated', 'Custodian', 'Facility Team', asset.custodian, 'Web'],
    ['Updated', 'Next Maintenance', fmt(addDays(TODAY, -r(60, 120))), asset.nextMaintenance ? fmt(new Date(asset.nextMaintenance)) : fmt(addDays(TODAY, r(10, 40))), 'API'],
    ['Transferred', 'Department', 'Facilities', asset.department, 'Web'],
    ['Updated', 'Criticality', 'Medium', asset.criticality, 'Web'],
    ['Status Change', 'Status', 'In Store', 'Active', 'Web'],
    ['Created', 'Asset Record', '-', `${asset.tag} · ${asset.name}`, 'Web']
  ];
  let at = addDays(TODAY, -r(0, 3));
  const trail: AuditTrailRow[] = events.map(([action, field, oldValue, newValue, source], i) => {
    const when = i === events.length - 1 ? purchase : at;
    const row: AuditTrailRow = {
      when: stamp(when),
      user: source === 'RFID Reader' || source === 'API' ? 'System' : who(),
      action,
      field,
      oldValue,
      newValue,
      source
    };
    at = addDays(at, -r(8, 60));
    if (at < purchase) at = addDays(purchase, r(1, 10));
    return row;
  });

  const methods: VerificationRow['method'][] = page.online ? ['RFID Scan', 'RFID Scan', 'Barcode Scan', 'Manual Count'] : ['Barcode Scan', 'Manual Count', 'Barcode Scan', 'Manual Count'];
  const verifications: VerificationRow[] = Array.from({ length: 6 }, (_, i) => {
    const d = addDays(TODAY, -(i * 91 + r(2, 20)));
    const q = Math.ceil((d.getMonth() + 1) / 3);
    const roll = r(0, 9);
    const result: VerificationRow['result'] = i === 0 ? 'Found' : roll === 0 ? 'Not Found' : roll <= 2 ? 'Location Mismatch' : 'Found';
    return {
      cycle: `Q${q} ${d.getFullYear()} Stock Take`,
      date: fmt(d),
      method: methods[i % methods.length],
      by: methods[i % methods.length] === 'RFID Scan' ? 'System' : who(),
      result,
      tone: result === 'Found' ? 'green' : result === 'Location Mismatch' ? 'amber' : 'red'
    };
  });

  const discrepancies: DiscrepancyRow[] = verifications
    .filter((v) => v.result !== 'Found')
    .map((v, i) => ({
      no: `DSC-${v.date.slice(-4)}-${String(r(10, 99)).padStart(3, '0')}`,
      issue: v.result === 'Not Found' ? 'Asset not found at location' : 'Found at a different location',
      cycle: v.cycle,
      expected: asset.area,
      actual: v.result === 'Not Found' ? '-' : ['Store Room', 'Loading Bay', 'Workshop'][r(0, 2)],
      status: (i === 0 && r(0, 1) === 1 ? 'Open' : 'Resolved') as DiscrepancyRow['status'],
      tone: 'green'
    }))
    .map((d) => ({ ...d, tone: (d.status === 'Open' ? 'red' : 'green') as Tone }));
  // Always show at least one record so the card is not empty for clean assets
  if (!discrepancies.length) {
    discrepancies.push({ no: `DSC-${TODAY.getFullYear() - 1}-${String(r(10, 99)).padStart(3, '0')}`, issue: 'Tag label damaged, re-tagged', cycle: verifications[verifications.length - 1].cycle, expected: asset.tag, actual: asset.tag, status: 'Resolved', tone: 'green' });
  }

  const counts = new Map<string, number>();
  trail.forEach((t) => counts.set(t.user, (counts.get(t.user) ?? 0) + 1));
  users.slice(0, 4).forEach((u) => counts.set(u, (counts.get(u) ?? 0) + r(1, 9)));
  const byUser = [...counts.entries()].map(([user, count]) => ({ user, count })).sort((a, b) => b.count - a.count).slice(0, 5);

  const found = verifications.filter((v) => v.result === 'Found').length;
  const accuracy = Math.round((found / verifications.length) * 100);
  const open = discrepancies.filter((d) => d.status === 'Open').length;
  const recent = trail.filter((t) => (TODAY.getTime() - new Date(t.when.slice(0, 11)).getTime()) / 86400000 <= 90).length;

  return {
    kpis: [
      { label: 'Last Verified', value: verifications[0].date, sub: `${verifications[0].method} · ${verifications[0].result}`, tone: 'green' },
      { label: 'Verification Accuracy', value: `${accuracy}%`, sub: `${found} of ${verifications.length} cycles found as expected`, tone: accuracy >= 85 ? 'green' : accuracy >= 65 ? 'amber' : 'red' },
      { label: 'Record Changes (90 Days)', value: String(recent), sub: `${trail.length} changes in total`, tone: 'purple' },
      { label: 'Open Discrepancies', value: String(open), sub: open ? 'Need to be resolved' : 'All resolved', tone: open ? 'red' : 'green' }
    ],
    trail,
    verifications,
    discrepancies,
    byUser,
    byUserMax: Math.max(1, ...byUser.map((u) => u.count))
  };
}

/* ===== Lifecycle tab ===== */

export interface LifeStageRow {
  stage: string;
  date: string;
  duration: string;
  by: string;
  reference: string;
  note: string;
  state: LifecycleStep['state'];
}

export interface Asset360Lifecycle {
  kpis: { label: string; value: string; sub: string; tone: Tone | 'purple' }[];
  journey: (LifecycleStep & { duration: string })[];
  stages: LifeStageRow[];
  lifeUsed: number;
  lifeTone: Tone;
  ageYears: number;
  usefulLife: number;
  remainingYears: number;
  endOfLife: string;
  /** Condition score per year; forecast years are flagged */
  condition: { year: number; value: number; forecast: boolean }[];
  replacement: KeyRow[];
  recommendation: { action: 'Keep in Service' | 'Plan Replacement' | 'Replace Now'; tone: Tone; reason: string };
}

/** Sample lifecycle data for the Lifecycle tab of the Asset 360° View (the same for the same asset). */
export function buildAsset360Lifecycle(asset: AssetRecord, page: Asset360Page): Asset360Lifecycle {
  const r = rng(asset.tag + ':lifecycle');
  const m = page.money;
  const day = 86400000;
  const disposed = asset.status === 'Disposed';
  const people = ['Procurement Team', 'Stores', 'Isha Verma', 'Kabir Shah', `${asset.manufacturer.split(' ')[0]} Engineer`, 'Asset Manager'];

  const dated = page.lifecycle.map((s) => (s.date === '-' ? null : new Date(s.date)));
  const span = (from: Date | null, to: Date | null): string => {
    if (!from) return '-';
    const days = Math.max(0, Math.round(((to ?? TODAY).getTime() - from.getTime()) / day));
    return days >= 365 ? `${(days / 365).toFixed(1)} years` : days >= 60 ? `${Math.round(days / 30)} months` : `${days} days`;
  };
  const nextDate = (i: number) => {
    for (let j = i + 1; j < dated.length; j++) if (dated[j]) return dated[j];
    return null;
  };

  const notes: Record<string, [string, string, string]> = {
    Procured: [people[0], `PO-${m.purchase.getFullYear()}-${r(1000, 9999)}`, `Purchased from ${asset.manufacturer}`],
    Received: [people[1], `GRN-${m.purchase.getFullYear()}-${r(1000, 9999)}`, 'Goods received and inspected'],
    Installed: [people[4], `INS-${m.purchase.getFullYear()}-${r(100, 999)}`, `Installed at ${asset.area}`],
    Commissioned: [people[4], `COM-${m.purchase.getFullYear()}-${r(100, 999)}`, 'Commissioning tests passed'],
    'In Service': [people[5], '-', 'Handed over to operations'],
    Retired: [people[5], `DEC-${TODAY.getFullYear()}-${r(100, 999)}`, 'Removed from service'],
    Disposed: [people[5], `DSP-${TODAY.getFullYear()}-${r(100, 999)}`, 'Disposed through approved vendor']
  };

  const journey = page.lifecycle.map((s, i) => ({
    ...s,
    duration: s.state === 'todo' ? '' : s.state === 'current' ? `${span(dated[i], null)} so far` : span(dated[i], nextDate(i))
  }));
  const stages: LifeStageRow[] = page.lifecycle
    .map((s, i) => ({
      stage: s.stage,
      date: s.date,
      duration: journey[i].duration || '-',
      by: s.state === 'todo' ? '-' : notes[s.stage]?.[0] ?? '-',
      reference: s.state === 'todo' ? '-' : notes[s.stage]?.[1] ?? '-',
      note: s.state === 'todo' ? 'Not reached yet' : notes[s.stage]?.[2] ?? '',
      state: s.state
    }))
    .filter((s) => s.state !== 'todo' || s.stage === 'Retired' || s.stage === 'Disposed');

  const usefulLife = m.usefulLife;
  const ageYears = Number(m.ageYears.toFixed(1));
  const lifeUsed = Math.min(100, Math.round((m.ageYears / usefulLife) * 100));
  const remainingYears = Math.max(0, Number((usefulLife - m.ageYears).toFixed(1)));
  const eol = new Date(m.purchase.getTime() + usefulLife * 365.25 * day);
  const lifeTone: Tone = lifeUsed >= 85 ? 'red' : lifeUsed >= 60 ? 'amber' : 'green';

  const startYear = m.purchase.getFullYear();
  const nowYear = TODAY.getFullYear();
  const endYear = Math.min(eol.getFullYear(), nowYear + 4);
  const condition: Asset360Lifecycle['condition'] = [];
  let score = r(96, 100);
  for (let y = startYear; y <= endYear; y++) {
    condition.push({ year: y, value: Math.max(20, Math.round(score)), forecast: y > nowYear });
    score -= (100 / usefulLife) * (0.6 + r(0, 50) / 100);
  }
  // Keep the current year in line with the health score on the header
  const nowIdx = condition.findIndex((c) => c.year === nowYear);
  if (nowIdx >= 0) {
    const shift = page.health - condition[nowIdx].value;
    condition.forEach((c, i) => {
      if (i >= nowIdx) c.value = Math.max(15, Math.min(100, c.value + shift));
    });
  }

  const inflation = 1.04;
  const replaceYear = Math.max(nowYear, eol.getFullYear());
  const replaceCost = Math.round(m.cost * Math.pow(inflation, replaceYear - startYear));
  const repairRatio = m.maintYtd / Math.max(1, m.book);
  const recommendation: Asset360Lifecycle['recommendation'] = disposed
    ? { action: 'Replace Now', tone: 'red', reason: 'The asset has been disposed. Raise a replacement request if the function is still needed.' }
    : lifeUsed >= 85 || repairRatio > 0.5
      ? { action: 'Replace Now', tone: 'red', reason: `${lifeUsed}% of useful life used and yearly maintenance is ${Math.round(repairRatio * 100)}% of book value.` }
      : lifeUsed >= 60
        ? { action: 'Plan Replacement', tone: 'amber', reason: `About ${remainingYears} years of life left. Add the replacement to the ${replaceYear} capital budget.` }
        : { action: 'Keep in Service', tone: 'green', reason: `Only ${lifeUsed}% of useful life used and maintenance cost is within limits.` };

  const current = page.lifecycle.find((s) => s.state === 'current');

  return {
    kpis: [
      { label: 'Current Stage', value: current?.stage ?? '-', sub: current && current.date !== '-' ? `Since ${current.date}` : '', tone: disposed ? 'grey' : 'green' },
      { label: 'Asset Age', value: `${ageYears} years`, sub: `Useful life ${usefulLife} years`, tone: 'purple' },
      { label: 'Remaining Life', value: `${remainingYears} years`, sub: `${100 - lifeUsed}% left · ends ${fmt(eol)}`, tone: lifeTone },
      { label: 'Replacement Due', value: String(replaceYear), sub: `Est. ${inr(replaceCost)}`, tone: recommendation.tone }
    ],
    journey,
    stages,
    lifeUsed,
    lifeTone,
    ageYears,
    usefulLife,
    remainingYears,
    endOfLife: fmt(eol),
    condition,
    replacement: [
      { label: 'End of Useful Life', value: fmt(eol) },
      { label: 'Planned Replacement Year', value: String(replaceYear) },
      { label: 'Original Cost', value: inr(m.cost) },
      { label: 'Est. Replacement Cost', value: inr(replaceCost), note: `(+${Math.round((replaceCost / m.cost - 1) * 100)}%)` },
      { label: 'Net Book Value', value: inr(m.book) },
      { label: 'Maintenance vs Book Value', value: `${Math.round(repairRatio * 100)}%`, tone: repairRatio > 0.5 ? 'red' : repairRatio > 0.3 ? 'amber' : 'green' },
      { label: 'Capital Budget', value: replaceYear - nowYear <= 1 ? 'Requested' : 'Not yet requested', tone: replaceYear - nowYear <= 1 ? 'amber' : 'grey' }
    ],
    recommendation
  };
}

/* ===== Activity tab ===== */

export type ActivityType = 'Maintenance' | 'Inspection' | 'Movement' | 'IoT Alert' | 'Document' | 'Record Change';

export interface ActivityItem {
  type: ActivityType;
  title: string;
  detail: string;
  user: string;
  time: string;
  /** Sort key (ms) */
  at: number;
}

export interface ActivityDay {
  label: string;
  items: ActivityItem[];
}

export interface Asset360Activity {
  kpis: { label: string; value: string; sub: string; tone: Tone | 'purple' }[];
  items: ActivityItem[];
  byType: { label: ActivityType; count: number; value: number; color: string }[];
  users: { user: string; count: number }[];
  /** Last 12 weeks, 7 cells each (oldest first), count of activities per day */
  calendar: { date: string; count: number }[][];
  calendarMax: number;
}

export const ACTIVITY_COLORS: Record<ActivityType, string> = {
  Maintenance: '#f59e0b',
  Inspection: '#8b5cf6',
  Movement: '#2563eb',
  'IoT Alert': '#ef4444',
  Document: '#16a34a',
  'Record Change': '#64748b'
};

/** Parses "dd Mon yyyy" or "dd Mon yyyy HH:MM" as written by fmt(). */
function parseStamp(text: string): Date {
  const d = new Date(text);
  return isNaN(d.getTime()) ? TODAY : d;
}

/** Everything that happened to the asset, newest first, built from the other tabs so they agree. */
export function buildAsset360Activity(asset: AssetRecord, page: Asset360Page): Asset360Activity {
  const r = rng(asset.tag + ':activity');
  const items: ActivityItem[] = [];
  const add = (type: ActivityType, title: string, detail: string, user: string, when: string) => {
    const d = parseStamp(when);
    if (!/\d{2}:\d{2}$/.test(when)) d.setHours(r(8, 17), r(0, 59));
    items.push({ type, title, detail, user, at: d.getTime(), time: `${String(d.getHours()).padStart(2, '0')}:${String(d.getMinutes()).padStart(2, '0')}` });
  };

  const maint = buildAsset360Maintenance(asset, page);
  maint.workOrders.forEach((w) => add('Maintenance', `${w.no} ${w.status === 'Closed' ? 'closed' : w.status === 'Open' ? 'opened' : 'in progress'}`, `${w.type} · ${w.description}`, w.assignee, w.start));

  const insp = buildAsset360Inspection(asset, page);
  insp.history.forEach((h) => add('Inspection', `${h.type} ${h.result === 'Pass' ? 'passed' : 'failed'}`, `${h.no} · score ${h.score}% · ${h.findings} finding${h.findings === 1 ? '' : 's'}`, h.inspector, h.date));

  const loc = buildAsset360Location(asset, page);
  loc.moves.forEach((m) => add('Movement', `Moved to ${m.to}`, `From ${m.from} · ${m.method}`, m.by, m.when));

  const iot = buildAsset360Iot(asset, page);
  iot.alerts.forEach((a) => add('IoT Alert', a.title, `${a.metric} · ${a.open ? 'open' : 'resolved'}`, 'System', a.when));

  const docs = buildAsset360Documents(asset, page);
  docs.files.slice(0, 8).forEach((f) => add('Document', `${f.version === 'v1.0' ? 'Uploaded' : `Updated to ${f.version}`}: ${f.name}`, `${f.category} · ${f.size}`, f.uploadedBy, f.uploaded));

  const audit = buildAsset360Audit(asset, page);
  audit.trail.forEach((t) => add('Record Change', t.action === 'Created' ? 'Asset record created' : `${t.field} ${t.action === 'Verified' ? 'verified' : 'changed'}`, t.oldValue === '-' ? t.newValue : `${t.oldValue} → ${t.newValue}`, t.user, t.when));

  // Nothing in the future
  const now = TODAY.getTime() + 86400000;
  const list = items.filter((i) => i.at <= now).sort((a, b) => b.at - a.at);

  const types = Object.keys(ACTIVITY_COLORS) as ActivityType[];
  const byType = types.map((label) => {
    const count = list.filter((i) => i.type === label).length;
    return { label, count, value: Math.round((count / Math.max(1, list.length)) * 100), color: ACTIVITY_COLORS[label] };
  });

  const userCounts = new Map<string, number>();
  list.forEach((i) => userCounts.set(i.user, (userCounts.get(i.user) ?? 0) + 1));
  const users = [...userCounts.entries()].map(([user, count]) => ({ user, count })).sort((a, b) => b.count - a.count).slice(0, 5);

  // Calendar: 12 weeks ending this week (Mon-Sun rows per week column)
  const day = 86400000;
  const todayStart = new Date(TODAY.getFullYear(), TODAY.getMonth(), TODAY.getDate());
  const dow = (todayStart.getDay() + 6) % 7;
  const start = new Date(todayStart.getTime() - (dow + 7 * 11) * day);
  const perDay = new Map<string, number>();
  list.forEach((i) => {
    const k = fmt(new Date(i.at));
    perDay.set(k, (perDay.get(k) ?? 0) + 1);
  });
  const calendar = Array.from({ length: 12 }, (_, w) =>
    Array.from({ length: 7 }, (_, d) => {
      const date = new Date(start.getTime() + (w * 7 + d) * day);
      const key = fmt(date);
      // Background readings and scans that are not in the feed
      const extra = date > todayStart ? 0 : r(0, 9) < 3 ? r(1, 2) : 0;
      return { date: key, count: date > todayStart ? -1 : (perDay.get(key) ?? 0) + extra };
    })
  );
  const calendarMax = Math.max(1, ...calendar.flat().map((c) => c.count));

  const last30 = list.filter((i) => TODAY.getTime() - i.at <= 30 * day).length;
  const todayCount = list.filter((i) => i.at >= todayStart.getTime()).length;
  const openAlerts = iot.alerts.filter((a) => a.open).length;

  return {
    kpis: [
      { label: 'Activities (30 Days)', value: String(last30), sub: `${list.length} in total`, tone: 'purple' },
      { label: 'Today', value: String(todayCount), sub: todayCount ? `Latest at ${list[0].time}` : 'No activity yet today', tone: 'blue' },
      { label: 'People Involved', value: String(userCounts.size), sub: users[0] ? `Most active: ${users[0].user}` : '-', tone: 'green' },
      { label: 'Open Alerts', value: String(openAlerts), sub: openAlerts ? 'From IoT sensors' : 'All clear', tone: openAlerts ? 'amber' : 'green' }
    ],
    items: list,
    byType,
    users,
    calendar,
    calendarMax
  };
}
