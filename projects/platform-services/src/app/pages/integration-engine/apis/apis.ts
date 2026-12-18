import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  ArrowUp, BookOpen, Braces, ChartColumn, ChartNoAxesColumnIncreasing, ChevronDown, ChevronLeft, ChevronRight, CircleCheck, CirclePause, Code, Copy,
  Download, EllipsisVertical, ExternalLink, FileText, Layers, LucideAngularModule, Pencil, Play, Plus, Rocket, Search, ShieldCheck, Timer, Upload, Users, X
} from 'lucide-angular';
import { CartesianChart, Kpi, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, downloadCsv, nextId, num } from '../../../kit';
import { IeSectionKey, IeTabs, ieCrumbs, randomInt, stampNow } from '../integration-common';
import { IeSection, IntegrationStore } from '../integration-sections';
import {
  API_BASE_URL, API_CONSUMERS, APIS, AUTHS, AUTH_LABEL, ApiAuth, ApiDef, ApiResource, ApiStatus, AVG_RESPONSE_MS, CALLS_GROWTH, CATALOGUE_TOTALS,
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
}

const EMPTY_FORM: ApiForm = { name: '', module: 'Asset360', method: 'GET', endpoint: '/api/v1/', auth: 'OAuth2', rateLimit: 1000, version: 'v1.0', status: 'Active', description: '' };
const PAGE_SIZE = 5;

@Component({
  selector: 'sps-integration-apis',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, CartesianChart, IeTabs, IeSection],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../integration-common.css', './apis.css'],
  templateUrl: './apis.html',
  host: { '(document:click)': 'closeMenus()' }
})
export class ApisPage {
  private readonly toast = inject(Toast);
  private readonly store = inject(IntegrationStore);

  protected readonly crumbs = ieCrumbs('APIs');
  protected readonly section = signal<IeSectionKey | null>(null);
  protected readonly i = {
    Layers, Code, Plus, Upload, ChevronDown, Search, EllipsisVertical, Pencil, Play, ChevronLeft, ChevronRight, ChartNoAxesColumnIncreasing, ArrowUp,
    Braces, Copy, BookOpen, FileText, ExternalLink, Download, Rocket, X, CircleCheck
  };
  protected readonly num = num;
  protected readonly modules = MODULE_KEYS;
  protected readonly methods = METHODS;
  protected readonly statuses = STATUSES;
  protected readonly auths = AUTHS;
  protected readonly langs = LANGS;
  protected readonly resources = RESOURCES;
  protected readonly usageLabels = USAGE_LABELS;
  protected readonly usageSeries = [{ name: 'API Calls', values: USAGE_VALUES, color: RA_COLORS.violet, type: 'line' as const, area: true }];
  protected readonly totalCalls = TOTAL_CALLS_30D;
  protected readonly callsGrowth = CALLS_GROWTH;

  // ===== Catalogue state =====
  protected readonly apis = signal<ApiDef[]>(APIS.map((a) => ({ ...a })));
  protected readonly selectedId = signal('API-003');
  protected readonly checked = signal<Set<string>>(new Set());
  protected readonly query = signal('');
  protected readonly moduleFilter = signal('');
  protected readonly methodFilter = signal('');
  protected readonly statusFilter = signal('');
  protected readonly page = signal(1);
  protected readonly menuFor = signal<string | null>(null);
  protected readonly ioMenu = signal(false);
  protected readonly tests = signal<TestCall[]>(TEST_CALLS.map((t) => ({ ...t })));

  // APIs in the catalogue that are not loaded on this page (seed figures from the design)
  private readonly unloaded = {
    total: CATALOGUE_TOTALS.total - APIS.length,
    active: CATALOGUE_TOTALS.active - APIS.filter((a) => a.status === 'Active').length,
    deprecated: CATALOGUE_TOTALS.deprecated - APIS.filter((a) => a.status === 'Deprecated').length
  };

  protected readonly kpis = computed<Kpi[]>(() => {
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
  protected readonly pageCount = computed(() => Math.max(1, Math.ceil(this.filtered().length / PAGE_SIZE)));
  protected readonly pageNumbers = computed(() => Array.from({ length: this.pageCount() }, (_, k) => k + 1));
  protected readonly pageRows = computed(() => {
    const p = Math.min(this.page(), this.pageCount());
    return this.filtered().slice((p - 1) * PAGE_SIZE, p * PAGE_SIZE);
  });
  protected readonly rangeLabel = computed(() => {
    const n = this.filtered().length;
    if (!n) return 'Showing 0 of 0';
    const p = Math.min(this.page(), this.pageCount());
    return `Showing ${(p - 1) * PAGE_SIZE + 1} – ${Math.min(p * PAGE_SIZE, n)} of ${n}`;
  });
  protected readonly allOnPageChecked = computed(() => this.pageRows().length > 0 && this.pageRows().every((r) => this.checked().has(r.id)));
  protected readonly selected = computed(() => this.apis().find((a) => a.id === this.selectedId()) ?? this.apis()[0] ?? null);
  protected readonly moduleLong = (m: string) => MODULES[m] ?? m;
  protected readonly authLabel = (a: ApiAuth) => AUTH_LABEL[a];

  // ===== Example request / response =====
  protected readonly codeMode = signal<'request' | 'response'>('request');
  protected readonly lang = signal<CodeLang>('cURL');
  protected readonly codeLines = computed(() => {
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
    this.menuFor.set(this.menuFor() === id ? null : id);
  }

  protected toggleIoMenu(event: Event): void {
    event.stopPropagation();
    this.menuFor.set(null);
    this.ioMenu.set(!this.ioMenu());
  }

  // ===== Row actions =====
  protected setStatus(a: ApiDef, status: ApiStatus): void {
    this.apis.update((list) => list.map((x) => (x.id === a.id ? { ...x, status, lastUpdated: stampNow() } : x)));
    this.toast.show(`${a.name} marked ${status}`);
  }

  protected remove(a: ApiDef): void {
    this.apis.update((list) => list.filter((x) => x.id !== a.id));
    const next = new Set(this.checked());
    next.delete(a.id);
    this.checked.set(next);
    if (this.selectedId() === a.id) this.selectedId.set(this.apis()[0]?.id ?? '');
    this.goPage(this.page());
    this.toast.show(`${a.name} deleted`);
  }

  protected testApi(): void {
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
    this.form = { ...EMPTY_FORM };
    this.errors.set({});
    this.drawerOpen.set(true);
  }

  protected openEdit(a: ApiDef | null): void {
    if (!a) return;
    this.editingId.set(a.id);
    this.form = { name: a.name, module: a.module, method: a.method, endpoint: a.endpoint, auth: a.auth, rateLimit: a.rateLimit, version: a.version, status: a.status, description: a.description };
    this.errors.set({});
    this.drawerOpen.set(true);
  }

  protected closeDrawer(): void {
    this.drawerOpen.set(false);
  }

  protected save(): void {
    const f = this.form;
    const errors: Record<string, string> = {};
    if (!f.name.trim()) errors['name'] = 'API name is required';
    if (!/^\/api\/v\d+\/\S+/.test(f.endpoint.trim())) errors['endpoint'] = 'Endpoint must look like /api/v1/resource';
    else if (this.apis().some((a) => a.id !== this.editingId() && a.method === f.method && a.endpoint === f.endpoint.trim())) errors['endpoint'] = `${f.method} ${f.endpoint.trim()} already exists`;
    if (!(f.rateLimit >= 1)) errors['rateLimit'] = 'Rate limit is required';
    if (!f.version.trim()) errors['version'] = 'Version is required';
    this.errors.set(errors);
    if (Object.keys(errors).length) return;

    const values = { ...f, name: f.name.trim(), endpoint: f.endpoint.trim(), version: f.version.trim(), description: f.description.trim() || `${f.method} ${f.endpoint.trim()}`, lastUpdated: stampNow() };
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
  protected exportCsv(): void {
    const rows = this.checked().size ? this.apis().filter((a) => this.checked().has(a.id)) : this.filtered();
    downloadCsv('api-catalogue', ['Name', 'Module', 'Method', 'Endpoint', 'Status', 'Auth', 'Rate Limit', 'Version'],
      rows.map((a) => [a.name, a.module, a.method, a.endpoint, a.status, a.auth, a.rateLimit, a.version]));
    this.ioMenu.set(false);
  }

  protected importCsv(event: Event): void {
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
