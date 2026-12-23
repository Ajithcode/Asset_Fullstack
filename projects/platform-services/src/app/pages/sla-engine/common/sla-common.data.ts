import { sampleDMY, sampleDM, sampleDay } from 'shared-ui';
/** SLA Engine: shared types, seed data and helpers used by all four SLA pages. */

export type SlaPriority = 'Critical' | 'High' | 'Medium' | 'Normal' | 'Low';
export type PolicyStatus = 'Active' | 'Draft' | 'Expired' | 'Inactive';
export type RecordType = 'Incident' | 'Defect' | 'Service Request' | 'Maintenance';

export const PRIORITIES: SlaPriority[] = ['High', 'Medium', 'Normal', 'Low'];
export const POLICY_STATUSES: PolicyStatus[] = ['Active', 'Draft', 'Expired'];
export const RECORD_TYPES: RecordType[] = ['Incident', 'Defect', 'Service Request', 'Maintenance'];
export const BUSINESS_SERVICES = ['Incident Management', 'Service Request', 'Maintenance', 'Defect Management'];

/** Today's reference point for the SLA screens (designs are dated 27 Nov 2026) */
export const AS_OF = `${sampleDMY(0)}`;
/** All SLA-tracked records in the period (Within SLA + Breached + At Risk) */
export const TOTAL_RECORDS = 1310;

// ===== Durations (stored in minutes) =====
export const MIN = 1;
export const HOUR = 60;
export const DAY = 1440;

/** 15 → "15 min", 240 → "4 hrs", 1440 → "1 day", 90 → "1.5 hrs" */
export function fmtDur(minutes: number): string {
  if (!minutes) return '—';
  if (minutes < HOUR) return `${minutes} min`;
  if (minutes < DAY) {
    const h = +(minutes / HOUR).toFixed(1);
    return `${h} ${h === 1 ? 'hr' : 'hrs'}`;
  }
  const d = +(minutes / DAY).toFixed(1);
  return `${d} ${d === 1 ? 'day' : 'days'}`;
}

/** Time left / over as "12 min", "3 hrs 20 min", "1 day 2 hrs" */
export function fmtLeft(minutes: number): string {
  const m = Math.abs(minutes);
  const d = Math.floor(m / DAY);
  const h = Math.floor((m % DAY) / HOUR);
  const r = m % HOUR;
  if (d) return `${d} ${d === 1 ? 'day' : 'days'}${h ? ` ${h} ${h === 1 ? 'hr' : 'hrs'}` : ''}`;
  if (h) return `${h} ${h === 1 ? 'hr' : 'hrs'}${r ? ` ${r} min` : ''}`;
  return `${r} min`;
}

export type DurUnit = 'min' | 'hrs' | 'days';
export const DUR_UNITS: DurUnit[] = ['min', 'hrs', 'days'];
const UNIT_MIN: Record<DurUnit, number> = { min: MIN, hrs: HOUR, days: DAY };

export function toMinutes(value: number, unit: DurUnit): number {
  return Math.round(value * UNIT_MIN[unit]);
}

/** Splits minutes into the largest whole unit: 240 → {4, 'hrs'} */
export function splitDur(minutes: number): { value: number; unit: DurUnit } {
  if (minutes % DAY === 0) return { value: minutes / DAY, unit: 'days' };
  if (minutes % HOUR === 0) return { value: minutes / HOUR, unit: 'hrs' };
  return { value: minutes, unit: 'min' };
}

/** Pill colour per priority, matching the designs */
export function priorityTone(p: string): string {
  return { Critical: 'red', High: 'red', Medium: 'amber', Normal: 'sky', Low: 'lilac' }[p] ?? 'grey';
}

/** Pill colour per record type */
export function typeTone(t: string): string {
  return { Incident: 'lilac', 'Service Request': 'sky', Maintenance: 'lilac', Defect: 'rose' }[t] ?? 'grey';
}

/** Pill colour per SLA / alert status */
export function slaStatusTone(s: string): string {
  return (
    {
      Active: 'green', Draft: 'grey', Expired: 'red',
      'Within SLA': 'green', 'At Risk': 'amber', Breached: 'red',
      Open: 'lilac', 'In Progress': 'sky', Acknowledged: 'amber', Resolved: 'green'
    }[s] ?? 'grey'
  );
}

// ===== Date range selector =====
export interface DateRange {
  key: string;
  label: string;
}

export const DATE_RANGES: DateRange[] = [
  { key: 'today', label: `Today (${sampleDMY(0)})` },
  { key: '7d', label: `Last 7 Days (${sampleDM(-6)} – ${sampleDMY(0)})` },
  { key: '30d', label: `Last 30 Days (${sampleDM(-30)} – ${sampleDMY(0)})` },
  { key: 'mtd', label: `This Month (${sampleDM(-26)} – ${sampleDMY(0)})` },
  { key: '90d', label: `Last 90 Days (${sampleDM(-90)} – ${sampleDMY(0)})` }
];

export function rangeLabel(key: string): string {
  return DATE_RANGES.find((r) => r.key === key)?.label ?? key;
}

/** Compliance trend (%) per period; ranges without their own series reuse the nearest one */
export const COMPLIANCE_TRENDS: Record<string, { labels: string[]; values: number[] }> = {
  today: { labels: ['00:00', '04:00', '08:00', '12:00', '16:00', '20:00'], values: [96.1, 96.2, 96.0, 96.3, 96.4, 96.4] },
  '7d': { labels: ['21 Nov', '22 Nov', '23 Nov', '24 Nov', '25 Nov', '26 Nov', '27 Nov'], values: [93.5, 94.1, 94.8, 95.6, 95.9, 96.1, 96.4] },
  '30d': {
    labels: ['28 Oct', '31 Oct', '3 Nov', '6 Nov', '9 Nov', '12 Nov', '15 Nov', '18 Nov', '21 Nov', '24 Nov', '27 Nov'],
    values: [93.2, 94.0, 94.5, 95.0, 95.4, 95.8, 96.1, 96.2, 96.2, 96.3, 96.4]
  },
  mtd: {
    labels: ['1 Nov', '5 Nov', '9 Nov', '13 Nov', '17 Nov', '21 Nov', '25 Nov', '27 Nov'],
    values: [94.2, 94.8, 95.4, 95.8, 96.1, 96.2, 96.3, 96.4]
  },
  '90d': { labels: ['Sep', 'Oct', 'Nov'], values: [92.8, 94.6, 96.4] }
};

/** Compliance by priority (design figures) */
export const COMPLIANCE_BY_PRIORITY: { priority: SlaPriority; value: number }[] = [
  { priority: 'High', value: 97.2 },
  { priority: 'Medium', value: 96.1 },
  { priority: 'Normal', value: 95.8 },
  { priority: 'Low', value: 96.6 }
];

// ===== SLA policies =====
export interface SlaPolicy {
  id: string;
  name: string;
  service: string;
  priority: SlaPriority;
  /** Response / resolution targets in minutes */
  response: number;
  resolution: number;
  applicableTo: RecordType[];
  status: PolicyStatus;
  description: string;
  updated: string;
}

type PolicySeed = [string, string, SlaPriority, number, number, RecordType[], PolicyStatus, string];

const POLICY_SEED: PolicySeed[] = [
  ['INC – High Priority', 'Incident Management', 'High', 15, 4 * HOUR, ['Incident'], 'Active', 'SLA for high-priority incidents requiring immediate attention and faster resolution.'],
  ['INC – Medium Priority', 'Incident Management', 'Medium', 30, 8 * HOUR, ['Incident'], 'Active', 'SLA for medium-priority incidents with limited business impact.'],
  ['SR – Standard Request', 'Service Request', 'Normal', HOUR, DAY, ['Service Request'], 'Active', 'Standard service requests raised through the service desk.'],
  ['MAINT – Preventive', 'Maintenance', 'Low', 4 * HOUR, 3 * DAY, ['Maintenance'], 'Active', 'Planned preventive maintenance work orders.'],
  ['DEF – Defect Closure', 'Defect Management', 'High', 30, 6 * HOUR, ['Defect'], 'Active', 'Closure of defects raised during inspections and handover.'],
  ['INC – Low Priority', 'Incident Management', 'Low', 4 * HOUR, 3 * DAY, ['Incident'], 'Active', 'Low-impact incidents with a workaround in place.'],
  ['INC – Normal Priority', 'Incident Management', 'Normal', HOUR, DAY, ['Incident'], 'Active', 'Routine incidents affecting a single user or asset.'],
  ['INC – Critical Asset', 'Incident Management', 'High', 15, 2 * HOUR, ['Incident', 'Defect'], 'Active', 'Incidents on assets flagged as business critical.'],
  ['SR – Urgent Request', 'Service Request', 'High', 15, 4 * HOUR, ['Service Request'], 'Active', 'Urgent service requests approved by the facility manager.'],
  ['SR – Access Request', 'Service Request', 'Medium', 30, 8 * HOUR, ['Service Request'], 'Active', 'Access card, keys and permit requests.'],
  ['SR – IT Equipment', 'Service Request', 'Low', 4 * HOUR, 3 * DAY, ['Service Request'], 'Active', 'Requests for new or replacement IT equipment.'],
  ['MAINT – Corrective', 'Maintenance', 'High', 30, 6 * HOUR, ['Maintenance'], 'Active', 'Corrective maintenance raised from inspections or failures.'],
  ['MAINT – Breakdown', 'Maintenance', 'High', 15, 4 * HOUR, ['Maintenance', 'Incident'], 'Active', 'Breakdown maintenance on critical equipment.'],
  ['MAINT – Calibration', 'Maintenance', 'Normal', HOUR, 2 * DAY, ['Maintenance'], 'Active', 'Scheduled calibration of measuring instruments.'],
  ['MAINT – Statutory Inspection', 'Maintenance', 'Medium', HOUR, DAY, ['Maintenance'], 'Active', 'Statutory and authority inspections (fire, lifts, pressure vessels).'],
  ['DEF – Safety Defect', 'Defect Management', 'High', 15, 4 * HOUR, ['Defect'], 'Active', 'Defects with a health and safety impact.'],
  ['DEF – Cosmetic Defect', 'Defect Management', 'Low', 4 * HOUR, 5 * DAY, ['Defect'], 'Active', 'Cosmetic defects with no functional impact.'],
  ['DEF – Warranty Claim', 'Defect Management', 'Normal', HOUR, 2 * DAY, ['Defect'], 'Active', 'Defects covered by supplier warranty.'],
  ['HVAC – Chiller Fault', 'Maintenance', 'High', 15, 4 * HOUR, ['Maintenance', 'Incident'], 'Active', 'Chiller and AHU faults affecting occupied areas.'],
  ['FM – Soft Services', 'Service Request', 'Normal', HOUR, DAY, ['Service Request'], 'Active', 'Cleaning, pest control and landscaping requests.'],
  ['IT – Network Outage', 'Incident Management', 'High', 15, 2 * HOUR, ['Incident'], 'Draft', 'Network outages affecting building systems (draft for review).'],
  ['VEND – Contractor Response', 'Maintenance', 'Medium', 30, 8 * HOUR, ['Maintenance'], 'Draft', 'Response targets for third-party maintenance contractors.'],
  ['SEC – Access Card Fault', 'Incident Management', 'Medium', 30, 8 * HOUR, ['Incident'], 'Expired', 'Replaced by SR – Access Request.'],
  ['LEGACY – Fleet Service', 'Maintenance', 'Low', 4 * HOUR, 3 * DAY, ['Maintenance'], 'Expired', 'Fleet servicing SLA from the previous contract.']
];

export const SEED_POLICIES: SlaPolicy[] = POLICY_SEED.map(([name, service, priority, response, resolution, applicableTo, status, description], i) => ({
  id: `SLA-${String(i + 1).padStart(3, '0')}`,
  name,
  service,
  priority,
  response,
  resolution,
  applicableTo,
  status,
  description,
  updated: sampleDMY(-(i % 20))
}));

/** Default targets per priority (SLA Target Summary / Rules & Targets) */
export interface PriorityTarget {
  priority: SlaPriority;
  response: number;
  resolution: number;
  /** Raise "At Risk" once this % of the target has elapsed */
  atRisk: number;
  pauseOnHold: boolean;
}

export const SEED_TARGETS: PriorityTarget[] = [
  { priority: 'High', response: 15, resolution: 4 * HOUR, atRisk: 75, pauseOnHold: false },
  { priority: 'Medium', response: 30, resolution: 8 * HOUR, atRisk: 75, pauseOnHold: true },
  { priority: 'Normal', response: HOUR, resolution: DAY, atRisk: 80, pauseOnHold: true },
  { priority: 'Low', response: 4 * HOUR, resolution: 3 * DAY, atRisk: 80, pauseOnHold: true }
];

// ===== Escalation matrix =====
export interface EscalationLevel {
  level: number;
  /** % of the target elapsed that triggers this level */
  trigger: number;
  notify: string;
  channel: string;
  action: string;
}

export const ESCALATION_ROLES = ['Assigned Technician', 'Team Lead', 'Service Manager', 'Head of Operations', 'Client Account Manager'];
export const ESCALATION_CHANNELS = ['Email', 'Email + In-app', 'Email + SMS', 'SMS + Call', 'In-app'];

export const SEED_ESCALATION: EscalationLevel[] = [
  { level: 1, trigger: 75, notify: 'Team Lead', channel: 'Email + In-app', action: 'Warn of potential breach, re-prioritise queue' },
  { level: 2, trigger: 100, notify: 'Service Manager', channel: 'Email + SMS', action: 'Breach raised, reassign or add resources' },
  { level: 3, trigger: 125, notify: 'Head of Operations', channel: 'SMS + Call', action: 'Management review and recovery plan' },
  { level: 4, trigger: 150, notify: 'Client Account Manager', channel: 'Email', action: 'Inform client and log service credit' }
];

// ===== SLA calendar =====
export interface WorkDay {
  day: string;
  working: boolean;
  start: string;
  end: string;
}

export interface Holiday {
  date: string;
  name: string;
}

export const SEED_HOURS: WorkDay[] = [
  { day: 'Monday', working: true, start: '08:00', end: '18:00' },
  { day: 'Tuesday', working: true, start: '08:00', end: '18:00' },
  { day: 'Wednesday', working: true, start: '08:00', end: '18:00' },
  { day: 'Thursday', working: true, start: '08:00', end: '18:00' },
  { day: 'Friday', working: true, start: '08:00', end: '18:00' },
  { day: 'Saturday', working: true, start: '08:00', end: '13:00' },
  { day: 'Sunday', working: false, start: '08:00', end: '13:00' }
];

export const SEED_HOLIDAYS: Holiday[] = [
  { date: sampleDay(36), name: 'Company Foundation Day' },
  { date: sampleDay(37), name: 'Company Foundation Day (Observed)' },
  { date: sampleDay(66), name: "New Year's Day" },
  { date: sampleDay(144), name: 'Eid Al Fitr' }
];

// ===== Monitoring and breach data =====
export const OWNERS = ['Demo Admin', 'Isha Verma', 'Neha Kulkarni', 'Rohan Desai', 'Kabir Shah', 'Isha Verma', 'Meera Iyer', 'Neha Kulkarni'];

/** Small deterministic PRNG so generated rows are the same on every load */
export function seededRandom(seed: number): () => number {
  let a = seed;
  return () => {
    a = (a + 0x6d2b79f5) | 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

export function pick<T>(rand: () => number, list: readonly T[]): T {
  return list[Math.floor(rand() * list.length)]!;
}

/** Business service for each record type */
export const SERVICE_OF: Record<RecordType, string> = {
  Incident: 'Incident Management',
  'Service Request': 'Service Request',
  Maintenance: 'Maintenance',
  Defect: 'Defect Management'
};

export const percentText = (v: number | null | undefined): string => (v === null || v === undefined ? '—' : `${v}%`);
export const hoursText = (v: number | null | undefined): string => (v === null || v === undefined ? '—' : `${v} hrs`);

/** Bottom of a percent axis: 90 while every value fits, else 0 */
export function percentMin(values: number[]): number {
  return values.every((v) => v >= 90) ? 90 : 0;
}

/** "+2.8 pts" / "-24%" against the previous period; nothing without a previous figure */
export function changeText(now: number | null | undefined, before: number | null | undefined, unit: 'pts' | '%'): string | undefined {
  if (now === null || now === undefined || before === null || before === undefined || (unit === '%' && !before)) return undefined;
  const d = unit === 'pts' ? now - before : ((now - before) / before) * 100;
  return `${d >= 0 ? '+' : ''}${+d.toFixed(1)}${unit === 'pts' ? ' pts' : '%'}`;
}

/** Page buttons with gaps: pageList(1, 262) → [1, 2, 3, 4, 5, '…', 262] */
export function pageList(current: number, total: number): (number | '…')[] {
  if (total <= 7) return Array.from({ length: total }, (_, i) => i + 1);
  const start = Math.max(1, Math.min(current - 2, total - 5));
  const pages: (number | '…')[] = Array.from({ length: 5 }, (_, i) => start + i);
  if (start > 1) pages.unshift(1, '…');
  if (start + 4 < total) pages.push('…', total);
  return pages;
}
