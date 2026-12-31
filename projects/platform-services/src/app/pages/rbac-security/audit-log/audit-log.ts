import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService } from 'shared-ui';
import {
  ArrowUp, ArrowUpDown, Calendar, ChartColumn, ChevronDown, ChevronLeft, ChevronRight, CircleAlert, CircleCheck, CircleX, ClipboardList, Cog,
  Download, EllipsisVertical, FileClock, KeyRound, Laptop, Lock, LucideAngularModule, Search, Settings, ShieldCheck, ShieldUser, TriangleAlert,
  User, X
} from 'lucide-angular';
import { ChartSlice, DonutChart, Kpi, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, downloadCsv, num } from '../../../kit';
import { RbacExtra, RbacTab, RbacTabs, isInPageTab } from '../rbac-common';
import { AUDIT_LOGS, AuditEntry, AuditResult, auditTime, pageList } from '../rbac-common.data';
import {
  AUDIT_KPIS, LOG_AS_OF, LOG_INSIGHTS, LOG_PAGE_SIZE, RETENTION, RETENTION_DAYS, RetentionPolicy, SECURITY_EVENTS, SecurityEventKey, TIME_RANGES,
  TOP_ACTIVITIES
} from './audit-log.data';
import { ApiAuditRow, ApiPage, RbacStore, toEntry, when, words } from '../rbac-store';
import { rangeParams } from '../../iot-engine/iot-store';

type SortKey = 'at' | 'user' | 'action' | 'ip' | 'result';

/* What the server answers (api mode) */
interface ApiTiles { totalLogEntries: number; successfulEvents: number; successfulPercent: number; failedOrDenied: number; failedOrDeniedPercent: number; uniqueUsers: number; adminActions: number; securityEvents: number }
interface ApiInsights {
  total: number; success: number; failed: number; successPercent: number | null; changePercent: number | null;
  topActivities: { action: string; count: number; percent: number }[]; securityEvents: { key: SecurityEventKey; count: number }[];
}
interface ApiRetention { enabled: boolean; retentionDays: number; minimumDays: number; archiveEnabled: boolean; archiveAfterDays: number; lastAppliedAt: string | null; archived: number }
const SORTS: Record<SortKey, string> = { at: 'at', user: 'actor', action: 'action', ip: 'ip_address', result: 'outcome' };
const same = (list: string[]) => list.map((v) => ({ value: v, name: v }));

@Component({
  selector: 'sps-rbac-security-audit-log',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, DonutChart, RbacTabs, RbacExtra],
  templateUrl: './audit-log.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../rbac-common.css', './audit-log.css'],
  host: { '(document:click)': 'closeMenus()' }
})
export class AuditLogPage {
  private readonly toast = inject(Toast);
  protected readonly store = inject(RbacStore);
  protected readonly api = this.store.api;
  /** Date range chosen in the header (by log time); intersects the page's own time range */
  private readonly dateScope = inject(DateScopeService);
  protected readonly I = {
    ShieldUser, ClipboardList, Download, ChevronDown, Settings, Search, Calendar, ArrowUpDown, EllipsisVertical, CircleCheck, CircleX, User, Cog,
    FileClock, ChevronLeft, ChevronRight, ChartColumn, ArrowUp, ShieldCheck, X
  };
  protected readonly eventIcons: Record<SecurityEventKey, typeof TriangleAlert> = { failed: TriangleAlert, denied: Lock, privilege: KeyRound, device: Laptop };
  protected readonly crumbs = [
    { label: 'Shared Platform Services', link: '/platform-services' },
    { label: 'RBAC & Security', link: '/platform-services/rbac-security' },
    { label: 'Audit Logs' }
  ];

  protected readonly tab = signal<RbacTab>('audit-logs');
  protected readonly inPageTab = computed(() => {
    const t = this.tab();
    return isInPageTab(t) ? t : null;
  });

  private readonly tiles = signal<ApiTiles | null>(null);
  private readonly found = signal<ApiInsights | null>(null);
  private readonly options = signal<{ actions: string[]; areas: string[]; archived: number }>({ actions: [], areas: [], archived: 0 });
  protected readonly kpis = computed<Kpi[]>(() => {
    if (!this.api) return this.sampleKpis;
    const t = this.tiles();
    const values = [t?.totalLogEntries, t?.successfulEvents, t?.failedOrDenied, t?.uniqueUsers, t?.adminActions, t?.securityEvents];
    const shares = [undefined, t?.successfulPercent, t?.failedOrDeniedPercent];
    return this.sampleKpis.map(({ suffix: _, ...k }, i) => ({
      ...k, value: values[i] === undefined ? '—' : num(values[i]), ...(t?.totalLogEntries && shares[i] !== undefined ? { suffix: `(${shares[i]}%)` } : {})
    }));
  });
  private readonly sampleKpis: Kpi[] = [
    { label: 'Total Log Entries', value: num(AUDIT_KPIS.total), icon: ClipboardList, tone: 'purple' },
    { label: 'Successful Events', value: num(AUDIT_KPIS.success), suffix: `(${AUDIT_KPIS.successPct})`, icon: CircleCheck, tone: 'green' },
    { label: 'Failed / Denied Events', value: num(AUDIT_KPIS.failed), suffix: `(${AUDIT_KPIS.failedPct})`, icon: CircleAlert, tone: 'red' },
    { label: 'Unique Users', value: num(AUDIT_KPIS.uniqueUsers), icon: User, tone: 'purple' },
    { label: 'Admin Actions', value: num(AUDIT_KPIS.adminActions), icon: Cog, tone: 'purple' },
    { label: 'Security Events', value: num(AUDIT_KPIS.securityEvents), icon: ShieldCheck, tone: 'purple' }
  ];

  protected readonly insights = computed(() => {
    if (!this.api) return LOG_INSIGHTS;
    const i = this.found();
    const c = i?.changePercent;
    return {
      total: i?.total ?? 0, success: i?.success ?? 0, failed: i?.failed ?? 0, successPct: i?.successPercent == null ? '—' : `${i.successPercent}%`, change: c == null ? '' : `${c > 0 ? '+' : ''}${c}%`
    };
  });
  protected readonly insightSlices = computed<ChartSlice[]>(() => [
    { name: 'Success', value: this.insights().success, color: '#15803d' },
    { name: 'Failed', value: this.insights().failed, color: RA_COLORS.red }
  ]);
  protected readonly topActivities = computed(() => (this.api ? (this.found()?.topActivities ?? []).map((a) => ({ label: words(a.action), pct: a.percent })) : TOP_ACTIVITIES));
  protected readonly topMax = computed(() => Math.max(1, ...this.topActivities().map((a) => a.pct)));
  protected readonly securityEvents = computed(() => (this.api
    ? SECURITY_EVENTS.map((e) => ({ ...e, label: e.key === 'failed' ? 'People with 3 or more failed logins' : e.label, count: this.found()?.securityEvents.find((x) => x.key === e.key)?.count ?? 0 })) : SECURITY_EVENTS));
  protected readonly ranges = TIME_RANGES;
  protected retentionDays = RETENTION_DAYS;
  protected readonly auditTime = auditTime;
  protected readonly num = num;

  protected readonly logs = signal<AuditEntry[]>(this.api ? [] : AUDIT_LOGS.map((l) => ({ ...l })));
  private readonly total = signal(0);
  protected readonly moduleOptions = computed(() => same(this.api ? this.options().areas : [...new Set(AUDIT_LOGS.map((l) => l.module))].sort()));
  protected readonly actionOptions = computed(() => (this.api
    ? this.options().actions.map((a) => ({ value: a, name: words(a) })).sort((a, b) => a.name.localeCompare(b.name)) : same([...new Set(AUDIT_LOGS.map((l) => l.action))].sort())));
  /** Entries moved to the archive (api mode) */
  protected readonly archivedCount = computed(() => this.options().archived);
  protected readonly resultOptions: AuditResult[] = ['Success', 'Denied', 'Failed'];

  /* ----- Filters, sorting, paging ----- */
  protected readonly search = signal('');
  protected readonly range = signal('all');
  protected readonly moduleFilter = signal('');
  protected readonly actionFilter = signal('');
  protected readonly resultFilter = signal('');
  /** api mode: a kind of security event, and whether the archive is read */
  protected readonly eventFilter = signal<SecurityEventKey | ''>('');
  protected readonly eventLabel = computed(() => SECURITY_EVENTS.find((e) => e.key === this.eventFilter())?.label ?? '');
  protected readonly archived = signal(false);
  protected readonly sortKey = signal<SortKey>('at');
  protected readonly sortDir = signal<1 | -1>(-1);
  protected readonly page = signal(1);

  constructor() {
    // New header date range: back to page 1
    effect(() => {
      this.dateScope.value();
      untracked(() => this.page.set(1));
    });
    if (!this.api) return;
    this.store.read<ApiInsights>('insights', 'audit-log/insights', (i) => this.found.set(i));
    this.store.read<{ actions: string[]; areas: string[]; archived: number }>('audit-options', 'audit-log/options', (o) => this.options.set(o));
    effect(() => {
      this.dateScope.value();
      untracked(() => {
        const range = rangeParams(this.dateScope);
        this.store.read<{ tiles: ApiTiles }>('audit-tiles', 'audit-log/summary', (s) => this.tiles.set(s.tiles), Object.keys(range).length ? range : { range: 'all' });
      });
    });
    effect(() => {
      const params = { ...this.query(), page: this.page(), pageSize: LOG_PAGE_SIZE };
      untracked(() => this.store.read<ApiPage<ApiAuditRow>>('logs', 'audit-log', (p) => {
        this.total.set(p.total);
        this.logs.set(p.items.map(toEntry));
        if (!p.items.length && p.total && this.page() > 1) this.page.set(this.pageCount());
      }, params));
    });
  }

  /** api mode: the filters and the order. The time range and the header's dates: the later start counts. */
  private query(): Record<string, string | boolean> {
    this.dateScope.value();
    const header = rangeParams(this.dateScope);
    const days = TIME_RANGES.find((r) => r.value === this.range())?.days ?? 0;
    const start = this.range() === 'today' ? new Date().setHours(0, 0, 0, 0) : days ? Date.now() - days * 86_400_000 : 0;
    const from = start ? new Date(Math.max(start, header['from'] ? Date.parse(header['from']) : 0)).toISOString() : header['from'];
    const all = { ...header, from, search: this.search().trim(), area: this.moduleFilter(), action: this.actionFilter(), outcome: this.resultFilter(), event: this.eventFilter() };
    return {
      ...Object.fromEntries(Object.entries(all).filter(([, v]) => v)) as Record<string, string>, ...(this.archived() ? { archived: true } : {}),
      sort: SORTS[this.sortKey()], descending: this.sortDir() === -1
    };
  }

  protected readonly filtered = computed(() => {
    if (this.api) return this.logs();
    const q = this.search().trim().toLowerCase();
    const days = TIME_RANGES.find((r) => r.value === this.range())?.days ?? 0;
    const from = days ? new Date(LOG_AS_OF).getTime() - days * 86_400_000 : 0;
    const [mod, act, res] = [this.moduleFilter(), this.actionFilter(), this.resultFilter()];
    const key = this.sortKey();
    const dir = this.sortDir();
    return this.logs()
      .filter((l) => (!from || new Date(l.at).getTime() > from) && this.dateScope.matches(l.at) && (!mod || l.module === mod) && (!act || l.action === act) && (!res || l.result === res) &&
        (!q || `${l.user} ${l.action} ${l.module} ${l.details} ${l.ip}`.toLowerCase().includes(q)))
      .sort((a, b) => a[key].localeCompare(b[key], 'en', { numeric: true }) * dir);
  });
  protected readonly count = computed(() => (this.api ? this.total() : this.filtered().length));
  protected readonly pageCount = computed(() => Math.max(1, Math.ceil(this.count() / LOG_PAGE_SIZE)));
  protected readonly pageRows = computed(() => {
    if (this.api) return this.logs();
    const p = Math.min(this.page(), this.pageCount());
    return this.filtered().slice((p - 1) * LOG_PAGE_SIZE, p * LOG_PAGE_SIZE);
  });
  protected readonly pages = computed(() => pageList(Math.min(this.page(), this.pageCount()), this.pageCount()));
  protected readonly showing = computed(() => {
    const n = this.count();
    if (!n) return 'No log entries found';
    const p = Math.min(this.page(), this.pageCount());
    return `Showing ${(p - 1) * LOG_PAGE_SIZE + 1} – ${Math.min(p * LOG_PAGE_SIZE, n)} of ${num(n)}`;
  });
  protected readonly hasFilters = computed(() => !!(this.eventFilter() || this.archived() || this.search() || this.range() !== 'all' || this.moduleFilter() || this.actionFilter() || this.resultFilter()));

  protected setFilter(which: 'search' | 'range' | 'module' | 'action' | 'result', value: string): void {
    ({ search: this.search, range: this.range, module: this.moduleFilter, action: this.actionFilter, result: this.resultFilter })[which].set(value);
    this.page.set(1);
  }

  protected clearFilters(): void {
    this.search.set('');
    this.range.set('all');
    this.moduleFilter.set('');
    this.actionFilter.set('');
    this.resultFilter.set('');
    this.eventFilter.set('');
    this.archived.set(false);
    this.page.set(1);
  }

  protected setArchived(on: boolean): void {
    this.archived.set(on);
    this.page.set(1);
  }

  protected sortBy(key: SortKey): void {
    if (this.sortKey() === key) this.sortDir.set(this.sortDir() === 1 ? -1 : 1);
    else { this.sortKey.set(key); this.sortDir.set(key === 'at' ? -1 : 1); }
  }

  protected goTo(p: number | '…'): void {
    if (p !== '…') this.page.set(Math.max(1, Math.min(p, this.pageCount())));
  }

  /** Security Events list: each item narrows the table to the matching entries */
  protected showEvent(key: SecurityEventKey): void {
    this.clearFilters();
    if (this.api) {
      this.eventFilter.set(key);
      this.range.set('7d');
      this.toast.show('Audit log filtered to matching entries');
      return;
    }
    if (key === 'failed') this.resultFilter.set('Failed');
    if (key === 'denied') this.resultFilter.set('Denied');
    if (key === 'privilege') this.moduleFilter.set('Roles & Permissions');
    if (key === 'device') this.search.set('new device');
    this.toast.show('Audit log filtered to matching entries');
  }

  /* ----- Menus, detail drawer ----- */
  protected readonly menuFor = signal<string | null>(null);
  protected readonly exportOpen = signal(false);
  protected readonly detail = signal<AuditEntry | null>(null);

  protected closeMenus(): void {
    this.menuFor.set(null);
    this.exportOpen.set(false);
  }

  protected openMenu(id: string, ev: Event): void {
    ev.stopPropagation();
    this.exportOpen.set(false);
    this.menuFor.set(this.menuFor() === id ? null : id);
  }

  protected toggleExport(ev: Event): void {
    ev.stopPropagation();
    this.menuFor.set(null);
    this.exportOpen.set(!this.exportOpen());
  }

  protected filterUser(l: AuditEntry): void {
    this.clearFilters();
    this.search.set(l.user);
    this.closeMenus();
  }

  protected copyIp(l: AuditEntry): void {
    this.closeMenus();
    if (l.ip === '-') { this.toast.show('No IP address recorded for this entry'); return; }
    navigator.clipboard?.writeText(l.ip).then(() => this.toast.show(`Copied ${l.ip}`), () => this.toast.show('Copy failed'));
  }

  protected exportCsv(all: boolean): void {
    this.closeMenus();
    if (this.api) {
      const { sort: _s, descending: _d, ...filters } = this.query();
      this.store.file('audit-log/export', all ? 'audit-logs-all.csv' : 'audit-logs-filtered.csv', all ? {} : filters);
      return;
    }
    const rows = all ? this.logs() : this.filtered();
    downloadCsv(all ? 'audit-logs-all' : 'audit-logs-filtered', ['Timestamp', 'User', 'Action', 'Module / Area', 'Details', 'IP Address', 'Result'],
      rows.map((l) => [auditTime(l.at), l.user, l.action, l.module, l.details, l.ip, l.result]));
  }

  protected resultTone(r: AuditResult): string {
    return r === 'Success' ? 'green' : 'red';
  }

  /* ----- Retention policy drawer ----- */
  private savedRetention: RetentionPolicy = { ...RETENTION };
  protected retention: RetentionPolicy = { ...RETENTION };
  protected readonly retentionOpen = signal(false);
  protected retentionTried = false;

  /** api mode: the policy in force */
  protected readonly inForce = signal<ApiRetention | null>(null);

  /** Api mode: the audit trail's integrity check (every entry present, in order and unchanged) */
  protected readonly integrity = signal<{ valid: boolean; entries: number; brokenAtSequence: number | null; problem: string | null; fromSequence: number } | null>(null);

  protected verifyIntegrity(): void {
    this.store.read<{ valid: boolean; entries: number; brokenAtSequence: number | null; problem: string | null; fromSequence: number }>('verify', 'audit-log/verify', (v) => {
      this.integrity.set(v);
      this.toast.show(v.valid ? `Audit trail intact – ${num(v.entries)} entries checked` : `Audit trail broken: ${v.problem ?? 'see the note'}`);
    });
  }

  /** Removes entries older than the saved retention period now (needs the delete permission) */
  protected applyRetentionNow(): void {
    this.store.save(this.store.post<{ removed: number; throughSequence: number | null; cutoff: string }>('audit-log/retention/apply'), (r) => {
      this.toast.show(r.removed ? `${num(r.removed)} entries older than ${when(r.cutoff)} removed` : 'No entries were old enough to remove');
      this.retentionOpen.set(false);
    }, () => this.store.read<ApiPage<ApiAuditRow>>('logs', 'audit-log', (p) => { this.total.set(p.total); this.logs.set(p.items.map(toEntry)); },
      { ...this.query(), page: this.page(), pageSize: LOG_PAGE_SIZE }));
  }
  protected readonly when = when;

  private showRetention(r: ApiRetention): void {
    this.inForce.set(r);
    const days = r.enabled ? String(r.retentionDays) : '0';
    this.retentionDays = [...new Set([...RETENTION_DAYS, ...(r.enabled ? [days] : [])])].sort((a, b) => Number(a) - Number(b));
    this.savedRetention = { days, archive: r.archiveEnabled, archiveAfter: r.archiveAfterDays };
    this.retention = { ...this.savedRetention };
    this.retentionTried = false;
    this.retentionOpen.set(true);
  }

  private sendRetention(): void {
    const r = this.retention;
    const enabled = Number(r.days) > 0;
    this.store.save(this.store.put('audit-log/retention', {
      enabled, ...(enabled ? { retentionDays: Number(r.days) } : {}), archiveEnabled: r.archive, ...(r.archive ? { archiveAfterDays: r.archiveAfter } : {})
    }), () => {
      this.retentionOpen.set(false);
      this.toast.show(enabled ? `Retention policy saved: keep logs ${r.days} days` : 'Retention policy saved: keep all logs');
    });
  }

  protected openRetention(): void {
    if (this.api) { this.store.read<ApiRetention>('retention', 'audit-log/retention', (r) => this.showRetention(r)); return; }
    this.retention = { ...this.savedRetention };
    this.retentionTried = false;
    this.retentionOpen.set(true);
  }

  protected retentionError(): string {
    const r = this.retention;
    if (!r.days) return 'Select a retention period';
    if (this.api) {
      const least = this.inForce()?.minimumDays ?? 30;
      const most = Number(r.days) > 0 ? Number(r.days) - 1 : 3650;
      return r.archive && !(Number.isInteger(r.archiveAfter) && r.archiveAfter >= least && r.archiveAfter <= most) ? `Archive after ${least} – ${most} days` : '';
    }
    if (r.archive && !(r.archiveAfter >= 30 && r.archiveAfter < Number(r.days))) return `Archive after 30 – ${Number(r.days) - 1} days`;
    return '';
  }

  protected saveRetention(): void {
    this.retentionTried = true;
    if (this.retentionError()) return;
    if (this.api) { this.sendRetention(); return; }
    this.savedRetention = { ...this.retention };
    this.retentionOpen.set(false);
    this.toast.show(`Retention policy saved: keep logs ${this.retention.days} days`);
  }
}
