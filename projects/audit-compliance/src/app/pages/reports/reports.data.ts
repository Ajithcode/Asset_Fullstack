import { rdIso, sampleDay } from 'shared-ui';
/** Sample data of the Audit & Compliance Reports page: 124 reports in 9 categories (first eight rows as in the design). */

export type GroupKey = 'audit' | 'compliance' | 'certification' | 'permit' | 'inspection' | 'capa' | 'nc' | 'expiry' | 'analytics';
export type ReportStatus = 'Generated' | 'Scheduled' | 'In Progress' | 'Failed';
export type ReportType = 'Summary' | 'Detail' | 'Alert' | 'Trend';
export type ReportsTab = 'library' | 'scheduled' | 'mine' | 'templates';

export interface Report {
  id: string;
  name: string;
  group: GroupKey;
  type: ReportType;
  /** ISO date */
  lastGenerated: string;
  status: ReportStatus;
  /** Frequency when the report is scheduled */
  schedule: string | null;
  /** ISO date of the next scheduled run */
  nextDue: string | null;
  owner: string;
  period: string;
  preview: { compliant: number; inProgress: number; nonCompliant: number; na: number };
  /** Live only: the compliance rate per month (yyyy-MM) and the schedule's addresses */
  trend?: { month: string; percent: number | null }[];
  recipients?: string;
}

export interface ReportGroup {
  key: GroupKey;
  label: string;
  /** Category pill text */
  tag: string;
  tone: string;
  count: number;
}

export const GROUPS: ReportGroup[] = [
  { key: 'audit', label: 'Audit Reports', tag: 'Audit', tone: 'green', count: 16 },
  { key: 'compliance', label: 'Compliance Reports', tag: 'Compliance', tone: 'green', count: 18 },
  { key: 'certification', label: 'Certification Reports', tag: 'Certification', tone: 'blue', count: 10 },
  { key: 'permit', label: 'Permit Reports', tag: 'Permit', tone: 'amber', count: 8 },
  { key: 'inspection', label: 'Inspection Reports', tag: 'Inspection', tone: 'blue', count: 20 },
  { key: 'capa', label: 'CAPA Reports', tag: 'CAPA', tone: 'purple', count: 14 },
  { key: 'nc', label: 'Non-Conformance Reports', tag: 'Non-Conformance', tone: 'red', count: 8 },
  { key: 'expiry', label: 'Expiry & Renewal Reports', tag: 'Expiry & Renewal', tone: 'amber', count: 12 },
  { key: 'analytics', label: 'Analytics & Trend Reports', tag: 'Analytics', tone: 'teal', count: 18 }
];

export const STATUSES: ReportStatus[] = ['Generated', 'Scheduled', 'In Progress', 'Failed'];
export const TYPES: ReportType[] = ['Summary', 'Detail', 'Alert', 'Trend'];
export const FREQUENCIES = ['Daily', 'Weekly', 'Monthly', 'Quarterly'];
export const ME = 'Demo Admin';
const OWNERS = [ME, 'Rohan Desai', 'Ananya R.', 'Sanjay P.', 'Syed Ali'];
export const TREND_LABELS = Array.from({ length: 6 }, (_, i) => new Date(new Date().getFullYear(), new Date().getMonth() - 5 + i, 1).toLocaleDateString('en-GB', { month: 'short' }));
const fmtDay = (iso: string) => new Date(`${iso}T00:00:00`).toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
const THIS_PERIOD = `${fmtDay(sampleDay(-24))} – ${fmtDay(sampleDay(0))}`;

type Seed = Pick<Report, 'name' | 'group' | 'type' | 'lastGenerated' | 'status'>;
const SEED: Seed[] = [
  { name: 'Compliance Summary Report', group: 'compliance', type: 'Summary', lastGenerated: rdIso('2026-11-25'), status: 'Generated' },
  { name: 'Inspection Compliance Report', group: 'inspection', type: 'Detail', lastGenerated: rdIso('2026-11-24'), status: 'Generated' },
  { name: 'CAPA Status Report', group: 'capa', type: 'Summary', lastGenerated: rdIso('2026-11-24'), status: 'Generated' },
  { name: 'Non-Conformance Report', group: 'nc', type: 'Detail', lastGenerated: rdIso('2026-11-22'), status: 'Generated' },
  { name: 'Certification Status Report', group: 'certification', type: 'Summary', lastGenerated: rdIso('2026-11-20'), status: 'Generated' },
  { name: 'Permit Expiry Report', group: 'permit', type: 'Alert', lastGenerated: rdIso('2026-11-20'), status: 'Scheduled' },
  { name: 'Audit Activity Log', group: 'audit', type: 'Detail', lastGenerated: rdIso('2026-11-18'), status: 'Generated' },
  { name: 'Regulatory Compliance Report', group: 'compliance', type: 'Summary', lastGenerated: rdIso('2026-11-15'), status: 'Generated' }
];

const BASES: Record<GroupKey, string[]> = {
  audit: ['Asset Audit Summary', 'Audit Findings Report', 'Audit Variance Report', 'Physical Verification Report', 'Audit Closure Report'],
  compliance: ['Compliance Scorecard', 'Regulation Coverage Report', 'Compliance Gap Analysis', 'Obligation Register'],
  certification: ['Certificate Register', 'Certification Renewal Report', 'Expired Certificates'],
  permit: ['Active Permits Report', 'Permit Approval Log', 'Hot Work Permit Summary'],
  inspection: ['Inspection Schedule Report', 'Overdue Inspections', 'Inspection Findings Report', 'Inspector Workload Report'],
  capa: ['CAPA Ageing Report', 'CAPA Effectiveness Report', 'Corrective Action Register', 'Preventive Action Register'],
  nc: ['NC Root Cause Summary', 'Open Non-Conformances', 'NC by Department'],
  expiry: ['Upcoming Renewals (90 Days)', 'Expiry Calendar', 'Renewal Cost Forecast'],
  analytics: ['Compliance Trend Report', 'Audit Performance Trend', 'Risk Heatmap Report', 'KPI Dashboard Export']
};
const VARIANTS = ['Tech Park Office', 'Central Warehouse', 'Riverside Plant', 'Tech Park Office – Floor 2', 'Q3 2026', 'Q4 2026', 'Facilities', 'IT Assets', 'Fleet', 'Central Warehouse – Bay 1'];

const pad = (n: number) => String(n).padStart(2, '0');

function preview(i: number) {
  return i === 0
    ? { compliant: 352, inProgress: 38, nonCompliant: 28, na: 8 }
    : { compliant: 180 + ((i * 37) % 200), inProgress: 12 + ((i * 7) % 30), nonCompliant: 6 + ((i * 11) % 26), na: 2 + (i % 9) };
}

export function buildReports(): Report[] {
  const rows: Report[] = SEED.map((s, i) => ({
    ...s,
    id: `RPT-${String(1001 + i)}`,
    schedule: s.status === 'Scheduled' ? 'Weekly' : null,
    nextDue: s.status === 'Scheduled' ? rdIso('2026-11-30') : null,
    owner: i % 3 === 0 ? ME : OWNERS[i % OWNERS.length],
    period: THIS_PERIOD,
    preview: preview(i)
  }));

  // Remaining reports per category, interleaved so the list mixes categories
  const left = new Map(GROUPS.map((g) => [g.key, g.count - SEED.filter((s) => s.group === g.key).length]));
  const used = new Map<GroupKey, number>();
  let g = 0;
  while ([...left.values()].some((n) => n > 0)) {
    for (const grp of GROUPS) {
      if ((left.get(grp.key) ?? 0) <= 0) continue;
      left.set(grp.key, left.get(grp.key)! - 1);
      const k = used.get(grp.key) ?? 0;
      used.set(grp.key, k + 1);
      const bases = BASES[grp.key];
      const base = bases[k % bases.length];
      const variant = VARIANTS[Math.floor(k / bases.length) % VARIANTS.length];
      const scheduled = g < 105 && g % 3 === 0; // 35 + the seeded one = 36 scheduled
      const month = g < 50 ? 11 : g < 85 ? 10 : 9; // 50 + 8 seeded = 58 generated this month
            const status: ReportStatus = g % 29 === 7 ? 'Failed' : g % 17 === 5 ? 'In Progress' : scheduled && g % 2 === 0 ? 'Scheduled' : 'Generated';
      rows.push({
        id: `RPT-${1009 + g}`,
        name: `${base} – ${variant}`,
        group: grp.key,
        type: grp.key === 'analytics' ? 'Trend' : grp.key === 'expiry' ? 'Alert' : TYPES[g % 2],
        lastGenerated: month === 11 ? sampleDay(-(g % 24)) : month === 10 ? sampleDay(-(31 + ((g * 7) % 28))) : sampleDay(-(61 + ((g * 7) % 28))),
        status,
        schedule: scheduled ? FREQUENCIES[g % FREQUENCIES.length] : null,
        nextDue: scheduled ? sampleDay(1 + (g % 27)) : null,
        owner: OWNERS[g % OWNERS.length],
        period: month === 11 ? THIS_PERIOD : month === 10 ? `${fmtDay(sampleDay(-58))} – ${fmtDay(sampleDay(-31))}` : `${fmtDay(sampleDay(-88))} – ${fmtDay(sampleDay(-61))}`,
        preview: preview(g + 8)
      });
      g++;
    }
  }
  return rows;
}

/** Overdue report actions (design figure) */
export const OVERDUE_ITEMS = 12;

export const TEMPLATES: { name: string; group: GroupKey; type: ReportType; description: string }[] = [
  { name: 'Compliance Summary', group: 'compliance', type: 'Summary', description: 'Compliance status by regulation, site and asset class.' },
  { name: 'Audit Findings', group: 'audit', type: 'Detail', description: 'All findings of an audit campaign with severity and owner.' },
  { name: 'Inspection Compliance', group: 'inspection', type: 'Detail', description: 'Inspections completed, overdue and non-compliant.' },
  { name: 'CAPA Status', group: 'capa', type: 'Summary', description: 'Open and closed corrective / preventive actions and ageing.' },
  { name: 'Certificate Expiry', group: 'expiry', type: 'Alert', description: 'Certificates and permits expiring in the next 90 days.' },
  { name: 'Compliance Trend', group: 'analytics', type: 'Trend', description: 'Monthly compliance rate with targets.' }
];
