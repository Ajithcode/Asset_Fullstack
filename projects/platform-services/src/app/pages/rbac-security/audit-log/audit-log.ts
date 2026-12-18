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

type SortKey = 'at' | 'user' | 'action' | 'ip' | 'result';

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

  protected readonly kpis: Kpi[] = [
    { label: 'Total Log Entries', value: num(AUDIT_KPIS.total), icon: ClipboardList, tone: 'purple' },
    { label: 'Successful Events', value: num(AUDIT_KPIS.success), suffix: `(${AUDIT_KPIS.successPct})`, icon: CircleCheck, tone: 'green' },
    { label: 'Failed / Denied Events', value: num(AUDIT_KPIS.failed), suffix: `(${AUDIT_KPIS.failedPct})`, icon: CircleAlert, tone: 'red' },
    { label: 'Unique Users', value: num(AUDIT_KPIS.uniqueUsers), icon: User, tone: 'purple' },
    { label: 'Admin Actions', value: num(AUDIT_KPIS.adminActions), icon: Cog, tone: 'purple' },
    { label: 'Security Events', value: num(AUDIT_KPIS.securityEvents), icon: ShieldCheck, tone: 'purple' }
  ];

  protected readonly insights = LOG_INSIGHTS;
  protected readonly insightSlices: ChartSlice[] = [
    { name: 'Success', value: LOG_INSIGHTS.success, color: '#15803d' },
    { name: 'Failed', value: LOG_INSIGHTS.failed, color: RA_COLORS.red }
  ];
  protected readonly topActivities = TOP_ACTIVITIES;
  protected readonly topMax = Math.max(...TOP_ACTIVITIES.map((a) => a.pct));
  protected readonly securityEvents = SECURITY_EVENTS;
  protected readonly ranges = TIME_RANGES;
  protected readonly retentionDays = RETENTION_DAYS;
  protected readonly auditTime = auditTime;
  protected readonly num = num;

  protected readonly logs = signal<AuditEntry[]>(AUDIT_LOGS.map((l) => ({ ...l })));
  protected readonly moduleOptions = [...new Set(AUDIT_LOGS.map((l) => l.module))].sort();
  protected readonly actionOptions = [...new Set(AUDIT_LOGS.map((l) => l.action))].sort();
  protected readonly resultOptions: AuditResult[] = ['Success', 'Denied', 'Failed'];

  /* ----- Filters, sorting, paging ----- */
  protected readonly search = signal('');
  protected readonly range = signal('all');
  protected readonly moduleFilter = signal('');
  protected readonly actionFilter = signal('');
  protected readonly resultFilter = signal('');
  protected readonly sortKey = signal<SortKey>('at');
  protected readonly sortDir = signal<1 | -1>(-1);
  protected readonly page = signal(1);

  constructor() {
    // New header date range: back to page 1
    effect(() => {
      this.dateScope.value();
      untracked(() => this.page.set(1));
    });
  }

  protected readonly filtered = computed(() => {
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
  protected readonly pageCount = computed(() => Math.max(1, Math.ceil(this.filtered().length / LOG_PAGE_SIZE)));
  protected readonly pageRows = computed(() => {
    const p = Math.min(this.page(), this.pageCount());
    return this.filtered().slice((p - 1) * LOG_PAGE_SIZE, p * LOG_PAGE_SIZE);
  });
  protected readonly pages = computed(() => pageList(Math.min(this.page(), this.pageCount()), this.pageCount()));
  protected readonly showing = computed(() => {
    const n = this.filtered().length;
    if (!n) return 'No log entries found';
    const p = Math.min(this.page(), this.pageCount());
    return `Showing ${(p - 1) * LOG_PAGE_SIZE + 1} – ${Math.min(p * LOG_PAGE_SIZE, n)} of ${num(n)}`;
  });
  protected readonly hasFilters = computed(() => !!(this.search() || this.range() !== 'all' || this.moduleFilter() || this.actionFilter() || this.resultFilter()));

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

  protected openRetention(): void {
    this.retention = { ...this.savedRetention };
    this.retentionTried = false;
    this.retentionOpen.set(true);
  }

  protected retentionError(): string {
    const r = this.retention;
    if (!r.days) return 'Select a retention period';
    if (r.archive && !(r.archiveAfter >= 30 && r.archiveAfter < Number(r.days))) return `Archive after 30 – ${Number(r.days) - 1} days`;
    return '';
  }

  protected saveRetention(): void {
    this.retentionTried = true;
    if (this.retentionError()) return;
    this.savedRetention = { ...this.retention };
    this.retentionOpen.set(false);
    this.toast.show(`Retention policy saved: keep logs ${this.retention.days} days`);
  }
}
