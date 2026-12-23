import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { Type } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { environment } from 'shared-ui';
import { Toast } from '../../kit/toast';
import { DashboardsPage } from './dashboards/dashboards';
import { ExportApiPage } from './export-api/export-api';
import { ApiDesign, cellText, groupsOf, recipientOf, sizeLabel } from './reporting-store';
import { ApiSource, designToForm, formToCommand, groupChoices, measureFields } from './standard-custom/report-design';
import { StandardCustomPage } from './standard-custom/standard-custom';

const AT = '2026-12-20T08:30:00Z';
const field = (key: string, label: string, type: string, operators: string[], groupable = true) => ({ key, label, type, groupable, isList: false, values: key === 'status' ? ['Open', 'Closed'] : null, operators });
const SOURCE: ApiSource = {
  key: 'tickets', name: 'Tickets', libraryModule: 'Helpdesk', dateField: 'createdAt',
  fields: [field('code', 'Code', 'Text', ['eq', 'contains'], false), field('status', 'Status', 'Text', ['eq', 'ne', 'in', 'isEmpty']), field('hours', 'Hours', 'Number', ['gt', 'between'], false), field('createdAt', 'Created', 'Date', ['gte', 'lastDays', 'between'])]
};
const design = (over: Partial<ApiDesign> & { kind?: string } = {}): ApiDesign & { kind: string } => ({
  id: 'rp1', code: 'STD-001', name: 'Tickets by status', description: 'All tickets', source: 'tickets', columns: [{ field: 'code', label: 'No.' }, { field: 'status' }],
  filters: [{ field: 'createdAt', operator: 'lastDays', value: '30' }, { field: 'status', operator: 'eq', parameter: 'status' }],
  parameters: [{ name: 'status', label: 'Status', type: 'Text', required: false }], groupBy: ['status'], measures: [{ key: 'count', function: 'count', label: 'Tickets' }, { key: 'sum_hours', function: 'sum', field: 'hours' }],
  sort: [{ field: 'count', descending: true }], rowLimit: 20, chart: { type: 'Donut', x: 'status', y: ['count'] }, visibility: 'Shared', revision: 3, kind: 'Standard', ...over
});
const CUSTOM = design({ id: 'rp2', code: 'RPT-7', name: 'My tickets', kind: 'Custom', visibility: 'Private' });
const COLUMNS = [{ key: 'status', label: 'Status', type: 'Text', role: 'group' }, { key: 'count', label: 'Tickets', type: 'Number', role: 'measure' }];
const RESULT = { columns: COLUMNS, rows: [{ status: 'Open', count: 7 }, { status: '', count: 2 }], hasMore: false, total: 2, chart: { type: 'Donut', x: 'status', y: ['count'] }, generatedAt: AT };
const widget = (key: string, type: string, over = {}) => ({
  key, title: `Widget ${key}`, type, reportName: 'Tickets by status', columns: COLUMNS, rows: RESULT.rows, value: null, valueLabel: null, chart: RESULT.chart, hasMore: false, error: null, kpis: null, ...over
});
const kpi = (code: string, over = {}) => ({ code, name: `Figure ${code}`, module: 'Helpdesk', value: 82.5, display: '82.5%', target: 90, targetDisplay: '≥ 90%', status: 'At Risk', trendPercent: 4, trendDays: 30, error: null, ...over });
const DASH = {
  id: 'ds1', code: 'STD-DSH-003', name: 'Overview', kind: 'Standard', module: null, owner: null, visibility: 'Shared', updatedAt: AT, revision: 1,
  widgets: [{ key: 'w1', libraryCode: 'STD-W1' }, { key: 'w2', libraryCode: 'STD-W2' }, { key: 'w3' }]
};
const MINE = { id: 'ds2', code: 'DSH-2', name: 'My board', kind: 'Custom', module: 'Helpdesk', owner: 'Ann', visibility: 'Private', updatedAt: AT, revision: 4, widgets: [{ key: 'w1', libraryCode: 'STD-W1', x: 0 }, { key: 'w9', title: 'Own widget', x: 6 }] };
const DATA = {
  dashboard: DASH, generatedAt: AT, widgets: [widget('w1', 'Donut'), widget('w2', 'Column'), widget('w3', 'KpiTable', { kpis: [kpi('K1'), kpi('K2', { error: 'No data', targetDisplay: null, status: 'No Target' })] }),
    widget('w4', 'Table'), widget('w5', 'Kpi', { value: 5, valueLabel: 'Open tickets' }), widget('w6', 'Line', { columns: [{ ...COLUMNS[0], key: 'createdAt_month' }, COLUMNS[1]], rows: [{ createdAt_month: '2026-11', count: 3 }], chart: null }),
    widget('w7', 'Bar', { error: 'Your role may not read Tickets', rows: null, columns: null }), widget('w8', 'Map')]
};
const SETTINGS = { settings: { defaultFormat: 'xlsx', retentionDays: 45, rateLimitPerHour: 500, ipAllowlist: ['10.0.0.0/8'], watermark: true, refreshSeconds: 120, cacheSeconds: 60, refreshOnOpen: true }, canEdit: true };
const reportRow = (r: ApiDesign & { kind: string }) => ({ id: r.id, code: r.code, name: r.name, module: 'Helpdesk', type: r.kind, owner: r.kind === 'Custom' ? 'Ann' : null, updatedAt: AT, runs: 4, canRun: true, canEdit: r.kind === 'Custom' });
const SCHEDULE = {
  id: 'sc1', code: 'SCH-1', name: 'Weekly', reportCode: 'STD-001', reportName: 'Tickets by status', schedule: 'Weekly, Mon 08:00', format: 'pdf', recipientCount: 2, status: 'Active', nextRunAt: AT, lastStatus: 'Failed', lastError: 'Too large'
};

/** What the server answers to GET; empty: a client that has nothing yet */
function answer(path: string, full: boolean, params: { get(name: string): string | null }): unknown {
  const list = (rows: unknown[]) => (full ? rows : []);
  const page = (rows: unknown[]) => ({ items: list(rows), total: full ? rows.length : 0, page: 1, pages: full ? 1 : 0 });
  const custom = params.get('kind') === 'Custom';
  const fixed: Record<string, unknown> = {
    // dashboards
    'dashboards/options': { modules: list(['All Modules', 'Helpdesk', 'Inventory']) },
    dashboards: list([{ dashboard: DASH, canEdit: false }, { dashboard: MINE, canEdit: true }]),
    'dashboards/summary': { cards: list([kpi('K1'), kpi('K2', { name: 'Open tickets', display: '7', trendPercent: 10 }), kpi('K3', { error: 'No data', trendPercent: null })]) },
    'dashboards/ds1/data': DATA, 'dashboards/ds2/data': { dashboard: MINE, generatedAt: AT, widgets: [widget('w1', 'Donut'), widget('w9', 'Bar')] },
    'dashboards/ds1/widgets/w1/records': { ...RESULT, columns: [{ key: 'code', label: 'Code', type: 'Text', role: 'column' }, { key: 'createdAt', label: 'Created', type: 'Date', role: 'column' }], rows: [{ code: 'TCK-1', createdAt: AT }], total: 7 },
    'dashboards/ds1/access': { visibility: 'Shared', canChange: false, roles: [{ role: 'Manager', permission: 'View' }] },
    'dashboards/ds2/access': { visibility: 'Private', canChange: true, roles: [{ role: 'Manager', permission: 'None' }, { role: 'Auditor', permission: 'View' }] },
    widgets: list([{ code: 'STD-W1', name: 'Tickets by status', description: null, module: 'Helpdesk', label: 'Tickets by status (Donut chart)' }, { code: 'STD-W2', name: 'Stock', description: 'Stock', module: 'Inventory', label: 'Stock (Column chart)' }]),
    'widgets/STD-W2/data': widget('STD-W2', 'Column'),
    kpis: list([{ id: 'k1', code: 'K1', name: 'Closed in time', kind: 'Standard', module: 'Helpdesk', comparison: 'gte' }, { id: 'k9', code: 'K9', name: 'My figure', kind: 'Custom', module: 'Inventory', comparison: 'lte' }]),
    'kpis/values': { kpis: list([kpi('K1'), kpi('K9', { status: 'Off Track' })]) },
    // reports
    reports: params.get('kind') ? { counts: { standard: full ? 21 : 0, custom: full ? 1 : 0 }, result: page([reportRow(custom ? CUSTOM : design())]) } : list([{ report: design(), canRun: true }, { report: design({ code: 'STD-9', measures: [] }), canRun: true }]),
    'reports/rp1': { report: design(), sourceName: 'Tickets', module: 'Helpdesk', reportType: 'Summary', canRun: true, canEdit: false }, 'reports/rp2': { report: CUSTOM, module: 'Helpdesk', reportType: 'Summary', canRun: true, canEdit: true },
    builder: { sources: list([SOURCE]) },
    summary: { totalReports: full ? 22 : 0, standardReports: full ? 21 : 0, customReports: full ? 1 : 0, scheduledReports: full ? 3 : 0, activeSubscriptions: full ? 6 : 0 },
    schedules: page([SCHEDULE, { ...SCHEDULE, id: 'sc2', code: 'SCH-2', status: 'Paused', nextRunAt: null, lastStatus: null, lastError: null }]),
    'distribution-lists': list([{ id: 'l1', code: 'DL-1', name: 'Leads', members: [{ type: 'User', key: 'ann', name: 'Ann' }, { type: 'Role', key: 'Manager', name: null }], reports: 1, lastSentAt: null, canEdit: true, canDelete: true }]),
    'report-templates': list([{ template: design({ id: 't1', code: 'TPL-1', name: 'Ticket ageing' }), module: 'Helpdesk', reportType: 'Summary', canUse: true, canEdit: true }]),
    people: { users: list([{ key: 'ann', name: 'Ann', email: 'ann@x.test', role: 'Manager' }, { key: 'bob', name: 'Bob', email: null, role: null }]), roles: list(['Manager', 'Auditor']) },
    // export and API
    'exports/options': { reports: list([{ code: 'STD-001', name: 'Tickets by status', hasDates: true }]), formats: [{ format: 'pdf', protectable: true }, { format: 'csv', protectable: false }], dateRanges: [{ label: 'This Month', from: '2026-12-01', to: '2026-12-31' }] },
    'exports/recent': page([{ id: 'e1', number: 'EXP-1', reportName: 'Tickets by status', format: 'pdf', exportedAt: AT, exportedBy: 'Ann', size: 2048, fileName: 'tickets.pdf', from: null, to: null, downloadUrl: '/x' }]),
    'api-overview': { baseUrl: '', endpoints: [{ endpoint: '/reports', method: 'GET', description: 'List' }, { endpoint: '/exports', method: 'POST', description: 'Export' }], limits: { apiMaxPageSize: 500, maxExportRows: 5000 } },
    'api-keys/options': { scopes: ['Read'], expiresIn: ['30 days', '1 year'] },
    'api-keys': list([{ id: 'ak1', name: 'BI', keyPrefix: 'rk_ab', scope: 'Read', issuedAt: AT, expiresAt: AT, lastUsedAt: null, status: 'Active' }, { id: 'ak2', name: 'Old', keyPrefix: 'rk_cd', scope: 'Read', issuedAt: AT, expiresAt: AT, lastUsedAt: AT, status: 'Revoked' }]),
    'usage-summary': full ? { exportsThisMonth: 12, exportsChangePercent: 20, apiCallsThisMonth: 340, apiCallsChangePercent: -5, activeKeys: 1, averageResponseMs: 45, answeredPercent: 99.5 }
      : { exportsThisMonth: 0, exportsChangePercent: null, apiCallsThisMonth: 0, apiCallsChangePercent: null, activeKeys: 0, averageResponseMs: null, answeredPercent: null },
    'api-calls': page([{ at: AT, method: 'GET', path: '/api/reporting-engine/external/v1/reports', statusCode: 200, tookMs: 12, client: 'BI' }, { at: AT, method: 'GET', path: '/x', statusCode: 429, tookMs: 1, client: 'BI' }]),
    feeds: list([{ id: 'f1', code: 'FEED-1', name: 'Warehouse', reportName: 'Tickets by status', format: 'json', host: 'data.x.test', schedule: 'Daily', status: 'Active', lastRunAt: AT, lastStatus: 'Failed', lastError: 'Refused', lastRows: 0, canEdit: true, canDelete: true }]),
    settings: SETTINGS
  };
  if (!(path in fixed)) throw new Error(`No answer for ${path}`);
  return fixed[path];
}

describe('Reporting Engine conversion', () => {
  it('writes values, sizes and groups', () => {
    expect([null, true, 12.345, ['a', 'b'], 'x'].map((v) => cellText(v, 'Text'))).toEqual(['—', 'Yes', '12.35', 'a, b', 'x']);
    expect([10, 2048, 3_145_728].map(sizeLabel)).toEqual(['10 B', '2.0 KB', '3.0 MB']);
    expect(recipientOf('Role:QA: site')).toEqual({ type: 'Role', key: 'QA: site' });
    expect(groupsOf(RESULT).groups).toEqual([{ raw: 'Open', label: 'Open', value: 7 }, { raw: '', label: 'Not set', value: 2 }]);
  });

  it('keeps what the builder does not show of an unchanged report', () => {
    const base = design();
    const form = designToForm(base, 'Helpdesk', 'Summary', SOURCE);
    expect([form.dateRange, form.filters.length, form.groupBy, form.summary, form.chart]).toEqual(['Last 30 Days', 1, 'status', 'Count', 'Donut + Bar']);
    const sent = formToCommand(form, SOURCE, base) as unknown as ApiDesign;
    for (const key of ['columns', 'parameters', 'groupBy', 'measures', 'sort', 'rowLimit', 'chart'] as const) expect(sent[key] as unknown).withContext(key).toEqual(base[key]);
    expect(sent.filters).toEqual(jasmine.arrayWithExactContents(base.filters));
  });

  it('drops what no longer fits a changed report', () => {
    const base = design();
    const form = designToForm(base, 'Helpdesk', 'Summary', SOURCE);
    const list = formToCommand({ ...form, kind: 'Tabular', filters: [], dateRange: 'Last Quarter' }, SOURCE, base);
    expect(list).toEqual(jasmine.objectContaining({
      groupBy: [], measures: [], sort: [], parameters: [], chart: { type: 'Table' }, filters: [{ field: 'createdAt', operator: 'between', value: 'lastQuarterStart', valueTo: 'lastQuarterEnd' }]
    }));
    const total = formToCommand({ ...form, groupBy: '', summary: 'Sum', measureField: 'hours' }, SOURCE, null);
    expect(total).toEqual(jasmine.objectContaining({ groupBy: [], measures: [{ function: 'sum', field: 'hours' }], chart: { type: 'Kpi' } }));
    expect(measureFields(SOURCE, 'Sum').map((f) => f.key)).toEqual(['hours']);
    expect(groupChoices(SOURCE, '').map((g) => g.value)).toEqual(['', 'status', 'createdAt:day', 'createdAt:week', 'createdAt:month', 'createdAt:quarter', 'createdAt:year']);
  });
});

describe('Reporting Engine pages', () => {
  const env = environment as { dataMode: 'mock' | 'api' };
  const before = env.dataMode;
  const API = 'api/reporting-engine/';
  let http: HttpTestingController;
  const expectCall = (method: string, path: string): TestRequest => http.expectOne((r) => r.method === method && r.url.endsWith(API + path));

  function settle(fixture: ComponentFixture<unknown>, full = true): void {
    for (let i = 0; i < 6; i++) {
      fixture.detectChanges();
      http.match((r) => r.method === 'GET' && r.responseType !== 'blob').filter((r) => !r.cancelled).forEach((r) => r.flush(structuredClone(answer(r.request.url.split(API)[1]!, full, r.request.params)) as object));
    }
    fixture.detectChanges();
  }
  function start(mode: 'mock' | 'api'): void {
    env.dataMode = mode;
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
  }
  function open<T>(page: Type<T>, full = true): ComponentFixture<T> {
    const fixture = TestBed.createComponent(page);
    settle(fixture, full);
    return fixture;
  }
  // eslint-disable-next-line @typescript-eslint/no-explicit-any -- reaches the pages' protected members
  const of = (fixture: ComponentFixture<unknown>): any => fixture.componentInstance;
  const el = (fixture: ComponentFixture<unknown>) => fixture.nativeElement as HTMLElement;
  const text = (fixture: ComponentFixture<unknown>): string => (el(fixture).textContent ?? '').replace(/\s+/g, ' ');
  const kpis = (fixture: ComponentFixture<unknown>): string[] => [...el(fixture).querySelectorAll('.kpi-value')].map((e) => e.textContent!.trim());
  const toast = (): string => TestBed.inject(Toast).message() ?? '';
  const refuse = (call: TestRequest, message: string, status = 409) => call.flush({ message }, { status, statusText: 'x' });
  afterEach(() => { env.dataMode = before; http.verify(); });

  const has = (p: any, rows: unknown[], step: () => void) => () => { if (p.api && rows.length) step(); }; // eslint-disable-line @typescript-eslint/no-explicit-any
  const PAGES: [Type<unknown>, string[], (p: any) => (() => void)[]][] = [ // eslint-disable-line @typescript-eslint/no-explicit-any
    [DashboardsPage, ['my', 'builder', 'widgets', 'kpis', 'access', 'refresh'], (p) => [() => p.openCreate?.(), () => p.drawerOpen.set(true), () => p.saveDashboard(), () => p.drawerOpen.set(false), () => { p.tab.set('kpis'); p.openKpi(); p.saveKpi(); },
      has(p, p.dashboards(), () => { p.editDashboard(p.dashboards()[1]); p.addToCanvas('STD-W2'); })]],
    [StandardCustomPage, [], (p) => [() => p.scheduleOpen?.set(true), () => p.distOpen.set(true), ...p.steps.map((_: unknown, i: number) => () => p.step.set(i)), has(p, p.reports(), () => p.openReport(p.reports()[0])),
      ...p.steps.map((_: unknown, i: number) => () => p.step.set(i))]],
    [ExportApiPage, [], (p) => [() => p.openKeyDrawer(), () => p.closeKeyDrawer(), () => p.feedOpen.set(true), () => p.saveFeed(), ...p.apiTabs.map((t: { key: string }) => () => p.apiTab.set(t.key))]]
  ];
  for (const [page, tabs, steps] of PAGES) {
    for (const [mode, full] of [['mock', true], ['api', true], ['api', false]] as const) {
      it(`${page.name} shows every state and tab (${mode}${mode === 'api' ? (full ? ', full' : ', empty') : ''})`, () => {
        start(mode);
        const fixture = open(page, full);
        const p = of(fixture);
        const main = p.tab();
        const check = () => {
          settle(fixture, full);
          http.match((r) => r.method === 'POST' && r.url.endsWith('reports/preview')).forEach((r) => r.flush(structuredClone(RESULT)));
          fixture.detectChanges();
          expect(text(fixture).length).toBeGreaterThan(100);
          if (mode === 'api') expect(text(fixture)).not.toMatch(/Asset Utilization|Demo Admin|Aarav|Neha|Power BI|undefined|NaN|null|\[object/);
        };
        check();
        for (const step of steps(p)) { step(); check(); }
        for (const t of new Set([...tabs, ...p.tabs.filter((x: { route?: string }) => !x.route).map((x: { key: string }) => x.key), main])) { p.tab.set(t); check(); }
      });
    }
  }

  it('shows the open dashboard, its records and the chosen module', () => {
    start('api');
    const fixture = open(DashboardsPage);
    const p = of(fixture);
    expect(kpis(fixture)).toEqual(['82.5%', '7', '—']);
    expect(p.kpis().map((k: { deltaGood?: boolean }) => k.deltaGood)).toEqual([true, false, undefined]);
    expect(text(fixture)).toContain('Your role may not read Tickets');
    const first = el(fixture).querySelector<HTMLButtonElement>('sps-report-widget .group')!;
    first.click();
    fixture.detectChanges();
    const call = expectCall('GET', 'dashboards/ds1/widgets/w1/records');
    expect(call.request.params.get('value')).toBe('Open');
    call.flush({ ...RESULT, columns: [{ key: 'code', label: 'Code', type: 'Text', role: 'column' }], rows: [{ code: 'TCK-1' }], total: 7 });
    fixture.detectChanges();
    expect(text(fixture)).toContain('TCK-1');
    expect(text(fixture)).toContain('The first 1 are shown.');
    expect([...el(fixture).querySelectorAll<HTMLButtonElement>('.group')].some((b) => b.textContent!.includes('2026-11'))).toBeFalse();

    p.moduleFilter.set('Inventory');
    fixture.detectChanges();
    const cards = expectCall('GET', 'dashboards/summary');
    expect(cards.request.params.get('module')).toBe('Inventory');
    cards.flush({ cards: [] });
    settle(fixture);
    expect(p.shownWidgets().map((w: { key: string }) => w.key)).not.toContain('w1');
    expect(p.shownWidgets().map((w: { key: string }) => w.key)).toContain('w2');
    p.refreshNow();
    const data = expectCall('GET', 'dashboards/ds1/data');
    expect(data.request.params.get('fresh')).toBe('true');
    data.flush(DATA);
    settle(fixture);
  });

  it('changes a dashboard in the builder without losing its own widgets, and deletes after asking', () => {
    start('api');
    const fixture = open(DashboardsPage);
    const p = of(fixture);
    p.editDashboard(p.dashboards()[1]);
    settle(fixture);
    expect(p.canvas()).toEqual(['STD-W1', 'own:w9']);
    p.saveBuilder();
    let call = expectCall('PUT', 'dashboards/ds2');
    expect(call.request.body).toEqual({ name: 'My board', widgets: MINE.widgets, arrange: false, revision: 4 });
    refuse(call, 'Changed by someone else');
    expect([toast(), p.canvas().length]).toEqual(['Changed by someone else', 2]);
    p.addToCanvas('STD-W2');
    settle(fixture);
    p.saveBuilder();
    call = expectCall('PUT', 'dashboards/ds2');
    expect([call.request.body.arrange, call.request.body.widgets[2]]).toEqual([true, { libraryCode: 'STD-W2' }]);
    call.flush({ dashboard: MINE, canEdit: true });
    settle(fixture);
    expect([p.tab(), p.current(), p.canvas()]).toEqual(['dashboards', 'ds2', []]);
    p.removeDashboard(p.dashboards()[1]);
    http.expectNone((r) => r.method === 'DELETE');
    p.removeDashboard(p.dashboards()[1]);
    expectCall('DELETE', 'dashboards/ds2').flush(null);
    settle(fixture);
  });

  it('creates dashboards and KPIs, shares and sets the refresh', () => {
    start('api');
    const fixture = open(DashboardsPage);
    const p = of(fixture);
    p.form = { name: 'Board', module: 'Helpdesk', visibility: 'Public', widgets: ['STD-W1'] };
    p.saveDashboard();
    const made = expectCall('POST', 'dashboards');
    expect(made.request.body).toEqual({ name: 'Board', module: 'Helpdesk', visibility: 'Public', libraryWidgets: ['STD-W1'] });
    made.flush({ dashboard: MINE, canEdit: true });
    settle(fixture);

    p.openKpi();
    settle(fixture);
    expect(p.kpiReports().map((r: { code: string }) => r.code)).toEqual(['STD-001']);
    Object.assign(p.kpiForm, { name: 'Open', module: 'Helpdesk', report: 'STD-001', target: 5, unit: '', higherIsBetter: false });
    p.saveKpi();
    const added = expectCall('POST', 'kpis');
    expect(added.request.body).toEqual(jasmine.objectContaining({ name: 'Open', reportCode: 'STD-001', format: 'Number', decimals: 0, target: 5, comparison: 'lte' }));
    added.flush({});
    settle(fixture);
    expect(p.kpiRows().map((k: { status: string; removable: boolean }) => [k.status, k.removable])).toEqual([['At Risk', false], ['Off Track', true]]);

    p.tab.set('access');
    settle(fixture);
    expect([p.accessDashboard(), p.canShare(), p.roles()]).toEqual(['ds2', true, ['Manager', 'Auditor']]);
    p.access['ds2'].Manager = 'Edit';
    p.saveAccess();
    const shared = expectCall('PUT', 'dashboards/ds2/access');
    expect(shared.request.body).toEqual({ roles: [{ role: 'Manager', permission: 'Edit' }, { role: 'Auditor', permission: 'View' }] });
    shared.flush({ visibility: 'Team', canChange: true, roles: [{ role: 'Manager', permission: 'Edit' }] });
    settle(fixture);

    expect([p.refresh.interval, p.refresh.cache]).toEqual(['Every 120 seconds', '1 minute']);
    p.saveRefresh();
    const saved = expectCall('PUT', 'settings');
    expect(saved.request.body).toEqual({ refreshSeconds: 120, cacheSeconds: 60, refreshOnOpen: true });
    saved.flush(SETTINGS);
    settle(fixture);
  });

  it('searches the library on the server, runs a report and saves a standard one as new', () => {
    start('api');
    const fixture = open(StandardCustomPage);
    const p = of(fixture);
    expect(kpis(fixture)).toEqual(['22', '21', '1', '3', '6']);
    p.setSearch?.('late');
    const found = http.match((r) => r.method === 'GET' && r.params.get('search') === 'late');
    found.forEach((r) => r.flush({ counts: { standard: 21, custom: 1 }, result: { items: [reportRow(design())], total: 12, page: 1, pages: 2 } }));
    expect(p.pageCount()).toBeGreaterThan(1);

    p.runReport(p.reports()[0]);
    settle(fixture);
    expectCall('POST', 'reports/rp1/run').flush(RESULT);
    settle(fixture);
    expect([toast(), p.resultCharts().length]).toEqual(['Tickets by status: 2 record(s)', 2]);
    expect(text(fixture)).toContain('saved as a new report');
    p.saveReport();
    const made = expectCall('POST', 'reports');
    expect(made.request.body).toEqual(jasmine.objectContaining({ name: 'Tickets by status', source: 'tickets', reportType: 'Summary', module: 'Helpdesk', rowLimit: 20 }));
    made.flush({ report: CUSTOM, module: 'Helpdesk', reportType: 'Summary', canEdit: true });
    settle(fixture);
    p.saveReport();   // now the user's own: changed, not added again
    const changed = expectCall('PUT', 'reports/rp2');
    expect(changed.request.body.revision).toBe(3);
    refuse(changed, 'Changed by someone else');
    expect(toast()).toBe('Changed by someone else');
  });

  it('builds a report from the fields of the server and schedules it', () => {
    start('api');
    const fixture = open(StandardCustomPage);
    const p = of(fixture);
    p.generate();
    http.expectNone((r) => r.method === 'POST');
    p.builder.name = 'Hours';
    p.moduleChanged('Helpdesk');
    expect([p.builder.source, p.builder.fields.length]).toEqual(['tickets', 4]);
    p.builder.kind = 'Summary';
    p.builder.groupBy = 'status';
    p.summaryChanged('Sum');
    expect(p.builder.measureField).toBe('hours');
    p.addFilter();
    p.filterFieldChanged(p.builder.filters[0], 'hours');
    expect(p.builder.filters[0].operator).toBe('gt');
    p.builder.filters[0].value = '2';
    p.generate();
    const preview = expectCall('POST', 'reports/preview');
    expect(preview.request.body.report).toEqual(jasmine.objectContaining({ filters: [{ field: 'hours', operator: 'gt', value: '2' }], groupBy: ['status'], measures: [{ function: 'sum', field: 'hours' }] }));
    refuse(preview, 'Too many records', 400);
    expect(toast()).toBe('Too many records');

    p.scheduleBuilt();
    expect(toast()).toBe('Add at least one recipient');
    p.addPerson(p.builder, 'List:DL-1');
    p.builder.frequency = 'Monthly';
    p.builder.monthDay = 5;
    p.scheduleBuilt();
    expectCall('POST', 'reports').flush({ report: CUSTOM, module: 'Helpdesk', reportType: 'Summary', canEdit: true });
    const call = expectCall('POST', 'schedules');
    expect(call.request.body).toEqual(jasmine.objectContaining({ report: 'RPT-7', frequency: 'Monthly', dayOfMonth: 5, daysOfWeek: null, timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone, recipients: [{ type: 'List', key: 'DL-1' }] }));
    call.flush(SCHEDULE);
    settle(fixture);
    expect(p.builder.people).toEqual([]);
  });

  it('keeps schedules, lists and templates on the server', () => {
    start('api');
    const fixture = open(StandardCustomPage);
    const p = of(fixture);
    p.toggleSchedule(p.schedules()[0]);
    expectCall('POST', 'schedules/sc1/pause').flush({});
    settle(fixture);
    p.editDistribution(p.distributions()[0]);
    p.tab.set('distribution');
    settle(fixture);
    p.removePerson(p.distForm, 'Role:Manager');
    p.addPerson(p.distForm, 'User:bob');
    p.saveDistribution();
    const saved = expectCall('PUT', 'distribution-lists/l1');
    expect(saved.request.body).toEqual({ name: 'Leads', members: [{ type: 'User', key: 'ann' }, { type: 'User', key: 'bob' }] });
    saved.flush({});
    settle(fixture);
    p.sendNow(p.distributions()[0]);
    expectCall('POST', 'distribution-lists/l1/send-now').flush({ sent: 1, notSent: 1, error: 'Too large' });
    expect(toast()).toBe('1 report(s) sent to Leads, 1 not: Too large');
    settle(fixture);
    p.useTemplate(p.templates()[0]);
    expectCall('POST', 'reports/preview').flush(RESULT);
    settle(fixture);
    p.saveReport();
    const made = expectCall('POST', 'reports');
    expect([made.request.body.templateCode, made.request.body.visibility]).toEqual(['TPL-1', 'Private']);
    made.flush({ report: CUSTOM, module: 'Helpdesk', reportType: 'Summary', canEdit: true });
    settle(fixture);
    for (const [step, path] of [[() => p.removeSchedule(p.schedules()[0]), 'schedules/sc1'], [() => p.removeDistribution(p.distributions()[0]), 'distribution-lists/l1'], [() => p.removeTemplate(p.templates()[0]), 'report-templates/t1'],
      [() => p.remove(p.customRows()[0]), 'reports/rp2']] as const) {
      step();
      http.expectNone((r) => r.method === 'DELETE');
      step();
      expectCall('DELETE', path).flush(null);
      settle(fixture);
    }
  });

  it('exports, and keeps keys, feeds and settings on the server', () => {
    start('api');
    const fixture = open(ExportApiPage);
    const p = of(fixture);
    expect(kpis(fixture)).toEqual(['12', '340', '1', '45 ms', '99.5%']);
    const clicked = spyOn(HTMLAnchorElement.prototype, 'click');
    Object.assign(p.form, { report: 'STD-001', range: 'This Month', format: 'pdf', protect: true, password: 'secret1' });
    p.exportNow();
    const made = expectCall('POST', 'exports');
    expect(made.request.body).toEqual(jasmine.objectContaining({ report: 'STD-001', from: '2026-12-01', to: '2026-12-31', passwordProtect: true, password: 'secret1' }));
    made.flush(new Blob(['x']));
    expect([clicked.calls.count(), toast(), p.form.password]).toEqual([1, 'Tickets-by-status.pdf downloaded', '']);
    settle(fixture);

    p.openKeyDrawer();
    p.keyForm.name = 'BI 2';
    p.createKey();
    expectCall('POST', 'api-keys').flush({ key: { name: 'BI 2' }, apiKey: 'rk_secret' });
    expect(p.newSecret()).toBe('rk_secret');
    settle(fixture);
    p.closeKeyDrawer();
    p.toggleKey(p.keys()[0]);
    http.expectNone((r) => r.method === 'POST');
    p.toggleKey(p.keys()[0]);
    expectCall('POST', 'api-keys/ak1/revoke').flush({});
    settle(fixture);

    p.feedOpen.set(true);
    Object.assign(p.feedForm, { name: 'Lake', destination: 'https://lake.x.test', report: 'STD-001', token: '' });
    p.saveFeed();
    const feed = expectCall('POST', 'feeds');
    expect(feed.request.body).toEqual({ name: 'Lake', report: 'STD-001', format: 'JSON', url: 'https://lake.x.test', token: null, frequency: 'Daily' });
    refuse(feed, 'Only public https addresses', 400);
    expect([toast(), p.feedOpen()]).toEqual(['Only public https addresses', true]);
    p.sendFeed(p.feeds()[0]);
    expectCall('POST', 'feeds/f1/send-now').flush({ lastStatus: 'Failed', lastError: 'Refused', lastRows: 0 });
    expect(toast()).toBe('Warehouse was not sent: Refused');
    settle(fixture);
    expect([p.settings.retention, p.settings.ipAllowlist]).toEqual(['45 days', '10.0.0.0/8']);
  });

  it('tries the API with the key only', async () => {
    start('api');
    const fixture = open(ExportApiPage);
    const p = of(fixture);
    const sent = spyOn(window, 'fetch').and.resolveTo(new Response('{"a":1}', { status: 200 }));
    p.tryEndpoint(p.endpoints()[0]);
    p.tryKey = 'rk_secret';
    await p.runTry();
    const [url, options] = sent.calls.mostRecent().args as [string, RequestInit];
    expect(url).toContain('api/reporting-engine/external/v1/reports');
    expect([options.credentials, options.headers]).toEqual(['omit', { 'X-Report-Key': 'rk_secret' }]);
    expect(p.tryResult().status).toBe(200);
    settle(fixture);
  });
});
