import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  ChartColumn, CircleCheck, Clock, EllipsisVertical, Hourglass, LucideAngularModule, MonitorCheck, Radio, RefreshCw, Search, Settings,
  ShieldAlert, Target, Timer, TriangleAlert, X
} from 'lucide-angular';
import { CartesianChart, DonutChart, Kpi, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, dateTimeLabel, downloadCsv, initials, num, pct } from '../../../kit';
import { ExportOption, SlaExport, SlaPriorityBars, SlaRange, SlaTabs, SlaView } from '../common/sla-common';
import {
  BUSINESS_SERVICES, COMPLIANCE_BY_PRIORITY, COMPLIANCE_TRENDS, RECORD_TYPES, SERVICE_OF, changeText, fmtLeft, hoursText, pageList, percentMin, percentText, priorityTone, slaStatusTone
} from '../common/sla-common.data';
import { batchText } from '../../../shared/platform-api';
import { SlaConfig } from '../common/sla-config';
import { LIST_LIMIT, SlaStore, TrackerAction } from '../common/sla-store';
import { AGING, AVG_RESOLUTION, COMPLIANCE, LiveRecord, LiveStatus, SERVICE_COMPLIANCE, SLA_TARGET, buildLiveRecords } from './monitoring.data';

const PAGE_SIZE = 5;

@Component({
  selector: 'sps-sla-monitoring',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, CartesianChart, DonutChart, SlaTabs, SlaRange, SlaExport, SlaPriorityBars, SlaConfig],
  templateUrl: './monitoring.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../common/sla-common.css', './monitoring.css']
})
export class MonitoringPage {
  private readonly toast = inject(Toast);
  protected readonly store = inject(SlaStore);

  protected readonly crumbs = [
    { label: 'Shared Platform Services', link: '/platform-services' },
    { label: 'SLA Engine', link: '/platform-services/sla-engine' },
    { label: 'Monitoring' }
  ];
  protected readonly icons = { ChartColumn, Clock, EllipsisVertical, MonitorCheck, Radio, RefreshCw, Search, Settings, ShieldAlert, Target, X };
  /** "All Services" filter: business services from the server, record types in the sample data */
  protected readonly types = computed<string[]>(() => (this.store.api ? [...new Set([...this.store.services(), ...this.records().map((r) => r.service)])] : RECORD_TYPES));
  protected readonly priorities = this.store.priorities;
  protected readonly owners = this.store.people;
  protected readonly aging = computed(() => (this.store.api
    ? (this.store.overview()?.aging ?? []).map((a, i) => ({ label: a.bucket, value: a.count, color: AGING[i % AGING.length]!.color })) : AGING));
  protected readonly agingMax = computed(() => Math.max(1, ...this.aging().map((a) => a.value)));
  protected readonly byPriority = computed<{ priority: string; value: number }[]>(() => (this.store.api
    ? (this.store.overview()?.byPriority ?? []).map((p) => ({ priority: p.label, value: p.compliancePercent ?? 0 })) : COMPLIANCE_BY_PRIORITY));
  protected readonly initials = initials;
  protected readonly num = num;
  protected readonly priorityTone = priorityTone;
  protected readonly slaStatusTone = slaStatusTone;
  protected readonly exportOptions: ExportOption[] = [
    { key: 'live', label: 'Active SLA list (CSV)' },
    { key: 'service', label: 'SLA by business service (CSV)' },
    { key: 'trend', label: 'Compliance trend (CSV)' }
  ];

  protected readonly view = signal<SlaView | null>(null);
  protected readonly range = signal('7d');
  /** The live list shows the server's first records only */
  protected readonly cut = computed(() => this.store.api && this.records().length >= LIST_LIMIT);
  protected readonly limit = LIST_LIMIT;
  protected readonly refreshing = signal(false);
  protected readonly refreshedAt = signal(dateTimeLabel(new Date()));

  // ===== Live records =====
  protected readonly records = this.store.api ? this.store.live : signal<LiveRecord[]>(buildLiveRecords());
  /** Records of the period by status */
  protected readonly counts = computed(() => {
    const c: Record<LiveStatus, number> = { 'Within SLA': 0, 'At Risk': 0, Breached: 0 };
    const s = this.store.overview()?.status;
    if (this.store.api) return s ? { 'Within SLA': s.withinSla, 'At Risk': s.atRisk, Breached: s.breached } : c;
    for (const r of this.records()) c[r.status]++;
    return c;
  });

  protected readonly kpis = computed<Kpi[]>(() => {
    const c = this.counts();
    const now = this.store.overview()?.status;
    const before = this.store.overview()?.previous;
    const delta = this.store.api ? changeText(now?.compliancePercent, before?.compliancePercent, 'pts') : COMPLIANCE.delta;
    const time = this.store.api ? changeText(now?.averageResolutionHours, before?.averageResolutionHours, '%') : AVG_RESOLUTION.delta;
    return [
      { label: 'SLA Compliance', value: this.store.api ? percentText(now?.compliancePercent) : COMPLIANCE.value, icon: CircleCheck, tone: 'white', delta, deltaGood: !delta?.startsWith('-') },
      { label: 'Within SLA', value: num(c['Within SLA']), icon: Target, tone: 'white' },
      { label: 'Breached', value: num(c.Breached), icon: TriangleAlert, tone: 'white' },
      { label: 'At Risk', value: num(c['At Risk']), icon: Hourglass, tone: 'white' },
      { label: 'Avg. Resolution Time', value: this.store.api ? hoursText(now?.averageResolutionHours) : AVG_RESOLUTION.value, icon: Timer, tone: 'white', delta: time, deltaGood: !time?.startsWith('+') },
      { label: 'SLA Met (Target)', value: this.store.api ? `≥ ${this.store.complianceTarget()}%` : SLA_TARGET, icon: ChartColumn, tone: 'white' }
    ];
  });

  // ===== Charts =====
  protected readonly trend = computed(() => (this.store.api ? this.store.complianceTrend() : COMPLIANCE_TRENDS[this.range()] ?? COMPLIANCE_TRENDS['7d']!));
  protected readonly trendMin = computed(() => percentMin(this.trend().values));
  protected readonly trendSeries = computed(() => [{ name: 'SLA Compliance', values: this.trend().values, color: RA_COLORS.purple, type: 'line' as const, area: true }]);
  protected readonly latest = computed(() => percentText(this.trend().values.at(-1)));
  protected readonly pctFmt = (v: number) => `${v}%`;
  protected readonly statusSlices = computed(() => {
    const c = this.counts();
    return [
      { name: 'Within SLA', value: c['Within SLA'], color: '#16a34a' },
      { name: 'Breached', value: c.Breached, color: RA_COLORS.red },
      { name: 'At Risk', value: c['At Risk'], color: '#f5c542' }
    ];
  });
  protected readonly total = computed(() => (this.store.api ? this.store.overview()?.status.total ?? 0 : this.records().length));
  protected readonly share = (v: number) => pct((v / Math.max(1, this.total())) * 100);

  protected readonly byService = computed<{ service: string; type: string; compliance: number; total: number; breached: number }[]>(() => this.store.api
    ? (this.store.overview()?.byBusinessService ?? []).map((s) => ({ service: s.label, type: s.label, compliance: s.compliancePercent ?? 0, total: s.total, breached: s.breached }))
    : BUSINESS_SERVICES.map((service) => {
      const rows = this.records().filter((r) => r.service === service);
      const type = RECORD_TYPES.find((t) => SERVICE_OF[t] === service) ?? 'Incident';
      return { service, type, compliance: SERVICE_COMPLIANCE[service] ?? 0, total: rows.length, breached: rows.filter((r) => r.status === 'Breached').length };
    })
  );

  // ===== Table =====
  protected readonly typeFilter = signal('All');
  protected readonly priorityFilter = signal('All');
  protected readonly statusFilter = signal('All');
  protected readonly search = signal('');
  private readonly pageNo = signal(1);
  protected readonly page = computed(() => Math.min(this.pageNo(), this.pageCount()));
  private readonly ticked = signal<string[]>([]);
  protected readonly checked = computed(() => this.ticked().filter((id) => this.records().some((r) => r.id === id)));
  protected readonly menuFor = signal<string | null>(null);

  protected readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const t = this.typeFilter();
    const p = this.priorityFilter();
    const s = this.statusFilter();
    return this.records().filter(
      (r) =>
        (t === 'All' || (this.store.api ? r.service : r.type) === t) &&
        (p === 'All' || r.priority === p) &&
        (s === 'All' || r.status === s) &&
        (!q || `${r.ref} ${r.title} ${r.asset} ${r.owner}`.toLowerCase().includes(q))
    );
  });
  protected readonly pageCount = computed(() => Math.max(1, Math.ceil(this.filtered().length / PAGE_SIZE)));
  protected readonly pageRows = computed(() => this.filtered().slice((this.page() - 1) * PAGE_SIZE, this.page() * PAGE_SIZE));
  protected readonly pages = computed(() => pageList(this.page(), this.pageCount()));
  protected readonly showing = computed(() => {
    const n = this.filtered().length;
    if (!n) return 'Showing 0 of 0';
    return `Showing ${num((this.page() - 1) * PAGE_SIZE + 1)} – ${num(Math.min(n, this.page() * PAGE_SIZE))} of ${num(n)}`;
  });
  protected readonly allChecked = computed(() => this.pageRows().length > 0 && this.pageRows().every((r) => this.checked().includes(r.id)));

  setFilter(which: 'type' | 'priority' | 'status' | 'search', value: string): void {
    ({ type: this.typeFilter, priority: this.priorityFilter, status: this.statusFilter, search: this.search })[which].set(value);
    this.pageNo.set(1);
  }

  /** Clicking a donut legend row filters the table by that SLA status */
  filterStatus(status: string): void {
    this.setFilter('status', this.statusFilter() === status ? 'All' : status);
  }

  goTo(p: number | '…'): void {
    if (p === '…') return;
    this.pageNo.set(Math.min(Math.max(1, p), this.pageCount()));
  }

  clearChecked(): void {
    this.ticked.set([]);
  }

  toggleCheck(id: string): void {
    this.ticked.update((c) => (c.includes(id) ? c.filter((x) => x !== id) : [...c, id]));
  }

  toggleAll(): void {
    const ids = this.pageRows().map((r) => r.id);
    this.ticked.update((c) => (this.allChecked() ? c.filter((x) => !ids.includes(x)) : [...new Set([...c, ...ids])]));
  }

  escalate(ids: string[]): void {
    this.menuFor.set(null);
    const rows = this.records().filter((r) => ids.includes(r.id));
    if (this.store.api) {
      return this.store.escalateRecords(rows, (refused) => {
        this.clearChecked();
        this.detail.set(null);
        this.toast.show(refused.length && rows.length === 1 ? refused[0]! : batchText(rows.length, refused, rows.length === 1 ? 'record escalated to the next level' : 'records escalated'));
      });
    }
    this.records.update((list) => list.map((r) => (ids.includes(r.id) ? { ...r, escalated: true } : r)));
    this.clearChecked();
    this.detail.set(null);
    this.toast.show(rows.length === 1 ? `${rows[0]!.ref} escalated to the service manager` : `${rows.length} records escalated`);
  }

  /** "12 min"; from the server "12 min over" once overdue */
  protected timeLeft(r: LiveRecord): string {
    if (r.minutesLeft === null) return '—';
    return fmtLeft(r.minutesLeft) + (this.store.api && r.minutesLeft < 0 ? ' over' : '') + (r.paused ? ' (paused)' : '');
  }

  // ===== Detail drawer =====
  protected readonly detail = signal<LiveRecord | null>(null);
  protected readonly ownerDraft = signal('');

  open(r: LiveRecord): void {
    this.menuFor.set(null);
    this.detail.set(r);
    this.clockReason.set('');
    this.ownerDraft.set(this.owners().some((o) => o.key === r.ownerKey) ? r.ownerKey : '');
  }

  saveOwner(): void {
    const d = this.detail();
    if (!d) return;
    if (!this.ownerDraft()) return this.toast.show('Select an owner');
    const owner = this.owners().find((o) => o.key === this.ownerDraft())!;
    if (owner.key === d.ownerKey) return this.detail.set(null);
    const done = () => { this.toast.show(`${d.ref} reassigned to ${owner.name}`); this.detail.set(null); };
    if (this.store.api) return this.store.reassign(d, owner.key, done);
    this.records.update((list) => list.map((r) => (r.id === d.id ? { ...r, owner: owner.name, ownerKey: owner.key } : r)));
    done();
  }

  // ===== SLA clock (api mode): pause / resume, targets met, complete, cancel =====
  protected readonly clockReason = signal('');
  private static readonly CLOCK_DONE: Record<TrackerAction, string> = {
    pause: 'SLA clock paused', resume: 'SLA clock resumed', meet: 'running targets marked met', complete: 'SLA completed', cancel: 'SLA cancelled'
  };

  clockAction(action: TrackerAction): void {
    const d = this.detail();
    if (!d) return;
    if ((action === 'pause' || action === 'cancel') && !this.clockReason().trim()) return this.toast.show('Enter a reason first');
    this.store.trackerAction(d, action, this.clockReason(), () => {
      this.toast.show(`${d.ref}: ${MonitoringPage.CLOCK_DONE[action]}`);
      this.clockReason.set('');
      this.detail.set(null);
    });
  }

  constructor() {
    this.store.open(['live'], this.range());
  }

  // ===== Header actions =====
  refresh(): void {
    this.refreshing.set(true);
    setTimeout(() => this.refreshing.set(false), 700);
    const done = () => { this.refreshedAt.set(dateTimeLabel()); this.toast.show('Live SLA data refreshed'); };
    if (this.store.api) this.store.refresh(done);
    else done();
  }

  setRange(key: string): void {
    this.range.set(key);
    if (this.store.api) this.store.setRange(key);
    this.toast.show(`Showing ${this.store.ranges.find((r) => r.key === key)?.label ?? key}`);
  }

  exportCsv(key: string): void {
    if (key === 'service') {
      downloadCsv('sla-by-business-service', ['Business Service', 'Compliance %', 'Total', 'Breached'], this.byService().map((s) => [s.service, s.compliance, s.total, s.breached]));
    } else if (key === 'trend') {
      const t = this.trend();
      downloadCsv('sla-compliance-trend', ['Period', 'Compliance %'], t.labels.map((l, i) => [l, t.values[i] ?? '']));
    } else {
      downloadCsv(
        'sla-active-monitoring',
        ['Ref. No.', 'Title / Summary', 'Service', 'Priority', 'SLA Time Left', 'SLA Status', 'Owner', 'Asset', 'Opened'],
        this.filtered().map((r) => [r.ref, r.title, r.type, r.priority, this.store.api ? this.timeLeft(r) : (r.status === 'Breached' ? '-' : '') + this.timeLeft(r), r.status, r.owner, r.asset, r.opened])
      );
    }
    this.toast.show('Export downloaded');
  }

}
