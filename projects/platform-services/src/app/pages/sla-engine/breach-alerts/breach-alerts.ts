import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService } from 'shared-ui';
import {
  Bell, Calendar, CircleArrowDown, CircleCheck, Clock, EllipsisVertical, ExternalLink, Eye, LayoutGrid, List, LucideAngularModule,
  Mail, RefreshCw, Save, Search, Target, Timer, TriangleAlert, X
} from 'lucide-angular';
import { CartesianChart, DonutChart, Kpi, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, dateTimeLabel, downloadCsv, initials, num, pct } from '../../../kit';
import { ExportOption, SlaExport, SlaRange, SlaTabs, SlaView } from '../common/sla-common';
import { batchText } from '../../../shared/platform-api';
import { nextStatuses, timelineFromApi, trendLabels } from '../common/sla-api';
import { SlaPriority, TOTAL_RECORDS, changeText, fmtDur, fmtLeft, hoursText, pageList, percentText, priorityTone, slaStatusTone } from '../common/sla-common.data';
import { SlaConfig } from '../common/sla-config';
import { LIST_LIMIT, SlaStore } from '../common/sla-store';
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
  protected readonly store = inject(SlaStore);

  protected readonly crumbs = [
    { label: 'Shared Platform Services', link: '/platform-services' },
    { label: 'SLA Engine', link: '/platform-services/sla-engine' },
    { label: 'Breach Alerts' }
  ];
  protected readonly icons = { Bell, Calendar, Clock, EllipsisVertical, ExternalLink, Eye, LayoutGrid, List, Mail, RefreshCw, Save, Search, TriangleAlert, X };
  protected readonly services = this.store.services;
  protected readonly priorities = computed<SlaPriority[]>(() => (this.store.api ? this.store.priorities() : ALERT_PRIORITIES));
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
  protected readonly alerts = this.store.api ? this.store.alerts : signal<BreachAlert[]>(buildAlerts());
  protected readonly cut = computed(() => this.store.api && this.alerts().length >= LIST_LIMIT);
  protected readonly limit = LIST_LIMIT;
  /** Date range chosen in the header (alerts, by breached-since time) */
  private readonly dateScope = inject(DateScopeService);
  /** Alerts breached in the header date range */
  protected readonly scoped = computed(() => this.dateScope.filter(this.alerts(), (a) => a.since));
  protected readonly notices = this.store.api ? this.store.notices : signal<BreachNotice[]>([...RECENT_NOTICES]);

  protected readonly kpis = computed<Kpi[]>(() => {
    if (this.store.api) {
      const now = this.store.overview()?.status;
      const before = this.store.overview()?.previous;
      const breaches = changeText(now?.breached, before?.breached, '%');
      return [
        { label: 'Total Breaches', value: num(now?.breached ?? 0), icon: TriangleAlert, tone: 'white', delta: breaches, deltaGood: !breaches?.startsWith('+') || breaches === '+0%' },
        { label: 'At Risk (Potential)', value: num(now?.atRisk ?? 0), icon: Clock, tone: 'white' },
        { label: 'Within SLA', value: num(now?.withinSla ?? 0), icon: CircleCheck, tone: 'white' },
        { label: 'Breach Rate', value: percentText(now?.breachedPercent), icon: Target, tone: 'white' },
        { label: 'Avg. Resolution (Breached)', value: hoursText(now?.averageBreachedResolutionHours), icon: Timer, tone: 'white' },
        {
          label: 'Change vs. Previous', value: changeText(now?.averageBreachedResolutionHours, before?.averageBreachedResolutionHours, '%') ?? '—', icon: CircleArrowDown, tone: 'white',
          sub: 'resolution time vs. previous period'
        }
      ];
    }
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
  private readonly pageNo = signal(1);
  protected readonly page = computed(() => Math.min(this.pageNo(), this.pageCount()));
  protected readonly pageSize = signal(5);
  private readonly ticked = signal<string[]>(this.store.api ? [] : ['BA-100478']);
  protected readonly checked = computed(() => this.ticked().filter((id) => this.alerts().some((a) => a.id === id)));
  private readonly picked = signal<string | null>(null);
  protected readonly selected = computed(() => this.alerts().find((a) => a.id === this.picked()) ?? this.scoped()[0] ?? null);
  protected readonly selectedId = computed(() => this.selected()?.id ?? null);
  protected readonly menuFor = signal<string | null>(null);

  constructor() {
    this.store.open(['breaches'], this.range());
    // Timeline and related records of the selected alert, again whenever the alerts are read again
    effect(() => {
      const a = this.selected();
      if (!a) return;
      untracked(() => {
        this.statusDraft.set(a.status);
        if (this.store.api) this.store.loadAlert(a.id);
      });
    });
    // New header date range: back to page 1, and untick alerts out of range
    effect(() => {
      this.dateScope.value();
      untracked(() => {
        this.pageNo.set(1);
        const inScope = new Set(this.scoped().map((a) => a.id));
        this.ticked.update((ids) => ids.filter((id) => inScope.has(id)));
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
        (!q || `${a.no} ${a.record} ${a.title} ${a.assignedTo}`.toLowerCase().includes(q))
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
    this.pageNo.set(1);
  }

  goTo(p: number | '…'): void {
    if (p !== '…') this.pageNo.set(Math.min(Math.max(1, p), this.pageCount()));
  }

  setPageSize(size: number): void {
    this.pageSize.set(Number(size));
    this.pageNo.set(1);
  }

  select(id: string): void {
    this.picked.set(id);
    this.cancelDescription();
  }

  editDescription(id: string, text: string): void {
    this.picked.set(id);
    this.descEdit.set({ id, text });
    this.descError.set('');
  }

  clearChecked(): void {
    this.ticked.set([]);
  }

  toggleCheck(id: string): void {
    this.ticked.update((c) => (c.includes(id) ? c.filter((x) => x !== id) : [...c, id]));
    if (this.checked().includes(id)) this.select(id);
  }

  toggleAll(): void {
    const ids = this.pageRows().map((a) => a.id);
    this.ticked.update((c) => (this.allChecked() ? c.filter((x) => !ids.includes(x)) : [...new Set([...c, ...ids])]));
  }

  /** Alerts waiting for "How was it resolved?" (the server keeps the answer) */
  protected readonly resolving = signal<string[] | null>(null);
  protected readonly remarks = signal('');
  protected readonly remarksError = signal('');
  /** The status select: goes back to the alert's status when a change is refused or cancelled */
  protected readonly statusDraft = signal<AlertStatus>('Open');

  /** Statuses an alert can be given */
  protected statusChoices(a: BreachAlert): AlertStatus[] {
    return this.store.api ? nextStatuses(a.status) : this.statuses;
  }

  setStatus(ids: string[], status: AlertStatus): void {
    this.menuFor.set(null);
    this.statusDraft.set(status);
    if (this.store.api && status === 'Resolved') {
      this.remarks.set('');
      this.remarksError.set('');
      return this.resolving.set(ids);
    }
    this.applyStatus(ids, status);
  }

  confirmResolve(): void {
    if (!this.remarks().trim()) return this.remarksError.set('Say how it was resolved');
    this.applyStatus(this.resolving() ?? [], 'Resolved', this.remarks().trim());
  }

  cancelResolve(): void {
    this.resolving.set(null);
    this.statusDraft.set(this.selected()?.status ?? 'Open');
  }

  private applyStatus(ids: string[], status: AlertStatus, remarks?: string): void {
    const rows = this.alerts().filter((a) => ids.includes(a.id));
    if (this.store.api) {
      return this.store.updateAlerts(rows, { status, remarks }, (refused) => {
        if (refused.length < rows.length) this.resolving.set(null);
        this.toast.show(refused.length && rows.length === 1 ? refused[0]! : refused.length ? batchText(rows.length, refused, `alerts marked ${status}`)
          : `${rows.length === 1 ? rows[0]!.no : rows.length + ' alerts'} marked ${status}`);
      });
    }
    this.alerts.update((list) => list.map((a) => (ids.includes(a.id) ? { ...a, status } : a)));
    this.toast.show(`${rows.length === 1 ? rows[0]!.no : rows.length + ' alerts'} marked ${status}`);
  }

  escalate(id: string): void {
    const a = this.alerts().find((x) => x.id === id);
    if (!a) return;
    if (this.store.api) {
      this.menuFor.set(null);
      return this.store.escalateAlert(id, (l) => this.toast.show(`${a.no} escalated to level ${l.level} (${l.notify})`));
    }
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
  protected readonly detailTab = signal<DetailTab>('details');
  /** Unsaved description (null: not changed) */
  private readonly descEdit = signal<{ id: string; text: string } | null>(null);
  protected readonly descDraft = computed(() => {
    const edit = this.descEdit();
    return edit && edit.id === this.selectedId() ? edit.text : this.selected()?.description ?? '';
  });
  protected readonly descError = signal('');

  saveDescription(): void {
    const a = this.selected();
    if (!a) return;
    if (!this.descDraft().trim()) return this.descError.set('Description is required');
    this.descError.set('');
    const description = this.descDraft().trim();
    if (this.store.api) {
      return this.store.updateAlerts([a], { description }, (refused) => {
        if (!refused.length && this.selectedId() === a.id) this.descEdit.set(null);
        this.toast.show(refused[0] ?? `${a.no} updated`);
      });
    }
    this.alerts.update((list) => list.map((x) => (x.id === a.id ? { ...x, description } : x)));
    this.descEdit.set(null);
    this.toast.show(`${a.no} updated`);
  }

  // ===== Exclude from compliance / reinstate (api mode) =====
  protected readonly excludeReason = signal('');
  protected readonly excludeError = signal('');

  toggleExcluded(): void {
    const a = this.selected();
    if (!a) return;
    const reason = this.excludeReason().trim();
    if (!a.excluded && !reason) return this.excludeError.set('Say why the breach does not count');
    if (reason.length > 1000) return this.excludeError.set('At most 1000 characters');
    this.excludeError.set('');
    const done = () => {
      this.excludeReason.set('');
      this.toast.show(a.excluded ? `${a.no} counts towards compliance again` : `${a.no} excluded from compliance`);
    };
    if (a.excluded) this.store.reinstateAlert(a, reason, done);
    else this.store.excludeAlert(a, reason, done);
  }

  cancelDescription(): void {
    this.descEdit.set(null);
    this.descError.set('');
  }

  /** Escalation matrix levels with how far this alert got */
  protected readonly escalationPath = computed(() => {
    const a = this.selected();
    return this.store.escalation().map((l) => ({ ...l, reached: !!a && l.level <= a.escalationLevel, after: a ? fmtDur(Math.round((a.targetMin * l.trigger) / 100)) : '' }));
  });

  /** The server's details of the selected alert, once read */
  protected readonly detail = computed(() => {
    const d = this.store.alertDetail();
    return d && d.id === this.selectedId() ? d.data : null;
  });
  protected readonly related = computed(() => {
    const a = this.selected();
    if (!a) return [];
    if (!this.store.api) {
      return [
        { ref: a.record, type: 'Source record', status: a.status === 'Resolved' ? 'Closed' : 'Open' },
        { ref: `WO-${a.record.replace('-', '').slice(-6)}`, type: 'Work Order', status: 'In Progress' }, { ref: a.no, type: 'Breach Alert', status: a.status }
      ];
    }
    const d = this.detail();
    return d ? [
      { ref: a.record, type: d.details.recordType, status: d.tracker?.slaStatus ?? '—' }, ...(d.tracker ? [{ ref: d.tracker.number, type: 'SLA Clock', status: d.tracker.status }] : []),
      { ref: a.no, type: 'Breach Alert', status: a.status }, ...d.relatedRecords.otherAlerts.map((o) => ({ ref: o.number, type: 'Breach Alert', status: o.boardStatus }))
    ] : [];
  });

  protected readonly timeline = computed(() => {
    const a = this.selected();
    if (!a) return [];
    if (this.store.api) return this.detail() ? timelineFromApi(this.detail()!) : [];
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
  protected readonly trend = computed(() => {
    if (!this.store.api) return BREACH_TREND;
    const points = this.store.overview()?.trend ?? [];
    return { labels: trendLabels(points), breaches: points.map((p) => p.breached), rate: points.map((p) => (p.total ? +((p.breached / p.total) * 100).toFixed(1) : 0)) };
  });
  protected readonly trendSeries = computed(() => [
    { name: 'Breaches', values: this.trend().breaches, color: RA_COLORS.violet, type: 'bar' as const },
    { name: 'Breach Rate', values: this.trend().rate, color: RA_COLORS.purple, type: 'line' as const, axis: 'right' as const }
  ]);
  protected readonly rateFmt = (v: number) => `${v.toFixed(1)}%`;
  protected readonly prioritySlices = computed(() => {
    const colors: Record<string, string> = { Critical: '#991b1b', High: RA_COLORS.red, Medium: '#f5c542', Normal: '#c4b5fd', Low: '#93c5fd' };
    if (this.store.api) {
      return (this.store.overview()?.byPriority ?? []).filter((p) => p.breached).map((p) => ({ name: p.label, value: p.breached, color: colors[p.label] ?? RA_COLORS.grey }));
    }
    return this.priorities().map((p) => ({ name: p, value: this.scoped().filter((a) => a.priority === p).length, color: colors[p] ?? RA_COLORS.grey }));
  });
  protected readonly breachTotal = computed(() => (this.store.api ? this.store.overview()?.status.breached ?? 0 : this.scoped().length));
  protected readonly share = (v: number) => pct((v / Math.max(1, this.breachTotal())) * 100);

  // ===== Header actions =====
  refresh(): void {
    this.refreshing.set(true);
    setTimeout(() => this.refreshing.set(false), 700);
    const done = () => this.toast.show(`Breach alerts refreshed at ${dateTimeLabel()}`);
    if (this.store.api) this.store.refresh(done);
    else done();
  }

  setRange(key: string): void {
    this.range.set(key);
    if (this.store.api) this.store.setRange(key);
    this.toast.show(`Showing ${this.store.ranges.find((r) => r.key === key)?.label ?? key}`);
  }

  exportCsv(key: string): void {
    if (key === 'trend') {
      downloadCsv('sla-breach-trend', ['Date', 'Breaches', 'Breach Rate %'], this.trend().labels.map((l, i) => [l, this.trend().breaches[i] ?? 0, this.trend().rate[i] ?? 0]));
    } else if (key === 'notices') {
      downloadCsv('sla-breach-notifications', ['Notification', 'Time'], this.notices().map((n) => [n.title, n.time]));
    } else {
      downloadCsv(
        'sla-breach-alerts',
        ['Alert ID', 'SLA / Service', 'Title / Summary', 'Related Record', 'Breach By', 'Priority', 'Status', 'Breach Since', 'SLA Target', 'Assigned To'],
        this.filtered().map((a) => [a.no, a.service, a.title, a.record, (a.overBy > 0 ? '+' : '-') + fmtLeft(a.overBy), a.priority, a.status, a.since, a.target, a.assignedTo])
      );
    }
    this.toast.show('Export downloaded');
  }
}
