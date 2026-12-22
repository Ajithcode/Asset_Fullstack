import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { FormsModule } from '@angular/forms';
import {
  LucideAngularModule, Bell, Settings, Plus, Search, List, LayoutGrid, Eye, EllipsisVertical, ChevronLeft, ChevronRight, CalendarDays, CircleCheck, Clock,
  TriangleAlert, CalendarClock, Send, History, FileText, Mail, MessageSquare, Users, Smartphone, RefreshCw, Pencil, Trash2, ShieldCheck, Wrench
} from 'lucide-angular';
import { ALERTS, AlertItem, NOTIF_RULES, NotifRule, NOTIF_CHANNELS, NOTIF_TEMPLATES, NOTIF_LOGS, sevClass, alertStClass } from '../cw.data';
import { DateScopeService, SiteScopeService, siteIdOf } from 'shared-ui';

type Tab = 'register' | 'rules' | 'templates' | 'channels' | 'logs';

@Component({
  selector: 'app-alerts-notifications',
  standalone: true,
  imports: [FormsModule, RouterLink, LucideAngularModule],
  templateUrl: './alerts-notifications.html',
  styleUrls: ['../cw.css']
})
export class AlertsNotifications {
  readonly I = { Bell, Settings, Plus, Search, List, LayoutGrid, Eye, EllipsisVertical, ChevronLeft, ChevronRight, Mail, MessageSquare, Users, Smartphone, FileText, Pencil, Trash2, Send, Clock, CircleCheck };
  readonly sevClass = sevClass; readonly stClass = alertStClass;
  readonly templates = NOTIF_TEMPLATES;
  /** Date range chosen in the header: notifications sent in it (alerts are due dates, so they stay). */
  private readonly dateScope = inject(DateScopeService);
  readonly scopedLogs = computed(() => this.dateScope.filter(NOTIF_LOGS, (l) => l.on));
  get logs() { return this.scopedLogs(); }
  readonly rows = signal<AlertItem[]>(ALERTS);
  /** Site chosen in the header; rows naming no known site stay visible. */
  private readonly siteScope = inject(SiteScopeService);
  readonly siteRows = computed(() => this.rows().filter((r) => !siteIdOf(r.location) || this.siteScope.matches(r.location)));
  readonly rules = signal<NotifRule[]>(NOTIF_RULES);
  readonly channels = signal(NOTIF_CHANNELS);
  readonly chIcons = [Mail, MessageSquare, Users, Smartphone];

  private readonly typeIcons: Record<string, typeof Bell> = {
    'Contract Expiry': Bell, 'Warranty Expiry': Settings, 'SLA Breach': RefreshCw, 'Renewal Due': CalendarDays, 'Claim Update': FileText,
    'Contract Overdue': TriangleAlert, 'Service Due': Bell, 'Document Expiry': FileText, 'SLA at Risk': Settings, 'Renewal Reminder': CalendarDays
  };
  icon(t: string) { return this.typeIcons[t] ?? Bell; }

  readonly kpis = computed(() => {
    const r = this.siteRows();
    const n = (f: (x: AlertItem) => boolean) => r.filter(f).length;
    const pc = (n: number, t: number) => (t ? `(${(Math.round((n / t) * 1000) / 10).toFixed(1)}%)` : '');
    return [
      { label: 'Total Alerts (30 Days)', value: String(r.length), sub: '', tone: 'purple', icon: CalendarDays },
      { label: 'Resolved', value: String(n((x) => x.status === 'Resolved')), sub: pc(n((x) => x.status === 'Resolved'), r.length), tone: 'green', icon: CircleCheck },
      { label: 'Open', value: String(n((x) => x.status === 'Open' || x.status === 'In Progress')), sub: pc(n((x) => x.status === 'Open' || x.status === 'In Progress'), r.length), tone: 'amber', icon: Clock },
      { label: 'Overdue', value: String(n((x) => x.status === 'Overdue')), sub: pc(n((x) => x.status === 'Overdue'), r.length), tone: 'red', icon: TriangleAlert },
      { label: 'Upcoming (Next 30 Days)', value: String(n((x) => x.status !== 'Resolved' && x.status !== 'Overdue')), sub: '', tone: 'purple', icon: CalendarClock },
      { label: 'Notifications Sent', value: String(NOTIF_LOGS.length), sub: '', tone: 'purple', icon: Send }
    ];
  });
  readonly tabs: { key: Tab; label: string; icon: typeof Bell }[] = [
    { key: 'register', label: 'Alert Register', icon: List }, { key: 'rules', label: 'Notification Rules', icon: Settings },
    { key: 'templates', label: 'Notification Templates', icon: FileText }, { key: 'channels', label: 'Delivery Channels', icon: Send },
    { key: 'logs', label: 'Notification Logs', icon: History }
  ];

  tab = signal<Tab>('register'); view = signal<'list' | 'grid'>('list');
  search = signal(''); type = signal(''); severity = signal(''); status = signal('');
  page = signal(1); pageSize = signal(10); selectedId = signal('a1'); checked = signal<Set<string>>(new Set()); toast = signal('');
  readonly types = [...new Set(ALERTS.map((x) => x.type))];

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.siteRows().filter((x) => (!this.type() || x.type === this.type()) && (!this.severity() || x.severity === this.severity()) && (!this.status() || x.status === this.status()) &&
      (!q || [x.type, x.ref, x.message].some((t) => t.toLowerCase().includes(q))));
  });
  readonly pages = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  readonly pageList = computed(() => Array.from({ length: this.pages() }, (_, i) => i + 1));
  readonly visible = computed(() => { const s = (this.page() - 1) * this.pageSize(); return this.filtered().slice(s, s + this.pageSize()); });
  readonly allChecked = computed(() => this.visible().length > 0 && this.visible().every((x) => this.checked().has(x.id)));
  readonly from = computed(() => (this.filtered().length ? (this.page() - 1) * this.pageSize() + 1 : 0));
  readonly to = computed(() => Math.min(this.page() * this.pageSize(), this.filtered().length));

  setTab(t: Tab) { this.tab.set(t); this.page.set(1); }
  filter(sig: { set(v: string): void }, v: string) { sig.set(v); this.page.set(1); }
  toggle(id: string) { const s = new Set(this.checked()); s.has(id) ? s.delete(id) : s.add(id); this.checked.set(s); }
  toggleAll() { const s = new Set(this.checked()); const all = this.allChecked(); this.visible().forEach((x) => (all ? s.delete(x.id) : s.add(x.id))); this.checked.set(s); }
  goto(p: number) { this.page.set(Math.min(Math.max(1, p), this.pages())); }
  setSize(n: string) { this.pageSize.set(+n); this.page.set(1); }
  toggleRule(id: string) { this.rules.update((l) => l.map((r) => (r.id === id ? { ...r, active: !r.active } : r))); }
  toggleChannel(k: string) { this.channels.update((l) => l.map((c) => (c.key === k ? { ...c, on: !c.on } : c))); }
  act(msg: string) { this.toast.set(msg); setTimeout(() => this.toast.set(''), 2200); }
}
