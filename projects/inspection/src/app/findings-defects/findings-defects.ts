import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  LucideAngularModule,
  ChartColumn,
  Check,
  CircleAlert,
  CircleCheck,
  CircleDot,
  Clock,
  ClipboardList,
  Download,
  Funnel,
  Image,
  Info,
  Layers,
  List,
  MapPin,
  Plus,
  Search,
  Settings,
  Target,
  Upload,
  User,
  Wrench,
  X,
  Box,
  ChevronLeft,
  ChevronRight,
  Calendar
} from 'lucide-angular';
import { DateScopeService, SiteScopeService } from 'shared-ui';
import { FindingScreenApi, InspectionApi, apiErrorMessage } from '../shared/inspection-api';
import { FindingEvidence, InspectionFinding } from '../shared/inspection.models';
import { downloadCsv, fmtDate, fmtDateTime, isoDay } from '../shared/insp-utils';
import { FindingFormDrawer } from '../findings/finding-form-drawer';
import { BulkUpdateDialog } from '../findings/bulk-update-dialog';
import { MasterDialog, defectMasters } from '../findings/master-dialog';
import { findingHistory } from '../findings/finding-history';

type View = 'list' | 'inspection' | 'asset' | 'location';
type DetailTab = 'details' | 'action' | 'history';
type DefectStatus = 'Open' | 'In Progress' | 'Resolved';

/** Display status used by the defect register (the server's `defectStatus`, else derived from the status). */
export function defectStatus(f: InspectionFinding): DefectStatus {
  if (f.defectStatus === 'Open' || f.defectStatus === 'In Progress' || f.defectStatus === 'Resolved') return f.defectStatus;
  if (f.status === 'Closed') return 'Resolved';
  if (f.status === 'In Progress' || f.status === 'Pending Verification') return 'In Progress';
  return 'Open';
}

/** The finding's priority (server value, else derived from severity); Critical collapses into High. */
export function defectPriority(f: InspectionFinding): 'High' | 'Medium' | 'Low' {
  const s = (f.priority || f.severity || '').toLowerCase();
  return s === 'critical' || s === 'high' ? 'High' : s === 'medium' ? 'Medium' : 'Low';
}

interface Group {
  key: string;
  total: number;
  open: number;
  progress: number;
  resolved: number;
  high: number;
}

/** Inspection Findings – Defects: defect register with grouped views and a details panel. */
@Component({
  selector: 'app-insp-findings-defects',
  imports: [FormsModule, RouterLink, LucideAngularModule, FindingFormDrawer, BulkUpdateDialog, MasterDialog],
  templateUrl: './findings-defects.html',
  styleUrls: ['../shared/insp-page.css', './findings-defects.css']
})
export class FindingDefectsPage {
  private readonly api = inject(InspectionApi);
  private readonly screen = inject(FindingScreenApi);
  /** Site chosen in the header */
  private readonly siteScope = inject(SiteScopeService);

  /** Date range chosen in the header: findings raised in it. */
  private readonly dateScope = inject(DateScopeService);
  readonly icons = { ChartColumn, Check, CircleAlert, CircleCheck, CircleDot, Clock, ClipboardList, Download, Funnel, Image, Info, Layers, List, MapPin, Plus, Search, Settings, Target, Upload, User, Wrench, X, Box, ChevronLeft, ChevronRight, Calendar };
  readonly fmtDate = fmtDate;
  readonly fmtDateTime = fmtDateTime;
  readonly defectStatus = defectStatus;
  readonly defectPriority = defectPriority;
  readonly today = isoDay(new Date());

  readonly findings = this.api.findings;
  readonly tabs: { id: View; label: string; icon: typeof List }[] = [
    { id: 'list', label: 'Defect List', icon: List },
    { id: 'inspection', label: 'By Inspection', icon: ClipboardList },
    { id: 'asset', label: 'By Asset', icon: Box },
    { id: 'location', label: 'By Location', icon: MapPin }
  ];
  readonly pageSizes = [5, 8, 10, 25];

  readonly view = signal<View>('list');
  readonly detailTab = signal<DetailTab>('details');
  readonly search = signal('');
  readonly status = signal('');
  readonly priority = signal('');
  readonly groupKey = signal<string | null>(null);
  readonly page = signal(1);
  readonly pageSize = signal(8);
  readonly checked = signal<Set<string>>(new Set());
  readonly selectedId = signal<string | null>(null);
  readonly drawerOpen = signal(false);
  readonly bulkOpen = signal(false);
  readonly settingsOpen = signal(false);
  readonly uploading = signal(false);
  readonly defectMasters = defectMasters(this.api);
  readonly toast = signal<string | null>(null);
  private toastTimer?: ReturnType<typeof setTimeout>;

  private readonly locByInspection = computed(() => new Map(this.api.inspections.items().map((i) => [i.inspectionCode, i])));
  /** Inspections / findings at the site and in the date range chosen in the header */
  private readonly scopedInspections = this.api.datedInspections;
  readonly scopedFindings = this.api.scopedFindings;

  constructor() {
    this.api.findings.load();
    this.api.inspections.load();
    this.screen.loadSummary();
    // a new header site resets paging and the bulk selection
    effect(() => {
      this.siteScope.selected();
      this.dateScope.value();
      untracked(() => {
        this.page.set(1);
        this.checked.set(new Set());
      });
    });
    effect(() => {
      const rows = this.filtered();
      const id = this.selectedId();
      if (rows.length && (!id || !this.scopedFindings().some((f) => f.id === id))) this.selectedId.set(rows[0]!.id);
    });
  }

  location(f: InspectionFinding): string {
    return f.location || this.locByInspection().get(f.inspectionCode)?.location || '—';
  }

  inspectionTitle(f: InspectionFinding): string {
    return f.inspectionTitle || this.locByInspection().get(f.inspectionCode)?.title || '';
  }

  groupOf(f: InspectionFinding, v: View): string {
    return v === 'inspection' ? f.inspectionCode || 'Unlinked' : v === 'asset' ? f.assetCode || 'Unassigned' : this.location(f);
  }

  isOverdue(f: InspectionFinding): boolean {
    if (typeof f.isOverdue === 'boolean') return f.isOverdue;
    return f.status !== 'Closed' && !!f.dueDate && f.dueDate.slice(0, 10) < this.today;
  }

  statusClass(s: string): string {
    return s === 'Resolved' ? 'st st--green' : s === 'In Progress' ? 'st st--blue' : 'st st--red';
  }

  priorityClass(p: string): string {
    return p === 'High' ? 'pr pr--high' : p === 'Medium' ? 'pr pr--med' : 'pr pr--low';
  }

  readonly kpis = computed(() => {
    const all = this.scopedFindings();
    // Server tiles (GET /summary) while the header is unscoped; otherwise count the scoped list.
    const server = this.screen.summary()?.defects;
    const st = (s: DefectStatus) => all.filter((f) => defectStatus(f) === s).length;
    const closed = all.filter((f) => f.status === 'Closed' && f.createdAt && (f.closedAt || f.updatedAt));
    const days = closed.map((f) => (new Date((f.closedAt || f.updatedAt)!).getTime() - new Date(f.createdAt!).getTime()) / 86400000).filter((d) => d >= 0);
    const avg = days.length ? days.reduce((a, b) => a + b, 0) / days.length : 0;
    const inspections = this.scopedInspections().length;
    const total = server?.total ?? all.length;
    return {
      total,
      open: server?.open ?? st('Open'),
      progress: server ? server.inProgress + server.pendingVerification : st('In Progress'),
      resolved: server?.resolved ?? st('Resolved'),
      avgDays: avg.toFixed(1),
      rate: inspections ? ((total / inspections) * 100).toFixed(1) : '0.0'
    };
  });

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const st = this.status();
    const pr = this.priority();
    const gk = this.groupKey();
    const v = this.view();
    return this.scopedFindings().filter((f) => {
      if (st && defectStatus(f) !== st) return false;
      if (pr && defectPriority(f) !== pr) return false;
      if (gk && v !== 'list' && this.groupOf(f, v) !== gk) return false;
      if (!q) return true;
      return [f.findingCode, f.title, f.assetCode, f.assetName, f.inspectionCode, this.location(f)].some((x) => (x ?? '').toLowerCase().includes(q));
    });
  });

  readonly groups = computed<Group[]>(() => {
    const v = this.view();
    if (v === 'list') return [];
    const map = new Map<string, Group>();
    for (const f of this.filtered().length || this.groupKey() === null ? this.filteredNoGroup() : []) {
      const key = this.groupOf(f, v);
      const g = map.get(key) ?? { key, total: 0, open: 0, progress: 0, resolved: 0, high: 0 };
      g.total++;
      const s = defectStatus(f);
      if (s === 'Open') g.open++;
      else if (s === 'In Progress') g.progress++;
      else g.resolved++;
      if (defectPriority(f) === 'High') g.high++;
      map.set(key, g);
    }
    return [...map.values()].sort((a, b) => b.total - a.total);
  });

  /** Filtered by search/status/priority only (ignores group drill-down). */
  private readonly filteredNoGroup = computed(() => {
    const q = this.search().trim().toLowerCase();
    const st = this.status();
    const pr = this.priority();
    return this.scopedFindings().filter((f) => {
      if (st && defectStatus(f) !== st) return false;
      if (pr && defectPriority(f) !== pr) return false;
      if (!q) return true;
      return [f.findingCode, f.title, f.assetCode, f.assetName, f.inspectionCode, this.location(f)].some((x) => (x ?? '').toLowerCase().includes(q));
    });
  });

  readonly showTable = computed(() => this.view() === 'list' || this.groupKey() !== null);

  readonly pageCount = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  readonly rows = computed(() => {
    const p = Math.min(this.page(), this.pageCount());
    return this.filtered().slice((p - 1) * this.pageSize(), p * this.pageSize());
  });
  readonly pageList = computed(() => {
    const n = this.pageCount();
    const cur = Math.min(this.page(), n);
    if (n <= 6) return Array.from({ length: n }, (_, i) => i + 1);
    const set = new Set([1, 2, 3, cur, n]);
    return [...set].filter((p) => p >= 1 && p <= n).sort((a, b) => a - b);
  });
  readonly label = computed(() => {
    const total = this.filtered().length;
    if (!total) return 'No records';
    const p = Math.min(this.page(), this.pageCount());
    return `Showing ${(p - 1) * this.pageSize() + 1} – ${Math.min(p * this.pageSize(), total)} of ${total} records`;
  });

  readonly selected = computed(() => this.scopedFindings().find((f) => f.id === this.selectedId()) ?? null);
  readonly allChecked = computed(() => this.rows().length > 0 && this.rows().every((f) => this.checked().has(f.id)));
  /** GET /{id}/history for the details panel. */
  private readonly history = findingHistory(() => this.selected(), (m) => this.flash(m));
  readonly selectedHistory = this.history.entries;
  readonly selectedEvidence = computed<FindingEvidence[]>(() => this.selected()?.evidenceItems ?? []);
  readonly people = computed(() => {
    const names = new Set<string>();
    this.findings.items().forEach((f) => { if (f.owner) names.add(f.owner); if (f.assignedTo) names.add(f.assignedTo); });
    return [...names].sort();
  });

  setView(v: View): void {
    this.view.set(v);
    this.groupKey.set(null);
    this.page.set(1);
  }

  setFilter(kind: 'search' | 'status' | 'priority', value: string): void {
    this[kind].set(value);
    this.page.set(1);
  }

  openGroup(key: string): void {
    this.groupKey.set(key);
    this.page.set(1);
  }

  goPage(p: number): void {
    this.page.set(Math.min(Math.max(1, p), this.pageCount()));
  }

  setPageSize(n: string | number): void {
    this.pageSize.set(Number(n));
    this.page.set(1);
  }

  toggleAll(on: boolean): void {
    this.checked.update((s) => {
      const n = new Set(s);
      this.rows().forEach((f) => (on ? n.add(f.id) : n.delete(f.id)));
      return n;
    });
  }

  toggleOne(id: string, on: boolean): void {
    this.checked.update((s) => {
      const n = new Set(s);
      if (on) n.add(id); else n.delete(id);
      return n;
    });
  }

  checkedList(): string[] {
    return [...this.checked()];
  }

  /** POST /bulk-update for the checked defects (resolving goes through verification). */
  bulkResolve(): void {
    if (!this.checked().size) return this.flash('Select defects with the checkboxes first.');
    this.bulkOpen.set(true);
  }

  onBulkDone(message: string): void {
    this.bulkOpen.set(false);
    this.checked.set(new Set());
    this.flash(message);
  }

  /** Multipart POST /{id}/evidence for the selected defect. */
  uploadEvidence(ev: Event): void {
    const input = ev.target as HTMLInputElement;
    const files = Array.from(input.files ?? []);
    input.value = '';
    const f = this.selected();
    if (!f || !files.length) return;
    this.uploading.set(true);
    this.screen.uploadEvidence(f.id, files, { stage: 'Finding', captureDevice: 'Web', capturedBy: this.screen.currentUser() }).subscribe({
      next: () => {
        this.uploading.set(false);
        this.flash(`${files.length} file(s) added to ${f.findingCode}.`);
      },
      error: (e) => {
        this.uploading.set(false);
        this.flash(apiErrorMessage(e));
      }
    });
  }

  onSaved(f: InspectionFinding): void {
    this.drawerOpen.set(false);
    this.selectedId.set(f.id);
    this.flash(`Defect ${f.findingCode || f.title} saved.`);
  }

  isImage(e: FindingEvidence): boolean {
    return e.mediaType !== 'Video' && /^(https?:|data:image|\/)/i.test(e.url);
  }

  export(): void {
    const rows = this.filtered().map((f) => ({
      'Defect ID': f.findingCode,
      Inspection: f.inspectionCode,
      Asset: f.assetName ? `${f.assetName} - ${f.assetCode}` : f.assetCode,
      Location: this.location(f),
      Description: f.title,
      Priority: defectPriority(f),
      Status: defectStatus(f),
      'Due Date': f.dueDate ?? '',
      'Assigned To': f.assignedTo || f.owner
    }));
    if (!rows.length) return this.flash('No defects to export.');
    downloadCsv(`inspection-defects-${this.today}.csv`, rows);
  }

  flash(message: string): void {
    this.toast.set(message);
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => this.toast.set(null), 3000);
  }
}
