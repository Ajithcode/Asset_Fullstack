import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  LucideAngularModule, ChevronLeft, ChevronRight, CircleAlert, CircleCheck, ClipboardList, Download, Flag,
  Funnel, Layers, LayoutGrid, ListChecks, Plus, Search, Settings, TriangleAlert, X
} from 'lucide-angular';
import { DateScopeService, SiteScopeService } from 'shared-ui';
import { FindingScreenApi, InspectionApi } from '../shared/inspection-api';
import { FindingPriorityLevel, FindingSeverityLevel, InspectionFinding } from '../shared/inspection.models';
import { Pager, downloadCsv, fmtDate, isoDay, pillClass } from '../shared/insp-utils';
import { FindingFormDrawer } from '../findings/finding-form-drawer';
import { BulkUpdateDialog } from '../findings/bulk-update-dialog';
import { MasterDialog, severityMasters } from '../findings/master-dialog';

export type SevLevel = 'Critical' | 'Major' | 'Minor' | 'Trivial';
export type PriLevel = 'Critical' | 'High' | 'Medium' | 'Low';
export const SEV_LEVELS: SevLevel[] = ['Critical', 'Major', 'Minor', 'Trivial'];
export const PRI_LEVELS: PriLevel[] = ['Critical', 'High', 'Medium', 'Low'];

/** Model severity (Critical/High/Medium/Low) to display level; used only when the server's `severityLevel` is missing. */
export function sevLevel(s: string | null | undefined): SevLevel {
  switch (s) {
    case 'Critical': return 'Critical';
    case 'Major': case 'High': return 'Major';
    case 'Minor': case 'Medium': return 'Minor';
    default: return 'Trivial';
  }
}

/** Severity level of a finding (server value first). */
export function levelOf(f: InspectionFinding): SevLevel {
  return sevLevel(f.severityLevel || f.severity);
}

/** Priority of a finding: the server's (follows the severity rule unless chosen). */
export function findingPriority(f: InspectionFinding): string {
  return f.priority || '';
}

@Component({
  selector: 'app-insp-findings-severity',
  imports: [FormsModule, RouterLink, LucideAngularModule, FindingFormDrawer, BulkUpdateDialog, MasterDialog],
  templateUrl: './findings-severity.html',
  styleUrls: ['../shared/insp-page.css', './findings-severity.css']
})
export class FindingSeverityPage {
  private readonly api = inject(InspectionApi);
  private readonly screen = inject(FindingScreenApi);
  /** Site chosen in the header */
  private readonly siteScope = inject(SiteScopeService);

  /** Date range chosen in the header: findings raised in it. */
  private readonly dateScope = inject(DateScopeService);
  readonly icons = {
    ChevronLeft, ChevronRight, CircleAlert, CircleCheck, ClipboardList, Download, Flag, Funnel, Layers, LayoutGrid,
    ListChecks, Plus, Search, Settings, TriangleAlert, X
  };
  readonly fmtDate = fmtDate;
  readonly pillClass = pillClass;
  readonly sevLevels = SEV_LEVELS;
  readonly levelOf = levelOf;
  readonly priorityOf = findingPriority;
  readonly pager = new Pager(8);
  readonly severityMasters = severityMasters(this.api);

  readonly findings = this.api.findings;
  /** Findings at the site chosen in the header */
  readonly scoped = this.api.scopedFindings;
  readonly tab = signal<'findings' | 'matrix' | 'rules'>('findings');
  readonly sideTab = signal<'sev' | 'pri'>('sev');
  readonly sidePanel = signal(true);
  readonly search = signal('');
  readonly severity = signal('');
  readonly priority = signal('');
  readonly page = signal(1);
  readonly drawerOpen = signal(false);
  readonly bulkOpen = signal(false);
  readonly settingsOpen = signal(false);
  readonly toast = signal<string | null>(null);
  private toastTimer?: ReturnType<typeof setTimeout>;

  /** Severity levels and priority rules from GET /severity-matrix. */
  readonly levels = computed<FindingSeverityLevel[]>(() => this.screen.matrix()?.levels ?? []);
  readonly priorities = computed<FindingPriorityLevel[]>(() => this.screen.matrix()?.priorities ?? []);
  readonly priLevels = computed(() => (this.priorities().length ? this.priorities().map((p) => p.priority) : PRI_LEVELS));

  readonly people = computed(() => {
    const names = new Set<string>();
    this.findings.items().forEach((f) => f.owner && names.add(f.owner));
    return [...names].sort();
  });

  readonly counts = computed(() => {
    const server = this.screen.unscoped() ? this.screen.matrix()?.bySeverity : null;
    const items = this.scoped();
    const total = items.length;
    return SEV_LEVELS.map((level) => {
      const s = server?.find((c) => c.name === level);
      if (s) return { level, count: s.count, pct: s.percent };
      const count = items.filter((f) => levelOf(f) === level).length;
      return { level, count, pct: total ? Math.round((count / total) * 1000) / 10 : 0 };
    });
  });

  /** Findings per severity level x priority: the server's cells while the header is unscoped, else the scoped list. */
  readonly grid = computed(() => {
    const cells = this.screen.unscoped() ? this.screen.matrix()?.cells : null;
    const items = this.scoped();
    return SEV_LEVELS.map((level) => ({
      level,
      cells: this.priLevels().map((p) =>
        cells ? (cells.find((c) => c.severity === level && c.priority === p)?.count ?? 0) : items.filter((f) => levelOf(f) === level && f.priority === p).length
      )
    }));
  });

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const sev = this.severity();
    const pri = this.priority();
    return this.scoped().filter((f) => {
      if (sev && levelOf(f) !== sev) return false;
      if (pri && f.priority !== pri) return false;
      if (!q) return true;
      return [f.findingCode, f.title, f.assetCode, f.assetName, f.inspectionCode, f.sourceTask, f.location].some((v) => (v ?? '').toLowerCase().includes(q));
    });
  });

  readonly rows = computed(() => {
    const all = this.filtered();
    this.pager.page = Math.min(this.page(), this.pager.pages(all.length));
    return this.pager.slice(all);
  });

  readonly selectedIds = signal<Set<string>>(new Set());

  constructor() {
    this.api.findings.load();
    this.screen.loadMatrix(true);
    // a new header site resets paging and the bulk selection
    effect(() => {
      this.siteScope.selected();
      this.dateScope.value();
      untracked(() => {
        this.page.set(1);
        this.selectedIds.set(new Set());
      });
    });
  }

  setFilter(kind: 'search' | 'severity' | 'priority', v: string): void {
    this[kind].set(v);
    this.page.set(1);
  }

  pageCount(): number {
    return this.pager.pages(this.filtered().length);
  }

  goPage(p: number): void {
    this.page.set(Math.min(Math.max(1, p), this.pageCount()));
  }

  toggleRow(id: string): void {
    this.selectedIds.update((s) => {
      const n = new Set(s);
      n.has(id) ? n.delete(id) : n.add(id);
      return n;
    });
  }

  allSelected(): boolean {
    const r = this.rows();
    return !!r.length && r.every((f) => this.selectedIds().has(f.id));
  }

  toggleAll(): void {
    const r = this.rows();
    const all = this.allSelected();
    this.selectedIds.update((s) => {
      const n = new Set(s);
      r.forEach((f) => (all ? n.delete(f.id) : n.add(f.id)));
      return n;
    });
  }

  /** Priority pill class (the page styles High/Medium/Low; Critical shares the High colour). */
  priClass(p: string | null | undefined): string {
    const k = (p || '').toLowerCase();
    return 'pri pri--' + (k === 'critical' ? 'high' : k);
  }

  responseTime(priority: string): string {
    return this.priorities().find((p) => p.priority === priority)?.responseTime ?? '';
  }

  sevClass(level: string): string {
    return 'sev sev--' + level.toLowerCase();
  }

  bulkUpdate(): void {
    if (!this.selectedIds().size) return this.flash('Select findings to bulk update.');
    this.bulkOpen.set(true);
  }

  onBulkDone(message: string): void {
    this.bulkOpen.set(false);
    this.selectedIds.set(new Set());
    this.screen.loadMatrix(true);
    this.flash(message);
  }

  /** Severity master (/api/severities). */
  openSettings(): void {
    this.settingsOpen.set(true);
  }

  selectedList(): string[] {
    return [...this.selectedIds()];
  }

  onSaved(f: InspectionFinding): void {
    this.drawerOpen.set(false);
    this.screen.loadMatrix(true);
    this.flash(`Finding ${f.findingCode || f.title} saved.`);
  }

  export(): void {
    const rows = this.filtered().map((f) => ({
      'Finding ID': f.findingCode,
      Inspection: f.inspectionCode,
      Asset: f.assetCode,
      Finding: f.title,
      Severity: levelOf(f),
      Priority: f.priority ?? '',
      Status: f.status ?? '',
      'Due Date': f.dueDate ?? ''
    }));
    if (!rows.length) return this.flash('No findings to export.');
    downloadCsv(`findings-severity-${isoDay(new Date())}.csv`, rows);
  }

  flash(message: string): void {
    this.toast.set(message);
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => this.toast.set(null), 3000);
  }
}
