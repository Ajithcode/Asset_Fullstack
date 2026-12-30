import { DestroyRef, Injectable, computed, inject, signal } from '@angular/core';
import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Observable, Subscription } from 'rxjs';
import { isMockMode } from 'shared-ui';
import { environment } from '../../../../../../src/environments/environment';
import { Toast } from '../kit/toast';
import { Cell, OvPage } from './board.model';

/** The overview boards of the Dashboard service: GET /api/dashboards/{group} (every widget), /filters and the "View All" lists. */
export type OvGroup =
  | 'executive'
  | 'maintenance-overview'
  | 'inspection-overview'
  | 'compliance-overview'
  | 'financial-overview'
  | 'alerts-notifications'
  | 'kpis-insights'
  | 'my-tasks-approvals';

/** DashboardPage<T> / ExecutiveAlertsPage: one page of a list */
export interface OvPageDto<T> {
  items: T[];
  page: number;
  pageSize: number;
  total: number;
}

/**
 * The /filters responses: DashboardFiltersResponse (days + defaultDays), FinancialFiltersResponse (periods as { key, name } +
 * defaultPeriod) and MyTasksFiltersResponse (periods as strings + defaultPeriod).
 */
interface FiltersDto {
  organizations?: { id: string; name: string; siteIds?: string[] }[];
  sites?: { id: string; name: string; code?: string | null }[];
  days?: number[];
  defaultDays?: number;
  periods?: (string | { key: string; name: string })[];
  defaultPeriod?: string;
}

export interface OvOption {
  id: string;
  name: string;
  siteIds?: string[];
}

/** Filter bar of a live board: the choices and what is picked ('' = all). */
export interface OvFilterView {
  organizations: OvOption[];
  sites: OvOption[];
  periods: OvOption[];
  organizationId: string;
  siteId: string;
  period: string;
}

const PERIOD_NAMES: Record<string, string> = { today: 'Today', week: 'This Week', month: 'This Month' };

/** Message of a failed call: the API's validation errors or problem detail when it sent them. */
export function apiError(err: unknown, fallback: string): string {
  const e = err instanceof HttpErrorResponse ? err.error : null;
  const errors = e && typeof e === 'object' ? (e as { errors?: Record<string, string[]> }).errors : null;
  const first = errors ? Object.values(errors).flat()[0] : null;
  const detail = e && typeof e === 'object' ? (e as { detail?: string; title?: string }).detail ?? (e as { title?: string }).title : null;
  return first || detail || fallback;
}

@Injectable({ providedIn: 'root' })
export class OvApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.dashboardApiUrl}api/dashboards/`;

  private params(q: Record<string, string | number | null | undefined>): HttpParams {
    let p = new HttpParams();
    for (const [k, v] of Object.entries(q)) if (v !== undefined && v !== null && v !== '') p = p.set(k, String(v));
    return p;
  }

  filters(group: OvGroup): Observable<FiltersDto> {
    return this.http.get<FiltersDto>(`${this.base}${group}/filters`);
  }

  /** GET /api/dashboards/{group}: every widget of the board */
  board<T>(group: OvGroup, query: Record<string, string>): Observable<T> {
    return this.http.get<T>(`${this.base}${group}`, { params: this.params(query) });
  }

  /** GET /api/dashboards/{group}/{path}: one page of a "View All" list */
  list<T>(group: OvGroup, path: string, query: Record<string, string | number | undefined>): Observable<OvPageDto<T>> {
    return this.http.get<OvPageDto<T>>(`${this.base}${group}/${path}`, { params: this.params(query) });
  }

  /**
   * The service an approval belongs to, from the API path My Tasks gives (MyApprovalDecision): asset disposals, status changes
   * and criticality assessments are the Asset service's, workflow tasks the Shared Platform's. Null for any other path.
   */
  serviceUrl(path: string): string | null {
    const p = path.replace(/^\/+/, '');
    if (p.startsWith('api/asset-')) return `${environment.assetApiUrl}${p}`;
    if (p.startsWith('api/workflow-engine/')) return `${environment.sharedPlatformApiUrl}${p}`;
    return null;
  }

  post<T>(url: string, body: unknown): Observable<T> {
    return this.http.post<T>(url, body);
  }
}

/** A "View All" list opened from a board */
export interface OvListSpec {
  title: string;
  group: OvGroup;
  /** e.g. 'work-orders' */
  path: string;
  /** The board's filters plus the list's own parameters (view, priority, module, state) */
  query: Record<string, string>;
  columns: { label: string; align?: 'left' | 'right' | 'center' }[];
  // eslint-disable-next-line @typescript-eslint/no-explicit-any
  row: (item: any) => Cell[];
}

/** The list dialog of the overview boards (one at a time) */
@Injectable({ providedIn: 'root' })
export class OvLists {
  readonly current = signal<OvListSpec | null>(null);
  show(spec: OvListSpec): void {
    this.current.set(spec);
  }
  close(): void {
    this.current.set(null);
  }
}

/** What a board builder gets besides the data */
export interface OvCtx {
  /** Name of the chosen period, e.g. "Last 30 Days" */
  readonly periodLabel: string;
  /** Opens a "View All" list with the board's current filters */
  list(spec: Omit<OvListSpec, 'group' | 'query'> & { params?: Record<string, string> }): void;
  toast(message: string): void;
  /** Loads the board again (after an approval, for instance) */
  reload(): void;
  readonly api: OvApi;
}

export interface OvLiveConfig<T> {
  group: OvGroup;
  /** How the period is sent: days=7|30|90 (most boards) or period=key (Financial, My Tasks) */
  periodParam: 'days' | 'period';
  /** Period picked at first when the API offers it, e.g. '7' */
  defaultPeriod?: string;
  /** The board from the response; null while loading, after an error and in mock mode (dashes and empty lists). */
  build: (dto: T | null, ctx: OvCtx) => OvPage;
}

/**
 * A board fed by the Dashboard service: loads /filters, then the board for the picked organization, site and period, and
 * again whenever one of them changes. In mock mode nothing is called and the board is built without data.
 */
export class OvLive<T> {
  private readonly api = inject(OvApi);
  private readonly lists = inject(OvLists);
  private readonly toaster = inject(Toast);
  readonly mock = isMockMode();

  readonly filters = signal<OvFilterView | null>(null);
  readonly status = signal<'loading' | 'ready' | 'error'>('loading');
  private readonly data = signal<T | null>(null);
  private sub: Subscription | null = null;

  private readonly ctx: Omit<OvCtx, 'periodLabel'> = {
    list: (spec) => this.openList(spec),
    toast: (m) => this.toaster.show(m),
    reload: () => this.reload(),
    api: this.api,
  };

  readonly page = computed(() => {
    const f = this.filters();
    const label = f?.periods.find((p) => p.id === f.period)?.name ?? '';
    return this.cfg.build(this.data(), { ...this.ctx, periodLabel: label });
  });

  constructor(private readonly cfg: OvLiveConfig<T>) {
    inject(DestroyRef).onDestroy(() => this.sub?.unsubscribe());
    if (this.mock) {
      this.status.set('ready');
      return;
    }
    this.api.filters(cfg.group).subscribe({
      next: (dto) => {
        this.filters.set(this.toView(dto));
        this.reload();
      },
      error: (err) => {
        // The board still loads with the API's default filters
        this.toaster.show(apiError(err, 'Could not load the filter options.'));
        this.filters.set({ organizations: [], sites: [], periods: [], organizationId: '', siteId: '', period: '' });
        this.reload();
      },
    });
  }

  /** The filters as query parameters (also used by the lists) */
  query(): Record<string, string> {
    const f = this.filters();
    const q: Record<string, string> = {};
    if (f?.organizationId) q['organizationId'] = f.organizationId;
    if (f?.siteId) q['siteId'] = f.siteId;
    if (f?.period) q[this.cfg.periodParam] = f.period;
    return q;
  }

  /** Picks an organization (sites outside it are dropped), site or period, and reloads */
  set(change: Partial<Pick<OvFilterView, 'organizationId' | 'siteId' | 'period'>>): void {
    const f = this.filters();
    if (!f) return;
    const next = { ...f, ...change };
    if (change.organizationId !== undefined) {
      const org = f.organizations.find((o) => o.id === change.organizationId);
      if (org && next.siteId && !(org.siteIds ?? []).includes(next.siteId)) next.siteId = '';
    }
    this.filters.set(next);
    this.reload();
  }

  /** The sites of the picked organization (all when none is picked) */
  sitesFor(f: OvFilterView): OvOption[] {
    const org = f.organizations.find((o) => o.id === f.organizationId);
    return org?.siteIds ? f.sites.filter((s) => org.siteIds!.includes(s.id)) : f.sites;
  }

  reload(): void {
    if (this.mock) return;
    this.sub?.unsubscribe();
    this.status.set('loading');
    this.sub = this.api.board<T>(this.cfg.group, this.query()).subscribe({
      next: (dto) => {
        this.data.set(dto);
        this.status.set('ready');
      },
      error: (err) => {
        this.data.set(null);
        this.status.set('error');
        this.toaster.show(apiError(err, 'Could not load the dashboard.'));
      },
    });
  }

  private openList(spec: Omit<OvListSpec, 'group' | 'query'> & { params?: Record<string, string> }): void {
    if (this.mock) return;
    const { params, ...rest } = spec;
    this.lists.show({ ...rest, group: this.cfg.group, query: { ...this.query(), ...(params ?? {}) } });
  }

  private toView(dto: FiltersDto): OvFilterView {
    const periods: OvOption[] =
      this.cfg.periodParam === 'days'
        ? (dto.days ?? []).map((d) => ({ id: String(d), name: `Last ${d} Days` }))
        : (dto.periods ?? []).map((p) => (typeof p === 'string' ? { id: p, name: PERIOD_NAMES[p] ?? p } : { id: p.key, name: p.name }));
    const fallback = this.cfg.periodParam === 'days' ? (dto.defaultDays != null ? String(dto.defaultDays) : '') : dto.defaultPeriod ?? '';
    const wanted = this.cfg.defaultPeriod && periods.some((p) => p.id === this.cfg.defaultPeriod) ? this.cfg.defaultPeriod : fallback;
    return {
      organizations: (dto.organizations ?? []).map((o) => ({ id: o.id, name: o.name, siteIds: o.siteIds ?? [] })),
      sites: (dto.sites ?? []).map((s) => ({ id: s.id, name: s.name })),
      periods,
      organizationId: '',
      siteId: '',
      period: periods.some((p) => p.id === wanted) ? wanted : periods[0]?.id ?? '',
    };
  }
}
