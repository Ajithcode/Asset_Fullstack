import { sampleDay } from 'shared-ui';
/** Shared store, helpers and UI pieces of the Issue & Exception Engine pages. */
import { Component, Injectable, computed, inject, input, model, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  ChartColumn, ChartPie, ChevronLeft, ChevronRight, CircleCheck, ClipboardList, Clock, Download, FileImage, FileSpreadsheet, FileText,
  Hourglass, Layers, Link, LucideAngularModule, LucideIconData, Network, Search, Settings, Target, TriangleAlert
} from 'lucide-angular';
import { MkCard, MkInsights, Toast, Tone, downloadCsv, initials } from '../../kit';
import { CartesianChart, DonutChart, RA_COLORS } from '../../kit/charts';
import {
  EvidenceKind, IeeRecord, RecType, SEED_RECORDS, TELEMETRY_LABELS, TELEMETRY_PRESSURE, TELEMETRY_TEMP, TREND_CLOSED, TREND_LABELS, TREND_REPORTED
} from './iee-data';

export const IEE_CRUMBS = [
  { label: 'Shared Platform Services', link: '/platform-services' },
  { label: 'Issue & Exception Engine', link: '/platform-services/issue-exception-engine' }
];
export const IEE_BASE = '/platform-services/issue-exception-engine';

/* ---------- helpers ---------- */

const TONES: Record<string, Tone> = {
  Open: 'purple', 'In Progress': 'blue', 'Pending Action': 'amber', Resolved: 'green', Closed: 'green',
  Investigation: 'purple', Analysis: 'grey', Audit: 'grey', Completed: 'green', 'Awaiting Approval': 'amber',
  'Ready to Close': 'blue', 'Pending Closure': 'amber', 'Under Validation': 'grey', Corrective: 'purple', Preventive: 'purple',
  High: 'red', Medium: 'amber', Low: 'green', Approved: 'green', Pending: 'amber', 'Within SLA': 'green', Breached: 'red', Effective: 'green', Overdue: 'red'
};

/** Pill colour of an engine status / priority word */
export function ieeTone(word: string): Tone {
  return TONES[word] ?? 'grey';
}

/** Minutes left → "1h 24m", "1d 6h"; null → "—" */
export function slaLabel(mins: number | null): string {
  if (mins === null) return '—';
  if (mins < 60) return `${mins}m`;
  if (mins < 1440) return `${Math.floor(mins / 60)}h ${String(mins % 60).padStart(2, '0')}m`;
  return `${Math.floor(mins / 1440)}d ${Math.floor((mins % 1440) / 60)}h`;
}

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

/** sampleDay(34) → "30 Nov 2026" */
export function isoDateLabel(iso: string): string {
  const [y, m, d] = iso.split('-');
  return y && m && d ? `${d.slice(0, 2)} ${MONTHS[Number(m) - 1]} ${y}` : iso || '–';
}

/** `${sampleDay(31)}T10:35` → "27 Nov 2026 10:35" */
export function isoDateTimeLabel(iso: string): string {
  const [date, time] = iso.split('T');
  return date ? `${isoDateLabel(date)}${time ? ' ' + time.slice(0, 5) : ''}` : '–';
}

/** Current local time as a datetime-local value */
export function nowLocal(): string {
  const d = new Date();
  const p = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}T${p(d.getHours())}:${p(d.getMinutes())}`;
}

export function avatarOf(name: string): string {
  return initials(name || '?');
}

/** KPI base with every figure 0 (the bases are all-dates totals, so a header date range drops them) */
export function zeroBase<T extends Record<string, number>>(base: T): T {
  return Object.fromEntries(Object.keys(base).map((k) => [k, 0])) as T;
}

/** Rows of one page; the page is clamped to the last page */
export function pageRows<T>(rows: T[], page: number, size: number): T[] {
  const last = Math.max(1, Math.ceil(rows.length / size));
  const p = Math.min(Math.max(1, page), last);
  return rows.slice((p - 1) * size, p * size);
}

/** Downloads a small text file (stands in for evidence / attachment downloads) */
export function downloadText(name: string, content: string): void {
  const url = URL.createObjectURL(new Blob([content], { type: 'text/plain;charset=utf-8' }));
  const a = document.createElement('a');
  a.href = url;
  a.download = name;
  a.click();
  URL.revokeObjectURL(url);
}

export const KIND_ICONS: Record<EvidenceKind, LucideIconData> = {
  log: FileText, chart: ChartColumn, photo: FileImage, doc: FileSpreadsheet, pdf: FileText
};

/* ---------- store ---------- */

/** Records shared by all engine pages; kept for the session so changes on one page show on the others */
@Injectable({ providedIn: 'root' })
export class IeeStore {
  private readonly _records = signal<IeeRecord[]>(structuredClone(SEED_RECORDS));
  readonly records = this._records.asReadonly();
  /** Records that went into the investigation lifecycle */
  readonly lifecycle = computed(() => this._records().filter((r) => !!r.inv));
  /** Record selected on the lifecycle pages (kept when switching pages) */
  readonly selectedRef = signal('INC-100478');
  readonly selected = computed<IeeRecord | null>(() => this.lifecycle().find((r) => r.ref === this.selectedRef()) ?? this.lifecycle()[0] ?? null);

  find(ref: string): IeeRecord | undefined {
    return this._records().find((r) => r.ref === ref);
  }

  update(ref: string, change: (r: IeeRecord) => IeeRecord): void {
    this._records.update((rows) => rows.map((r) => (r.ref === ref ? change(r) : r)));
  }

  add(record: IeeRecord): void {
    this._records.update((rows) => [record, ...rows]);
  }

  remove(ref: string): void {
    this._records.update((rows) => rows.filter((r) => r.ref !== ref));
  }
}

const STYLES = ['../../shared/mnt-base.css', '../../kit/kit.css', './iee-common.css'];

/* ---------- small pills ---------- */

const TYPE_ICONS: Record<RecType, LucideIconData> = { Incident: TriangleAlert, Defect: Settings, Issue: Layers };

/** Incident / Defect / Issue pill with its icon */
@Component({
  selector: 'iee-type',
  standalone: true,
  imports: [LucideAngularModule],
  styleUrls: STYLES,
  template: `<span class="type-pill" [class]="'type-pill type-pill--' + type().toLowerCase()"><lucide-icon [img]="icons[type()]" [size]="15" />{{ type() }}</span>`
})
export class IeeType {
  readonly type = input.required<RecType>();
  protected readonly icons = TYPE_ICONS;
}

/** Status pill; finished states get a tick, waiting states a clock / hourglass */
@Component({
  selector: 'iee-status',
  standalone: true,
  imports: [LucideAngularModule],
  styleUrls: STYLES,
  template: `
    <span [class]="'status status--' + tone()">
      @if (icon(); as i) { <lucide-icon [img]="i" [size]="14" /> }{{ value() }}
    </span>
  `
})
export class IeeStatus {
  readonly value = input.required<string>();
  protected readonly tone = computed(() => ieeTone(this.value()));
  protected readonly icon = computed<LucideIconData | null>(() => {
    const v = this.value();
    if (['Resolved', 'Completed', 'Closed', 'Effective', 'Approved', 'Within SLA'].includes(v)) return CircleCheck;
    if (v === 'Under Validation') return Clock;
    if (v === 'Awaiting Approval') return Hourglass;
    return null;
  });
}

/* ---------- pager ---------- */

@Component({
  selector: 'iee-pager',
  standalone: true,
  imports: [FormsModule, LucideAngularModule],
  styleUrls: STYLES,
  template: `
    <div class="pager">
      <span>Showing {{ from() }} – {{ to() }} of {{ total() }}</span>
      <div class="pages">
        <button type="button" aria-label="Previous page" [disabled]="current() <= 1" (click)="page.set(current() - 1)"><lucide-icon [img]="ChevronLeft" [size]="16" /></button>
        @for (p of pages(); track p) {
          <button type="button" [class.on]="p === current()" (click)="page.set(p)">{{ p }}</button>
        }
        <button type="button" aria-label="Next page" [disabled]="current() >= last()" (click)="page.set(current() + 1)"><lucide-icon [img]="ChevronRight" [size]="16" /></button>
      </div>
      @if (sizes().length) {
        <label class="inline">Rows per page:
          <select class="select-sm" [ngModel]="size()" (ngModelChange)="size.set(+$event); page.set(1)">
            @for (s of sizes(); track s) { <option [ngValue]="s">{{ s }}</option> }
          </select>
        </label>
      }
    </div>
  `
})
export class IeePager {
  readonly total = input.required<number>();
  readonly sizes = input<number[]>([5, 10, 20]);
  readonly page = model(1);
  readonly size = model(10);
  protected readonly last = computed(() => Math.max(1, Math.ceil(this.total() / this.size())));
  protected readonly current = computed(() => Math.min(Math.max(1, this.page()), this.last()));
  protected readonly from = computed(() => (this.total() ? (this.current() - 1) * this.size() + 1 : 0));
  protected readonly to = computed(() => Math.min(this.total(), this.current() * this.size()));
  protected readonly pages = computed(() => Array.from({ length: this.last() }, (_, i) => i + 1));
  protected readonly ChevronLeft = ChevronLeft;
  protected readonly ChevronRight = ChevronRight;
}

/* ---------- lifecycle tab bar ---------- */

export type IeePage = 'investigation' | 'root-cause' | 'capa' | 'closure';
export type IeeView = 'main' | 'analysis' | 'findings' | 'linked' | 'reports';

interface TabDef {
  key: IeePage | Exclude<IeeView, 'main'>;
  label: string;
  icon: LucideIconData;
  route: boolean;
}

const TABS: TabDef[] = [
  { key: 'investigation', label: 'Investigation', icon: Search, route: true },
  { key: 'analysis', label: 'Analysis & Evidence', icon: ChartColumn, route: false },
  { key: 'root-cause', label: 'Root Cause (RCA)', icon: Network, route: true },
  { key: 'capa', label: 'CAPA', icon: Target, route: true },
  { key: 'findings', label: 'Findings & Actions', icon: ClipboardList, route: false },
  { key: 'closure', label: 'Closure', icon: CircleCheck, route: true },
  { key: 'linked', label: 'Linked Records', icon: Link, route: false },
  { key: 'reports', label: 'Reports', icon: ChartPie, route: false }
];

/** Tab bar of the lifecycle pages: lifecycle stages are routes, the rest switch content in the page */
@Component({
  selector: 'iee-tabs',
  standalone: true,
  imports: [RouterLink, LucideAngularModule],
  styleUrls: STYLES,
  template: `
    <nav class="iee-tabs" aria-label="Issue lifecycle">
      @for (t of tabs; track t.key) {
        @if (t.route && t.key !== page()) {
          <a class="iee-tab" [routerLink]="base + '/' + t.key" [title]="t.key === 'capa' ? 'Corrective & Preventive Action (CAPA)' : t.label">
            <lucide-icon [img]="t.icon" [size]="20" />{{ t.label }}
          </a>
        } @else {
          <button type="button" class="iee-tab" [class.active]="t.key === page() ? view() === 'main' : view() === t.key"
            (click)="view.set(t.route ? 'main' : $any(t.key))">
            <lucide-icon [img]="t.icon" [size]="20" />{{ t.label }}
          </button>
        }
      }
    </nav>
  `
})
export class IeeTabs {
  readonly page = input.required<IeePage>();
  readonly view = model<IeeView>('main');
  protected readonly tabs = TABS;
  protected readonly base = IEE_BASE;
}

/* ---------- in-page views (Analysis & Evidence, Findings & Actions, Linked Records, Reports) ---------- */

@Component({
  selector: 'iee-extra-view',
  standalone: true,
  imports: [FormsModule, RouterLink, LucideAngularModule, MkCard, MkInsights, CartesianChart, DonutChart, IeeType, IeeStatus],
  styleUrls: STYLES,
  templateUrl: './iee-extra-view.html'
})
export class IeeExtraView {
  readonly view = input.required<IeeView>();
  protected readonly store = inject(IeeStore);
  private readonly toast = inject(Toast);
  protected readonly base = IEE_BASE;
  protected readonly kindIcons = KIND_ICONS;
  protected readonly Download = Download;
  protected readonly FileSpreadsheet = FileSpreadsheet;
  protected readonly avatarOf = avatarOf;
  protected readonly isoDateLabel = isoDateLabel;
  protected readonly tone = ieeTone;

  /* Analysis & Evidence */
  protected readonly evidenceRef = signal('All');
  protected readonly evidenceSearch = signal('');
  protected readonly evidence = computed(() => {
    const q = this.evidenceSearch().trim().toLowerCase();
    return this.store.lifecycle()
      .filter((r) => this.evidenceRef() === 'All' || r.ref === this.evidenceRef())
      .flatMap((r) => (r.evidence ?? []).map((e) => ({ ...e, ref: r.ref })))
      .filter((e) => !q || `${e.ref} ${e.name} ${e.source}`.toLowerCase().includes(q));
  });
  protected readonly telemetryLabels = TELEMETRY_LABELS;
  protected readonly telemetrySeries = [
    { name: 'Temperature (°C)', values: TELEMETRY_TEMP, color: RA_COLORS.red, type: 'line' as const, area: true },
    { name: 'Pressure (bar)', values: TELEMETRY_PRESSURE, color: RA_COLORS.blue, type: 'line' as const, axis: 'right' as const }
  ];

  /* Findings & Actions */
  protected readonly insights = computed(() =>
    this.store.lifecycle().filter((r) => r.rca?.status === 'Completed').map((r) => `${r.ref}: ${r.rca!.rootCause}`)
  );

  /* Reports */
  protected readonly typeSlices = computed(() => {
    const rows = this.store.records();
    const count = (t: RecType) => rows.filter((r) => r.type === t).length;
    return [
      { name: 'Incident', value: count('Incident'), color: RA_COLORS.red },
      { name: 'Defect', value: count('Defect'), color: RA_COLORS.blue },
      { name: 'Issue', value: count('Issue'), color: RA_COLORS.violet }
    ];
  });
  protected readonly stageLabels = ['Investigation', 'RCA Completed', 'CAPA Completed', 'Ready to Close', 'Closed'];
  protected readonly stageSeries = computed(() => {
    const rows = this.store.lifecycle();
    return [{
      name: 'Records', color: RA_COLORS.purple, type: 'bar' as const,
      values: [
        rows.filter((r) => r.inv && r.inv.phase !== 'Completed').length,
        rows.filter((r) => r.rca?.status === 'Completed').length,
        rows.filter((r) => r.capa?.status === 'Completed').length,
        rows.filter((r) => r.closure?.status === 'Ready to Close').length,
        rows.filter((r) => r.closure?.status === 'Closed').length
      ]
    }];
  });
  protected readonly trendLabels = TREND_LABELS;
  protected readonly trendSeries = [
    { name: 'Reported', values: TREND_REPORTED, color: RA_COLORS.purple, type: 'bar' as const },
    { name: 'Closed', values: TREND_CLOSED, color: RA_COLORS.green, type: 'line' as const }
  ];

  protected select(ref: string): void {
    this.store.selectedRef.set(ref);
  }

  protected download(name: string, ref: string): void {
    downloadText(`${ref}_${name.replace(/\W+/g, '_')}.txt`, `${name}\nRecord: ${ref}\nExported from Asset360 Issue & Exception Engine`);
    this.toast.show(`Downloading ${name}`);
  }

  protected exportReport(): void {
    downloadCsv('issue-exception-lifecycle', ['Ref. No.', 'Title', 'Type', 'Priority', 'Status', 'Investigation', 'RCA', 'CAPA', 'Closure'],
      this.store.lifecycle().map((r) => [r.ref, r.title, r.type, r.priority, r.status, r.inv?.phase ?? '', r.rca?.status ?? '', r.capa?.status ?? '', r.closure?.status ?? '']));
    this.toast.show('Lifecycle report exported');
  }
}
