import {
  Award, Bell, Boxes, CalendarDays, ChartLine, CircleAlert, CircleCheck, CirclePause, ClipboardCheck, ClipboardList,
  Hourglass, Settings, ShieldAlert, TriangleAlert, Wrench,
} from 'lucide-angular';
import { Cell, OvPage, Tone } from '../../ov/board/board.model';
import { OvCtx } from '../../ov/board/ov-api';
import { alertItem, assetText, bar, change, day, goodChange, kpiDelta, num, pct, sevTone, share } from '../../ov/board/ov-fmt';

// ===== GET /api/dashboards/inspection-overview (InspectionOverviewResponse) =====
interface Kpi { value: number | null; unit: string; percent?: number | null; change?: number | null; changeUnit?: string | null; higherIsBetter?: boolean }
interface Slice { key: string; name: string; count: number; percent: number }
interface Breakdown { total: number; items: Slice[] }
/** Also the rows of /inspections (InspectionRow) */
interface InspectionRow {
  id: string; inspectionId: string | null; title: string | null; assetId: string | null; assetTag: string | null; assetName: string | null; location: string | null;
  site: string | null; type: string; dueDate: string | null; priority: string | null; status: string; result: string | null; assignedTo: string | null; completedAt: string | null;
}
export interface InspectionOverviewDto {
  cards: { totalInspections: Kpi; completed: Kpi; inProgress: Kpi; scheduled: Kpi; overdue: Kpi; complianceRate: Kpi };
  inspectionsByType: Breakdown;
  complianceTrend: { compliance: number | null; changePoints: number | null; points: { label: string; compliance: number | null }[] };
  results: Breakdown;
  findingsBySeverity: Breakdown;
  correctiveActions: Breakdown;
  inspectionsByAssetCategory: Breakdown;
  schedule: { adherence: number | null; changePoints: number | null; onSchedule: number; onSchedulePercent: number; missed: number; missedPercent: number };
  upcoming: InspectionRow[];
  alerts: { key: string; severity: string; count: number; message: string }[];
}

const KIND_TONES: Tone[] = ['green', 'blue', 'amber', 'violet', 'sky', 'orange'];
const RESULT_TONES: Record<string, Tone> = { passed: 'green', 'passed-with-remarks': 'amber', failed: 'red' };
const SEVERITY_TONES: Record<string, Tone> = { minor: 'green', major: 'amber', critical: 'red', trivial: 'grey' };
const ACTION_TONES: Record<string, Tone> = { closed: 'green', 'in-progress': 'blue', pending: 'amber', overdue: 'red' };
const STATUS_TONES: Record<string, Tone> = { Completed: 'green', 'In Progress': 'blue', Scheduled: 'grey', Overdue: 'red' };
const TITLES: Record<string, string> = {
  all: 'Inspections', upcoming: 'Upcoming Inspections (Next 7 Days)', overdue: 'Overdue Inspections', 'failed-pending': 'Failed Inspections Pending Corrective Action',
  'in-progress': 'Inspections in Progress',
};

const prio = (p: string | null): Cell => (p ? { text: p, pill: sevTone(p) as Tone } : '–');

export function buildInspectionOverview(d: InspectionOverviewDto | null, ctx: OvCtx): OvPage {
  const c = d?.cards;
  const trend = d?.complianceTrend;
  const pts = trend?.points ?? [];
  const sev = d?.findingsBySeverity.items ?? [];
  const sevMax = Math.max(4, ...sev.map((s) => s.count));
  const cats = d?.inspectionsByAssetCategory.items ?? [];
  const catMax = Math.max(0, ...cats.map((x) => x.count));
  const sch = d?.schedule;

  const open = (view: string) =>
    ctx.list({
      title: TITLES[view] ?? 'Inspections', path: 'inspections', params: { view },
      columns: [{ label: 'Inspection ID' }, { label: 'Asset / Location' }, { label: 'Type' }, { label: 'Due Date' }, { label: 'Priority', align: 'center' },
        { label: 'Status', align: 'center' }, { label: 'Result' }, { label: 'Assigned To' }],
      row: (i: InspectionRow) => [i.inspectionId ?? i.id, assetText(i.assetName, i.assetTag) + (i.location ? ` · ${i.location}` : ''), i.type, day(i.dueDate), prio(i.priority),
        { text: i.status, status: STATUS_TONES[i.status] ?? 'grey' }, i.result ?? '–', i.assignedTo ?? '–'],
    });

  return {
    crumb: 'Inspection Overview',
    title: 'Dashboard – Inspection Overview',
    subtitle: 'Complete view of inspections, compliance, findings and corrective actions.',
    icon: ClipboardCheck,
    filters: { organization: true, site: true, period: ctx.periodLabel || 'Last 30 Days' },
    kpis: [
      { label: 'Total Inspections', value: num(c?.totalInspections.value ?? 0), icon: ClipboardList, tone: 'purple', ...kpiDelta(c?.totalInspections) },
      { label: 'Completed', value: num(c?.completed.value ?? 0), icon: CircleCheck, tone: 'green', suffix: share(c?.completed.percent ?? 0) },
      { label: 'In Progress', value: num(c?.inProgress.value ?? 0), icon: Hourglass, tone: 'purple', suffix: share(c?.inProgress.percent ?? 0), suffixTone: 'blue' },
      { label: 'Scheduled', value: num(c?.scheduled.value ?? 0), icon: CirclePause, tone: 'amber', suffix: share(c?.scheduled.percent ?? 0) },
      { label: 'Overdue', value: num(c?.overdue.value ?? 0), icon: TriangleAlert, tone: 'red', suffix: share(c?.overdue.percent ?? 0) },
      { label: 'Compliance Rate', value: pct(c?.complianceRate.value), icon: Award, tone: 'purple', ...kpiDelta(c?.complianceRate) },
    ],
    panels: [
      {
        title: 'Inspections by Type', icon: Settings, span: 4,
        widgets: [{
          kind: 'donut', center: num(d?.inspectionsByType.total ?? 0), centerLabel: 'Inspections',
          slices: (d?.inspectionsByType.items ?? []).map((k, i) => ({ name: k.name, value: k.count, tone: KIND_TONES[i % KIND_TONES.length], pct: share(k.percent) })),
        }],
      },
      {
        title: 'Inspection Compliance Trend', icon: ChartLine, span: 4,
        delta: change(trend?.changePoints, 'pts'), good: goodChange(trend?.changePoints), deltaNote: trend?.changePoints != null ? 'vs. previous period' : undefined,
        widgets: [{
          kind: 'chart', mark: 'line', labels: pts.map((p) => p.label), min: 0, max: 100, format: 'pct', badge: pct(trend?.compliance), legend: false, height: 200,
          series: [{ name: 'Compliance', values: pts.map((p) => p.compliance ?? 0), area: true, tone: 'violet' }],
        }],
      },
      {
        title: 'Inspection Results', icon: Award, span: 4,
        widgets: [{
          kind: 'donut', center: num(d?.results.total ?? 0), centerLabel: 'Completed',
          slices: (d?.results.items ?? []).map((s) => ({ name: s.name, value: s.count, tone: RESULT_TONES[s.key] ?? 'grey', pct: share(s.percent) })),
        }],
      },
      {
        title: 'Findings by Severity', icon: ShieldAlert, span: 3,
        widgets: [{
          kind: 'chart', mark: 'bar', labels: sev.map((s) => s.name), min: 0, max: Math.ceil(sevMax * 1.2),
          showValues: true, legend: false, height: 190, barTones: sev.map((s) => SEVERITY_TONES[s.key] ?? 'grey'),
          series: [{ name: 'Findings', values: sev.map((s) => s.count), tone: 'green' }],
        }],
      },
      {
        title: 'Corrective Action Status', icon: Wrench, span: 3,
        widgets: [{
          kind: 'donut', center: num(d?.correctiveActions.total ?? 0), centerLabel: 'Findings',
          slices: (d?.correctiveActions.items ?? []).map((s) => ({ name: s.name, value: s.count, tone: ACTION_TONES[s.key] ?? 'grey', pct: share(s.percent) })),
        }],
      },
      {
        title: 'Inspections by Asset Category', icon: Boxes, span: 3,
        widgets: [{ kind: 'hbars', ramp: true, rows: cats.map((x) => ({ label: x.name, value: `${num(x.count)} ${share(x.percent)}`, pct: bar(x.count, catMax) })) }],
      },
      {
        title: 'Inspection Schedule Status', icon: CalendarDays, span: 3, stack: true,
        widgets: [
          { kind: 'lead', value: pct(sch?.adherence), label: 'Schedule Adherence', icon: CalendarDays, tone: 'purple', ...kpiDelta({ change: sch?.changePoints, changeUnit: 'pts' }) },
          { kind: 'stats', rows: [
            { label: 'On Schedule', value: `${num(sch?.onSchedule ?? 0)} ${share(sch?.onSchedulePercent ?? 0)}`, icon: CircleCheck, tone: 'green' },
            { label: 'Missed', value: `${num(sch?.missed ?? 0)} ${share(sch?.missedPercent ?? 0)}`, icon: CircleAlert, tone: 'red' },
          ] },
        ],
      },
      {
        title: 'Upcoming Inspections (Next 7 Days)', icon: CalendarDays, span: 7, viewAll: true, onViewAll: () => open('upcoming'),
        widgets: [{
          kind: 'table',
          columns: [{ label: 'Inspection ID' }, { label: 'Asset / Location' }, { label: 'Inspection Type' }, { label: 'Due Date' }, { label: 'Priority', align: 'center' }],
          rows: (d?.upcoming ?? []).map((i) => [i.inspectionId ?? i.id, assetText(i.assetName, i.assetTag), i.type, day(i.dueDate), prio(i.priority)]),
        }],
      },
      {
        title: 'Inspection Alerts & Actions', icon: Bell, span: 5, viewAll: true, onViewAll: () => open('all'),
        widgets: [{ kind: 'alerts', items: (d?.alerts ?? []).map((a) => alertItem(a, () => open(a.key))) }],
      },
    ],
  };
}
