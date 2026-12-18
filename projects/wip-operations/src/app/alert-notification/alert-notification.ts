import { Component, HostListener, OnDestroy, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  LucideAngularModule,
  Bell,
  BellRing,
  Check,
  ChevronRight,
  CircleAlert,
  CircleCheck,
  Clock,
  Download,
  Eye,
  FileText,
  Funnel,
  Info,
  Mail,
  MapPin,
  MessageCircle,
  MessageSquare,
  MonitorSmartphone,
  Package,
  Plus,
  Settings,
  Smartphone,
  TriangleAlert,
  Users,
  Wifi,
  Wrench,
  X,
} from 'lucide-angular';
import { DateScopeService, SiteScopeService, siteIdOf } from 'shared-ui';
import { Alert, AlertCategory, AlertRule, AlertSeverity, AlertStatus, Channel } from './alert.model';
import { rd } from '../shared/wip-dates';
import { mockOnly } from 'shared-ui';

type Tab = 'active' | 'acknowledged' | 'in-progress' | 'resolved' | 'all';

const SEVERITIES: AlertSeverity[] = ['Critical', 'High', 'Medium', 'Low'];
const STATUSES: AlertStatus[] = ['Open', 'In Progress', 'Acknowledged', 'Resolved'];
const CATEGORIES: AlertCategory[] = ['IoT / Tracking', 'Maintenance', 'SLA / Delay', 'Compliance', 'Operations'];

/** Demo alerts, kept in memory until the alerts API is wired up. */
const ALERTS: Alert[] = mockOnly(() => [
  { id: 'ALT-10587', title: 'Asset Temperature High', detail: '(85°C > 70°C)', category: 'IoT / Tracking', severity: 'Critical', relatedTo: 'MTR-001', location: 'Plant – Line A', at: rd('2026-11-17T14:25'), status: 'Open' },
  { id: 'ALT-10586', title: 'PM Overdue – Conveyor Motor', detail: '', category: 'Maintenance', severity: 'High', relatedTo: 'JO-000784', location: 'Assembly A', at: rd('2026-11-17T13:50'), status: 'In Progress' },
  { id: 'ALT-10585', title: 'SLA Breach – Work Order', detail: '(> 4 hrs)', category: 'SLA / Delay', severity: 'High', relatedTo: 'JO-000783', location: 'Production', at: rd('2026-11-17T13:10'), status: 'Open' },
  { id: 'ALT-10584', title: 'Permit Expiring in 2 Days', detail: '(Hot Work)', category: 'Compliance', severity: 'Medium', relatedTo: 'PRM-0145', location: 'Utility Area', at: rd('2026-11-17T11:40'), status: 'Open' },
  { id: 'ALT-10583', title: 'Low Inventory – Filter Media', detail: '(Stock < Min)', category: 'Operations', severity: 'Medium', relatedTo: 'INV-00321', location: 'Main Store', at: rd('2026-11-17T10:25'), status: 'In Progress' },
  { id: 'ALT-10582', title: 'Asset Offline – BLE Tracker', detail: '(No data for 30 min)', category: 'IoT / Tracking', severity: 'Low', relatedTo: 'TRK-0981', location: 'Yard – Zone B', at: rd('2026-11-17T09:50'), status: 'Acknowledged' },
], []);

const RULES: AlertRule[] = [
  { name: 'High Temperature Alert', condition: '> 70°C', enabled: true, severity: 'Critical', category: 'IoT / Tracking' },
  { name: 'PM Overdue Reminder', condition: 'PM past due date', enabled: true, severity: 'High', category: 'Maintenance' },
  { name: 'SLA Breach Alert', condition: 'Job exceeds SLA time', enabled: true, severity: 'High', category: 'SLA / Delay' },
  { name: 'Permit Expiry Alert', condition: '≤ 3 Days', enabled: true, severity: 'Medium', category: 'Compliance' },
  { name: 'Asset Offline Alert', condition: '> 30 Min', enabled: true, severity: 'Low', category: 'IoT / Tracking' },
];

const CHANNELS: Channel[] = [
  { key: 'app', label: 'In-App Notification', enabled: true },
  { key: 'email', label: 'Email', enabled: true },
  { key: 'sms', label: 'SMS', enabled: true },
  { key: 'push', label: 'Mobile Push', enabled: true },
  { key: 'teams', label: 'Microsoft Teams', enabled: false },
  { key: 'slack', label: 'Slack', enabled: false },
];

/** 30-day / 7-day aggregates shown on the dashboard (the list below holds only recent alerts). */
const SUMMARY = { critical: 28, high: 46, medium: 62, low: 18, resolvedToday: 148, total: 302, rulesTotal: 24 };
const TAB_COUNTS: Record<Tab, number> = { active: 68, acknowledged: 86, 'in-progress': 38, resolved: 148, all: 302 };
const TREND_DAYS = ['11-Nov', '12-Nov', '13-Nov', '14-Nov', '15-Nov', '16-Nov', '17-Nov'];
const TREND: Record<AlertSeverity, number[]> = {
  Critical: [24, 22, 27, 25, 33, 40, 37], High: [20, 20, 23, 21, 28, 33, 30], Medium: [11, 10, 12, 11, 12, 13, 13], Low: [5, 4, 5, 4, 5, 6, 5],
};
const SEV_COLOR: Record<AlertSeverity, string> = { Critical: '#ef4444', High: '#f97316', Medium: '#fbbf24', Low: '#2563eb' };
const CATEGORY_SHARE = [
  { name: 'Maintenance', count: 97, pct: 32, color: '#6d28d9' }, { name: 'Operations', count: 60, pct: 20, color: '#2563eb' }, { name: 'IoT / Tracking', count: 54, pct: 18, color: '#16a34a' },
  { name: 'Compliance', count: 30, pct: 10, color: '#f59e0b' }, { name: 'SLA / Delay', count: 24, pct: 8, color: '#ec4899' }, { name: 'Others', count: 37, pct: 12, color: '#d1d5db' },
];
const STATUS_SHARE = [
  { name: 'Resolved', count: 148, pct: 49, color: '#16a34a' }, { name: 'In Progress', count: 86, pct: 28, color: '#f5a524' }, { name: 'Open', count: 68, pct: 23, color: '#ef4444' },
];

const pad = (n: number) => String(n).padStart(2, '0');
const stamp = (d: Date) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;

@Component({
  selector: 'app-alert-notification',
  standalone: true,
  imports: [CommonModule, FormsModule, LucideAngularModule],
  templateUrl: './alert-notification.html',
  styleUrls: ['../job-templates/job-master.css', '../job-orders/job-order-page.css', './alert-notification.css', '../shared/wip-purple-theme.css'],
})
export class AlertNotification implements OnDestroy {
  readonly icons = {
    Bell, BellRing, Check, ChevronRight, CircleAlert, CircleCheck, Clock, Download, Eye, FileText, Funnel, Info, Mail, MapPin, MessageCircle, MessageSquare, MonitorSmartphone,
    Package, Plus, Settings, Smartphone, TriangleAlert, Users, Wifi, Wrench, X,
  };

  readonly summary = SUMMARY;
  readonly severities = SEVERITIES;
  readonly statuses = STATUSES;
  readonly categories = CATEGORIES;
  readonly trendDays = TREND_DAYS;
  readonly categoryShare = CATEGORY_SHARE;
  readonly statusShare = STATUS_SHARE;
  readonly sevColor = SEV_COLOR;
  readonly tabCounts = TAB_COUNTS;
  readonly tabs: { key: Tab; label: string }[] = [
    { key: 'active', label: 'Active Alerts' }, { key: 'acknowledged', label: 'Acknowledged' }, { key: 'in-progress', label: 'In Progress' },
    { key: 'resolved', label: 'Resolved' }, { key: 'all', label: 'All Alerts' },
  ];

  alerts: Alert[] = ALERTS;
  rules: AlertRule[] = RULES;
  channels: Channel[] = CHANNELS;

  tab: Tab = 'active';
  showFilter = false;
  fSeverity = '';
  fCategory = '';
  selected = new Set<string>();
  menuFor = '';
  viewing: Alert | null = null;

  ruleDialog = false;
  showErrors = false;
  ruleForm = { name: '', condition: '', severity: 'High' as AlertSeverity, category: CATEGORIES[0] as AlertCategory };

  toast = '';
  toastError = false;
  private toastTimer?: ReturnType<typeof setTimeout>;

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  // ===== Charts =====

  readonly chart = { x0: 36, x1: 300, y0: 22, y1: 120 };
  yOf(v: number): number { return this.chart.y1 - (v / 50) * (this.chart.y1 - this.chart.y0); }
  xOf(i: number): number { return this.chart.x0 + (i / (TREND_DAYS.length - 1)) * (this.chart.x1 - this.chart.x0); }
  readonly yTicks = [0, 10, 20, 30, 40, 50];
  line(s: AlertSeverity): string { return TREND[s].map((v, i) => `${this.xOf(i)},${this.yOf(v)}`).join(' '); }
  area(s: AlertSeverity): string { return `${this.chart.x0},${this.chart.y1} ${this.line(s)} ${this.chart.x1},${this.chart.y1}`; }
  points(s: AlertSeverity): { x: number; y: number }[] { return TREND[s].map((v, i) => ({ x: this.xOf(i), y: this.yOf(v) })); }

  readonly donutLen = 2 * Math.PI * 48;
  segments(list: { count: number; color: string }[]): { color: string; len: number; offset: number }[] {
    const sum = list.reduce((a, c) => a + c.count, 0) || 1;
    let acc = 0;
    return list.map((c) => {
      const len = (c.count / sum) * this.donutLen;
      const seg = { color: c.color, len, offset: -acc };
      acc += len;
      return seg;
    });
  }
  readonly catSegments = this.segments(CATEGORY_SHARE);
  readonly statusSegments = this.segments(STATUS_SHARE);

  // ===== Table =====

  /** Site chosen in the header; locations that name no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);
  private inSite(location: string): boolean { return !siteIdOf(location) || this.siteScope.matches(location); }
  /** Date range chosen in the header: alerts raised in it. */
  private readonly dateScope = inject(DateScopeService);

  get rows(): Alert[] {
    return this.alerts.filter((a) => {
      if (!this.inSite(a.location) || !this.dateScope.matches(a.at)) return false;
      const inTab =
        this.tab === 'all' || (this.tab === 'active' && a.status !== 'Resolved') || (this.tab === 'acknowledged' && a.status === 'Acknowledged') ||
        (this.tab === 'in-progress' && a.status === 'In Progress') || (this.tab === 'resolved' && a.status === 'Resolved');
      return inTab && (!this.fSeverity || a.severity === this.fSeverity) && (!this.fCategory || a.category === this.fCategory);
    });
  }

  get allSelected(): boolean { return this.rows.length > 0 && this.rows.every((a) => this.selected.has(a.id)); }
  toggleAll(on: boolean): void { this.rows.forEach((a) => (on ? this.selected.add(a.id) : this.selected.delete(a.id))); }
  toggleRow(id: string, on: boolean): void { if (on) this.selected.add(id); else this.selected.delete(id); }

  sevClass(s: AlertSeverity): string { return 'sv--' + s.toLowerCase(); }
  statusClass(s: AlertStatus): string { return 'as--' + s.toLowerCase().replace(/\s+/g, '-'); }
  isRef(a: Alert): boolean { return a.relatedTo.startsWith('JO-'); }
  catIcon(c: AlertCategory) {
    return ({ 'IoT / Tracking': Wifi, Maintenance: Wrench, 'SLA / Delay': Clock, Compliance: FileText, Operations: Package } as Record<AlertCategory, typeof Wifi>)[c];
  }
  fmt(s: string): string {
    const [y, m, d] = s.slice(0, 10).split('-').map(Number);
    return `${pad(d)}-${['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'][m - 1]}-${y} ${s.slice(11, 16)}`;
  }
  channelIcon(k: string) {
    return ({ app: MonitorSmartphone, email: Mail, sms: MessageSquare, push: Smartphone, teams: Users, slack: MessageCircle } as Record<string, typeof Mail>)[k];
  }

  // ===== Actions =====

  setStatus(a: Alert, s: AlertStatus): void {
    a.status = s;
    this.menuFor = '';
    this.showToast(`${a.id} marked as ${s}.`);
  }

  /** The tick button moves an alert one step toward resolved. */
  advance(a: Alert): void {
    this.setStatus(a, a.status === 'Open' ? 'Acknowledged' : 'Resolved');
  }

  advanceLabel(a: Alert): string { return a.status === 'Open' ? 'Acknowledge' : a.status === 'Resolved' ? 'Resolved' : 'Resolve'; }

  toggleMenu(id: string, e: Event): void { e.stopPropagation(); this.menuFor = this.menuFor === id ? '' : id; }

  toggleRule(r: AlertRule): void {
    r.enabled = !r.enabled;
    this.showToast(`${r.name} ${r.enabled ? 'enabled' : 'disabled'}.`);
  }

  toggleChannel(c: Channel): void {
    c.enabled = !c.enabled;
  }

  openRule(): void {
    this.ruleForm = { name: '', condition: '', severity: 'High', category: CATEGORIES[0] };
    this.showErrors = false;
    this.ruleDialog = true;
  }

  saveRule(): void {
    const f = this.ruleForm;
    this.showErrors = true;
    if (!f.name.trim() || !f.condition.trim()) return;
    this.rules = [{ name: f.name.trim(), condition: f.condition.trim(), enabled: true, severity: f.severity, category: f.category }, ...this.rules];
    this.ruleDialog = false;
    this.showToast(`Rule "${f.name.trim()}" created.`);
  }

  exportCsv(): void {
    const head = ['Alert ID', 'Title', 'Category', 'Severity', 'Related To', 'Location', 'Time', 'Status'];
    const rows = this.rows.map((a) => [a.id, `${a.title} ${a.detail}`.trim(), a.category, a.severity, a.relatedTo, a.location, a.at, a.status]);
    const csv = [head, ...rows].map((r) => r.map((c) => `"${String(c).replace(/"/g, '""')}"`).join(',')).join('\n');
    const a = document.createElement('a');
    a.href = URL.createObjectURL(new Blob([csv], { type: 'text/csv' }));
    a.download = `alerts_${stamp(new Date()).slice(0, 10)}.csv`;
    a.click();
    URL.revokeObjectURL(a.href);
  }

  @HostListener('document:click')
  onDocClick(): void { this.menuFor = ''; }

  @HostListener('document:keydown.escape')
  onEscape(): void { this.ruleDialog = false; this.viewing = null; this.menuFor = ''; }

  private showToast(message: string, error = false): void {
    this.toast = message;
    this.toastError = error;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 4000);
  }
}
