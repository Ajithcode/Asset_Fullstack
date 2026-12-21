import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  LucideAngularModule, ChevronLeft, ChevronRight, CircleAlert, CircleCheck, ClipboardList, Download, Flag,
  Funnel, Layers, LayoutGrid, ListChecks, Plus, Search, Settings, TriangleAlert, X
} from 'lucide-angular';
import { DateScopeService, SiteScopeService } from 'shared-ui';
import { InspectionApi } from '../shared/inspection-api';
import { InspectionFinding } from '../shared/inspection.models';
import { Pager, downloadCsv, fmtDate, isoDay, pillClass } from '../shared/insp-utils';
import { FindingFormDrawer } from '../findings/finding-form-drawer';

export type SevLevel = 'Critical' | 'Major' | 'Minor' | 'Trivial';
export type PriLevel = 'High' | 'Medium' | 'Low';
export const SEV_LEVELS: SevLevel[] = ['Critical', 'Major', 'Minor', 'Trivial'];
export const PRI_LEVELS: PriLevel[] = ['High', 'Medium', 'Low'];

/** Model severity (Critical/High/Medium/Low) to display level. */
export function sevLevel(s: string | null | undefined): SevLevel {
  switch (s) {
    case 'Critical': return 'Critical';
    case 'High': return 'Major';
    case 'Medium': return 'Minor';
    default: return 'Trivial';
  }
}

/** Action priority derived from severity level. */
export function priorityOf(level: SevLevel): PriLevel {
  return level === 'Critical' || level === 'Major' ? 'High' : level === 'Minor' ? 'Medium' : 'Low';
}

export const SEV_INFO: { level: SevLevel; desc: string; example: string }[] = [
  { level: 'Critical', desc: 'Safety risk, regulatory non-compliance, or immediate operational impact (stop work).', example: 'Major leak, electrical hazard, fire safety breach' },
  { level: 'Major', desc: 'Significant issue affecting performance, reliability, or compliance (needs fix).', example: 'Equipment degradation, protection not working' },
  { level: 'Minor', desc: 'Low to moderate issue, limited impact, can be scheduled.', example: 'Wear and tear, minor adjustment needed' },
  { level: 'Trivial', desc: 'Cosmetic or non-operational issue, no immediate risk.', example: 'Paint damage, label missing' }
];
export const PRI_INFO: { level: PriLevel; desc: string; timeframe: string }[] = [
  { level: 'High', desc: 'Act immediately; resolve within 24 hours.', timeframe: '≤ 24 hrs' },
  { level: 'Medium', desc: 'Plan and resolve within 3 days.', timeframe: '≤ 3 days' },
  { level: 'Low', desc: 'Schedule within 7 days or the next maintenance window.', timeframe: '≤ 7 days' }
];
/** Severity x Priority -> action timeframe. */
export const MATRIX: Record<SevLevel, string[]> = {
  Critical: ['Immediate Action', '≤ 24 hrs', '≤ 48 hrs'],
  Major: ['≤ 24 hrs', '≤ 3 days', '≤ 5 days'],
  Minor: ['≤ 3 days', '≤ 5 days', '≤ 7 days'],
  Trivial: ['≤ 5 days', '≤ 5 days', 'Planned']
};

@Component({
  selector: 'app-insp-findings-severity',
  imports: [FormsModule, RouterLink, LucideAngularModule, FindingFormDrawer],
  templateUrl: './findings-severity.html',
  styleUrls: ['../shared/insp-page.css', './findings-severity.css']
})
export class FindingSeverityPage {
  private readonly api = inject(InspectionApi);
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
  readonly priLevels = PRI_LEVELS;
  readonly sevInfo = SEV_INFO;
  readonly priInfo = PRI_INFO;
  readonly matrix = MATRIX;
  readonly sevLevel = sevLevel;
  readonly priorityOf = (f: InspectionFinding) => priorityOf(sevLevel(f.severity));
  readonly pager = new Pager(8);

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
  readonly toast = signal<string | null>(null);
  private toastTimer?: ReturnType<typeof setTimeout>;

  readonly people = computed(() => {
    const names = new Set<string>();
    this.findings.items().forEach((f) => f.owner && names.add(f.owner));
    return [...names].sort();
  });

  readonly counts = computed(() => {
    const items = this.scoped();
    const total = items.length;
    return SEV_LEVELS.map((level) => {
      const count = items.filter((f) => sevLevel(f.severity) === level).length;
      return { level, count, pct: total ? Math.round((count / total) * 1000) / 10 : 0 };
    });
  });

  /** Counts per severity level x priority for the matrix tab. */
  readonly grid = computed(() => {
    const items = this.scoped();
    return SEV_LEVELS.map((level) => ({
      level,
      cells: PRI_LEVELS.map((p) => items.filter((f) => sevLevel(f.severity) === level && priorityOf(level) === p).length)
    }));
  });

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const sev = this.severity();
    const pri = this.priority();
    return this.scoped().filter((f) => {
      const lvl = sevLevel(f.severity);
      if (sev && lvl !== sev) return false;
      if (pri && priorityOf(lvl) !== pri) return false;
      if (!q) return true;
      return [f.findingCode, f.title, f.assetCode, f.assetName, f.inspectionCode, f.sourceTask].some((v) => (v ?? '').toLowerCase().includes(q));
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

  priorityOf2(level: SevLevel): string {
    return priorityOf(level).toLowerCase();
  }

  priorityIdx(level: SevLevel): number {
    return PRI_LEVELS.indexOf(priorityOf(level));
  }

  sevClass(level: string): string {
    return 'sev sev--' + level.toLowerCase();
  }

  bulkUpdate(): void {
    this.flash(this.selectedIds().size ? `${this.selectedIds().size} finding(s) selected for bulk update.` : 'Select findings to bulk update.');
  }

  openSettings(): void {
    this.sidePanel.set(true);
    this.flash('Severity and priority rules are shown in the side panel.');
  }

  onSaved(f: InspectionFinding): void {
    this.drawerOpen.set(false);
    this.flash(`Finding ${f.findingCode || f.title} saved.`);
  }

  export(): void {
    const rows = this.filtered().map((f) => ({
      'Finding ID': f.findingCode,
      Inspection: f.inspectionCode,
      Asset: f.assetCode,
      Finding: f.title,
      Severity: sevLevel(f.severity),
      Priority: priorityOf(sevLevel(f.severity)),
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
