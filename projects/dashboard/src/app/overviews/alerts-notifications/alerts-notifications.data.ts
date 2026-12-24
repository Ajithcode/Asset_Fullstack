import {
  Bell, BellRing, ChartColumnIncreasing, ChartLine, CircleAlert, CircleCheck, Hourglass, Info, Mail, MessageSquareMore, Send,
  ShieldCheck, Smartphone, TriangleAlert, Users,
} from 'lucide-angular';
import { SAMPLE_ASSETS, SAMPLE_DISPOSALS, SAMPLE_INSPECTIONS, SAMPLE_SITES, SAMPLE_WORK_ORDERS, sampleAssetByTag, sampleDay } from 'shared-ui';
import { OvPage, Tone } from '../../ov/board/board.model';
import { demoAlertsSince } from '../../services/dashboard/dashboard.data';
import { assetLabel, n, p } from '../figures';

type Sev = 'Critical' | 'High' | 'Medium' | 'Low';
interface Alert { id: string; text: string; module: string; severity: Sev; status: 'Open' | 'In Progress' | 'Acknowledged' | 'Closed'; hoursAgo: number; day: number; siteId: string }

const siteOfTag = (tag: string) => sampleAssetByTag(tag)?.siteId ?? SAMPLE_SITES[0]?.id ?? '';
const sevOf = (c: string): Sev => (c === 'Critical' ? 'High' : c === 'High' ? 'Medium' : 'Low');

/**
 * The alert feed: every alert comes from the shared sample dataset (IoT alerts of the last 7 days, overdue work orders and
 * inspections, assets in repair, disposal requests waiting for approval), so the totals match the module pages.
 */
function buildAlerts(): Alert[] {
  const out: Alert[] = [];
  let seq = 10400;
  const add = (text: string, module: string, severity: Sev, status: Alert['status'], hoursAgo: number, siteId: string) =>
    out.push({ id: `ALT-${seq++}`, text, module, severity, status, hoursAgo, day: Math.min(6, Math.floor(hoursAgo / 24)), siteId });
  for (const a of demoAlertsSince(7)) {
    const hours = Math.max(0, (Date.now() - new Date(a.at).getTime()) / 3_600_000);
    add(`${a.event} – ${assetLabel(a.tag)}`, 'IoT & Tracking', a.severity === 'Critical' ? 'Critical' : a.severity === 'Warning' ? 'Medium' : 'Low',
      a.status === 'Resolved' ? 'Closed' : a.status, hours, siteOfTag(a.tag));
  }
  for (const w of SAMPLE_WORK_ORDERS.filter((x) => x.overdue)) add(`Work order ${w.code} overdue – ${assetLabel(w.assetTag)}`, 'Maintenance', sevOf(w.priority), 'Open', 12 + (w.code.charCodeAt(5) % 60), siteOfTag(w.assetTag));
  for (const i of SAMPLE_INSPECTIONS.filter((x) => x.status === 'Overdue')) add(`Inspection ${i.code} overdue – ${assetLabel(i.assetTag)}`, 'Inspection', 'High', 'Open', 20 + i.code.length * 2 - i.dayOffset * 6, siteOfTag(i.assetTag));
  for (const a of SAMPLE_ASSETS.filter((x) => x.status === 'In Repair')) add(`Asset in repair – ${assetLabel(a.tag)}`, 'Asset', a.criticality === 'Critical' ? 'Critical' : 'Medium', 'In Progress', 30 + a.id, a.siteId);
  for (const d of SAMPLE_DISPOSALS.filter((x) => x.status === 'Pending')) add(`Disposal request awaiting approval – ${assetLabel(d.assetTag)}`, 'Compliance', 'Low', 'Acknowledged', d.daysAgo * 24, siteOfTag(d.assetTag));
  return out;
}
const ALERTS = buildAlerts();
const A = ALERTS.length;
const sev = (s: Sev) => ALERTS.filter((a) => a.severity === s).length;
const count = (f: (a: Alert) => boolean) => ALERTS.filter(f).length;
const modules: [string, Tone][] = [['Maintenance', 'green'], ['Inspection', 'blue'], ['IoT & Tracking', 'amber'], ['Asset', 'purple'], ['Compliance', 'grey']];
const since = (h: number) => (h >= 24 ? `${Math.floor(h / 24)}d ${Math.floor(h % 24)}h` : `${Math.floor(h)}h ${Math.floor((h % 1) * 60)}m`);
const sevPill = (s: Sev) => (s === 'Critical' ? 'red' : s === 'High' ? 'orange' : s === 'Medium' ? 'amber' : 'green') as 'red' | 'orange' | 'amber' | 'green';
const top = [...ALERTS].filter((a) => a.status !== 'Closed').sort((a, b) => ['Critical', 'High', 'Medium', 'Low'].indexOf(a.severity) - ['Critical', 'High', 'Medium', 'Low'].indexOf(b.severity) || a.hoursAgo - b.hoursAgo).slice(0, 5);
const openAlerts = ALERTS.filter((a) => a.status !== 'Closed');
const age = (lo: number, hi: number) => openAlerts.filter((a) => a.hoursAgo >= lo && a.hoursAgo < hi).length;
const sent = Math.round(A * 4.3);
const dayCount = (s: Sev, d: number) => count((a) => a.severity === s && a.day === 6 - d);

const DAYS = Array.from({ length: 7 }, (_, i) => new Date(`${sampleDay(i - 6)}T00:00:00`).toLocaleDateString('en-GB', { day: 'numeric', month: 'short' }));

export const ALERTS_NOTIFICATIONS: OvPage = {
  crumb: 'Alerts & Notifications',
  title: 'Dashboard – Alerts & Notifications',
  subtitle: 'Real-time alerts, exception monitoring and notification delivery across assets, operations and compliance.',
  icon: Bell,
  filters: { organization: true, site: true, period: 'Last 7 Days' },
  kpis: [
    { label: 'Total Alerts', value: n(A), icon: TriangleAlert, tone: 'red', delta: '+16.8%' },
    { label: 'Critical', value: n(sev('Critical')), icon: CircleAlert, tone: 'red', suffix: `(${p(sev('Critical'), A)})` },
    { label: 'High', value: n(sev('High')), icon: TriangleAlert, tone: 'amber', suffix: `(${p(sev('High'), A)})` },
    { label: 'Medium', value: n(sev('Medium')), icon: Info, tone: 'blue', suffix: `(${p(sev('Medium'), A)})` },
    { label: 'Low', value: n(sev('Low')), icon: CircleCheck, tone: 'green', suffix: `(${p(sev('Low'), A)})` },
    { label: 'Notifications Sent', value: n(sent), icon: Bell, tone: 'purple', delta: '+12.3%' },
  ],
  panels: [
    {
      title: 'Alerts by Module', icon: ShieldCheck, span: 4,
      widgets: [{
        kind: 'donut', center: n(A), centerLabel: 'Total Alerts',
        slices: modules.map(([m, tone]) => ({ name: m, value: count((x) => x.module === m), tone, pct: `(${p(count((x) => x.module === m), A)})` })),
      }],
    },
    {
      title: 'Alerts Trend (Last 7 Days)', icon: ChartLine, span: 4,
      widgets: [{
        kind: 'chart', mark: 'line', labels: DAYS, min: 0, max: Math.max(10, Math.ceil(A / 3 / 5) * 5), legend: true, height: 210,
        series: [
          ...(['Critical', 'High', 'Medium', 'Low'] as Sev[]).map((v, i) => ({ name: v, values: DAYS.map((_, d) => dayCount(v, d)), tone: (['red', 'amber', 'blue', 'green'] as Tone[])[i], ...(v === 'Medium' ? { area: true } : {}) })),
        ],
      }],
    },
    {
      title: 'Alert Status', icon: BellRing, span: 4,
      widgets: [{
        kind: 'donut', center: n(A), centerLabel: 'Alerts',
        slices: ([['Open', 'green'], ['In Progress', 'blue'], ['Acknowledged', 'amber'], ['Closed', 'grey']] as [Alert['status'], Tone][]).map(([st, tone]) => ({ name: st, value: count((x) => x.status === st), tone, pct: `(${p(count((x) => x.status === st), A)})` })),
      }],
    },
    {
      title: 'Top Active Alerts', icon: TriangleAlert, span: 6, viewAll: true,
      widgets: [{
        kind: 'table',
        columns: [{ label: 'Alert ID' }, { label: 'Description' }, { label: 'Module' }, { label: 'Severity', align: 'center' }, { label: 'Since' }],
        rows: top.map((x) => [x.id, x.text, x.module, { text: x.severity, pill: sevPill(x.severity) }, since(x.hoursAgo)]),
      }],
    },
    {
      title: 'Alerts by Severity & Site', icon: ChartColumnIncreasing, span: 6,
      widgets: [{
        kind: 'stack-bars',
        names: ['Critical', 'High', 'Medium', 'Low'],
        tones: ['red', 'amber', 'blue', 'green'],
        rows: SAMPLE_SITES.map((x) => ({ label: `${x.name} (${x.city})`, total: n(count((a) => a.siteId === x.id)), parts: (['Critical', 'High', 'Medium', 'Low'] as Sev[]).map((v) => count((a) => a.siteId === x.id && a.severity === v)) })),
      }],
    },
    {
      title: 'Notification Delivery Status', icon: Mail, span: 4,
      widgets: [{
        kind: 'donut', center: '98.6%', centerLabel: 'Delivery Rate',
        slices: [
          { name: 'Delivered', value: Math.round(sent * 0.986), tone: 'green', pct: '(98.6%)' },
          { name: 'Pending', value: Math.round(sent * 0.011), tone: 'amber', pct: '(1.1%)' },
          { name: 'Failed', value: Math.max(0, sent - Math.round(sent * 0.986) - Math.round(sent * 0.011)), tone: 'red', pct: '(0.3%)' },
        ],
      }],
    },
    {
      title: 'Alert Aging (Open Alerts)', icon: Hourglass, span: 4,
      widgets: [{
        kind: 'chart', mark: 'bar', labels: ['< 1 Hour', '1 – 4 Hours', '4 – 8 Hours', '8 – 24 Hours', '> 24 Hours'],
        min: 0, max: Math.max(5, openAlerts.length), showValues: true, legend: false, height: 210,
        // One stacked series per bucket so each bar gets its own colour (the chart has no per-bar colours)
        stacked: true,
        series: [
          { name: '< 1 Hour', values: [age(0, 1), 0, 0, 0, 0], tone: 'green' },
          { name: '1 – 4 Hours', values: [0, age(1, 4), 0, 0, 0], tone: 'blue' },
          { name: '4 – 8 Hours', values: [0, 0, age(4, 8), 0, 0], tone: 'amber' },
          { name: '8 – 24 Hours', values: [0, 0, 0, age(8, 24), 0], tone: 'orange' },
          { name: '> 24 Hours', values: [0, 0, 0, 0, age(24, 1e9)], tone: 'red' },
        ],
      }],
    },
    {
      title: 'Notification Channels (Last 7 Days)', icon: Send, span: 4,
      widgets: [{
        kind: 'tiles', cols: 5,
        items: [
          { icon: Mail, label: 'Email', value: n(Math.round(sent * 0.605)), sub: '(60.5%)', tone: 'purple' },
          { icon: MessageSquareMore, label: 'SMS', value: n(Math.round(sent * 0.189)), sub: '(18.9%)', tone: 'purple' },
          { icon: Smartphone, label: 'Mobile App', value: n(Math.round(sent * 0.131)), sub: '(13.1%)', tone: 'purple' },
          { icon: Bell, label: 'In-App', value: n(Math.round(sent * 0.073)), sub: '(7.3%)', tone: 'purple' },
          { icon: Users, label: 'Team chat', value: n(sent - Math.round(sent * 0.605) - Math.round(sent * 0.189) - Math.round(sent * 0.131) - Math.round(sent * 0.073)), sub: '(0.2%)', tone: 'purple' },
        ],
      }],
    },
  ],
};
