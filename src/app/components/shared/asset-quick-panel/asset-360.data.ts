import { AssetRecord, TODAY, assetCondition, assetLocation, sampleAssetByTag } from 'shared-ui';

/** One line in a section card: a label and its value (value omitted for plain bullet items). */
export interface A360Item {
  label: string;
  value?: string;
  /** Pill colour for the value */
  tone?: 'green' | 'amber' | 'red' | 'blue' | 'grey';
}

export interface A360Section {
  key: string;
  title: string;
  /** Header colour theme of the card (see .a360-card--<theme>) */
  theme: string;
  items: A360Item[];
  /** Page that holds the full detail; /assets/* pages get ?tag=<asset tag> */
  link: string;
  withTag?: boolean;
}

export interface A360View {
  tag: string;
  name: string;
  type: string;
  status: string;
  statusTone: A360Item['tone'];
  location: string;
  health: number;
  healthTone: A360Item['tone'];
  image: string | null;
  sections: A360Section[];
}

/* ---------- small deterministic helpers: the same asset always shows the same sample values ---------- */

export function seedOf(text: string): number {
  let h = 2166136261;
  for (let i = 0; i < text.length; i++) h = Math.imul(h ^ text.charCodeAt(i), 16777619);
  return h >>> 0;
}

export function rng(tag: string): (min: number, max: number) => number {
  let s = seedOf(tag) || 1;
  return (min, max) => {
    s = (Math.imul(s, 1664525) + 1013904223) >>> 0;
    return min + (s % (max - min + 1));
  };
}

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

export function fmt(d: Date): string {
  return `${String(d.getDate()).padStart(2, '0')} ${MONTHS[d.getMonth()]} ${d.getFullYear()}`;
}

export function addDays(d: Date, days: number): Date {
  const r = new Date(d);
  r.setDate(r.getDate() + days);
  return r;
}

function plural(n: number, word: string): string {
  return `${n} ${word}${n === 1 ? '' : 's'}`;
}

export function inr(v: number): string {
  return `INR ${v.toLocaleString('en-US')}`;
}

/** Rough purchase price by asset type, so the financial figures look plausible */
export const BASE_COST: Record<string, number> = {
  Generator: 2400000, Chiller: 3500000, UPS: 1250000, Forklift: 1650000, 'Fire System': 620000, 'Air Conditioner': 145000, Laptop: 95000,
  CCTV: 20000, Transformer: 1800000, 'Solar Panel': 42000, AHU: 780000, 'Pallet Jack': 320000
};

export function healthOf(asset: AssetRecord): number {
  const r = rng(asset.tag + ':health');
  const base = asset.status === 'Active' || asset.status === 'Checked Out' ? 82 : asset.status === 'In Storage' ? 76 : asset.status === 'Disposed' ? 30 : 58;
  return Math.min(98, base + r(0, 12));
}

export function toneOfHealth(h: number): A360Item['tone'] {
  return h >= 80 ? 'green' : h >= 60 ? 'amber' : 'red';
}

export function toneOfStatus(status: string): A360Item['tone'] {
  if (status === 'Active') return 'green';
  if (status === 'Disposed') return 'red';
  if (status === 'Checked Out' || status === 'In Storage') return 'blue';
  return 'amber';
}

/** Everything the Asset 360° View shows for one asset */
export function buildAsset360(asset: AssetRecord): A360View {
  const r = rng(asset.tag);
  const health = healthOf(asset);
  const disposed = asset.status === 'Disposed';

  // dates
  const purchase = asset.purchaseDate ? new Date(asset.purchaseDate) : addDays(TODAY, -r(400, 2600));
  const ageYears = Math.max(0, (TODAY.getTime() - purchase.getTime()) / (365.25 * 86400000));
  const lastPm = addDays(TODAY, -r(8, 80));
  const nextPm = asset.nextMaintenance ? new Date(asset.nextMaintenance) : null;
  const lastMove = addDays(TODAY, -r(5, 160));
  const lastInspection = addDays(TODAY, -r(4, 70));
  const nextInspection = addDays(lastInspection, 90);
  const calibration = addDays(TODAY, r(15, 200));
  const sampleWarranty = sampleAssetByTag(asset.tag)?.warrantyEnd;
  const warrantyEnd = sampleWarranty ? new Date(sampleWarranty) : addDays(purchase, 365 * r(2, 5));
  const warrantyDays = Math.round((warrantyEnd.getTime() - TODAY.getTime()) / 86400000);
  const amcEnd = addDays(TODAY, r(20, 330));

  // money
  const cost = sampleAssetByTag(asset.tag)?.cost ?? Math.round((BASE_COST[asset.type] ?? 50000) * (0.9 + r(0, 20) / 100));
  const usefulLife = asset.type === 'Laptop' || asset.type === 'CCTV' ? 5 : asset.type === 'Solar Panel' ? 25 : 15;
  const depreciated = Math.min(cost, Math.round((cost / usefulLife) * ageYears));
  const bookValue = disposed ? 0 : cost - depreciated;
  const tco = Math.round(cost * (1 + ageYears * (0.06 + r(0, 6) / 100)));

  // counts
  const openWo = disposed ? 0 : asset.status === 'Under Maintenance' || asset.status === 'In Repair' ? r(1, 3) : r(0, 1);
  const findings = asset.status === 'Active' ? r(0, 1) : r(1, 3);
  const alerts = asset.status === 'Active' ? r(0, 2) : r(1, 4);
  const nc = health < 70 ? r(1, 2) : 0;
  const stage = disposed ? 'Disposed' : asset.status === 'In Storage' ? 'In Storage' : ageYears > usefulLife * 0.8 ? 'End of Life Review' : 'Operational';
  const replaceYear = purchase.getFullYear() + usefulLife;
  const hasIot = !['Laptop', 'Solar Panel'].includes(asset.type) || r(0, 1) === 1;

  const sections: A360Section[] = [
    {
      key: 'overview', title: 'Overview', theme: 'blue', link: '/assets/overview', withTag: true,
      items: [
        { label: 'Basic Details', value: `${asset.manufacturer} ${asset.model}` },
        { label: 'Current Status', value: asset.status, tone: toneOfStatus(asset.status) },
        { label: 'Health Score', value: `${health}%`, tone: toneOfHealth(health) },
        { label: 'Quick Links', value: 'Overview · Health · History' }
      ]
    },
    {
      key: 'location', title: 'Location', theme: 'sky', link: '/movement-custody/location-history', withTag: true,
      items: [
        { label: 'Current Location', value: assetLocation(asset) },
        { label: 'Location History', value: `Last move ${fmt(lastMove)}` },
        { label: 'Movement History', value: `${r(1, 9)} moves (12 months)` },
        { label: 'Custody', value: `${asset.custodian} · ${asset.department}` }
      ]
    },
    {
      key: 'iot', title: 'IoT / Telemetry', theme: 'purple', link: '/tracking-iot/device-management',
      items: hasIot
        ? [
            { label: 'Real-time Data', value: disposed ? 'Offline' : 'Online', tone: disposed ? 'grey' : 'green' },
            { label: 'Device Details', value: `BLE-${String(r(1000, 9999))}` },
            { label: 'Sensor Readings', value: `${r(32, 58)} °C · ${r(20, 70)}% RH` },
            { label: 'Alerts', value: `${alerts} open`, tone: alerts ? 'amber' : 'green' },
            { label: 'Utilization', value: disposed ? '0%' : `${r(45, 92)}%` }
          ]
        : [{ label: 'Real-time Data', value: 'No device linked', tone: 'grey' }, { label: 'Device Details', value: '—' }, { label: 'Sensor Readings', value: '—' }, { label: 'Alerts', value: '0' }, { label: 'Utilization', value: '—' }]
    },
    {
      key: 'maintenance', title: 'Maintenance', theme: 'orange', link: '/assets/maintenance-details', withTag: true,
      items: [
        { label: 'Last / Next PM', value: `${fmt(lastPm)} / ${nextPm ? fmt(nextPm) : 'Not scheduled'}` },
        { label: 'Open WO', value: String(openWo), tone: openWo ? 'amber' : 'green' },
        { label: 'Maintenance History', value: plural(r(6, 28), 'work order') },
        { label: 'Downtime', value: `${r(4, 60)} h (12 months)` },
        { label: 'MTBF / MTTR', value: `${r(420, 1900)} h / ${r(2, 9)} h` }
      ]
    },
    {
      key: 'inspection', title: 'Inspection', theme: 'pink', link: '/inspection/overview',
      items: [
        { label: 'Inspection History', value: `Last ${fmt(lastInspection)}` },
        { label: 'Findings', value: `${findings} open`, tone: findings ? 'amber' : 'green' },
        { label: 'Next Inspection', value: fmt(nextInspection) },
        { label: 'Calibration', value: `Due ${fmt(calibration)}` },
        { label: 'Compliance Status', value: findings > 1 ? 'Partial' : 'Compliant', tone: findings > 1 ? 'amber' : 'green' }
      ]
    },
    {
      key: 'financial', title: 'Financial', theme: 'teal', link: '/financial/acquisition-cost',
      items: [
        { label: 'Acquisition Cost', value: inr(cost) },
        { label: 'Depreciation', value: `${inr(depreciated)} (SL, ${usefulLife} yrs)` },
        { label: 'Book Value', value: inr(bookValue) },
        { label: 'Lifetime Cost (TCO)', value: inr(tco) }
      ]
    },
    {
      key: 'warranty', title: 'Warranty', theme: 'green', link: '/contracts-warranty/warranty-management',
      items: [
        { label: 'Warranty Details', value: warrantyDays > 0 ? `Until ${fmt(warrantyEnd)}` : `Expired ${fmt(warrantyEnd)}`, tone: warrantyDays > 0 ? 'green' : 'red' },
        { label: 'AMC Details', value: `${asset.manufacturer} AMC · ${fmt(amcEnd)}` },
        { label: 'Claims', value: plural(r(0, 3), 'claim') },
        { label: 'Expiry & Renewal', value: warrantyDays > 0 ? `${warrantyDays} days left` : 'Renewal due', tone: warrantyDays > 90 ? 'green' : 'amber' }
      ]
    },
    {
      key: 'documents', title: 'Documents', theme: 'lime', link: '/assets/documents', withTag: true,
      items: [
        { label: 'Attachments', value: String(r(3, 14)) },
        { label: 'Manuals', value: String(r(1, 4)) },
        { label: 'Certificates', value: String(r(1, 5)) },
        { label: 'Images / Videos', value: String(r(2, 12)) }
      ]
    },
    {
      key: 'compliance', title: 'Compliance', theme: 'amber', link: '/audit-compliance/compliance-management/certification',
      items: [
        { label: 'Certifications', value: `${r(1, 4)} valid`, tone: 'green' },
        { label: 'Permits', value: `${r(0, 3)} active` },
        { label: 'Non-Conformance', value: `${nc} open`, tone: nc ? 'red' : 'green' },
        { label: 'CAPA', value: `${nc ? r(1, 2) : 0} in progress` }
      ]
    },
    {
      key: 'lifecycle', title: 'Lifecycle', theme: 'slate', link: '/assets/lifecycle', withTag: true,
      items: [
        { label: 'Lifecycle Stages', value: stage, tone: disposed ? 'red' : stage === 'Operational' ? 'green' : 'amber' },
        { label: 'Age', value: `${ageYears.toFixed(1)} years` },
        { label: 'Replacement Plan', value: disposed ? '—' : String(replaceYear) },
        { label: 'Disposal Details', value: disposed ? `Disposed ${fmt(addDays(TODAY, -r(10, 120)))}` : 'Not applicable' }
      ]
    },
    {
      key: 'security', title: 'Security', theme: 'navy', link: '/audit-compliance/audit-trail',
      items: [
        { label: 'Audit Trail', value: `${r(12, 140)} events` },
        { label: 'Last Change', value: `${fmt(addDays(TODAY, -r(0, 20)))} by ${asset.custodian}` },
        { label: 'Condition', value: assetCondition(asset) }
      ]
    },
    {
      key: 'activity', title: 'Activity', theme: 'violet', link: '/assets/history', withTag: true,
      items: [
        { label: 'All Activities', value: `${r(20, 180)} records` },
        { label: 'Changes', value: `${r(2, 15)} this month` },
        { label: 'History', value: `Registered ${fmt(purchase)}` }
      ]
    }
  ];

  return {
    tag: asset.tag,
    name: asset.name,
    type: asset.type,
    status: asset.status,
    statusTone: toneOfStatus(asset.status),
    location: asset.site,
    health,
    healthTone: toneOfHealth(health),
    image: asset.image ? `/${asset.image.replace(/^\/+/, '')}` : null,
    sections
  };
}
