import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  ChartColumn, CircleCheck, Clock, EllipsisVertical, Hourglass, LucideAngularModule, MonitorCheck, Radio, RefreshCw, Search, Settings,
  ShieldAlert, Target, Timer, TriangleAlert, X
} from 'lucide-angular';
import { CartesianChart, DonutChart, Kpi, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, dateTimeLabel, downloadCsv, initials, num, pct } from '../../../kit';
import { ExportOption, SlaExport, SlaPriorityBars, SlaRange, SlaTabs, SlaView } from '../common/sla-common';
import {
  BUSINESS_SERVICES, COMPLIANCE_BY_PRIORITY, COMPLIANCE_TRENDS, OWNERS, PRIORITIES, RECORD_TYPES, SERVICE_OF,
  fmtLeft, pageList, priorityTone, rangeLabel, slaStatusTone
} from '../common/sla-common.data';
import { SlaConfig } from '../common/sla-config';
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

  protected readonly crumbs = [
    { label: 'Shared Platform Services', link: '/platform-services' },
    { label: 'SLA Engine', link: '/platform-services/sla-engine' },
    { label: 'Monitoring' }
  ];
  protected readonly icons = { ChartColumn, Clock, EllipsisVertical, MonitorCheck, Radio, RefreshCw, Search, Settings, ShieldAlert, Target, X };
  protected readonly types = RECORD_TYPES;
  protected readonly priorities = PRIORITIES;
  protected readonly owners = OWNERS;
  protected readonly aging = AGING;
  protected readonly agingMax = Math.max(...AGING.map((a) => a.value));
  protected readonly byPriority = COMPLIANCE_BY_PRIORITY;
  protected readonly fmtLeft = fmtLeft;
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
  protected readonly refreshing = signal(false);
  protected readonly refreshedAt = signal(dateTimeLabel(new Date(2026, 10, 27, 11, 50)));

  // ===== Live records =====
  protected readonly records = signal<LiveRecord[]>(buildLiveRecords());
  protected readonly counts = computed(() => {
    const c: Record<LiveStatus, number> = { 'Within SLA': 0, 'At Risk': 0, Breached: 0 };
    for (const r of this.records()) c[r.status]++;
    return c;
  });

  protected readonly kpis = computed<Kpi[]>(() => {
    const c = this.counts();
    return [
      { label: 'SLA Compliance', value: COMPLIANCE.value, icon: CircleCheck, tone: 'white', delta: COMPLIANCE.delta, deltaGood: true },
      { label: 'Within SLA', value: num(c['Within SLA']), icon: Target, tone: 'white' },
      { label: 'Breached', value: num(c.Breached), icon: TriangleAlert, tone: 'white' },
      { label: 'At Risk', value: num(c['At Risk']), icon: Hourglass, tone: 'white' },
      { label: 'Avg. Resolution Time', value: AVG_RESOLUTION.value, icon: Timer, tone: 'white', delta: AVG_RESOLUTION.delta, deltaGood: true },
      { label: 'SLA Met (Target)', value: SLA_TARGET, icon: ChartColumn, tone: 'white' }
    ];
  });

  // ===== Charts =====
  protected readonly trend = computed(() => COMPLIANCE_TRENDS[this.range()] ?? COMPLIANCE_TRENDS['7d']!);
  protected readonly trendSeries = computed(() => [{ name: 'SLA Compliance', values: this.trend().values, color: RA_COLORS.purple, type: 'line' as const, area: true }]);
  protected readonly latest = computed(() => this.trend().values.at(-1) ?? 0);
  protected readonly pctFmt = (v: number) => `${v}%`;
  protected readonly statusSlices = computed(() => {
    const c = this.counts();
    return [
      { name: 'Within SLA', value: c['Within SLA'], color: '#16a34a' },
      { name: 'Breached', value: c.Breached, color: RA_COLORS.red },
      { name: 'At Risk', value: c['At Risk'], color: '#f5c542' }
    ];
  });
  protected readonly total = computed(() => this.records().length);
  protected readonly share = (v: number) => pct((v / Math.max(1, this.total())) * 100);

  protected readonly byService = computed(() =>
    BUSINESS_SERVICES.map((service) => {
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
  protected readonly page = signal(1);
  protected readonly checked = signal<string[]>([]);
  protected readonly menuFor = signal<string | null>(null);

  protected readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const t = this.typeFilter();
    const p = this.priorityFilter();
    const s = this.statusFilter();
    return this.records().filter(
      (r) =>
        (t === 'All' || r.type === t) &&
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
  protected readonly allChecked = computed(() => this.pageRows().length > 0 && this.pageRows().every((r) => this.checked().includes(r.ref)));

  setFilter(which: 'type' | 'priority' | 'status' | 'search', value: string): void {
    ({ type: this.typeFilter, priority: this.priorityFilter, status: this.statusFilter, search: this.search })[which].set(value);
    this.page.set(1);
  }

  /** Clicking a donut legend row filters the table by that SLA status */
  filterStatus(status: string): void {
    this.setFilter('status', this.statusFilter() === status ? 'All' : status);
  }

  goTo(p: number | '…'): void {
    if (p === '…') return;
    this.page.set(Math.min(Math.max(1, p), this.pageCount()));
  }

  toggleCheck(ref: string): void {
    this.checked.update((c) => (c.includes(ref) ? c.filter((x) => x !== ref) : [...c, ref]));
  }

  toggleAll(): void {
    const refs = this.pageRows().map((r) => r.ref);
    this.checked.update((c) => (this.allChecked() ? c.filter((x) => !refs.includes(x)) : [...new Set([...c, ...refs])]));
  }

  escalate(refs: string[]): void {
    this.records.update((list) => list.map((r) => (refs.includes(r.ref) ? { ...r, escalated: true } : r)));
    this.menuFor.set(null);
    this.checked.set([]);
    this.toast.show(refs.length === 1 ? `${refs[0]} escalated to the service manager` : `${refs.length} records escalated`);
  }

  // ===== Detail drawer =====
  protected readonly detail = signal<LiveRecord | null>(null);
  protected readonly ownerDraft = signal('');

  open(r: LiveRecord): void {
    this.menuFor.set(null);
    this.detail.set(r);
    this.ownerDraft.set(r.owner);
  }

  saveOwner(): void {
    const d = this.detail();
    if (!d) return;
    if (!this.ownerDraft()) return this.toast.show('Select an owner');
    this.records.update((list) => list.map((r) => (r.ref === d.ref ? { ...r, owner: this.ownerDraft() } : r)));
    this.toast.show(`${d.ref} reassigned to ${this.ownerDraft()}`);
    this.detail.set(null);
  }

  // ===== Header actions =====
  refresh(): void {
    this.refreshing.set(true);
    setTimeout(() => this.refreshing.set(false), 700);
    this.refreshedAt.set(dateTimeLabel());
    this.toast.show('Live SLA data refreshed');
  }

  setRange(key: string): void {
    this.range.set(key);
    this.toast.show(`Showing ${rangeLabel(key)}`);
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
        this.filtered().map((r) => [r.ref, r.title, r.type, r.priority, (r.status === 'Breached' ? '-' : '') + fmtLeft(r.minutesLeft), r.status, r.owner, r.asset, r.opened])
      );
    }
    this.toast.show('Export downloaded');
  }

}
