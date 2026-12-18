import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService } from 'shared-ui';
import {
  Bell, Calendar, CircleArrowDown, CircleCheck, Clock, EllipsisVertical, ExternalLink, Eye, LayoutGrid, List, LucideAngularModule,
  Mail, RefreshCw, Save, Search, Target, Timer, TriangleAlert, X
} from 'lucide-angular';
import { CartesianChart, DonutChart, Kpi, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, dateTimeLabel, downloadCsv, initials, num, pct } from '../../../kit';
import { ExportOption, SlaExport, SlaRange, SlaTabs, SlaView } from '../common/sla-common';
import { BUSINESS_SERVICES, TOTAL_RECORDS, fmtDur, fmtLeft, pageList, priorityTone, rangeLabel, slaStatusTone } from '../common/sla-common.data';
import { SlaConfig } from '../common/sla-config';
import { SlaStore } from '../common/sla-store';
import {
  ALERT_PRIORITIES, ALERT_STATUSES, AlertStatus, BREACH_KPIS, BREACH_TREND, BreachAlert, BreachNotice, DETAIL_TABS, DetailTab, RECENT_NOTICES, buildAlerts
} from './breach-alerts.data';

@Component({
  selector: 'sps-sla-breach-alerts',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, CartesianChart, DonutChart, SlaTabs, SlaRange, SlaExport, SlaConfig],
  templateUrl: './breach-alerts.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../common/sla-common.css', './breach-alerts.css']
})
export class BreachAlertsPage {
  private readonly toast = inject(Toast);
  private readonly store = inject(SlaStore);

  protected readonly crumbs = [
    { label: 'Shared Platform Services', link: '/platform-services' },
    { label: 'SLA Engine', link: '/platform-services/sla-engine' },
    { label: 'Breach Alerts' }
  ];
  protected readonly icons = { Bell, Calendar, Clock, EllipsisVertical, ExternalLink, Eye, LayoutGrid, List, Mail, RefreshCw, Save, Search, TriangleAlert, X };
  protected readonly services = BUSINESS_SERVICES;
  protected readonly priorities = ALERT_PRIORITIES;
  protected readonly statuses = ALERT_STATUSES;
  protected readonly detailTabs = DETAIL_TABS;
  protected readonly pageSizes = [5, 10, 25];
  protected readonly fmtLeft = fmtLeft;
  protected readonly initials = initials;
  protected readonly num = num;
  protected readonly priorityTone = priorityTone;
  protected readonly slaStatusTone = slaStatusTone;
  protected readonly exportOptions: ExportOption[] = [
    { key: 'alerts', label: 'Breach alerts (CSV)' },
    { key: 'trend', label: 'Breach trend (CSV)' },
    { key: 'notices', label: 'Recent notifications (CSV)' }
  ];

  protected readonly view = signal<SlaView | null>(null);
  protected readonly range = signal('7d');
  protected readonly refreshing = signal(false);

  // ===== Alerts =====
  protected readonly alerts = signal<BreachAlert[]>(buildAlerts());
  /** Date range chosen in the header (alerts, by breached-since time) */
  private readonly dateScope = inject(DateScopeService);
  /** Alerts breached in the header date range */
  protected readonly scoped = computed(() => this.dateScope.filter(this.alerts(), (a) => a.since));
  protected readonly notices = signal<BreachNotice[]>([...RECENT_NOTICES]);

  protected readonly kpis = computed<Kpi[]>(() => {
    const total = this.scoped().length;
    return [
      { label: 'Total Breaches', value: num(total), icon: TriangleAlert, tone: 'white', delta: BREACH_KPIS.delta, deltaGood: false },
      { label: 'At Risk (Potential)', value: num(BREACH_KPIS.atRisk), icon: Clock, tone: 'white' },
      { label: 'Within SLA', value: num(BREACH_KPIS.within), icon: CircleCheck, tone: 'white' },
      { label: 'Breach Rate', value: pct((total / TOTAL_RECORDS) * 100), icon: Target, tone: 'white' },
      { label: 'Avg. Resolution (Breached)', value: BREACH_KPIS.avgResolution, icon: Timer, tone: 'white' },
      { label: 'Change vs. Previous', value: BREACH_KPIS.change, icon: CircleArrowDown, tone: 'white', sub: 'resolution time vs. previous period' }
    ];
  });

  protected readonly serviceFilter = signal('All');
  protected readonly priorityFilter = signal('All');
  protected readonly statusFilter = signal('All');
  protected readonly search = signal('');
  protected readonly searchOpen = signal(false);
  protected readonly layout = signal<'list' | 'grid'>('list');
  protected readonly page = signal(1);
  protected readonly pageSize = signal(5);
  protected readonly checked = signal<string[]>(['BA-100478']);
  protected readonly selectedId = signal('BA-100478');
  protected readonly menuFor = signal<string | null>(null);

  constructor() {
    // New header date range: back to page 1, and untick alerts out of range
    effect(() => {
      this.dateScope.value();
      untracked(() => {
        this.page.set(1);
        const inScope = new Set(this.scoped().map((a) => a.id));
        this.checked.update((ids) => ids.filter((id) => inScope.has(id)));
      });
    });
  }

  protected readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const s = this.serviceFilter();
    const p = this.priorityFilter();
    const st = this.statusFilter();
    return this.scoped().filter(
      (a) =>
        (s === 'All' || a.service === s) &&
        (p === 'All' || a.priority === p) &&
        (st === 'All' || a.status === st) &&
        (!q || `${a.id} ${a.record} ${a.title} ${a.assignedTo}`.toLowerCase().includes(q))
    );
  });
  protected readonly pageCount = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  protected readonly pageRows = computed(() => this.filtered().slice((this.page() - 1) * this.pageSize(), this.page() * this.pageSize()));
  protected readonly pages = computed(() => pageList(this.page(), this.pageCount()));
  protected readonly showing = computed(() => {
    const n = this.filtered().length;
    if (!n) return 'Showing 0 of 0';
    return `Showing ${(this.page() - 1) * this.pageSize() + 1} – ${Math.min(n, this.page() * this.pageSize())} of ${n}`;
  });
  protected readonly allChecked = computed(() => this.pageRows().length > 0 && this.pageRows().every((a) => this.checked().includes(a.id)));

  setFilter(which: 'service' | 'priority' | 'status' | 'search', value: string): void {
    ({ service: this.serviceFilter, priority: this.priorityFilter, status: this.statusFilter, search: this.search })[which].set(value);
    this.page.set(1);
  }

  goTo(p: number | '…'): void {
    if (p !== '…') this.page.set(Math.min(Math.max(1, p), this.pageCount()));
  }

  setPageSize(size: number): void {
    this.pageSize.set(Number(size));
    this.page.set(1);
  }

  select(id: string): void {
    this.selectedId.set(id);
    const a = this.alerts().find((x) => x.id === id);
    this.descDraft.set(a?.description ?? '');
    this.descError.set('');
  }

  toggleCheck(id: string): void {
    this.checked.update((c) => (c.includes(id) ? c.filter((x) => x !== id) : [...c, id]));
    if (this.checked().includes(id)) this.select(id);
  }

  toggleAll(): void {
    const ids = this.pageRows().map((a) => a.id);
    this.checked.update((c) => (this.allChecked() ? c.filter((x) => !ids.includes(x)) : [...new Set([...c, ...ids])]));
  }

  setStatus(ids: string[], status: AlertStatus): void {
    this.alerts.update((list) => list.map((a) => (ids.includes(a.id) ? { ...a, status } : a)));
    this.menuFor.set(null);
    this.toast.show(`${ids.length === 1 ? ids[0] : ids.length + ' alerts'} marked ${status}`);
  }

  escalate(id: string): void {
    const a = this.alerts().find((x) => x.id === id);
    if (!a) return;
    const max = this.store.escalation().length;
    if (a.escalationLevel >= max) {
      this.menuFor.set(null);
      return this.toast.show(`${a.id} is already at the top escalation level`);
    }
    const level = a.escalationLevel + 1;
    this.alerts.update((list) => list.map((x) => (x.id === id ? { ...x, escalationLevel: level } : x)));
    this.notices.update((n) => [{ title: `SLA Escalated L${level} – ${a.record}`, time: dateTimeLabel(new Date(2026, 10, 27, 12, 30)) }, ...n]);
    this.menuFor.set(null);
    this.toast.show(`${a.id} escalated to level ${level} (${this.store.escalation()[level - 1]?.notify ?? ''})`);
  }

  // ===== Detail panel =====
  protected readonly selected = computed(() => this.alerts().find((a) => a.id === this.selectedId()) ?? null);
  protected readonly detailTab = signal<DetailTab>('details');
  protected readonly descDraft = signal(this.alerts()[0]?.description ?? '');
  protected readonly descError = signal('');

  saveDescription(): void {
    const a = this.selected();
    if (!a) return;
    if (!this.descDraft().trim()) return this.descError.set('Description is required');
    this.descError.set('');
    this.alerts.update((list) => list.map((x) => (x.id === a.id ? { ...x, description: this.descDraft().trim() } : x)));
    this.toast.show(`${a.id} updated`);
  }

  cancelDescription(): void {
    this.descDraft.set(this.selected()?.description ?? '');
    this.descError.set('');
  }

  /** Escalation matrix levels with how far this alert got */
  protected readonly escalationPath = computed(() => {
    const a = this.selected();
    return this.store.escalation().map((l) => ({ ...l, reached: !!a && l.level <= a.escalationLevel, after: a ? fmtDur(Math.round((a.targetMin * l.trigger) / 100)) : '' }));
  });

  protected readonly timeline = computed(() => {
    const a = this.selected();
    if (!a) return [];
    const breached = a.overBy > 0;
    return [
      { label: 'SLA clock started', note: `${a.record} logged, target: ${a.target}`, done: true },
      { label: 'Response target met', note: `Assigned to ${a.assignedTo}`, done: true },
      { label: 'At-risk warning sent', note: 'Level 1 – Team Lead notified', done: true },
      { label: breached ? `SLA breached (${fmtLeft(a.overBy)} over)` : `Breach expected in ${fmtLeft(a.overBy)}`, note: `Since ${a.since}`, done: breached },
      { label: `Status: ${a.status}`, note: a.status === 'Resolved' ? 'Breach closed' : 'Awaiting resolution', done: a.status === 'Resolved' }
    ];
  });

  // ===== Charts =====
  protected readonly trendSeries = [
    { name: 'Breaches', values: BREACH_TREND.breaches, color: RA_COLORS.violet, type: 'bar' as const },
    { name: 'Breach Rate', values: BREACH_TREND.rate, color: RA_COLORS.purple, type: 'line' as const, axis: 'right' as const }
  ];
  protected readonly trendLabels = BREACH_TREND.labels;
  protected readonly rateFmt = (v: number) => `${v.toFixed(1)}%`;
  protected readonly prioritySlices = computed(() => {
    const colors: Record<string, string> = { High: RA_COLORS.red, Medium: '#f5c542', Low: '#93c5fd' };
    return this.priorities.map((p) => ({ name: p, value: this.scoped().filter((a) => a.priority === p).length, color: colors[p] ?? RA_COLORS.grey }));
  });
  protected readonly share = (v: number) => pct((v / Math.max(1, this.scoped().length)) * 100);

  // ===== Header actions =====
  refresh(): void {
    this.refreshing.set(true);
    setTimeout(() => this.refreshing.set(false), 700);
    this.toast.show(`Breach alerts refreshed at ${dateTimeLabel()}`);
  }

  setRange(key: string): void {
    this.range.set(key);
    this.toast.show(`Showing ${rangeLabel(key)}`);
  }

  exportCsv(key: string): void {
    if (key === 'trend') {
      downloadCsv('sla-breach-trend', ['Date', 'Breaches', 'Breach Rate %'], BREACH_TREND.labels.map((l, i) => [l, BREACH_TREND.breaches[i] ?? 0, BREACH_TREND.rate[i] ?? 0]));
    } else if (key === 'notices') {
      downloadCsv('sla-breach-notifications', ['Notification', 'Time'], this.notices().map((n) => [n.title, n.time]));
    } else {
      downloadCsv(
        'sla-breach-alerts',
        ['Alert ID', 'SLA / Service', 'Title / Summary', 'Related Record', 'Breach By', 'Priority', 'Status', 'Breach Since', 'SLA Target', 'Assigned To'],
        this.filtered().map((a) => [a.id, a.service, a.title, a.record, (a.overBy > 0 ? '+' : '-') + fmtLeft(a.overBy), a.priority, a.status, a.since, a.target, a.assignedTo])
      );
    }
    this.toast.show('Export downloaded');
  }
}
