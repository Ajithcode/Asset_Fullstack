import { Component, DestroyRef, HostListener, OnDestroy, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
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
import { AuthService, DateScopeService, SiteScopeService, siteIdOf } from 'shared-ui';
import { AlertCategory, AlertSeverity, AlertStatus } from './alert.model';
import { AlertNotificationApiService, AlertSummary, AlertTabs, ApiAlert, ApiChannel, ApiRule } from './alert-notification-api.service';

type Tab = 'active' | 'acknowledged' | 'in-progress' | 'resolved' | 'all';

const SEVERITIES: AlertSeverity[] = ['Critical', 'High', 'Medium', 'Low'];
const STATUSES: AlertStatus[] = ['Open', 'In Progress', 'Acknowledged', 'Resolved'];
const CATEGORIES: AlertCategory[] = ['IoT / Tracking', 'Maintenance', 'SLA / Delay', 'Compliance', 'Operations', 'Others'];
/** The lifecycle action that moves an alert to each status (allowedActions). */
const ACTION_FOR: Record<AlertStatus, string> = { Open: 'reopen', Acknowledged: 'acknowledge', 'In Progress': 'start', Resolved: 'resolve' };

const DAY_MS = 86_400_000;
const MON = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const dayKey = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
/** The last 7 days, oldest first. */
const LAST_7: Date[] = Array.from({ length: 7 }, (_, i) => new Date(Date.now() - (6 - i) * DAY_MS));
const TREND_DAYS = LAST_7.map((d) => `${String(d.getDate()).padStart(2, '0')}-${MON[d.getMonth()]}`);
const SEV_COLOR: Record<AlertSeverity, string> = { Critical: '#ef4444', High: '#f97316', Medium: '#fbbf24', Low: '#2563eb' };
const CATEGORY_COLOR: Record<AlertCategory, string> = {
  Maintenance: '#6d28d9', Operations: '#2563eb', 'IoT / Tracking': '#16a34a', Compliance: '#f59e0b', 'SLA / Delay': '#ec4899', Others: '#94a3b8',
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
  private readonly api = inject(AlertNotificationApiService);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);

  readonly icons = {
    Bell, BellRing, Check, ChevronRight, CircleAlert, CircleCheck, Clock, Download, Eye, FileText, Funnel, Info, Mail, MapPin, MessageCircle, MessageSquare, MonitorSmartphone,
    Package, Plus, Settings, Smartphone, TriangleAlert, Users, Wifi, Wrench, X,
  };

  readonly severities = SEVERITIES;
  readonly statuses = STATUSES;
  readonly categories = CATEGORIES;
  readonly sevColor = SEV_COLOR;
  readonly tabs: { key: Tab; label: string }[] = [
    { key: 'active', label: 'Active Alerts' }, { key: 'acknowledged', label: 'Acknowledged' }, { key: 'in-progress', label: 'In Progress' },
    { key: 'resolved', label: 'Resolved' }, { key: 'all', label: 'All Alerts' },
  ];

  alerts: ApiAlert[] = [];
  rules: ApiRule[] = [];
  channels: ApiChannel[] = [];
  /** Cards and charts from GET /api/alert-masters/summary; tab counts from the list. */
  apiSummary: AlertSummary | null = null;
  apiTabs: AlertTabs | null = null;
  loading = false;
  error = '';
  /** A write is running; action buttons are disabled. */
  busy = false;

  tab: Tab = 'active';
  showFilter = false;
  fSeverity = '';
  fCategory = '';
  selected = new Set<string>();
  menuFor = '';
  viewing: ApiAlert | null = null;

  ruleDialog = false;
  showErrors = false;
  ruleForm = { name: '', condition: '', severity: 'High' as AlertSeverity, category: CATEGORIES[0] as AlertCategory };

  toast = '';
  toastError = false;
  private toastTimer?: ReturnType<typeof setTimeout>;

  constructor() {
    this.api.rules().pipe(takeUntilDestroyed()).subscribe({ next: (r) => (this.rules = r), error: () => undefined });
    this.api.channels().pipe(takeUntilDestroyed()).subscribe({ next: (c) => (this.channels = c), error: () => undefined });
    this.load();
  }

  ngOnDestroy(): void {
    clearTimeout(this.toastTimer);
  }

  /** Loads the alerts (GET /api/alert-masters) and the summary. */
  load(): void {
    this.loading = true;
    this.error = '';
    this.api.list().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (r) => {
        this.alerts = r.items;
        this.apiTabs = r.tabs;
        this.loading = false;
      },
      error: (err) => {
        this.alerts = [];
        this.apiTabs = null;
        this.error = this.auth.errorMessage(err, 'Could not load alerts. Check that the WIP service is running.');
        this.loading = false;
      },
    });
    this.loadSummary();
  }

  private loadSummary(): void {
    this.api.summary().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({ next: (s) => (this.apiSummary = s), error: () => (this.apiSummary = null) });
  }

// ===== Figures computed from the alerts list =====

  private get last30(): ApiAlert[] {
    const from = Date.now() - 30 * DAY_MS;
    return this.alerts.filter((a) => new Date(a.at).getTime() >= from);
  }

  get summary() {
    const s = this.apiSummary;
    if (s) return { critical: s.critical, high: s.high, medium: s.medium, low: s.low, resolvedToday: s.resolvedToday, total: s.totalLast30Days };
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
    const t = this.apiTabs;
    if (t) return { active: t.unresolved, acknowledged: t.acknowledged, 'in-progress': t.inProgress, resolved: t.resolved, all: t.all };
    const n = (s: AlertStatus) => this.alerts.filter((a) => a.status === s).length;
    return { active: this.alerts.length - n('Resolved'), acknowledged: n('Acknowledged'), 'in-progress': n('In Progress'), resolved: n('Resolved'), all: this.alerts.length };
  }

  get categoryShare(): { name: string; count: number; pct: number; color: string }[] {
    const s = this.apiSummary;
    if (s) return s.byCategory.map((c) => ({ name: c.name, count: c.count, pct: Math.round(c.percent), color: (CATEGORY_COLOR as Record<string, string>)[c.name] ?? '#94a3b8' }));
    const list = this.last30;
    return CATEGORIES.map((c) => { const count = list.filter((a) => a.category === c).length; return { name: c, count, pct: pctOf(count, list.length), color: CATEGORY_COLOR[c] }; });
  }

  get statusShare(): { name: string; count: number; pct: number; color: string }[] {
    const s = this.apiSummary;
    if (s) {
      const n = (x: string) => s.byStatus.find((b) => b.name === x)?.count ?? 0;
      const total = s.byStatus.reduce((a, b) => a + b.count, 0);
      return (['Resolved', 'In Progress', 'Open'] as const).map((x) => {
        const count = x === 'In Progress' ? n('In Progress') + n('Acknowledged') : n(x);
        return { name: x, count, pct: pctOf(count, total), color: STATUS_COLOR[x] };
      });
    }
    const list = this.last30;
    return (['Resolved', 'In Progress', 'Open'] as const).map((s) => {
      const count = list.filter((a) => (s === 'In Progress' ? a.status === 'In Progress' || a.status === 'Acknowledged' : a.status === s)).length;
      return { name: s, count, pct: pctOf(count, list.length), color: STATUS_COLOR[s] };
    });
  }

  /** Alerts per severity for each of the last 7 days. */
  get trendDays(): string[] { return this.apiSummary?.trend.length ? this.apiSummary.trend.map((t) => t.label) : TREND_DAYS; }
  private trend(s: AlertSeverity): number[] {
    const t = this.apiSummary?.trend;
    if (t?.length) return t.map((p) => ({ Critical: p.critical, High: p.high, Medium: p.medium, Low: p.low })[s]);
    return LAST_7.map((d) => { const k = dayKey(d); return this.alerts.filter((a) => a.severity === s && a.at.slice(0, 10) === k).length; });
  }
  /** Y axis top: 50, or the busiest day rounded up to 10. */
  private get yMax(): number {
    return Math.max(50, ...SEVERITIES.flatMap((s) => this.trend(s)).map((v) => Math.ceil(v / 10) * 10));
  }

  // ===== Charts =====

  readonly chart = { x0: 36, x1: 300, y0: 22, y1: 120 };
  yOf(v: number): number { return this.chart.y1 - (v / this.yMax) * (this.chart.y1 - this.chart.y0); }
  xOf(i: number): number { const n = this.trendDays.length; return this.chart.x0 + (n > 1 ? i / (n - 1) : 0) * (this.chart.x1 - this.chart.x0); }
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

  get rows(): ApiAlert[] {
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
  isRef(a: ApiAlert): boolean { return a.relatedTo.startsWith('JO-'); }
  catIcon(c: AlertCategory) {
    return ({ 'IoT / Tracking': Wifi, Maintenance: Wrench, 'SLA / Delay': Clock, Compliance: FileText, Operations: Package } as Record<string, typeof Wifi>)[c] ?? Bell;
  }
  fmt(s: string): string {
    if (!s) return '';
    const [y, m, d] = s.slice(0, 10).split('-').map(Number);
    return `${pad(d)}-${['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'][m - 1]}-${y} ${s.slice(11, 16)}`;
  }
  channelIcon(k: string) {
    return ({ app: MonitorSmartphone, email: Mail, sms: MessageSquare, push: Smartphone, teams: Users, slack: MessageCircle } as Record<string, typeof Mail>)[k] ?? Bell;
  }

  // ===== Actions =====

  /** Whether the alert's status allows moving to s (allowedActions). */
  canSet(a: ApiAlert, s: AlertStatus): boolean { return a.status !== s && (!a.allowed || a.allowed.includes(ACTION_FOR[s])); }

  /** PATCH /{id}/status. */
  setStatus(a: ApiAlert, s: AlertStatus): void {
    this.menuFor = '';
    if (!a.uid || this.busy) return;
    this.busy = true;
    this.api.setStatus(a.uid, s).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (saved) => {
        this.busy = false;
        this.alerts = this.alerts.map((x) => (x.uid === saved.uid ? saved : x));
        if (this.viewing?.uid === saved.uid) this.viewing = saved;
        this.refreshCounts();
        this.showToast(`${saved.id} marked as ${saved.status}.`);
      },
      error: (err) => {
        this.busy = false;
        this.showToast(this.auth.errorMessage(err, 'Could not change the alert status.'), true);
      },
    });
  }

  /** DELETE /{id}. */
  remove(a: ApiAlert): void {
    this.menuFor = '';
    if (!a.uid || this.busy || !confirm(`Delete alert ${a.id}?`)) return;
    this.busy = true;
    this.api.remove(a.uid).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.busy = false;
        this.alerts = this.alerts.filter((x) => x.uid !== a.uid);
        this.selected.delete(a.id);
        if (this.viewing?.uid === a.uid) this.viewing = null;
        this.refreshCounts();
        this.showToast(`${a.id} deleted.`);
      },
      error: (err) => {
        this.busy = false;
        this.showToast(this.auth.errorMessage(err, 'Could not delete the alert.'), true);
      },
    });
  }

  /** Tab counts follow the loaded list after a change; the summary is reloaded. */
  private refreshCounts(): void {
    this.apiTabs = null;
    this.loadSummary();
  }

  /** The tick button moves an alert one step toward resolved. */
  advance(a: ApiAlert): void {
    this.setStatus(a, a.status === 'Open' ? 'Acknowledged' : 'Resolved');
  }

  advanceLabel(a: ApiAlert): string { return a.status === 'Open' ? 'Acknowledge' : a.status === 'Resolved' ? 'Resolved' : 'Resolve'; }

  toggleMenu(id: string, e: Event): void { e.stopPropagation(); this.menuFor = this.menuFor === id ? '' : id; }

  /** PATCH /rules/{id}/enabled. */
  toggleRule(r: ApiRule): void {
    if (!r.uid || this.busy) return;
    this.busy = true;
    this.api.setRuleEnabled(r.uid, !r.enabled).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (saved) => {
        this.busy = false;
        this.rules = this.rules.map((x) => (x.uid === saved.uid ? saved : x));
        this.showToast(`${saved.name} ${saved.enabled ? 'enabled' : 'disabled'}.`);
      },
      error: (err) => {
        this.busy = false;
        this.rules = [...this.rules];
        this.showToast(this.auth.errorMessage(err, 'Could not change the rule.'), true);
      },
    });
  }

  /** PUT /channels with this channel switched. */
  toggleChannel(c: ApiChannel): void {
    if (this.busy) return;
    this.busy = true;
    this.api.saveChannel(c, !c.enabled).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (list) => {
        this.busy = false;
        this.channels = list;
        this.showToast(`${c.label} ${c.enabled ? 'turned off' : 'turned on'}.`);
      },
      error: (err) => {
        this.busy = false;
        this.channels = [...this.channels];
        this.showToast(this.auth.errorMessage(err, 'Could not save the channel.'), true);
      },
    });
  }

  openRule(): void {
    this.ruleForm = { name: '', condition: '', severity: 'High', category: CATEGORIES[0] };
    this.showErrors = false;
    this.ruleDialog = true;
  }

  saveRule(): void {
    const f = this.ruleForm;
    this.showErrors = true;
    if (!f.name.trim() || !f.condition.trim() || this.busy) return;
    this.busy = true;
    this.api.createRule(f).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (rule) => {
        this.busy = false;
        this.rules = [rule, ...this.rules];
        this.ruleDialog = false;
        this.showToast(`Rule "${rule.name}" created (${rule.ruleId}).`);
      },
      error: (err) => {
        this.busy = false;
        this.showToast(this.auth.errorMessage(err, 'Could not create the rule.'), true);
      },
    });
  }

  /** Server CSV (GET /api/alert-masters/export) for the open tab and filters. */
  exportCsv(): void {
    if (this.busy) return;
    this.busy = true;
    const tab = this.tab === 'active' ? 'unresolved' : this.tab === 'in-progress' ? 'inprogress' : this.tab;
    this.api.exportCsv({ tab, severity: this.fSeverity, category: this.fCategory }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (blob) => {
        this.busy = false;
        const a = document.createElement('a');
        a.href = URL.createObjectURL(blob);
        a.download = `alerts_${stamp(new Date()).slice(0, 10)}.csv`;
        a.click();
        URL.revokeObjectURL(a.href);
      },
      error: (err) => {
        this.busy = false;
        this.showToast(this.auth.errorMessage(err, 'Could not export alerts.'), true);
      },
    });
  }

  /** POST /{id}/start from the alert view. */
  start(a: ApiAlert): void {
    if (!a.uid || this.busy) return;
    this.busy = true;
    this.api.start(a.uid).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (saved) => {
        this.busy = false;
        this.alerts = this.alerts.map((x) => (x.uid === saved.uid ? saved : x));
        if (this.viewing?.uid === saved.uid) this.viewing = saved;
        this.refreshCounts();
        this.showToast(`${saved.id} is in progress.`);
      },
      error: (err) => {
        this.busy = false;
        this.showToast(this.auth.errorMessage(err, 'Could not start work on the alert.'), true);
      },
    });
  }

  /** Selected alerts on screen (the API takes their record ids). */
  private get selectedUids(): string[] {
    return this.alerts.filter((a) => this.selected.has(a.id) && a.uid).map((a) => a.uid as string);
  }

  /** POST /bulk-acknowledge or /bulk-resolve for the ticked alerts. */
  bulk(action: 'acknowledge' | 'resolve'): void {
    const uids = this.selectedUids;
    if (!uids.length || this.busy) return;
    this.busy = true;
    this.api.bulk(action, uids).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (r) => {
        this.busy = false;
        this.selected.clear();
        const skipped = r.skipped?.length ? `; skipped ${r.skipped.join(', ')}` : '';
        this.showToast(`${r.updated} alert(s) ${action === 'acknowledge' ? 'acknowledged' : 'resolved'}${skipped}.`, !!r.skipped?.length);
        this.load();
      },
      error: (err) => {
        this.busy = false;
        this.showToast(this.auth.errorMessage(err, `Could not ${action} the selected alerts.`), true);
      },
    });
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
