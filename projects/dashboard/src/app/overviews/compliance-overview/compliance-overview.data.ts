import {
  Award, Bell, CalendarCheck, CalendarDays, ChartLine, CircleCheck, ClipboardCheck, Clock, FileClock, Layers,
  MapPin, Scale, ShieldCheck, Target, TriangleAlert,
} from 'lucide-angular';
import { Cell, OvPage, Tone } from '../../ov/board/board.model';
import { OvCtx } from '../../ov/board/ov-api';
import { alertItem, assetText, bar, change, day, goodChange, kpiDelta, num, pct, sevTone, share } from '../../ov/board/ov-fmt';

// ===== GET /api/dashboards/compliance-overview (ComplianceOverviewResponse) =====
interface Kpi { value: number | null; unit: string; percent?: number | null; change?: number | null; changeUnit?: string | null; higherIsBetter?: boolean }
interface Share { key: string; name: string; compliance: number | null; changePoints: number | null; items: number; compliant: number }
/** Also the rows of /items (ComplianceItemRow) */
interface ItemRow {
  source: string; id: string; reference: string | null; assetId: string | null; assetTag: string | null; assetName: string | null; location: string | null; site: string | null;
  requirement: string | null; standard: string | null; category: string; state: string; actionStatus: string | null; dueDate: string | null; assessedAt: string | null;
}
/** Rows of /certificates (ComplianceCertificateRow) */
interface CertificateRow { source: string; id: string; number: string | null; name: string | null; holder: string | null; site: string | null; expiresAt: string | null; status: string }
export interface ComplianceOverviewDto {
  target: number;
  cards: { overallCompliance: Kpi; compliantItems: Kpi; minorNonCompliance: Kpi; majorNonCompliance: Kpi; dueForCompliance: Kpi; overdueCompliance: Kpi };
  byCategory: Share[];
  trend: { compliance: number | null; changePoints: number | null; points: { label: string; compliance: number | null }[] };
  bySite: Share[];
  standards: { name: string; status: string; compliance: number; items: number }[];
  schedule: { total: number; items: { key: string; name: string; count: number; percent: number }[] };
  certificates: { total: number; valid: number; expiring: number; expired: number };
  nonCompliance: ItemRow[];
  insights: { key: string; severity: string; count: number | null; message: string }[];
}

const CATEGORY_TONES: Record<string, Tone> = { statutory: 'purple', environmental: 'green', safety: 'red', quality: 'blue', asset: 'amber', other: 'grey' };
const DUE_TONES: Record<string, Tone> = { 'next-7': 'red', '8-30': 'amber', '31-60': 'blue', 'over-60': 'green' };
const ITEM_VIEWS = new Set(['all', 'compliant', 'non-compliance', 'minor', 'major', 'overdue', 'due']);
const TITLES: Record<string, string> = {
  all: 'Compliance Items', compliant: 'Compliant Items', 'non-compliance': 'Non-compliance', minor: 'Minor Non-compliance', major: 'Major Non-compliance',
  overdue: 'Overdue Compliance Items', due: 'Due for Compliance', expiring: 'Certifications Expiring (≤ 30 Days)', expired: 'Expired Certifications',
};
const STATE_PILL: Record<string, Tone> = { Compliant: 'green', Minor: 'amber', Major: 'red', Overdue: 'red', Due: 'blue' };
const ACTION_STATUS: Record<string, Tone> = { Open: 'red', 'In Progress': 'blue', Pending: 'amber' };

const state = (s: string): Cell => ({ text: s, pill: STATE_PILL[s] ?? 'grey' });

export function buildComplianceOverview(d: ComplianceOverviewDto | null, ctx: OvCtx): OvPage {
  const c = d?.cards;
  const trend = d?.trend;
  const pts = trend?.points ?? [];
  const sites = d?.bySite ?? [];
  const cert = d?.certificates;

  const openItems = (view: string) =>
    ctx.list({
      title: TITLES[view] ?? 'Compliance Items', path: 'items', params: { view },
      columns: [{ label: 'Ref. No.' }, { label: 'Source' }, { label: 'Asset / Location' }, { label: 'Requirement' }, { label: 'Standard' },
        { label: 'Severity', align: 'center' }, { label: 'Action', align: 'center' }, { label: 'Due Date' }],
      row: (i: ItemRow) => [i.reference ?? i.id, i.source, assetText(i.assetName, i.assetTag) + (i.location ? ` · ${i.location}` : ''), i.requirement ?? '–', i.standard ?? '–',
        state(i.state), i.actionStatus ? { text: i.actionStatus, status: ACTION_STATUS[i.actionStatus] ?? 'grey' } : '–', day(i.dueDate)],
    });
  const openCertificates = (view: string) =>
    ctx.list({
      title: TITLES[view] ?? 'Certifications & Permits', path: 'certificates', params: { view },
      columns: [{ label: 'Number' }, { label: 'Name' }, { label: 'Type' }, { label: 'Holder' }, { label: 'Site' }, { label: 'Expires' }, { label: 'Status', align: 'center' }],
      row: (r: CertificateRow) => [r.number ?? r.id, r.name ?? '–', r.source, r.holder ?? '–', r.site ?? '–', day(r.expiresAt), { text: r.status, pill: sevTone(r.status === 'Expired' ? 'critical' : r.status === 'Expiring' ? 'medium' : 'low') }],
    });
  /** Insight key → the list behind it (improvement has none) */
  const openInsight = (key: string): (() => void) | undefined =>
    ITEM_VIEWS.has(key) ? () => openItems(key)
    : key.startsWith('certificates-') ? () => openCertificates(key.slice('certificates-'.length))
    : undefined;

  return {
    crumb: 'Compliance Overview',
    title: 'Dashboard – Compliance Overview',
    subtitle: 'Regulatory, statutory and internal compliance status across assets, sites and operations.',
    icon: ShieldCheck,
    filters: { organization: true, site: true, period: ctx.periodLabel || 'Last 30 Days' },
    kpis: [
      { label: 'Overall Compliance', value: pct(c?.overallCompliance.value), icon: ClipboardCheck, tone: 'blue', ...kpiDelta(c?.overallCompliance) },
      { label: 'Compliant Items', value: num(c?.compliantItems.value ?? 0), icon: CircleCheck, tone: 'green', suffix: share(c?.compliantItems.percent) },
      { label: 'Minor Non-compliance', value: num(c?.minorNonCompliance.value ?? 0), icon: TriangleAlert, tone: 'amber', suffix: share(c?.minorNonCompliance.percent) },
      { label: 'Major Non-compliance', value: num(c?.majorNonCompliance.value ?? 0), icon: TriangleAlert, tone: 'red', suffix: share(c?.majorNonCompliance.percent) },
      { label: 'Due for Compliance', value: num(c?.dueForCompliance.value ?? 0), icon: CalendarCheck, tone: 'blue' },
      { label: 'Overdue Compliance', value: num(c?.overdueCompliance.value ?? 0), icon: FileClock, tone: 'purple', suffix: share(c?.overdueCompliance.percent), ...kpiDelta(c?.overdueCompliance) },
    ],
    panels: [
      {
        title: 'Compliance by Category', icon: Layers, span: 4,
        widgets: [{
          kind: 'donut', center: pct(c?.overallCompliance.value), centerLabel: 'Overall Compliance',
          slices: (d?.byCategory ?? []).map((s) => ({ name: s.name, value: s.items, tone: CATEGORY_TONES[s.key] ?? 'grey', text: pct(s.compliance), pct: `(${num(s.items)} items)` })),
        }],
      },
      {
        title: 'Compliance Trend', icon: ChartLine, span: 4,
        delta: change(trend?.changePoints, 'pts'), good: goodChange(trend?.changePoints), deltaNote: trend?.changePoints != null ? 'vs. previous period' : undefined,
        widgets: [{
          kind: 'chart', mark: 'line', labels: pts.map((p) => p.label), min: 0, max: 100, format: 'pct', badge: pct(trend?.compliance), legend: false, height: 200,
          series: [{ name: 'Compliance', values: pts.map((p) => p.compliance ?? 0), area: true, tone: 'purple' }],
        }],
      },
      {
        title: 'Compliance by Site', icon: MapPin, span: 4,
        widgets: [{ kind: 'hbars', ramp: true, rows: sites.map((s) => ({ label: s.name, value: pct(s.compliance), pct: bar(s.compliance ?? 0, 100) })) }],
      },
      {
        title: 'Regulatory / Standards Compliance', icon: Scale, span: 4,
        widgets: [{
          kind: 'table',
          columns: [{ label: 'Standard / Regulation' }, { label: 'Status' }, { label: 'Compliance', align: 'right' }],
          rows: (d?.standards ?? []).map((s) => [s.name, { text: s.status, status: (s.status === 'Compliant' ? 'green' : 'amber') as Tone }, pct(s.compliance)]),
        }],
      },
      {
        title: 'Compliance Schedule', icon: CalendarDays, span: 4,
        widgets: [{
          kind: 'donut', center: num(d?.schedule.total ?? 0), centerLabel: 'Due Items',
          slices: (d?.schedule.items ?? []).map((b) => ({ name: b.name, value: b.count, tone: DUE_TONES[b.key] ?? 'grey', pct: share(b.percent) })),
        }],
      },
      {
        title: 'Certifications & Permits', icon: Award, span: 4,
        widgets: [{ kind: 'tiles', cols: 4, items: [
          { icon: FileClock, label: 'Total Certifications', value: num(cert?.total ?? 0), tone: 'purple' },
          { icon: CircleCheck, label: 'Valid', value: num(cert?.valid ?? 0), tone: 'green' },
          { icon: Clock, label: 'Expiring (≤ 30 Days)', value: num(cert?.expiring ?? 0), tone: 'amber' },
          { icon: TriangleAlert, label: 'Expired', value: num(cert?.expired ?? 0), tone: 'red' },
        ] }],
      },
      {
        title: 'Non-compliance & Actions', icon: Target, span: 6,
        widgets: [{
          kind: 'table',
          columns: [{ label: 'Ref. No.' }, { label: 'Asset / Location' }, { label: 'Requirement' }, { label: 'Severity', align: 'center' }, { label: 'Status', align: 'center' }],
          rows: (d?.nonCompliance ?? []).map((i) => [i.reference ?? i.id, assetText(i.assetName, i.assetTag), i.requirement ?? '–', state(i.state),
            i.actionStatus ? { text: i.actionStatus, status: ACTION_STATUS[i.actionStatus] ?? 'grey' } : '–']),
        }],
      },
      {
        title: 'Key Insights & Alerts', icon: Bell, span: 6, viewAll: true, onViewAll: () => openItems('all'),
        widgets: [{ kind: 'alerts', items: (d?.insights ?? []).map((i) => alertItem(i, openInsight(i.key))) }],
      },
    ],
  };
}
