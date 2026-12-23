import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Observable, catchError, concatMap, finalize, forkJoin, map, of, throwError } from 'rxjs';
import { environment, isMockMode, sampleDay } from 'shared-ui';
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
import { batch, platformApi, platformError } from '../../shared/platform-api';
import { ApiBoard, ApiOptions, ApiPerson, ApiRow, months, recordFromApi, span } from './iee-api';
import {
  CATEGORIES, CAPA_STATUSES, CAPA_TYPES, CURRENT_PHASES, Capa, INV_PHASES, INV_TYPES, LOCATIONS, PEOPLE, PRIORITIES, RCA_STATUSES, REC_STATUSES, VERIFY_METHODS,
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
  Critical: 'red', Verified: 'green', Cancelled: 'grey', 'Awaiting Input': 'amber', 'At Risk': 'amber', 'Not Started': 'grey', None: 'grey',
  High: 'red', Medium: 'amber', Low: 'green', Approved: 'green', Pending: 'amber', 'Within SLA': 'green', Breached: 'red', Effective: 'green', Overdue: 'red'
};

/** Pill colour of an engine status / priority word */
export function ieeTone(word: string): Tone {
  return TONES[word] ?? 'grey';
}

/** Minutes left → "1h 24m", "1d 6h"; past the target → "2h 05m late"; null → "—" */
export function slaLabel(mins: number | null): string {
  if (mins === null) return '—';
  return mins < 0 ? `${span(-mins)} late` : span(mins);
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

const API = platformApi('issue-exception-engine');
const PAGE_SIZE = 1000;
/** The most records the pages hold; the note says when there are more */
const MAX_PAGES = 10;

export interface Choice { value: string; label: string }
const same = (values: string[]): Choice[] => values.map((v) => ({ value: v, label: v }));
/** The parts of a record that change: their address in the API */
export type IeePart = 'records' | 'investigations' | 'root-causes' | 'capas' | 'closures';

/**
 * Records shared by all engine pages. Mock mode: sample records the pages change themselves, kept for the session. Api
 * mode: read from the server; every change goes there, and the record it belongs to is read again.
 */
@Injectable({ providedIn: 'root' })
export class IeeStore {
  private readonly http = inject(HttpClient);
  private readonly toast = inject(Toast);
  readonly api = !isMockMode();

  private readonly mine = signal<IeeRecord[]>(structuredClone(SEED_RECORDS));
  private readonly rows = signal<ApiRow[]>([]);
  private readonly users = signal<ApiPerson[]>([]);
  readonly options = signal<ApiOptions | null>(null);
  /** How many records the server has */
  readonly total = signal(0);
  readonly records = computed(() => (this.api ? this.rows().map((r) => recordFromApi(r, this.nameOf, this.options()?.observationDays ?? 30)) : this.mine()));
  /** Records that went into the investigation lifecycle */
  readonly lifecycle = computed(() => this.records().filter((r) => (this.api ? !!r.closure : !!r.inv)));

  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  readonly saving = signal(false);
  private loaded = false;
  private reading = 0;

  /* ----- choices of the forms and filters ----- */
  /** Active users, and whoever a record names that isn't one any more */
  readonly people = computed<Choice[]>(() => {
    if (!this.api) return [...new Set(PEOPLE)].map((p) => ({ value: p, label: p }));
    const named = this.rows().flatMap((r) => [r.record.assignedTo, r.investigation?.owner, r.rootCause?.owner, r.closure?.verifiedBy, ...r.capas.map((c) => c.capa.owner)]);
    const byKey = new Map<string, Choice>();
    for (const p of [...this.users(), ...named]) if (p && !byKey.has(p.key.toLowerCase())) byKey.set(p.key.toLowerCase(), { value: p.key, label: p.name || p.key });
    return [...byKey.values()].sort((a, b) => a.label.localeCompare(b.label));
  });
  private readonly names = computed(() => new Map(this.people().map((p) => [p.value.toLowerCase(), p.label])));
  private readonly nameOf = (key: string | null): string => (key ? this.names().get(key.toLowerCase()) ?? key : '–');
  private readonly choice = <T>(mock: T, pick: (o: ApiOptions) => T, none: T) => computed(() => { const o = this.options(); return !this.api ? mock : o ? pick(o) : none; });
  readonly categories = this.choice(CATEGORIES, (o) => o.categories, []);
  readonly locations = this.choice(LOCATIONS, (o) => o.locations, []);
  readonly priorities = this.choice<string[]>(PRIORITIES, (o) => [...o.priorities].reverse(), []);
  readonly statuses = this.choice<string[]>(REC_STATUSES, (o) => o.statuses, []);
  readonly editable = this.choice<string[]>(REC_STATUSES, (o) => o.editableStatuses, []);
  readonly invTypes = this.choice(INV_TYPES, (o) => o.investigationTypes, []);
  readonly invPhases = this.choice<string[]>(INV_PHASES, (o) => o.investigationStatuses, []);
  readonly currentPhases = this.choice(CURRENT_PHASES, (o) => o.investigationPhases, []);
  readonly rcaStatuses: string[] = this.api ? ['Open', 'In Progress', 'Awaiting Approval', 'Completed'] : RCA_STATUSES;
  readonly capaTypes = this.choice<string[]>(CAPA_TYPES, (o) => o.capaTypes, []);
  readonly capaStatuses = this.choice<string[]>(CAPA_STATUSES, (o) => o.capaStatuses, []);
  readonly methods = this.choice(VERIFY_METHODS, (o) => o.verificationMethods, []);

  /** Said above the lists when not every record is shown */
  readonly note = computed(() => (this.rows().length < this.total() ? `Showing the newest ${this.rows().length} of ${this.total()} records.` : ''));

  /** Record selected on the lifecycle pages (kept when switching pages) */
  readonly selectedRef = signal('INC-100478');
  readonly selected = computed<IeeRecord | null>(() => this.lifecycle().find((r) => r.ref === this.selectedRef()) ?? this.lifecycle()[0] ?? null);

  find(ref: string): IeeRecord | undefined {
    return this.records().find((r) => r.ref === ref);
  }

  update(ref: string, change: (r: IeeRecord) => IeeRecord): void {
    this.mine.update((rows) => rows.map((r) => (r.ref === ref ? change(r) : r)));
  }

  add(record: IeeRecord): void {
    this.mine.update((rows) => [record, ...rows]);
  }

  remove(ref: string): void {
    this.mine.update((rows) => rows.filter((r) => r.ref !== ref));
  }

  /** Every CAPA of a record (the mock records have one at most) */
  capasOf(r: IeeRecord): Capa[] {
    return r.capas ?? (r.capa ? [r.capa] : []);
  }

  // ---------- server ----------

  /** Text of an empty table: `none` once the server has answered */
  emptyText(none: string): string {
    return this.loading() ? 'Loading…' : this.error() ?? none;
  }

  /** Each page calls it when it opens */
  open(): void {
    if (!this.api || typeof window === 'undefined') return;
    const mine = ++this.reading;  // a later read replaces this one
    this.loading.set(true);
    this.error.set(null);
    forkJoin([this.http.get<ApiOptions>(`${API}/records/options`), this.http.get<ApiPerson[]>(`${API}/records/people`), this.board()]).pipe(
      finalize(() => { if (mine === this.reading) this.loading.set(false); })
    ).subscribe({
      next: ([options, users, board]) => {
        if (mine !== this.reading) return;
        this.loaded = true;
        this.options.set(options);
        this.users.set(users);
        this.rows.set(board.items);
        this.total.set(board.total);
      },
      error: (e) => { if (mine === this.reading) { if (!this.loaded) this.error.set(platformError(e)); this.fail(e); } }
    });
  }

  private board(): Observable<{ items: ApiRow[]; total: number }> {
    const page = (n: number) => this.http.get<ApiBoard>(`${API}/records/board`, { params: { page: n, pageSize: PAGE_SIZE } });
    return page(1).pipe(concatMap((first) => {
      const pages = Math.min(MAX_PAGES, Math.ceil(first.total / PAGE_SIZE));
      const rest = Array.from({ length: Math.max(0, pages - 1) }, (_, i) => page(i + 2));
      return (rest.length ? forkJoin(rest) : of([])).pipe(map((others) => {
        // A record added meanwhile moves the others on: one may come twice
        const byId = new Map([first, ...others].flatMap((p) => p.items).map((r) => [r.record.id, r]));
        return { items: [...byId.values()], total: Math.max(first.total, byId.size) };
      }));
    }));
  }

  /** Reads the changed records again (a new one comes on top, a deleted one goes) */
  private reread(ids: string[]): Observable<unknown> {
    return forkJoin(ids.map((id) => this.http.get<ApiBoard>(`${API}/records/board`, { params: { id } }).pipe(map((b) => ({ id, row: b.items[0] ?? null }))))).pipe(map((changed) => {
      this.reading++;  // a list still on its way is older than this
      this.loading.set(false);
      for (const { id, row } of changed) {
        const known = this.rows().some((r) => r.record.id === id);
        this.rows.update((rows) => (known ? rows.flatMap((r) => (r.record.id !== id ? [r] : row ? [row] : [])) : row ? [row, ...rows] : rows));
        this.total.update((t) => t + (row && !known ? 1 : !row && known ? -1 : 0));
      }
    }));
  }

  /** Creates (POST) something of a record; `ok` gets what the server saved */
  create<T = unknown>(part: IeePart, path: string, recordId: string, body: object, ok: (saved: T) => void): void {
    this.run(this.http.post<T>(`${API}/${part}${path}`, body), [recordId], ok);
  }

  report(body: object, ok: (saved: { id: string; number: string }) => void): void {
    this.run(this.http.post<{ id: string; number: string }>(`${API}/records`, body), (r) => [r.id], ok);
  }

  /** Changes (PUT) the part; what `body` leaves out stays as it is. `after` runs whether or not it was refused. */
  change(part: IeePart, path: string, recordId: string, body: object, ok: () => void, after?: () => void): void {
    this.run(this.http.put(`${API}/${part}/${path}`, body), [recordId], ok, after);
  }

  erase(part: IeePart, path: string, recordId: string, ok: () => void): void {
    this.run(this.http.delete(`${API}/${part}/${path}`), [recordId], ok);
  }

  /** Marks records resolved, one after another; `ok` gets the refusals */
  resolve(rows: IeeRecord[], ok: (refused: string[]) => void): void {
    this.run(batch(rows, (r) => r.ref, (r) => this.http.put(`${API}/records/${r.id}`, { status: 'Resolved' })), rows.map((r) => r.id!), ok);
  }

  reopen(r: IeeRecord, reason: string, ok: () => void): void {
    this.create('records', `/${r.id}/reopen`, r.id!, { reason }, ok);
  }

  /** Closes the record; `resolution` is saved first when the form was changed */
  close(r: IeeRecord, resolution: object | null, ok: () => void): void {
    const save = resolution ? this.http.put<unknown>(`${API}/closures/${r.id}`, resolution) : of(null);
    this.run(save.pipe(concatMap(() => this.http.post(`${API}/closures/${r.id}/close`, {}))), [r.id!], ok);
  }

  /** Stores the file with the Media service, then adds it to the record, its investigation or its closure */
  attach(r: IeeRecord, to: 'records' | 'investigations' | 'closures', file: File, ok: () => void): void {
    const form = new FormData();
    form.append('file', file, file.name);
    form.append('category', 'issues');
    const path = to === 'investigations' ? `investigations/${r.inv?.id}/evidence` : `${to}/${r.id}/attachments`;
    this.run(this.http.post<{ url: string }>(`${environment.mediaApiUrl}api/media/upload`, form).pipe(
      catchError((e: HttpErrorResponse) => throwError(() => new Error(`${file.name} was not uploaded: ${e.status ? e.error?.message ?? `the Media service refused it (${e.status})` : 'the Media service could not be reached'}`))),
      concatMap(({ url }) => this.http.post(`${API}/${path}`, { fileName: file.name, url, sizeBytes: file.size, source: 'Upload' }))
    ), [r.id!], ok);
  }

  /** Opens a stored file */
  openFile(file: { name: string; url?: string | null }): void {
    if (!file.url || !/^(https?:\/\/|\/uploads\/)/i.test(file.url)) { this.toast.show(`${file.name} has no stored file`); return; }
    window.open(file.url.startsWith('/') ? environment.mediaApiUrl.replace(/\/$/, '') + file.url : file.url, '_blank', 'noopener');
  }

  private readonly fail = (e: unknown): void => {
    const blockers = e instanceof HttpErrorResponse && Array.isArray(e.error?.blockers) ? ` ${(e.error.blockers as string[]).join(' ')}` : '';
    this.toast.show((e instanceof HttpErrorResponse ? platformError(e) : e instanceof Error ? e.message : platformError(e)) + blockers);
  };

  /** One change at a time; then its records are read again (also after a refusal), then `ok` */
  private run<T>(call: Observable<T>, records: string[] | ((value: T) => string[]), ok: (value: T) => void, after?: () => void): void {
    if (this.saving()) { this.toast.show('Still saving the last change – try again in a moment'); after?.(); return; }
    this.saving.set(true);
    call.pipe(
      map((value) => ({ value })),
      catchError((e) => { this.fail(e); return of(null); }),
      concatMap((r) => {
        const ids = Array.isArray(records) ? records : r ? records(r.value) : [];
        return (ids.length ? this.reread(ids) : of(null)).pipe(catchError((e) => { this.fail(e); return of(null); }), map(() => r));
      }),
      finalize(() => { this.saving.set(false); after?.(); })
    ).subscribe((r) => { if (r) ok(r.value); });
  }
}

/**
 * What a form was filled with: in api mode a record is read again after every change, and what the user typed meanwhile
 * must stay. (Mock mode fills the form again each time, as before.)
 */
export class Filled<T> {
  private of: string | null | undefined;
  private text = '';
  constructor(private readonly api: boolean) {}

  /** `next` for another record or an untouched form, else what is typed */
  fill(of: string | null | undefined, typed: T, next: T): T {
    return this.api && of === this.of && this.edited(typed) ? typed : this.again(of, next);
  }

  /** Cancelled or saved: from the record again */
  again(of: string | null | undefined, next: T): T {
    this.of = of;
    this.text = JSON.stringify(next);
    return next;
  }

  edited(typed: T): boolean {
    return JSON.stringify(typed) !== this.text;
  }
}


/* ---------- small pills ---------- */

const TYPE_ICONS: Record<RecType, LucideIconData> = { Incident: TriangleAlert, Defect: Settings, Issue: Layers };

/** Incident / Defect / Issue pill with its icon */
@Component({
  selector: 'iee-type',
  standalone: true,
  imports: [LucideAngularModule],
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './iee-common.css'],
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
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './iee-common.css'],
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
    if (['Resolved', 'Completed', 'Closed', 'Effective', 'Approved', 'Within SLA', 'Verified'].includes(v)) return CircleCheck;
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
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './iee-common.css'],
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
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './iee-common.css'],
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
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './iee-common.css'],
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
  /** The sample telemetry belongs to a sample asset */
  protected readonly telemetry = !this.store.api;
  protected readonly telemetryLabels = TELEMETRY_LABELS;
  protected readonly telemetrySeries = [
    { name: 'Temperature (°C)', values: TELEMETRY_TEMP, color: RA_COLORS.red, type: 'line' as const, area: true },
    { name: 'Pressure (bar)', values: TELEMETRY_PRESSURE, color: RA_COLORS.blue, type: 'line' as const, axis: 'right' as const }
  ];

  /* Findings & Actions */
  protected readonly insights = computed(() =>
    this.store.lifecycle().filter((r) => r.rca?.status === 'Completed' && r.rca.rootCause).map((r) => `${r.ref}: ${r.rca!.rootCause}`)
  );

  /** A line per CAPA; a record without one has a line too */
  protected readonly findings = computed(() => this.store.lifecycle().flatMap((r) => {
    const capas = this.store.capasOf(r);
    return (capas.length ? capas : [undefined]).map((c) => ({ key: c?.key ?? r.ref, r, c }));
  }));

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
        rows.filter((r) => r.inv && r.inv.phase !== 'Completed' && r.inv.phase !== 'Cancelled').length,
        rows.filter((r) => r.rca?.status === 'Completed').length,
        rows.filter((r) => r.capa?.status === 'Completed' || r.capa?.status === 'Verified').length,
        rows.filter((r) => r.closure?.status === 'Ready to Close').length,
        rows.filter((r) => r.closure?.status === 'Closed').length
      ]
    }];
  });
  private readonly trend = months();
  protected readonly trendLabels = this.store.api ? this.trend.labels : TREND_LABELS;
  protected readonly trendSeries = computed(() => [
    { name: 'Reported', values: this.store.api ? this.trend.count(this.store.records().map((r) => r.createdAt)) : TREND_REPORTED, color: RA_COLORS.purple, type: 'bar' as const },
    { name: 'Closed', values: this.store.api ? this.trend.count(this.store.records().map((r) => r.closedAt)) : TREND_CLOSED, color: RA_COLORS.green, type: 'line' as const }
  ]);

  protected select(ref: string): void {
    this.store.selectedRef.set(ref);
  }

  protected download(name: string, ref: string, url?: string | null): void {
    if (this.store.api) { this.store.openFile({ name, url }); return; }
    downloadText(`${ref}_${name.replace(/\W+/g, '_')}.txt`, `${name}\nRecord: ${ref}\nExported from Asset360 Issue & Exception Engine`);
    this.toast.show(`Downloading ${name}`);
  }

  protected exportReport(): void {
    downloadCsv('issue-exception-lifecycle', ['Ref. No.', 'Title', 'Type', 'Priority', 'Status', 'Investigation', 'RCA', 'CAPA', 'Closure'],
      this.store.lifecycle().map((r) => [r.ref, r.title, r.type, r.priority, r.status, r.inv?.phase ?? '', r.rca?.status ?? '', r.capa?.status ?? '', r.closure?.status ?? '']));
    this.toast.show('Lifecycle report exported');
  }
}
