import {
  Bell, Box, CalendarCheck, ChartColumn, CircleAlert, CircleCheck, ClipboardList, Gauge, Info, Layers, MapPin, Activity,
  TriangleAlert, Wrench, Target,
} from 'lucide-angular';
import { AlertItem, OvPage, Tone } from '../../ov/board/board.model';
import { OvCtx } from '../../ov/board/ov-api';
import { assetText, bar, day, kpiDelta, num, pct, sevTone, share } from '../../ov/board/ov-fmt';

// ===== GET /api/dashboards/executive (ExecutiveDashboardResponse) =====
interface Kpi { value: number | null; unit: string; percent?: number | null; change?: number | null; changeUnit?: string | null; higherIsBetter?: boolean }
interface Slice { key: string; name: string; count: number; percent: number }
interface SiteRow { id: string | null; name: string; totalAssets: number; inService: number; withIssues: number; openWorkOrders: number; utilization: number | null; latitude: number | null; longitude: number | null }
interface Insight { key: string; tone: string; message: string }
export interface ExecutiveDto {
  cards: { totalAssets: Kpi; assetsInService: Kpi; assetsWithIssues: Kpi; openWorkOrders: Kpi; pmCompliance: Kpi; assetUtilization: Kpi };
  assetStatus: { total: number; items: Slice[] };
  workOrders: { open: number; change: number | null; byType: Slice[] };
  maintenance: { compliance: number | null; change: number | null; completed: number; scheduled: number; overdue: number };
  utilizationTrend: { utilization: number | null; change: number | null; points: { label: string; utilization: number | null }[] };
  assetsByCategory: Slice[];
  sites: SiteRow[];
  alerts: { total: number; items: { priority: string; count: number }[] };
  insights: Insight[];
}
/** GET /api/dashboards/executive/alerts (ExecutiveAlert) */
interface AlertRow { id: string; source: string; priority: string; title: string; detail: string | null; assetId: string | null; assetName: string | null; occurredAt: string }

const STATUS_TONES: Record<string, Tone> = { 'in-service': 'green', 'under-maintenance': 'amber', 'out-of-service': 'red', 'storage-disposed': 'grey', other: 'blue' };
const INSIGHT_ICON = { positive: CircleCheck, negative: TriangleAlert, neutral: Info } as const;
const INSIGHT_TONE: Record<string, Tone> = { positive: 'green', negative: 'red', neutral: 'blue' };
const PRIORITIES: { key: string; icon: AlertItem['icon']; tone: Tone; text: string }[] = [
  { key: 'High', icon: TriangleAlert, tone: 'red', text: 'High Priority (e.g., asset down, critical fault)' },
  { key: 'Medium', icon: CircleAlert, tone: 'amber', text: 'Medium Priority (e.g., service due, threshold)' },
  { key: 'Low', icon: Info, tone: 'blue', text: 'Low Priority (e.g., info, reminders)' },
];

/** Plots the sites that have coordinates inside the map box (no coordinates: no pin). */
function pins(sites: SiteRow[]): { x: number; y: number }[] {
  const located = sites.filter((s) => s.latitude != null && s.longitude != null);
  if (!located.length) return [];
  const lats = located.map((s) => s.latitude!);
  const lngs = located.map((s) => s.longitude!);
  const [minLat, maxLat, minLng, maxLng] = [Math.min(...lats), Math.max(...lats), Math.min(...lngs), Math.max(...lngs)];
  const pos = (v: number, lo: number, hi: number) => (hi - lo < 1e-6 ? 50 : 12 + ((v - lo) / (hi - lo)) * 76);
  return located.map((s) => ({ x: pos(s.longitude!, minLng, maxLng), y: 100 - pos(s.latitude!, minLat, maxLat) }));
}

export function buildExecutive(d: ExecutiveDto | null, ctx: OvCtx): OvPage {
  const c = d?.cards;
  const byType = d?.workOrders.byType ?? [];
  const typeMax = Math.max(0, ...byType.map((t) => t.count));
  const cats = d?.assetsByCategory ?? [];
  const catMax = Math.max(0, ...cats.map((x) => x.count));
  const points = d?.utilizationTrend.points ?? [];
  const m = d?.maintenance;
  const alertCount = (p: string) => d?.alerts.items.find((a) => a.priority === p)?.count ?? 0;
  const openAlerts = (priority?: string) =>
    ctx.list({
      title: priority ? `${priority} Priority Alerts` : 'Alerts & Notifications',
      path: 'alerts',
      params: priority ? { priority } : {},
      columns: [{ label: 'Priority', align: 'center' }, { label: 'Alert' }, { label: 'Source' }, { label: 'Asset' }, { label: 'Raised' }],
      row: (a: AlertRow) => [{ text: a.priority, pill: sevTone(a.priority) }, a.detail ? `${a.title} – ${a.detail}` : a.title, a.source, assetText(a.assetName, a.assetId), day(a.occurredAt)],
    });

  return {
    crumb: 'Executive Dashboard',
    title: 'Executive Dashboard',
    subtitle: 'Enterprise view of assets, operations, maintenance, inventory and utilization across all sites.',
    icon: ChartColumn,
    filters: { period: ctx.periodLabel || 'Last 30 Days', siteIcon: 'user', siteOptions: ['All Organizations'], refresh: true },
    kpis: [
      { label: 'Total Assets', value: num(c?.totalAssets.value ?? 0), icon: Box, tone: 'blue', ...kpiDelta(c?.totalAssets) },
      { label: 'Assets in Service', value: num(c?.assetsInService.value ?? 0), icon: Activity, tone: 'green', suffix: share(c?.assetsInService.percent ?? 0) },
      { label: 'Assets with Issues', value: num(c?.assetsWithIssues.value ?? 0), icon: TriangleAlert, tone: 'red', suffix: share(c?.assetsWithIssues.percent ?? 0) },
      { label: 'Open Work Orders', value: num(c?.openWorkOrders.value ?? 0), icon: Wrench, tone: 'purple', ...kpiDelta(c?.openWorkOrders) },
      { label: 'PM Compliance', value: pct(c?.pmCompliance.value), icon: CalendarCheck, tone: 'blue', ...kpiDelta(c?.pmCompliance) },
      { label: 'Asset Utilization', value: pct(c?.assetUtilization.value), icon: Gauge, tone: 'purple', ...kpiDelta(c?.assetUtilization) },
    ],
    panels: [
      {
        title: 'Asset Status Overview', icon: Box, span: 4,
        widgets: [{
          kind: 'donut', center: num(d?.assetStatus.total ?? 0), centerLabel: 'Total Assets',
          slices: (d?.assetStatus.items ?? []).map((s) => ({ name: s.name, value: s.count, tone: STATUS_TONES[s.key] ?? 'blue', pct: share(s.percent) })),
        }],
      },
      {
        title: 'Work Order Summary', icon: ClipboardList, span: 4, ratio: [2, 3],
        widgets: [
          { kind: 'lead', value: num(d?.workOrders.open ?? 0), label: 'Open Work Orders', ...kpiDelta({ change: d?.workOrders.change, higherIsBetter: false }) },
          { kind: 'hbars', rows: byType.map((t, i) => ({ label: t.name, value: num(t.count), pct: bar(t.count, typeMax), tone: i ? ('violet' as const) : undefined })) },
        ],
      },
      {
        title: 'Maintenance Performance', icon: Target, span: 4, ratio: [1, 1],
        widgets: [
          { kind: 'gauge', value: m?.compliance ?? 0, text: pct(m?.compliance), label: 'PM Compliance' },
          { kind: 'stats', rows: [
            { label: 'PM Completed', value: num(m?.completed ?? 0) },
            { label: 'PM Scheduled', value: num(m?.scheduled ?? 0) },
            { label: 'PM Overdue', value: num(m?.overdue ?? 0), valueTone: 'red' },
          ] },
        ],
      },
      {
        title: 'Asset Utilization Trend', icon: ChartColumn, span: 6,
        widgets: [{
          kind: 'chart', mark: 'line', labels: points.map((p) => p.label), min: 0, max: 100, format: 'pct', badge: pct(d?.utilizationTrend.utilization), legend: false, height: 200,
          series: [{ name: 'Utilization', values: points.map((p) => p.utilization ?? 0), area: true, tone: 'violet' }],
        }],
      },
      {
        title: 'Assets by Category', icon: Layers, span: 6,
        widgets: [{ kind: 'hbars', ramp: true, rows: cats.map((x) => ({ label: x.name, value: `${num(x.count)} ${share(x.percent)}`, pct: bar(x.count, catMax) })) }],
      },
      {
        title: 'Asset Location (Sites)', icon: MapPin, span: 5, ratio: [1, 1.3],
        widgets: [
          { kind: 'map', pins: pins(d?.sites ?? []) },
          { kind: 'table', columns: [{ label: 'Site' }, { label: 'Total Assets', align: 'right' }, { label: 'With Issues', align: 'right' }],
            rows: (d?.sites ?? []).map((s) => [s.name, num(s.totalAssets), { text: num(s.withIssues), tone: 'red' as const }]) },
        ],
      },
      {
        title: 'Alerts & Notifications', icon: Bell, span: 4, viewAll: true, onViewAll: () => openAlerts(),
        widgets: [{ kind: 'alerts', items: PRIORITIES.map((p) => ({ icon: p.icon, tone: p.tone, strong: num(alertCount(p.key)), text: p.text, chevron: true, onClick: () => openAlerts(p.key) })) }],
      },
      {
        title: 'Key Insights', icon: ChartColumn, span: 3,
        widgets: [{ kind: 'alerts', items: (d?.insights ?? []).map((i) => ({
          icon: INSIGHT_ICON[i.tone as keyof typeof INSIGHT_ICON] ?? Info, tone: INSIGHT_TONE[i.tone] ?? 'blue', text: i.message,
        })) }],
      },
    ],
  };
}
