import {
  Bell, BellRing, ChartColumnIncreasing, ChartLine, CircleAlert, CircleCheck, Hourglass, Info, Mail, MessageSquareMore, Send,
  ShieldCheck, Smartphone, TriangleAlert,
} from 'lucide-angular';
import { Cell, OvPage, Tone } from '../../ov/board/board.model';
import { OvCtx } from '../../ov/board/ov-api';
import { age, assetText, day, kpiDelta, num, pct, sevTone, share } from '../../ov/board/ov-fmt';

// ===== GET /api/dashboards/alerts-notifications (AlertsNotificationsResponse) =====
interface Kpi { value: number; percent?: number | null; change?: number | null }
interface Slice { key: string; name: string; count: number; percent: number }
interface Breakdown { total: number; items: Slice[] }
/** Also the rows of /alerts (AlertsRow) */
interface AlertRow {
  id: string; source: string; reference: string | null; description: string; module: string; severity: string; status: string; raisedAt: string; ageMinutes: number | null;
  assetId: string | null; assetTag: string | null; assetName: string | null; site: string | null;
}
export interface AlertsNotificationsDto {
  cards: { totalAlerts: Kpi; critical: Kpi; high: Kpi; medium: Kpi; low: Kpi; notificationsSent: Kpi };
  byModule: Breakdown;
  trend: { label: string; critical: number; high: number; medium: number; low: number }[];
  status: Breakdown;
  topActive: AlertRow[];
  bySite: { id: string | null; name: string; critical: number; high: number; medium: number; low: number; total: number }[];
  delivery: { total: number; deliveryRate: number | null; items: Slice[]; skipped: number };
  aging: Breakdown;
  channels: Breakdown;
}

const MODULE_TONES: Record<string, Tone> = { Maintenance: 'green', Inspection: 'blue', 'IoT & Tracking': 'amber', Asset: 'purple', Compliance: 'grey', Inventory: 'orange' };
const STATUS_TONES: Record<string, Tone> = { Open: 'green', 'In Progress': 'blue', Acknowledged: 'amber', Closed: 'grey' };
const DELIVERY_TONES: Record<string, Tone> = { Delivered: 'green', Pending: 'amber', Failed: 'red' };
const AGE_TONES: Tone[] = ['green', 'blue', 'amber', 'orange', 'red'];
const CHANNEL_ICONS: Record<string, typeof Mail> = { Email: Mail, SMS: MessageSquareMore, 'In-App': Bell, 'Mobile App': Smartphone };
const SEVERITIES = [
  { key: 'critical', name: 'Critical', tone: 'red' as Tone },
  { key: 'high', name: 'High', tone: 'amber' as Tone },
  { key: 'medium', name: 'Medium', tone: 'blue' as Tone },
  { key: 'low', name: 'Low', tone: 'green' as Tone },
] as const;

const severityCell = (s: string): Cell => ({ text: s, pill: sevTone(s) });

export function buildAlertsNotifications(d: AlertsNotificationsDto | null, ctx: OvCtx): OvPage {
  const c = d?.cards;
  const total = c?.totalAlerts.value ?? 0;
  const trend = d?.trend ?? [];
  const trendMax = Math.max(5, ...trend.map((t) => Math.max(t.critical, t.high, t.medium, t.low)));
  const aging = d?.aging.items ?? [];
  const period = ctx.periodLabel || 'Last 7 Days';

  const open = (view: string, title: string) =>
    ctx.list({
      title, path: 'alerts', params: { view },
      columns: [{ label: 'Alert ID' }, { label: 'Description' }, { label: 'Module' }, { label: 'Asset' }, { label: 'Site' }, { label: 'Severity', align: 'center' },
        { label: 'Status', align: 'center' }, { label: 'Raised' }, { label: 'Since' }],
      row: (a: AlertRow) => [a.reference ?? a.id, a.description, a.module, assetText(a.assetName, a.assetTag), a.site ?? '–', severityCell(a.severity),
        { text: a.status, status: STATUS_TONES[a.status] ?? 'grey' }, day(a.raisedAt), age(a.ageMinutes)],
    });

  return {
    crumb: 'Alerts & Notifications',
    title: 'Dashboard – Alerts & Notifications',
    subtitle: 'Real-time alerts, exception monitoring and notification delivery across assets, operations and compliance.',
    icon: Bell,
    filters: { organization: true, site: true, period },
    kpis: [
      { label: 'Total Alerts', value: num(total), icon: TriangleAlert, tone: 'red', ...kpiDelta({ change: c?.totalAlerts.change, higherIsBetter: false }) },
      { label: 'Critical', value: num(c?.critical.value ?? 0), icon: CircleAlert, tone: 'red', suffix: share(c?.critical.percent ?? 0) },
      { label: 'High', value: num(c?.high.value ?? 0), icon: TriangleAlert, tone: 'amber', suffix: share(c?.high.percent ?? 0) },
      { label: 'Medium', value: num(c?.medium.value ?? 0), icon: Info, tone: 'blue', suffix: share(c?.medium.percent ?? 0) },
      { label: 'Low', value: num(c?.low.value ?? 0), icon: CircleCheck, tone: 'green', suffix: share(c?.low.percent ?? 0) },
      { label: 'Notifications Sent', value: num(c?.notificationsSent.value ?? 0), icon: Bell, tone: 'purple', ...kpiDelta(c?.notificationsSent) },
    ],
    panels: [
      {
        title: 'Alerts by Module', icon: ShieldCheck, span: 4,
        widgets: [{
          kind: 'donut', center: num(d?.byModule.total ?? 0), centerLabel: 'Total Alerts',
          slices: (d?.byModule.items ?? []).map((s) => ({ name: s.name, value: s.count, tone: MODULE_TONES[s.key] ?? 'grey', pct: share(s.percent) })),
        }],
      },
      {
        title: `Alerts Trend (${period})`, icon: ChartLine, span: 4,
        widgets: [{
          kind: 'chart', mark: 'line', labels: trend.map((t) => t.label), min: 0, max: Math.ceil(trendMax * 1.2), legend: true, height: 210,
          series: SEVERITIES.map((s) => ({ name: s.name, values: trend.map((t) => t[s.key]), tone: s.tone, ...(s.key === 'medium' ? { area: true } : {}) })),
        }],
      },
      {
        title: 'Alert Status', icon: BellRing, span: 4,
        widgets: [{
          kind: 'donut', center: num(d?.status.total ?? 0), centerLabel: 'Alerts',
          slices: (d?.status.items ?? []).map((s) => ({ name: s.name, value: s.count, tone: STATUS_TONES[s.key] ?? 'grey', pct: share(s.percent) })),
        }],
      },
      {
        title: 'Top Active Alerts', icon: TriangleAlert, span: 6, viewAll: true, onViewAll: () => open('active', 'Active Alerts'),
        widgets: [{
          kind: 'table',
          columns: [{ label: 'Alert ID' }, { label: 'Description' }, { label: 'Module' }, { label: 'Severity', align: 'center' }, { label: 'Since' }],
          rows: (d?.topActive ?? []).map((a) => [a.reference ?? a.id, a.description, a.module, severityCell(a.severity), age(a.ageMinutes)]),
        }],
      },
      {
        title: 'Alerts by Severity & Site', icon: ChartColumnIncreasing, span: 6,
        widgets: [{
          kind: 'stack-bars',
          names: SEVERITIES.map((s) => s.name),
          tones: SEVERITIES.map((s) => s.tone),
          rows: (d?.bySite ?? []).map((s) => ({ label: s.name, total: num(s.total), parts: [s.critical, s.high, s.medium, s.low] })),
        }],
      },
      {
        title: 'Notification Delivery Status', icon: Mail, span: 4,
        widgets: [{
          kind: 'donut', center: pct(d?.delivery.deliveryRate), centerLabel: 'Delivery Rate',
          slices: (d?.delivery.items ?? []).map((s) => ({ name: s.name, value: s.count, tone: DELIVERY_TONES[s.key] ?? 'grey', pct: share(s.percent) })),
        }],
      },
      {
        title: 'Alert Aging (Open Alerts)', icon: Hourglass, span: 4,
        widgets: [{
          kind: 'chart', mark: 'bar', labels: aging.map((a) => a.name),
          min: 0, max: Math.max(5, ...aging.map((a) => a.count)), showValues: true, legend: false, height: 210,
          barTones: aging.map((_, i) => AGE_TONES[i % AGE_TONES.length]),
          series: [{ name: 'Open alerts', values: aging.map((a) => a.count), tone: 'green' }],
        }],
      },
      {
        title: `Notification Channels (${period})`, icon: Send, span: 4,
        widgets: [{
          kind: 'tiles', cols: Math.max(1, d?.channels.items.length ?? 3),
          items: (d?.channels.items ?? []).map((ch) => ({ icon: CHANNEL_ICONS[ch.name] ?? Bell, label: ch.name, value: num(ch.count), sub: share(ch.percent), tone: 'purple' as Tone })),
        }],
      },
    ],
  };
}
