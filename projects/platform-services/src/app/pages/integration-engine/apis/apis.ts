import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  ArrowUp, BookOpen, Braces, ChartColumn, ChartNoAxesColumnIncreasing, ChevronDown, ChevronLeft, ChevronRight, CircleCheck, CirclePause, Code, Copy,
  Download, EllipsisVertical, ExternalLink, FileText, Layers, LucideAngularModule, Pencil, Play, Plus, Rocket, Search, ShieldCheck, Timer, Upload, Users, X
} from 'lucide-angular';
import { CartesianChart, Kpi, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, dateLabel, downloadCsv, nextId, num } from '../../../kit';
import { parseCsv, readPickedFile } from '../../checklist-engine/checklist-common';
import { ApiPage, IntegrationApi, percent, plural, when } from '../integration-api';
import { ApiConsumers } from './api-consumers';
import { IeSectionKey, IeTabs, ieCrumbs, randomInt, stampNow } from '../integration-common';
import { IeSection, IntegrationStore } from '../integration-sections';
import {
  API_BASE_URL, API_CONSUMERS, APIS, AUTHS, AUTH_LABEL, ApiAuth, ApiCatalogueEntry, ApiCatalogueRow, ApiDef, ApiResource, ApiStatus, AVG_RESPONSE_MS, CALLS_GROWTH, CATALOGUE_TOTALS,
  CodeLang, HttpMethod, LANGS, METHODS, MODULES, MODULE_KEYS, RESOURCES, RESPONSE_DELTA, STATUSES, SUCCESS_RATE, TEST_CALLS, TOTAL_CALLS_30D,
  TestCall, USAGE_LABELS, USAGE_VALUES
} from './apis.data';

interface ApiForm {
  name: string;
  module: string;
  method: HttpMethod;
  endpoint: string;
  auth: ApiAuth;
  rateLimit: number;
  version: string;
  status: ApiStatus;
  description: string;
  sampleRequest: string;
  sampleResponse: string;
}

interface Summary {
  totalApis: number; active: number; deprecated: number; apiConsumers: number; totalApiCalls30Days: number; avgResponseMs: number | null; avgResponseChangePercent: number | null;
  successRate: number | null;
}
interface Usage { totalCalls: number; changePercent: number | null; points: { day: string; calls: number }[] }
interface Options { modules: string[]; methods: HttpMethod[]; statuses: ApiStatus[]; authTypes: ApiAuth[]; testAvailable: boolean }
interface TestRow { apiName: string; method: HttpMethod; at: string; statusCode: number | null; success: boolean; durationMs: number; error: string | null }
interface TestResult { success: boolean; statusCode: number | null; durationMs: number; error: string | null; url: string; json: unknown; body: string | null }

const SAMPLE_LANGS: Record<CodeLang, string> = { cURL: 'curl', JavaScript: 'javascript', Python: 'python', 'C#': 'csharp' };
const signed = (v: number) => `${v > 0 ? '+' : ''}${num(v, v % 1 ? 1 : 0)}%`;
const defOf = (r: ApiCatalogueRow): ApiDef => ({
  id: r.id, name: r.name, description: '', module: r.module, method: r.method, endpoint: r.path, status: r.status, auth: r.auth, rateLimit: 0, version: r.version, lastUpdated: when(r.updatedAt)
});

const EMPTY_FORM: ApiForm = { name: '', module: 'Asset360', method: 'GET', endpoint: '/api/v1/', auth: 'OAuth2', rateLimit: 1000, version: 'v1.0', status: 'Active', description: '', sampleRequest: '', sampleResponse: '' };
const PAGE_SIZE = 5;

@Component({
  selector: 'sps-integration-apis',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, CartesianChart, IeTabs, IeSection, ApiConsumers],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../integration-common.css', './apis.css'],
  templateUrl: './apis.html',
  host: { '(document:click)': 'closeMenus()' }
})
export class ApisPage {
  private readonly toast = inject(Toast);
  private readonly store = inject(IntegrationStore);
  protected readonly live = inject(IntegrationApi);
  protected readonly api = this.live.api;

  protected readonly crumbs = ieCrumbs('APIs');
  protected readonly section = signal<IeSectionKey | null>(null);
  protected readonly i = {
    Layers, Code, Plus, Upload, ChevronDown, Search, EllipsisVertical, Pencil, Play, ChevronLeft, ChevronRight, ChartNoAxesColumnIncreasing, ArrowUp,
    Braces, Copy, BookOpen, FileText, ExternalLink, Download, Rocket, X, CircleCheck
  };
  protected readonly num = num;
  protected readonly options = signal<Options>({ modules: MODULE_KEYS, methods: METHODS, statuses: STATUSES, authTypes: AUTHS, testAvailable: true });
  protected readonly langs = LANGS;
  protected readonly resources = signal<ApiResource[]>(this.api ? [] : RESOURCES);
  private readonly usage = signal<Usage | null>(null);
  private readonly counts = signal<Summary | null>(null);
  protected readonly usageLabels = computed(() => (this.api ? (this.usage()?.points ?? []).map((p, k) => (k % 3 ? '' : dateLabel(new Date(p.day)).replace(/ \d{4}$/, ''))) : USAGE_LABELS));
  protected readonly usageSeries = computed(() => [
    { name: 'API Calls', values: this.api ? (this.usage()?.points ?? []).map((p) => p.calls) : USAGE_VALUES, color: RA_COLORS.violet, type: 'line' as const, area: true }
  ]);
  protected readonly totalCalls = computed(() => (this.api ? this.usage()?.totalCalls ?? 0 : TOTAL_CALLS_30D));
  /** Change against the 30 days before; no comparison without calls then */
  protected readonly change = computed(() => (this.api ? this.usage()?.changePercent ?? null : 1));
  protected readonly callsGrowth = computed(() => (this.api ? (this.change() === null ? '–' : signed(this.change()!)) : CALLS_GROWTH));

  // ===== Catalogue state =====
  protected readonly apis = signal<ApiDef[]>(this.api ? [] : APIS.map((a) => ({ ...a })));
  private readonly total = signal(0);
  /** The selected API in full, and its example (api mode) */
  private readonly detail = signal<ApiCatalogueEntry | null>(null);
  private readonly example = signal<{ request: string; response: string } | null>(null);
  /** The API a second click deletes */
  protected readonly confirmDelete = signal<string | null>(null);
  protected readonly selectedId = signal(this.api ? '' : 'API-003');
  protected readonly checked = signal<Set<string>>(new Set());
  protected readonly query = signal('');
  protected readonly moduleFilter = signal('');
  protected readonly methodFilter = signal('');
  protected readonly statusFilter = signal('');
  protected readonly page = signal(1);
  protected readonly menuFor = signal<string | null>(null);
  protected readonly ioMenu = signal(false);
  protected readonly tests = signal<TestCall[]>(TEST_CALLS.map((t) => ({ ...t })));

  constructor() {
    effect(() => { if (!this.section()) { this.listParams(); this.page(); untracked(() => this.readRows()); } });
    effect(() => {
      if (this.section()) return;
      untracked(() => {
        this.live.read<Options>('api-options', 'catalogue/options', (o) => this.options.set(o));
        this.live.read<{ name: string; kind: string; url: string }[]>('api-resources', 'catalogue/resources', (list) => this.resources.set(list.map((r) => ({
          label: r.name, url: r.url, kind: /postman/i.test(r.name) ? 'postman' : /sdk/i.test(r.name) ? 'sdk' : /guide/i.test(r.name) ? 'guide' : 'docs'
        }))));
        this.readFigures();
        this.readTests();
      });
    });
    effect(() => { const id = this.selectedId(); if (!this.section()) untracked(() => this.readDetail(id)); });
    effect(() => { const id = this.selectedId(); const lang = this.lang(); if (!this.section()) untracked(() => this.readExample(id, lang)); });
  }

  private readonly listParams = computed<Record<string, string>>(() => ({
    ...(this.query().trim() ? { search: this.query().trim() } : {}), ...(this.moduleFilter() ? { module: this.moduleFilter() } : {}), ...(this.methodFilter() ? { method: this.methodFilter() } : {}),
    ...(this.statusFilter() ? { status: this.statusFilter() } : {})
  }));

  private readRows(): void {
    this.live.read<ApiPage<ApiCatalogueRow>>('api-rows', 'catalogue', (p) => {
      this.total.set(p.total);
      if (!p.items.length && p.total && this.page() > 1) { this.page.set(this.pageCount()); return; }
      this.apis.set(p.items.map(defOf));
      if (!this.selectedId() && p.items[0]) this.selectedId.set(p.items[0].id);
    }, { ...this.listParams(), page: this.page(), pageSize: PAGE_SIZE });
  }

  private readFigures(): void {
    this.live.read<Summary>('api-summary', 'catalogue/summary', (s) => this.counts.set(s));
    this.live.read<Usage>('api-usage', 'catalogue/usage', (u) => this.usage.set(u));
  }

  private readTests(): void {
    this.live.read<TestRow[]>('api-tests', 'catalogue/tests', (rows) => this.tests.set(rows.map((t) => ({
      time: when(t.at), api: t.apiName, method: t.method, status: t.statusCode ?? 'No answer', ms: Math.round(t.durationMs), failed: !t.success
    }))), { limit: 4 });
  }

  private readDetail(id: string): void {
    this.detail.set(null);
    if (id) this.live.read<{ api: ApiCatalogueEntry }>('api-detail', `catalogue/${id}`, (d) => this.detail.set(d.api));
  }

  private readExample(id: string, lang: CodeLang): void {
    if (!id) { this.example.set(null); return; }
    this.live.read<{ request: string; response: string }>('api-example', `catalogue/${id}/example`, (e) => this.example.set(e), { language: SAMPLE_LANGS[lang] });
  }

  private refresh(): void {
    this.readRows();
    this.readFigures();
    this.readDetail(this.selectedId());
    this.readExample(this.selectedId(), this.lang());
  }

  // APIs in the catalogue that are not loaded on this page (seed figures from the design)
  private readonly unloaded = {
    total: CATALOGUE_TOTALS.total - APIS.length,
    active: CATALOGUE_TOTALS.active - APIS.filter((a) => a.status === 'Active').length,
    deprecated: CATALOGUE_TOTALS.deprecated - APIS.filter((a) => a.status === 'Deprecated').length
  };

  protected readonly kpis = computed<Kpi[]>(() => {
    if (this.api) {
      const s = this.counts();
      const n = (v: number | null | undefined) => (v === undefined || v === null ? '–' : num(v));
      const change = s?.avgResponseChangePercent ?? null;
      return [
        { label: 'Total APIs', value: n(s?.totalApis), icon: Code, tone: 'white' },
        { label: 'Active APIs', value: n(s?.active), icon: CircleCheck, tone: 'white' },
        { label: 'Deprecated', value: n(s?.deprecated), icon: CirclePause, tone: 'white' },
        { label: 'API Consumers', value: n(s?.apiConsumers), icon: Users, tone: 'white' },
        { label: 'Total API Calls (30 Days)', value: n(s?.totalApiCalls30Days), icon: ChartColumn, tone: 'white' },
        { label: 'Avg. Response Time', value: n(s?.avgResponseMs), ...(s?.avgResponseMs ? { suffix: 'ms' } : {}), icon: Timer, tone: 'white', ...(change === null ? {} : { delta: signed(change), deltaGood: change <= 0 }) },
        { label: 'Success Rate', value: percent(s?.successRate), icon: ShieldCheck, tone: 'white' }
      ];
    }
    const list = this.apis();
    return [
      { label: 'Total APIs', value: num(this.unloaded.total + list.length), icon: Code, tone: 'white' },
      { label: 'Active APIs', value: num(this.unloaded.active + list.filter((a) => a.status === 'Active').length), icon: CircleCheck, tone: 'white' },
      { label: 'Deprecated', value: num(this.unloaded.deprecated + list.filter((a) => a.status === 'Deprecated').length), icon: CirclePause, tone: 'white' },
      { label: 'API Consumers', value: String(API_CONSUMERS), icon: Users, tone: 'white' },
      { label: 'Total API Calls (30 Days)', value: num(TOTAL_CALLS_30D + this.tests().length - TEST_CALLS.length), icon: ChartColumn, tone: 'white' },
      { label: 'Avg. Response Time', value: String(AVG_RESPONSE_MS), suffix: 'ms', icon: Timer, tone: 'white', delta: RESPONSE_DELTA, deltaGood: true },
      { label: 'Success Rate', value: SUCCESS_RATE, icon: ShieldCheck, tone: 'white' }
    ];
  });

  protected readonly filtered = computed(() => {
    const q = this.query().trim().toLowerCase();
    return this.apis().filter((a) =>
      (!q || `${a.name} ${a.endpoint} ${a.module}`.toLowerCase().includes(q)) &&
      (!this.moduleFilter() || a.module === this.moduleFilter()) &&
      (!this.methodFilter() || a.method === this.methodFilter()) &&
      (!this.statusFilter() || a.status === this.statusFilter()));
  });
  protected readonly pageCount = computed(() => Math.max(1, Math.ceil((this.api ? this.total() : this.filtered().length) / PAGE_SIZE)));
  protected readonly pageNumbers = computed(() => Array.from({ length: this.pageCount() }, (_, k) => k + 1));
  protected readonly pageRows = computed(() => {
    if (this.api) return this.apis();
    const p = Math.min(this.page(), this.pageCount());
    return this.filtered().slice((p - 1) * PAGE_SIZE, p * PAGE_SIZE);
  });
  protected readonly rangeLabel = computed(() => {
    const n = this.api ? this.total() : this.filtered().length;
    if (!n) return 'Showing 0 of 0';
    const p = Math.min(this.page(), this.pageCount());
    return `Showing ${(p - 1) * PAGE_SIZE + 1} – ${Math.min(p * PAGE_SIZE, n)} of ${n}`;
  });
  protected readonly allOnPageChecked = computed(() => this.pageRows().length > 0 && this.pageRows().every((r) => this.checked().has(r.id)));
  protected readonly selected = computed<ApiDef | null>(() => {
    const d = this.detail();
    if (!this.api) return this.sampleSelected();
    return d ? { ...defOf(d), description: d.description ?? '', rateLimit: d.rateLimitPerMinute ?? 0, authText: d.authDetail || AUTH_LABEL[d.auth] || d.auth, dataFormat: d.dataFormat } : null;
  });
  private readonly sampleSelected = computed(() => this.apis().find((a) => a.id === this.selectedId()) ?? this.apis()[0] ?? null);
  protected readonly moduleLong = (m: string) => MODULES[m] ?? m;
  protected readonly authLabel = (a: ApiAuth) => AUTH_LABEL[a];

  // ===== Example request / response =====
  protected readonly codeMode = signal<'request' | 'response'>('request');
  protected readonly lang = signal<CodeLang>('cURL');
  protected readonly codeLines = computed(() => {
    if (this.api) return ((this.codeMode() === 'request' ? this.example()?.request : this.example()?.response) ?? '').split('\n');
    const api = this.selected();
    if (!api) return [];
    return (this.codeMode() === 'request' ? requestSample(api, this.lang()) : responseSample(api)).split('\n');
  });

  // ===== Filters / paging =====
  protected setFilter(which: 'query' | 'module' | 'method' | 'status', value: string): void {
    ({ query: this.query, module: this.moduleFilter, method: this.methodFilter, status: this.statusFilter })[which].set(value);
    this.page.set(1);
  }

  protected goPage(p: number): void {
    this.page.set(Math.min(Math.max(1, p), this.pageCount()));
  }

  protected select(a: ApiDef): void {
    this.selectedId.set(a.id);
  }

  protected toggleCheck(a: ApiDef, event: Event): void {
    event.stopPropagation();
    const next = new Set(this.checked());
    if (next.has(a.id)) next.delete(a.id);
    else next.add(a.id);
    this.checked.set(next);
    this.selectedId.set(a.id);
  }

  protected toggleAll(): void {
    const next = new Set(this.checked());
    const all = this.allOnPageChecked();
    this.pageRows().forEach((r) => (all ? next.delete(r.id) : next.add(r.id)));
    this.checked.set(next);
  }

  protected closeMenus(): void {
    this.menuFor.set(null);
    this.ioMenu.set(false);
  }

  protected openMenu(id: string, event: Event): void {
    event.stopPropagation();
    this.ioMenu.set(false);
    this.confirmDelete.set(null);
    this.menuFor.set(this.menuFor() === id ? null : id);
  }

  protected toggleIoMenu(event: Event): void {
    event.stopPropagation();
    this.menuFor.set(null);
    this.ioMenu.set(!this.ioMenu());
  }

  // ===== Row actions =====
  protected setStatus(a: ApiDef, status: ApiStatus): void {
    if (this.api) {
      this.live.save(this.live.put(`catalogue/${a.id}/status`, { status }), () => this.toast.show(`${a.name} marked ${status}`), () => this.refresh());
      return;
    }
    this.apis.update((list) => list.map((x) => (x.id === a.id ? { ...x, status, lastUpdated: stampNow() } : x)));
    this.toast.show(`${a.name} marked ${status}`);
  }

  protected remove(a: ApiDef): void {
    if (this.api) {
      if (this.confirmDelete() !== a.id) { this.confirmDelete.set(a.id); return; }
      this.menuFor.set(null);
      this.live.save(this.live.remove(`catalogue/${a.id}`), () => {
        this.checked.update((ids) => new Set([...ids].filter((id) => id !== a.id)));
        if (this.selectedId() === a.id) this.selectedId.set('');
        this.toast.show(`${a.name} deleted`);
        this.refresh();
      });
      return;
    }
    this.menuFor.set(null);
    this.apis.update((list) => list.filter((x) => x.id !== a.id));
    const next = new Set(this.checked());
    next.delete(a.id);
    this.checked.set(next);
    if (this.selectedId() === a.id) this.selectedId.set(this.apis()[0]?.id ?? '');
    this.goPage(this.page());
    this.toast.show(`${a.name} deleted`);
  }

  // Api mode: Test API sends the call for real, so its values are asked first
  protected readonly testOpen = signal(false);
  protected readonly testResult = signal<{ ok: boolean; line: string; body: string } | null>(null);
  protected readonly testError = signal('');
  protected testValues: { name: string; value: string }[] = [];
  protected testBody = '';

  private openTest(): void {
    const d = this.detail();
    if (!d) return;
    if (!this.options().testAvailable) { this.toast.show('Test API is off: the service has no gateway address configured'); return; }
    this.testValues = [...new Set([...d.path.matchAll(/\{([^}]+)\}/g)].map((m) => m[1]))].map((name) => ({ name, value: d.sampleValues?.[name] ?? '' }));
    this.testBody = ['POST', 'PUT', 'PATCH'].includes(d.method) ? d.sampleRequest ?? '{}' : '';
    this.testResult.set(null);
    this.testError.set('');
    this.testOpen.set(true);
  }

  protected sendTest(): void {
    const d = this.detail();
    if (!d) return;
    const missing = this.testValues.find((v) => !v.value.trim());
    if (missing) { this.testError.set(`Give a value for ${missing.name}`); return; }
    let body: unknown = null;
    if (this.testBody.trim()) {
      try { body = JSON.parse(this.testBody); } catch { this.testError.set('The body must be valid JSON'); return; }
    }
    this.testError.set('');
    this.live.save(this.live.post<TestResult>(`catalogue/${d.id}/test`, { values: Object.fromEntries(this.testValues.map((v) => [v.name, v.value.trim()])), body }), (r) => {
      this.testResult.set({
        ok: r.success, line: `${r.statusCode ?? 'No answer'} in ${num(Math.round(r.durationMs))} ms${r.error ? ` – ${r.error}` : ''}`,
        body: r.json !== null && r.json !== undefined ? JSON.stringify(r.json, null, 2) : r.body ?? ''
      });
    }, () => this.readTests());
  }

  protected testApi(): void {
    if (this.api) { this.openTest(); return; }
    const a = this.selected();
    if (!a) return;
    if (a.status !== 'Active') {
      this.toast.show(`${a.name} is ${a.status.toLowerCase()} — only active APIs can be tested`);
      return;
    }
    const ms = randomInt(120, 320);
    const status = a.method === 'POST' ? 201 : a.method === 'DELETE' ? 204 : 200;
    this.tests.update((list) => [{ time: stampNow(), api: a.name, method: a.method, status, ms }, ...list]);
    this.store.log('INFO', `${a.method} ${a.endpoint}`, `Test call: ${status}`, ms);
    this.toast.show(`${a.method} ${a.endpoint} → ${status} in ${ms} ms`);
  }

  protected copyCode(): void {
    const text = this.codeLines().join('\n');
    navigator.clipboard?.writeText(text).then(
      () => this.toast.show(`${this.codeMode() === 'request' ? this.lang() + ' request' : 'Response'} copied to clipboard`),
      () => this.toast.show('Copy failed — select the code and copy manually')
    );
  }

  // ===== Create / edit drawer =====
  protected readonly drawerOpen = signal(false);
  protected readonly editingId = signal<string | null>(null);
  protected form: ApiForm = { ...EMPTY_FORM };
  protected readonly errors = signal<Record<string, string>>({});

  protected openCreate(): void {
    this.editingId.set(null);
    this.editing = null;
    this.form = { ...EMPTY_FORM };
    if (this.api) this.form.module = this.options().modules[0] ?? '';
    this.errors.set({});
    this.drawerOpen.set(true);
  }

  protected openEdit(a: ApiDef | null): void {
    if (!a) return;
    if (this.api) {
      this.live.read<{ api: ApiCatalogueEntry }>('api-edit', `catalogue/${a.id}`, ({ api }) => {
        this.editing = api;
        this.editingId.set(api.id);
        this.form = {
          name: api.name, module: api.module, method: api.method, endpoint: api.path, auth: api.auth, rateLimit: api.rateLimitPerMinute ?? 1000, version: api.version, status: api.status,
          description: api.description ?? '', sampleRequest: api.sampleRequest ?? '', sampleResponse: api.sampleResponse ?? ''
        };
        this.errors.set({});
        this.drawerOpen.set(true);
      });
      return;
    }
    this.editingId.set(a.id);
    this.form = { name: a.name, module: a.module, method: a.method, endpoint: a.endpoint, auth: a.auth, rateLimit: a.rateLimit, version: a.version, status: a.status, description: a.description, sampleRequest: '', sampleResponse: '' };
    this.errors.set({});
    this.drawerOpen.set(true);
  }

  protected closeDrawer(): void {
    this.drawerOpen.set(false);
  }

  /** The API being edited: what the form doesn't show is sent back as it was */
  private editing: ApiCatalogueEntry | null = null;

  private saveLive(): void {
    const f = this.form;
    const errors: Record<string, string> = {};
    if (!f.name.trim()) errors['name'] = 'API name is required';
    if (!/^\/\S+$/.test(f.endpoint.trim())) errors['endpoint'] = 'Endpoint must look like /api/v1/resource';
    if (!(f.rateLimit >= 1)) errors['rateLimit'] = 'Rate limit is required';
    if (!f.version.trim()) errors['version'] = 'Version is required';
    for (const key of ['sampleRequest', 'sampleResponse'] as const) {
      if (!f[key].trim()) continue;
      try { JSON.parse(f[key]); } catch { if ((this.editing?.dataFormat ?? 'JSON') === 'JSON') errors[key] = 'Must be valid JSON'; }
    }
    this.errors.set(errors);
    if (Object.keys(errors).length) return;
    const was = this.editing;
    const body = {
      ...(was ? {
        code: was.code, authDetail: was.auth === f.auth ? was.authDetail : null, dataFormat: was.dataFormat, tags: was.tags, sampleValues: was.sampleValues, documentationUrl: was.documentationUrl, replacedBy: was.replacedBy
      } : {}),
      name: f.name.trim(), description: f.description.trim() || null, module: f.module, method: f.method, path: f.endpoint.trim(), auth: f.auth, rateLimitPerMinute: f.rateLimit, version: f.version.trim(),
      status: f.status, sampleRequest: f.sampleRequest.trim() || null, sampleResponse: f.sampleResponse.trim() || null
    };
    this.live.save(was ? this.live.put<{ id: string }>(`catalogue/${was.id}`, body) : this.live.post<{ id: string }>('catalogue', body), (saved) => {
      this.drawerOpen.set(false);
      this.toast.show(`${body.name} ${was ? 'updated' : 'created'}`);
      if (!was) this.page.set(1);
      this.selectedId.set(saved.id);
      this.refresh();
    });
  }

  /** Whether the method has a body, for the form */
  protected hasBody(): boolean {
    return ['POST', 'PUT', 'PATCH'].includes(this.form.method);
  }

  private importLive(event: Event): void {
    readPickedFile(event, (text, name) => {
      let body: unknown;
      if (/\.json$/i.test(name)) {
        try { body = { document: JSON.parse(text) }; } catch { this.toast.show(`${name} is not valid JSON`); return; }
      } else {
        const clean = text.replace(/^\uFEFF/, '');
        const header = (parseCsv(`-\n${clean.split(/\r?\n/).find((l) => l.trim()) ?? ''}`)[0] ?? []).map((h) => h.toLowerCase());
        const at = (...names: string[]) => header.findIndex((h) => names.includes(h));
        const cols = {
          name: at('name', 'api name'), path: at('endpoint', 'path'), module: at('module'), method: at('method'), status: at('status'), auth: at('auth', 'authentication'),
          version: at('version'), description: at('description'), rate: at('rate limit', 'rate limit per minute', 'rate limit (per minute)')
        };
        if (cols.name < 0 || cols.path < 0) { this.toast.show('CSV needs at least "Name" and "Endpoint" columns'); return; }
        const rows = parseCsv(clean).map((cells) => {
          const pick = (k: number) => (k >= 0 ? cells[k]?.trim() || null : null);
          return {
            name: pick(cols.name), path: pick(cols.path), module: pick(cols.module), method: pick(cols.method), status: pick(cols.status), auth: pick(cols.auth), version: pick(cols.version),
            description: pick(cols.description), rateLimitPerMinute: Number((pick(cols.rate) ?? '').replace(/,/g, '')) || null
          };
        }).filter((r) => r.name || r.path);
        if (!rows.length) { this.toast.show('No valid rows found in the file'); return; }
        body = { rows };
      }
      this.live.save(this.live.post<{ created: string[]; skipped: string[]; problems: string[] }>('catalogue/import', body), (r) => {
        const refused = [...r.skipped, ...r.problems];
        this.toast.show(`${plural(r.created.length, 'API')} imported` + (refused.length ? `; ${refused.length} skipped – ${refused[0]}` : ''));
        this.page.set(1);
        this.refresh();
      });
    });
  }

  protected save(): void {
    if (this.api) { this.saveLive(); return; }
    const f = this.form;
    const errors: Record<string, string> = {};
    if (!f.name.trim()) errors['name'] = 'API name is required';
    if (!/^\/api\/v\d+\/\S+/.test(f.endpoint.trim())) errors['endpoint'] = 'Endpoint must look like /api/v1/resource';
    else if (this.apis().some((a) => a.id !== this.editingId() && a.method === f.method && a.endpoint === f.endpoint.trim())) errors['endpoint'] = `${f.method} ${f.endpoint.trim()} already exists`;
    if (!(f.rateLimit >= 1)) errors['rateLimit'] = 'Rate limit is required';
    if (!f.version.trim()) errors['version'] = 'Version is required';
    this.errors.set(errors);
    if (Object.keys(errors).length) return;

    const { sampleRequest: _request, sampleResponse: _response, ...shown } = f;
    const values = { ...shown, name: f.name.trim(), endpoint: f.endpoint.trim(), version: f.version.trim(), description: f.description.trim() || `${f.method} ${f.endpoint.trim()}`, lastUpdated: stampNow() };
    const id = this.editingId();
    if (id) {
      this.apis.update((list) => list.map((a) => (a.id === id ? { ...a, ...values } : a)));
      this.toast.show(`${values.name} updated`);
    } else {
      const newId = nextId(this.apis().map((a) => a.id), 'API-', 3);
      this.apis.update((list) => [{ id: newId, ...values, response: { ok: true } }, ...list]);
      this.selectedId.set(newId);
      this.page.set(1);
      this.toast.show(`${values.name} created`);
    }
    this.drawerOpen.set(false);
  }

  // ===== Import / export =====
  /** Api mode: the server makes the file */
  protected exportAs(format: 'csv' | 'xlsx' | 'openapi'): void {
    this.ioMenu.set(false);
    const name = format === 'openapi' ? 'asset360-openapi.json' : `api-catalogue.${format}`;
    this.live.file('catalogue/export', name, { format, ...(this.checked().size ? { ids: [...this.checked()].join(',') } : this.listParams()) });
  }

  protected exportCsv(): void {
    if (this.api) { this.exportAs('csv'); return; }
    const rows = this.checked().size ? this.apis().filter((a) => this.checked().has(a.id)) : this.filtered();
    downloadCsv('api-catalogue', ['Name', 'Module', 'Method', 'Endpoint', 'Status', 'Auth', 'Rate Limit', 'Version'],
      rows.map((a) => [a.name, a.module, a.method, a.endpoint, a.status, a.auth, a.rateLimit, a.version]));
    this.ioMenu.set(false);
  }

  protected importCsv(event: Event): void {
    if (this.api) { this.importLive(event); return; }
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    file.text().then((text) => {
      const lines = text.split(/\r?\n/).filter((l) => l.trim());
      const header = (lines.shift() ?? '').toLowerCase().split(',').map((h) => h.trim());
      const col = (name: string) => header.indexOf(name);
      if (col('name') < 0 || col('endpoint') < 0) {
        this.toast.show('CSV needs at least "Name" and "Endpoint" columns');
        return;
      }
      const added: ApiDef[] = [];
      const ids = this.apis().map((a) => a.id);
      for (const line of lines) {
        const cells = line.split(',').map((c) => c.trim().replace(/^"|"$/g, ''));
        const pick = (name: string) => (col(name) >= 0 ? cells[col(name)] ?? '' : '');
        const method = pick('method').toUpperCase() as HttpMethod;
        const status = pick('status') as ApiStatus;
        const auth = pick('auth') as ApiAuth;
        if (!pick('name') || !pick('endpoint')) continue;
        const id = nextId([...ids, ...added.map((a) => a.id)], 'API-', 3);
        added.push({
          id, name: pick('name'), description: `${pick('name')} (imported)`, module: MODULE_KEYS.includes(pick('module')) ? pick('module') : 'Asset360',
          method: METHODS.includes(method) ? method : 'GET', endpoint: pick('endpoint'), status: STATUSES.includes(status) ? status : 'Draft',
          auth: AUTHS.includes(auth) ? auth : 'OAuth2', rateLimit: Number(pick('rate limit')) || 1000, version: pick('version') || 'v1.0', lastUpdated: stampNow()
        });
      }
      this.apis.update((list) => [...added, ...list]);
      this.page.set(1);
      this.toast.show(added.length ? `${added.length} API(s) imported` : 'No valid rows found in the file');
    });
  }

  protected openResource(r: ApiResource): void {
    if (r.url) {
      const own = '/api/integration-engine/';
      if (r.url.startsWith(own)) this.live.file(r.url.slice(own.length), r.kind === 'postman' ? 'asset360-apis.postman_collection.json' : 'asset360-openapi.json');
      else window.open(r.url, '_blank', 'noopener');
      return;
    }
    if (r.kind === 'postman') {
      const collection = {
        info: { name: 'Asset360 APIs', schema: 'https://schema.getpostman.com/json/collection/v2.1.0/collection.json' },
        item: this.apis().map((a) => ({ name: a.name, request: { method: a.method, url: `${API_BASE_URL}${a.endpoint}`, auth: { type: a.auth === 'OAuth2' ? 'oauth2' : 'apikey' } } }))
      };
      const url = URL.createObjectURL(new Blob([JSON.stringify(collection, null, 2)], { type: 'application/json' }));
      const link = document.createElement('a');
      link.href = url;
      link.download = 'asset360-apis.postman_collection.json';
      link.click();
      URL.revokeObjectURL(url);
      this.toast.show('Postman collection downloaded');
      return;
    }
    this.toast.show(`Opening ${r.label}…`);
  }

  protected statusTone(s: ApiStatus): string {
    return s === 'Active' ? 'green' : s === 'Deprecated' ? 'amber' : 'grey';
  }

  protected methodTone(m: HttpMethod): string {
    return { GET: 'blue', POST: 'green', PUT: 'amber', PATCH: 'purple', DELETE: 'red' }[m];
  }

  protected moduleTone(m: string): string {
    return { People360: 'pink', Asset360: 'blue', 'IoT Engine': 'teal', Maintenance: 'amber', Inventory: 'green', Financial: 'purple' }[m] ?? 'purple';
  }
}

/** Code sample for calling an API in the chosen language */
function requestSample(a: ApiDef, lang: CodeLang): string {
  const url = `${API_BASE_URL}${a.endpoint.replace('{id}', a.sampleId ?? '123')}`;
  const body = a.body ? JSON.stringify(a.body, null, 2) : '';
  const hasBody = !!a.body;
  switch (lang) {
    case 'cURL':
      return [
        `curl -X ${a.method} \\`,
        `  "${url}" \\`,
        `  -H "Authorization: Bearer <access_token>" \\`,
        `  -H "Accept: application/json"${hasBody ? ' \\' : ''}`,
        ...(hasBody ? [`  -H "Content-Type: application/json" \\`, `  -d '${JSON.stringify(a.body)}'`] : [])
      ].join('\n');
    case 'JavaScript':
      return [
        `const res = await fetch("${url}", {`,
        `  method: "${a.method}",`,
        `  headers: {`,
        `    Authorization: "Bearer <access_token>",`,
        `    Accept: "application/json"${hasBody ? ',' : ''}`,
        ...(hasBody ? [`    "Content-Type": "application/json"`] : []),
        `  }${hasBody ? ',' : ''}`,
        ...(hasBody ? [`  body: JSON.stringify(${body.replace(/\n/g, '\n  ')})`] : []),
        `});`,
        `const data = await res.json();`
      ].join('\n');
    case 'Python':
      return [
        `import requests`,
        ``,
        `resp = requests.${a.method.toLowerCase()}(`,
        `    "${url}",`,
        `    headers={"Authorization": "Bearer <access_token>", "Accept": "application/json"},`,
        ...(hasBody ? [`    json=${body.replace(/\n/g, '\n    ')},`] : []),
        `)`,
        `print(resp.status_code, resp.json())`
      ].join('\n');
    case 'C#':
      return [
        `using var client = new HttpClient();`,
        `client.DefaultRequestHeaders.Authorization = new("Bearer", "<access_token>");`,
        `var req = new HttpRequestMessage(HttpMethod.${a.method[0]}${a.method.slice(1).toLowerCase()}, "${url}");`,
        ...(hasBody ? [`req.Content = new StringContent(@"${JSON.stringify(a.body).replace(/"/g, '""')}", Encoding.UTF8, "application/json");`] : []),
        `var res = await client.SendAsync(req);`,
        `var json = await res.Content.ReadAsStringAsync();`
      ].join('\n');
  }
}

function responseSample(a: ApiDef): string {
  const status = a.method === 'POST' ? '201 Created' : a.method === 'DELETE' ? '204 No Content' : '200 OK';
  const lines = [`HTTP/1.1 ${status}`, 'Content-Type: application/json', `X-RateLimit-Limit: ${a.rateLimit}`];
  return a.method === 'DELETE' ? lines.join('\n') : [...lines, '', JSON.stringify(a.response ?? {}, null, 2)].join('\n');
}
