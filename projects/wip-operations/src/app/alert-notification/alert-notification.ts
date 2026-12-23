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

type Tab = 'active' | 'acknowledged' | 'in-progress' | 'resolved' | 'all';

const SEVERITIES: AlertSeverity[] = ['Critical', 'High', 'Medium', 'Low'];
const STATUSES: AlertStatus[] = ['Open', 'In Progress', 'Acknowledged', 'Resolved'];
const CATEGORIES: AlertCategory[] = ['IoT / Tracking', 'Maintenance', 'SLA / Delay', 'Compliance', 'Operations'];

/** Alerts and alert rules; empty until the alerts API is connected. */
const ALERTS: Alert[] = [];
const RULES: AlertRule[] = [];

const CHANNELS: Channel[] = [
  { key: 'app', label: 'In-App Notification', enabled: true },
  { key: 'email', label: 'Email', enabled: true },
  { key: 'sms', label: 'SMS', enabled: true },
  { key: 'push', label: 'Mobile Push', enabled: true },
  { key: 'teams', label: 'Microsoft Teams', enabled: false },
  { key: 'slack', label: 'Slack', enabled: false },
];

const DAY_MS = 86_400_000;
const MON = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const dayKey = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
/** The last 7 days, oldest first. */
const LAST_7: Date[] = Array.from({ length: 7 }, (_, i) => new Date(Date.now() - (6 - i) * DAY_MS));
const TREND_DAYS = LAST_7.map((d) => `${String(d.getDate()).padStart(2, '0')}-${MON[d.getMonth()]}`);
const SEV_COLOR: Record<AlertSeverity, string> = { Critical: '#ef4444', High: '#f97316', Medium: '#fbbf24', Low: '#2563eb' };
const CATEGORY_COLOR: Record<AlertCategory, string> = {
  Maintenance: '#6d28d9', Operations: '#2563eb', 'IoT / Tracking': '#16a34a', Compliance: '#f59e0b', 'SLA / Delay': '#ec4899',
};
const STATUS_COLOR: Record<'Resolved' | 'In Progress' | 'Open', string> = { Resolved: '#16a34a', 'In Progress': '#f5a524', Open: '#ef4444' };
const pctOf = (n: number, total: number) => (total ? Math.round((n / total) * 100) : 0);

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

  readonly severities = SEVERITIES;
  readonly statuses = STATUSES;
  readonly categories = CATEGORIES;
  readonly trendDays = TREND_DAYS;
  readonly sevColor = SEV_COLOR;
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

// ===== Figures computed from the alerts list =====

  private get last30(): Alert[] {
    const from = Date.now() - 30 * DAY_MS;
    return this.alerts.filter((a) => new Date(a.at).getTime() >= from);
  }

  get summary() {
    const list = this.last30;
    const today = dayKey(new Date());
    const sev = (s: AlertSeverity) => list.filter((a) => a.severity === s).length;
    return {
      critical: sev('Critical'), high: sev('High'), medium: sev('Medium'), low: sev('Low'),
      resolvedToday: this.alerts.filter((a) => a.status === 'Resolved' && a.at.slice(0, 10) === today).length,
      total: list.length,
    };
  }

  get tabCounts(): Record<Tab, number> {
    const n = (s: AlertStatus) => this.alerts.filter((a) => a.status === s).length;
    return { active: this.alerts.length - n('Resolved'), acknowledged: n('Acknowledged'), 'in-progress': n('In Progress'), resolved: n('Resolved'), all: this.alerts.length };
  }

  get categoryShare(): { name: string; count: number; pct: number; color: string }[] {
    const list = this.last30;
    return CATEGORIES.map((c) => { const count = list.filter((a) => a.category === c).length; return { name: c, count, pct: pctOf(count, list.length), color: CATEGORY_COLOR[c] }; });
  }

  get statusShare(): { name: string; count: number; pct: number; color: string }[] {
    const list = this.last30;
    return (['Resolved', 'In Progress', 'Open'] as const).map((s) => {
      const count = list.filter((a) => (s === 'In Progress' ? a.status === 'In Progress' || a.status === 'Acknowledged' : a.status === s)).length;
      return { name: s, count, pct: pctOf(count, list.length), color: STATUS_COLOR[s] };
    });
  }

  /** Alerts per severity for each of the last 7 days. */
  private trend(s: AlertSeverity): number[] {
    return LAST_7.map((d) => { const k = dayKey(d); return this.alerts.filter((a) => a.severity === s && a.at.slice(0, 10) === k).length; });
  }
  /** Y axis top: 50, or the busiest day rounded up to 10. */
  private get yMax(): number {
    return Math.max(50, ...SEVERITIES.flatMap((s) => this.trend(s)).map((v) => Math.ceil(v / 10) * 10));
  }

  // ===== Charts =====

  readonly chart = { x0: 36, x1: 300, y0: 22, y1: 120 };
  yOf(v: number): number { return this.chart.y1 - (v / this.yMax) * (this.chart.y1 - this.chart.y0); }
  xOf(i: number): number { return this.chart.x0 + (i / (TREND_DAYS.length - 1)) * (this.chart.x1 - this.chart.x0); }
  get yTicks(): number[] { const m = this.yMax; return [0, 1, 2, 3, 4, 5].map((i) => (m / 5) * i); }
  line(s: AlertSeverity): string { return this.trend(s).map((v, i) => `${this.xOf(i)},${this.yOf(v)}`).join(' '); }
  area(s: AlertSeverity): string { return `${this.chart.x0},${this.chart.y1} ${this.line(s)} ${this.chart.x1},${this.chart.y1}`; }
  points(s: AlertSeverity): { x: number; y: number }[] { return this.trend(s).map((v, i) => ({ x: this.xOf(i), y: this.yOf(v) })); }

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
  get catSegments() { return this.segments(this.categoryShare); }
  get statusSegments() { return this.segments(this.statusShare); }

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
