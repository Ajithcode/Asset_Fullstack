import { Component, computed, effect, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { isMockMode } from 'shared-ui';
import { apiErrorMessage } from '../../shared/maintenance-api';
import { ComplianceInspectionDto, MntRecordsApi, apiDay, dayToApi } from '../../shared/mnt-records-api';
import {
  ArrowUpDown, Award, CalendarDays, ChartColumn, ChevronLeft, ChevronRight, CircleCheck, CircleX, ClipboardCheck, ClipboardList,
  FileCheck, Flame, LucideAngularModule, LucideIconData, Plus, Settings, Snowflake, TriangleAlert, Upload, Wrench, X, Zap
} from 'lucide-angular';
import {
  CartesianChart, ChartSeries, ChartSlice, Crumb, DonutChart, Kpi, MkCard, MkInsights, MkKpis, MkPageHead, MkToast, Toast,
  dateLabel, downloadCsv, nextId, num, toneOf
} from '../../kit';
import {
  CI_BASE, CI_CATEGORIES, CI_DEFAULT_SETTINGS, CI_PERIODS, CI_STANDARDS, CI_TEMPLATES, CI_TODAY, CI_TREND, CI_UPCOMING, ChecklistItem,
  ComplianceSettings, Inspection, InspectionType, ThumbKind
} from './compliance-inspection.data';

type UpcomingStatus = 'Scheduled' | 'Due Soon' | 'Overdue' | 'Upcoming' | 'Passed' | 'Failed';

/**
 * The API keeps a checklist as plain strings; each entry is saved as "item | Pass|Fail | remarks" so results and
 * remarks survive a reload. A bare string (written elsewhere) reads as a passed item without remarks.
 */
function checklistFromApi(lines: string[] | null): ChecklistItem[] {
  return (lines ?? []).map((line) => {
    const [item, result, ...rest] = line.split(' | ');
    return { item: item.trim(), result: result?.trim() === 'Fail' ? 'Fail' : 'Pass', remarks: rest.join(' | ').trim() };
  });
}

function checklistToApi(items: ChecklistItem[]): string[] {
  return items.map((c) => [c.item, c.result, c.remarks.trim()].filter((v, i) => i < 2 || v).join(' | '));
}

interface ScheduleForm {
  asset: string;
  code: string;
  type: InspectionType | '';
  due: string;
  inspector: string;
}

const EMPTY_SCHEDULE: ScheduleForm = { asset: '', code: '', type: '', due: '', inspector: '' };
const DAY_MS = 86_400_000;
const THUMB_BY_TYPE: Record<InspectionType, ThumbKind> = {
  'Safety (HSE)': 'fire', Regulatory: 'other', Environmental: 'generator', 'Quality (ISO)': 'other', Others: 'other'
};

@Component({
  selector: 'mnt-compliance-inspection',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkCard, MkInsights, MkToast, CartesianChart, DonutChart],
  templateUrl: './compliance-inspection.html',
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './compliance-inspection.css']
})
export class ComplianceInspectionPage {
  private readonly toast = inject(Toast);
  private readonly records = inject(MntRecordsApi);
  /** api mode: inspections come from /api/compliance-inspections instead of the sample data */
  protected readonly live = !isMockMode();
  /** api mode: earlier inspections of the selected asset (GET /asset/{assetId}) */
  readonly assetHistory = signal<{ assetId: string; total: number; failed: number; last: string } | null>(null);
  readonly saving = signal(false);

  protected readonly crumbs: Crumb[] = [{ label: 'Maintenance', link: '/maintenance' }, { label: 'Compliance & Inspection' }];
  protected readonly icons = {
    ClipboardCheck, CalendarDays, ChevronLeft, ChevronRight, Plus, Upload, Settings, X, ChartColumn, Award, ClipboardList, CircleCheck,
    CircleX
  };
  protected readonly thumbIcons: Record<ThumbKind, LucideIconData> = {
    fire: Flame, chiller: Snowflake, generator: Zap, lift: ArrowUpDown, other: Wrench
  };
  protected readonly thumbTone: Record<ThumbKind, string> = { fire: 'red', chiller: 'blue', generator: 'amber', lift: 'blue', other: '' };
  protected readonly periods = CI_PERIODS;
  protected readonly types = CI_CATEGORIES.map((c) => c.type);
  protected readonly toneOf = toneOf;
  protected readonly trendLabels = CI_TREND.labels;
  protected readonly trendSeries: ChartSeries[] = [
    { name: 'Completed', values: CI_TREND.completed, color: '#7c3aed', type: 'bar' },
    { name: 'Pending', values: CI_TREND.pending, color: '#c4b5fd', type: 'bar' },
    { name: 'Overdue', values: CI_TREND.overdue, color: '#facc15', type: 'bar' },
    { name: 'Compliance Rate', values: CI_TREND.compliance, color: '#6d28d9', type: 'line', axis: 'right' }
  ];
  protected readonly rateFormat = (v: number) => `${+v.toFixed(1)}%`;

  readonly periodKey = signal('nov');
  readonly rangeLabel = computed(() => this.periods.find((p) => p.key === this.periodKey())?.label ?? '');
  readonly inspections = signal<Inspection[]>(CI_UPCOMING.map((i) => ({ ...i, checklist: i.checklist.map((c) => ({ ...c })) })));
  /** Inspections added on this page (counted into Total / Pending) */
  readonly added = signal(0);
  readonly selectedId = signal(CI_UPCOMING[0]?.id ?? '');
  readonly settings = signal<ComplianceSettings>({ ...CI_DEFAULT_SETTINGS });

  readonly settingsOpen = signal(false);
  protected settingsDraft: ComplianceSettings = { ...CI_DEFAULT_SETTINGS };
  protected settingsError = '';

  readonly scheduleOpen = signal(false);
  protected form: ScheduleForm = { ...EMPTY_SCHEDULE };
  protected formErrors: Partial<Record<keyof ScheduleForm, string>> = {};

  readonly upcoming = computed(() =>
    [...this.inspections()].sort((a, b) => a.due.localeCompare(b.due)).map((i) => ({ ...i, status: this.statusOf(i) }))
  );
  readonly selected = computed(() => this.inspections().find((i) => i.id === this.selectedId()) ?? this.inspections()[0]);
  readonly passed = computed(() => this.selected()?.checklist.filter((c) => c.result === 'Pass').length ?? 0);

  /** api mode: figures from the loaded inspections (inspected = has a result) */
  private readonly liveCounts = computed(() => {
    const list = this.inspections();
    const inspected = list.filter((i) => i.result);
    const passed = inspected.filter((i) => i.result === 'Pass').length;
    const overdue = list.filter((i) => !i.result && this.statusOf(i) === 'Overdue').length;
    return {
      total: list.length,
      completed: inspected.length,
      overdue,
      pending: list.length - inspected.length - overdue,
      rate: inspected.length ? +((passed / inspected.length) * 100).toFixed(1) : 0
    };
  });

  readonly counts = computed(() => {
    if (this.live) {
      const l = this.liveCounts();
      const share = (n: number) => (l.total ? `(${num((n / l.total) * 100, 1)}%)` : '');
      return { total: l.total, pending: l.pending, completed: l.completed, overdue: l.overdue, share };
    }
    const total = CI_BASE.total + this.added();
    const pending = CI_BASE.pending + this.added();
    const share = (n: number) => `(${num((n / total) * 100, 1)}%)`;
    return { total, pending, completed: CI_BASE.completed, overdue: CI_BASE.overdue, share };
  });

  readonly kpis = computed<Kpi[]>(() => {
    const c = this.counts();
    const rate = this.live ? this.liveCounts().rate : CI_BASE.complianceRate;
    const items: Kpi[] = [
      { label: 'Total Inspections', value: String(c.total), icon: ClipboardCheck, tone: 'purple', delta: this.live ? undefined : CI_BASE.totalDelta },
      { label: 'Completed', value: String(c.completed), suffix: c.share(c.completed), icon: CircleCheck, tone: 'green' },
      { label: 'Pending', value: String(c.pending), suffix: c.share(c.pending), icon: CalendarDays, tone: 'blue' },
      { label: 'Overdue', value: String(c.overdue), suffix: c.share(c.overdue), icon: TriangleAlert, tone: 'red' },
      { label: 'Compliance Rate', value: `${rate}%`, icon: Award, tone: 'blue', delta: this.live ? undefined : CI_BASE.complianceDelta }
    ];
    // Certificates are not kept by the Maintenance service
    if (!this.live) items.push({ label: 'Certificates Valid', value: String(CI_BASE.certificates), icon: FileCheck, tone: 'blue', delta: CI_BASE.certificatesDelta });
    return items;
  });

  /** Category counts include inspections scheduled on this page; api mode counts the loaded inspections per type */
  readonly categories = computed(() => {
    if (this.live) {
      const list = this.inspections();
      const extra = [...new Set(list.map((i) => i.type))].filter((t) => !CI_CATEGORIES.some((c) => c.type === t));
      return [...CI_CATEGORIES, ...extra.map((t) => ({ type: t, name: t, inspections: 0, compliance: 0, color: '#9ca3af' }))].map((c) => {
        const ofType = list.filter((i) => i.type === c.type);
        const inspected = ofType.filter((i) => i.result);
        const passed = inspected.filter((i) => i.result === 'Pass').length;
        return { ...c, inspections: ofType.length, compliance: inspected.length ? (passed / inspected.length) * 100 : 0 };
      });
    }
    return CI_CATEGORIES.map((c) => ({
      ...c,
      inspections: c.inspections + this.inspections().filter((i) => i.type === c.type && !CI_UPCOMING.some((u) => u.id === i.id)).length
    }));
  });
  readonly slices = computed<ChartSlice[]>(() => this.categories().map((c) => ({ name: c.name, value: c.inspections, color: c.color })));

  readonly standards = computed(() => CI_STANDARDS.map((s) => ({ ...s, compliant: s.compliance >= this.settings().complianceTarget })));

  readonly insights = computed(() => {
    const c = this.counts();
    if (this.live) {
      if (!c.total) return ['No inspections recorded yet. Use Schedule Inspection to add the first one.'];
      const failed = this.inspections().filter((i) => i.result === 'Fail');
      const due = this.inspections().filter((i) => !i.result && this.statusOf(i) === 'Due Soon').length;
      return [
        `${c.completed} of ${c.total} inspections have a result; ${this.liveCounts().rate}% of them passed.`,
        `${c.overdue} inspection${c.overdue === 1 ? ' is' : 's are'} overdue and ${due} due within ${this.settings().dueSoonDays} days.`,
        failed.length
          ? `${failed.length} inspection${failed.length > 1 ? 's' : ''} failed (${failed.slice(0, 5).map((i) => i.id).join(', ')}).`
          : 'No failed inspections.'
      ];
    }
    const lowest = Math.min(...CI_STANDARDS.map((s) => s.compliance));
    const failing = this.inspections().filter((i) => i.checklist.some((x) => x.result === 'Fail'));
    return [
      `Overall compliance rate is ${CI_BASE.complianceRate}% (${CI_BASE.complianceDelta} vs. previous period).`,
      `${c.completed} of ${c.total} inspections completed on time (${num((c.completed / c.total) * 100, 1)}%).`,
      `${c.overdue} inspections are overdue (${num((c.overdue / c.total) * 100, 1)}%) – action required.`,
      `All major regulatory and ISO standards are above ${Math.floor(lowest)}% compliance.`,
      failing.length
        ? `${failing.length} upcoming checklist${failing.length > 1 ? 's have' : ' has'} failed items (${failing.map((i) => i.code).join(', ')}).`
        : `${CI_BASE.certificates} asset certificates are valid, with no critical expiries in the next 30 days.`
    ];
  });

  statusOf(i: Inspection): UpcomingStatus {
    if (i.result === 'Pass') return 'Passed';
    if (i.result === 'Fail') return 'Failed';
    if (!i.due) return i.inspector ? 'Scheduled' : 'Upcoming';
    const days = Math.round((new Date(`${i.due}T00:00`).getTime() - CI_TODAY.getTime()) / DAY_MS);
    if (days < 0) return 'Overdue';
    if (i.inspector) return 'Scheduled';
    return days <= this.settings().dueSoonDays ? 'Due Soon' : 'Upcoming';
  }

  constructor() {
    if (!this.live) return;
    const store = this.records.compliance;
    store.load(true);
    // api mode: the page works on the server's inspections
    effect(() => this.inspections.set(store.items().map((d) => this.fromApi(d))));
    effect(() => {
      const err = store.error();
      if (err) this.toast.show(`Could not load inspections: ${err}`);
    });
  }

  private fromApi(d: ComplianceInspectionDto): Inspection {
    const type = (d.inspectionType || 'Others') as InspectionType;
    return {
      id: d.inspectionId || d.id,
      apiId: d.id,
      asset: d.assetName || d.assetId,
      code: d.assetId,
      type,
      due: apiDay(d.nextInspectionDate),
      inspector: d.inspectorName ?? '',
      thumb: THUMB_BY_TYPE[type] ?? 'other',
      checklist: checklistFromApi(d.checklist),
      result: d.result || null
    };
  }

  /** Request body of POST / PUT /api/compliance-inspections */
  private toApi(i: Inspection, result: string | null): Partial<ComplianceInspectionDto> {
    return {
      id: i.apiId,
      inspectionId: i.id,
      assetId: i.code,
      assetName: i.asset,
      inspectionType: i.type,
      checklist: checklistToApi(i.checklist),
      inspectorName: i.inspector || null,
      result,
      nextInspectionDate: dayToApi(i.due),
      status: result ? 'Completed' : i.inspector ? 'Scheduled' : 'Pending'
    };
  }

  /** Opens an inspection; api mode reads the stored copy (GET /{id}) and the asset's other inspections (GET /asset/{assetId}). */
  select(id: string): void {
    this.selectedId.set(id);
    const s = this.inspections().find((i) => i.id === id);
    if (!this.live || !s?.apiId) return;
    this.records.get<ComplianceInspectionDto>('compliance-inspections', s.apiId).subscribe({
      next: (d) => this.inspections.update((list) => list.map((i) => (i.apiId === d.id ? this.fromApi(d) : i))),
      error: (e) => this.toast.show(apiErrorMessage(e))
    });
    this.assetHistory.set(null);
    this.records.byAsset<ComplianceInspectionDto>('compliance-inspections', s.code).subscribe({
      next: (rows) => {
        const done = rows.filter((r) => !r.isDeleted && r.result).sort((a, b) => (b.updatedAt ?? b.createdAt ?? '').localeCompare(a.updatedAt ?? a.createdAt ?? ''));
        this.assetHistory.set({
          assetId: s.code,
          total: rows.filter((r) => !r.isDeleted).length,
          failed: done.filter((r) => r.result === 'Fail').length,
          last: done[0] ? `${done[0].result} on ${dateLabel(new Date(done[0].updatedAt ?? done[0].createdAt ?? ''))}` : ''
        });
      },
      error: () => this.assetHistory.set(null)
    });
  }

  /** api mode: DELETE the selected inspection */
  deleteSelected(): void {
    const s = this.selected();
    if (!s?.apiId || this.saving()) return;
    if (!confirm(`Delete inspection ${s.id}?`)) return;
    this.saving.set(true);
    this.records.compliance.remove(s.apiId).subscribe({
      next: () => {
        this.saving.set(false);
        this.toast.show(`${s.id} deleted`);
      },
      error: (e) => {
        this.saving.set(false);
        this.toast.show(apiErrorMessage(e));
      }
    });
  }

  dueLabel(due: string): string {
    return due ? dateLabel(new Date(`${due}T00:00`)) : '–';
  }

  shiftPeriod(step: number): void {
    const i = this.periods.findIndex((p) => p.key === this.periodKey());
    this.periodKey.set(this.periods[(i + step + this.periods.length) % this.periods.length].key);
  }

  private patchItem(index: number, patch: Partial<ChecklistItem>): void {
    const id = this.selected().id;
    this.inspections.update((list) =>
      list.map((i) => (i.id === id ? { ...i, checklist: i.checklist.map((c, k) => (k === index ? { ...c, ...patch } : c)) } : i))
    );
  }

  toggleResult(index: number): void {
    const item = this.selected().checklist[index];
    this.patchItem(index, { result: item.result === 'Pass' ? 'Fail' : 'Pass' });
  }

  setRemarks(index: number, remarks: string): void {
    this.patchItem(index, { remarks });
  }

  saveChecklist(): void {
    const s = this.selected();
    if (this.live) {
      // PUT /{id}: the overall result is Fail when any item failed
      if (!s?.apiId || this.saving()) return;
      this.saving.set(true);
      const result = s.checklist.length ? (s.checklist.some((c) => c.result === 'Fail') ? 'Fail' : 'Pass') : null;
      this.records.compliance.save(this.toApi(s, result)).subscribe({
        next: () => {
          this.saving.set(false);
          this.toast.show(`Checklist for ${s.code} saved – ${this.passed()}/${s.checklist.length} passed`);
        },
        error: (e) => {
          this.saving.set(false);
          this.toast.show(apiErrorMessage(e));
        }
      });
      return;
    }
    this.toast.show(`Checklist for ${s.code} saved – ${this.passed()}/${s.checklist.length} passed`);
  }

  exportCsv(): void {
    const rows = this.upcoming().map((i) => [i.id, i.asset, i.type, this.dueLabel(i.due), i.inspector || '–', i.status]);
    downloadCsv('upcoming-inspections', ['Inspection ID', 'Asset / Equipment', 'Type', 'Due Date', 'Inspector', 'Status'], rows);
    this.toast.show(`Exported ${rows.length} inspections`);
  }

  openSchedule(): void {
    this.form = { ...EMPTY_SCHEDULE };
    this.formErrors = {};
    this.scheduleOpen.set(true);
  }

  saveSchedule(): void {
    const f = this.form;
    const errors: Partial<Record<keyof ScheduleForm, string>> = {};
    if (!f.asset.trim()) errors.asset = 'Enter the asset / equipment';
    if (!f.code.trim()) errors.code = 'Enter the asset code';
    if (!f.type) errors.type = 'Select an inspection type';
    if (!f.due) errors.due = 'Select a due date';
    else if (new Date(`${f.due}T00:00`) < CI_TODAY) errors.due = 'Due date cannot be in the past';
    this.formErrors = errors;
    if (Object.keys(errors).length || !f.type) return;
    const type = f.type;
    const id = nextId(this.inspections().map((i) => i.id), 'INSP-', 5);
    const inspection: Inspection = {
      id, asset: f.asset.trim(), code: f.code.trim().toUpperCase(), type, due: f.due, inspector: f.inspector.trim(), thumb: THUMB_BY_TYPE[type],
      checklist: CI_TEMPLATES[type].map((item) => ({ item, result: 'Pass', remarks: '' }))
    };
    if (this.live) {
      // POST: InspectionId, AssetId and InspectionType are required by the server
      if (this.saving()) return;
      this.saving.set(true);
      this.records.compliance.save(this.toApi(inspection, null)).subscribe({
        next: () => {
          this.saving.set(false);
          this.selectedId.set(id);
          this.scheduleOpen.set(false);
          this.toast.show(`${id} scheduled for ${this.dueLabel(f.due)}`);
        },
        error: (e) => {
          this.saving.set(false);
          this.toast.show(apiErrorMessage(e));
        }
      });
      return;
    }
    this.inspections.update((list) => [...list, inspection]);
    this.added.update((n) => n + 1);
    this.selectedId.set(id);
    this.scheduleOpen.set(false);
    this.toast.show(`${id} scheduled for ${this.dueLabel(f.due)}`);
  }

  openSettings(): void {
    this.settingsDraft = { ...this.settings() };
    this.settingsError = '';
    this.settingsOpen.set(true);
  }

  saveSettings(): void {
    const days = Number(this.settingsDraft.dueSoonDays);
    const target = Number(this.settingsDraft.complianceTarget);
    if (!(days >= 1 && days <= 60) || !(target > 0 && target <= 100)) {
      this.settingsError = 'Due-soon window must be 1–60 days and the target 0–100%';
      return;
    }
    this.settings.set({ dueSoonDays: days, complianceTarget: target });
    this.settingsOpen.set(false);
    this.toast.show('Compliance settings saved');
  }

  resetSettings(): void {
    this.settingsDraft = { ...CI_DEFAULT_SETTINGS };
    this.settingsError = '';
  }
}
