import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { Type } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { provideRouter } from '@angular/router';
import { environment } from 'shared-ui';
import { Toast } from '../../kit/toast';
import { ApisPage } from './apis/apis';
import { DataSyncPage } from './data-sync/data-sync';
import { ErpIntegrationPage } from './erp-integration/erp-integration';
import { IeJobSetup } from './ie-job-setup';
import { ApiRun, compact, logoOf, percent, runText, syncText, transformLabel } from './integration-api';
import { IeSectionLive } from './integration-live';
import { ThirdPartySystemsPage } from './third-party-systems/third-party-systems';

const AT = '2026-12-23T08:30:00Z';
const run = (over: Partial<ApiRun> = {}): ApiRun => ({ number: 'SYN-1', status: 'Succeeded', direction: 'Inbound', read: 12, sent: 0, created: 12, updated: 0, failed: 0, conflicts: 0, message: null, ...over });
const job = (id: string, over = {}) => ({
  id, code: `JOB-${id}`, name: `Job ${id}`, entity: 'Employee Master', recordType: 'Employee', sourceSystemId: 's1', sourceSystemCode: 'SYS-1', sourceSystemName: 'HR Suite', sourceVendor: 'Acme', targetModule: 'People360',
  syncType: 'Inbound', schedule: 'Every 15 min', lastRunAt: AT, lastRunStatus: 'Success', status: 'Active', running: false, ready: true, missing: [], mappedFields: 3, conflictRule: 'Source of Truth – HR Suite',
  retryPolicy: 'No Retry', dataScope: 'All Records', filters: 'Status = Active', nextRunAt: AT, trigger: 'Scheduled', steps: ['Read', 'Map', 'Write'], ...over
});
const JOBS = [
  job('j1'), job('j2', { lastRunAt: null, lastRunStatus: 'Never Run', status: 'Setup Needed', ready: false, missing: ['the field mapping', 'the key field'], targetModule: null, recordType: null, sourceVendor: null, nextRunAt: null, filters: 'None', trigger: 'Event-based', schedule: 'Manual', steps: [], mappedFields: 0 }),
  job('j3', { status: 'Disabled', syncType: 'Outbound', lastRunStatus: 'Failed', trigger: 'Real-time', schedule: 'Real-time' }), job('j4', { lastRunStatus: 'Partial', syncType: 'Bi-directional' })
];
const runRow = (id: string, over = {}) => ({
  id, number: `SYN-${id}`, jobId: 'j1', jobCode: 'JOB-j1', jobName: 'Job j1', systemCode: 'SYS-1', type: 'Manual', direction: 'Inbound', startTime: AT, durationSeconds: 65.4, records: 1200, failed: 0, conflicts: 0,
  status: 'Success', message: null, ...over
});
const RUNS = [runRow('r1'), runRow('r2', { status: 'Partial', message: '2 refused', type: 'Scheduled' }), runRow('r3', { status: 'Running', durationSeconds: null, systemCode: null }), runRow('r4', { status: 'Failed', message: 'No answer' })];
const MAP_ROWS = [
  { asset360Field: 'employeeCode', externalField: 'EMPID', transform: 'None', value: null, required: true, asset360Label: 'Employee Code' },
  { asset360Field: 'fullName', externalField: null, transform: 'Formula', value: '{FIRST} {LAST}', required: false, asset360Label: 'Full Name' }
];
const mapping = (id: string, over = {}) => ({
  jobId: id, code: `JOB-${id}`, name: `Job ${id}`, direction: 'Inbound', dataObject: 'Employee Master', keyField: 'employeeCode', rows: MAP_ROWS, read: { code: 'R', method: 'GET', path: '/employees', listAt: 'data' }, send: null,
  dataScope: 'All Records', conflictRule: 'SourceSystem', watermarkField: null, watermarkParam: null,
  asset360Fields: [{ key: 'employeeCode', label: 'Employee Code', key360: true }, { key: 'fullName', label: 'Full Name', key360: false }, { key: 'email', label: 'Email', key360: false }], ready: true, missing: [], ...over
});
const system = {
  id: 's1', code: 'SYS-1', name: 'HR Suite', description: 'Kept', category: 'HR', vendor: 'Acme', environment: 'Production', baseUrl: 'https://hr.test', authType: 'ApiKey', authUserName: null, apiKeyHeader: 'X-API-Key', tokenUrl: null,
  tokenScope: null, hasSecret: true, secretHint: '…-key', headers: {}, timeoutSeconds: null, healthPath: '/health', contactName: 'Ann', contactEmail: null, status: 'Active', systemType: 'HR / Payroll (HRIS)', integrationType: 'REST API',
  direction: 'Inbound', dataExchanged: 'People', connectorVersion: null
};
const connector = (id: string, over = {}) => ({
  id, code: `SYS-${id}`, name: `Connector ${id}`, system: 'Acme', protocol: 'REST API', version: '1.2.0', environment: 'Production', status: 'Active', enabled: true, health: 'Healthy', healthReason: null, lastCheckAt: AT, latencyMs: 40,
  calls24Hours: 9, successRate: 98.5, baseUrl: 'https://hr.test', authType: 'ApiKey', hasSecret: true, secretHint: '…-key', ...over
});
const CONNECTORS = [connector('s1'), connector('s2', { protocol: null, version: null, enabled: false, status: 'Inactive', health: 'Not Checked', healthReason: 'Switched off', lastCheckAt: null, latencyMs: null, calls24Hours: 0, successRate: null, baseUrl: null }), connector('s3', { health: 'Down', healthReason: 'No answer' })];
const channel = (id: string, over = {}) => ({ id, name: id, kind: 'Queue', waiting: 0, failed: 0, held: 0, ratePerMinute: 0.5, consumers: 1, consumer: 'Somebody', published: 4, oldestWaitingAt: null, lastError: null, canPublish: true, note: null, ...over });
const CHANNELS = [channel('alerts', { kind: 'Topic' }), channel('erp:e1', { canPublish: false, failed: 2, lastError: 'Refused', note: 'From the modules' }), channel('sync:j3', { waiting: 150, held: 3, oldestWaitingAt: AT })];
const SETTINGS = { environment: 'Production', timeoutSec: 30, retries: 3, backoff: 'Exponential', rateLimit: 1000, alertEmail: null, auditLogging: true, payloadLogging: true, deadLetter: true, savedAt: null, savedBy: null };
const tp = (id: string, over = {}) => ({
  id, code: `T${id}`, name: `System ${id}`, category: 'Security', systemType: 'Video Management (VMS)', group: 'VMS / Video', integrationType: 'REST API', direction: 'Inbound', dataExchanged: 'Cameras', status: 'Active', statusReason: null,
  lastSyncAt: AT, records30Days: 50, baseUrl: 'https://vms.test', reachable: true, ...over
});
const SYSTEMS = [tp('t1'), tp('t2', { systemType: null, integrationType: null, direction: null, dataExchanged: null, lastSyncAt: null, baseUrl: null, reachable: null, status: 'In Progress', category: 'Other' }), tp('t3', { status: 'Failed', statusReason: 'The last run failed', systemType: 'CRM', category: 'CRM' })];
const erp = (id: string, over = {}) => ({ id, code: `ERC-${id}`, vendor: 'SAP', systemName: `ERP ${id}`, connectionType: 'REST API (OData)', endpointUrl: 'https://erp.test', status: 'Connected', lastSyncAt: AT, lastTestedAt: AT, lastTestMessage: null, flows: 2, ...over });
const ERPS = [erp('e1'), erp('e2', { vendor: 'Microsoft Dynamics', status: 'Disconnected', lastTestMessage: 'No answer' }), erp('e3', { vendor: 'Oracle', status: 'Push Only', lastSyncAt: null }), erp('e4', { vendor: 'Odoo', status: 'Inactive', endpointUrl: null })];
const flow = (id: string, over = {}) => ({ id, code: `JOB-${id}`, flowName: `Flow ${id}`, direction: 'Outbound', dataObject: 'Cost Center', erpName: 'ERP e1', erpVendor: 'SAP', status: 'Active', ready: true, missing: [], schedule: 'Hourly', ...over });
const FLOWS = [flow('f1'), flow('f2', { status: 'Setup Needed', ready: false, missing: ['the key field'] }), flow('f3', { status: 'Disabled', direction: 'Bi-directional' })];
const entry = (id: string, over = {}) => ({
  id, code: `CAT-${id}`, name: `Api ${id}`, description: 'Does things', module: 'Asset360', method: 'GET', path: '/api/v1/things/{id}', auth: 'OAuth2', authDetail: null, rateLimitPerMinute: 1000, version: 'v1.0', dataFormat: 'JSON', tags: ['x'],
  sampleRequest: null, sampleResponse: '{"id":"1"}', sampleValues: { id: 'A-1' }, documentationUrl: 'https://docs.test', replacedBy: null, status: 'Active', updatedAt: AT, ...over
});
const ENTRIES = [entry('a1'), entry('a2', { method: 'POST', path: '/api/v1/things', status: 'Deprecated', auth: 'None', description: null, rateLimitPerMinute: null, sampleRequest: '{"n":1}', updatedAt: null, sampleValues: null }), entry('a3', { status: 'Retired', auth: 'Bearer (JWT)' })];
const CONFLICT = { id: 'c1', jobId: 'j4', jobName: 'Job j4', systemCode: 'SYS-1', key: 'E7', since: AT, differences: [{ field: 'Email', asset360: 'a@x.test', source: null }] };
const days = (n: number, of: (k: number) => object) => Array.from({ length: n }, (_, k) => ({ day: new Date(Date.UTC(2026, 11, 1 + k)).toISOString(), ...of(k) }));

/** What the server answers to GET; empty: a client that has nothing yet */
function answer(path: string, full: boolean): unknown {
  const list = <T>(rows: T[]): T[] => (full ? rows : []);
  const page = (rows: unknown[], total = rows.length) => ({ items: list(rows), total: full ? total : 0, page: 1, pageSize: 5 });
  const n = (v: number) => (full ? v : 0);
  const maybe = (v: number) => (full ? v : null);
  const fixed: Record<string, () => unknown> = {
    'sync/board': () => page(JOBS, 12), 'sync/mappings': () => list(MAP_ROWS.map((r) => ({ ...r, jobId: 'j1', jobName: 'Job j1', systemId: 's1', systemName: 'HR Suite', direction: 'Inbound', isKey: r.required }))),
    'sync/summary': () => ({ totalSyncJobs: n(12), activeJobs: n(9), runningNow: n(1), conflictsToReview: n(1), setupNeeded: n(2), completed24Hours: n(40), failed24Hours: n(3), records24Hours: n(12_800_000), successRate24Hours: maybe(93) }),
    'sync/form-options': () => ({
      sourceSystems: list([{ id: 's1', code: 'SYS-1', name: 'HR Suite', vendor: 'Acme' }]), targetModules: ['Asset360', 'People360'], syncTypes: ['Inbound', 'Outbound', 'Bi-directional'], schedules: ['Manual', 'Hourly', 'Every 15 min'],
      dataObjects: [{ name: 'Employee Master', module: 'People360', recordType: 'Employee' }], conflictRules: [{ value: 'SourceSystem', label: 'Source of Truth – Source' }, { value: 'LatestUpdate', label: 'Latest Update Wins' }],
      dataScopes: ['All Records', 'Changed Records Only'], retryPolicies: ['No Retry', '3 Retries (5 min, 15 min, 30 min)']
    }),
    'sync/runs/list': () => ({ items: list(RUNS), total: n(40) }), 'sync/conflicts': () => ({ items: list([CONFLICT]), total: n(1) }),
    'sync/monitoring': () => ({ records: n(5000), successful: n(4900), failed: n(100), successfulPercent: maybe(98), failedPercent: maybe(2), retries: n(4), averageSeconds: maybe(138), points: days(7, (k) => ({ runs: full && k ? 4 : 0, records: n(k * 100), successRate: full && k ? 97 : null })) }),
    connectors: () => list(CONNECTORS), 'systems/options': () => ({ environments: ['Production', 'Test'], authTypes: ['None', 'ApiKey', 'Basic', 'Bearer', 'OAuth2'], systemTypes: ['HR / Payroll (HRIS)', 'Other'], secretsAvailable: full }),
    'systems/s1': () => ({ system, apis: 1 }), broker: () => (full ? CHANNELS : CHANNELS.slice(0, 1)),
    logs: () => ({ ...page([{ id: 'l1', time: AT, level: 'INFO', source: 'SYS-1', message: 'GET → 200', ms: 1500, reference: 'SYN-1' }, { id: 'l2', time: AT, level: 'WARN', source: 'Job', message: 'Partial', ms: null, reference: null }, { id: 'l3', time: AT, level: 'ERROR', source: 'Job', message: 'Failed', ms: 9, reference: null }], 120), info: n(100), warn: n(15), error: n(5) }),
    settings: () => ({ settings: full ? { ...SETTINGS, alertEmail: 'ops@x.test', savedAt: AT, savedBy: 'ann' } : SETTINGS, environments: ['Production', 'Staging'], backoffs: ['Fixed', 'Exponential'] }),
    'erp/connections': () => list(ERPS), 'erp/flows': () => page(FLOWS), 'erp/sync-jobs': () => list(RUNS), 'erp/data-mapping': () => mapping('f1', { read: null }),
    'erp/connections/options': () => ({ vendors: ['SAP', 'Oracle'], connectionTypes: ['REST API (OData)', 'REST API', 'Database (JDBC)'], pushOnlyTypes: ['Database (JDBC)'], defaultConnectionType: { SAP: 'REST API (OData)', Oracle: 'REST API' } }),
    'erp/flows/options': () => ({ directions: ['Inbound', 'Outbound'], dataObjects: ['Asset Master', 'Cost Center'], schedules: ['Manual', 'Hourly'], erps: list([{ id: 'e1', name: 'ERP e1' }]) }),
    'erp/overview': () => ({
      connections: n(4), connected: n(1), disconnected: n(1), notTested: 0, activeFlows: n(2), syncJobs24Hours: n(8), nextScheduledSync: full ? AT : null, lastSync: full ? AT : null, openIssues: n(1), issues: list(["ERP e2 doesn't answer"]),
      flowsNeedingSetup: n(1), health: { syncSuccessRate: maybe(75), succeededRuns: n(6), partialRuns: n(1), failedRuns: n(1), records30Days: n(9000), failedRecords30Days: n(12) }
    }),
    'third-party-systems': () => page(SYSTEMS, 8), 'third-party-systems/sync-jobs': () => ({ items: list(RUNS), total: n(4) }),
    'third-party-systems/summary': () => ({ total: n(8), active: n(5), inProgress: n(1), failed: n(1), inactive: n(1), avgLatencyMs: maybe(120), successRate: maybe(99.5), dataExchanged30DaysLabel: full ? '1.2M' : '0', commonSystems: [{ systemType: 'Video Management (VMS)', total: n(3), connected: n(2) }] }),
    'third-party-systems/options': () => ({ systemTypes: ['Video Management (VMS)', 'CRM', 'Other'], categories: ['Security', 'CRM', 'Other'], integrationTypes: ['REST API'], directions: ['Inbound', 'Outbound', 'Bi-directional'], categoryOfType: { 'Video Management (VMS)': 'Security', CRM: 'CRM', Other: 'Other' } }),
    catalogue: () => page(ENTRIES, 11),
    'catalogue/summary': () => ({ totalApis: n(11), active: n(8), deprecated: n(2), apiConsumers: n(3), totalApiCalls30Days: n(5400), avgResponseMs: maybe(210), avgResponseChangePercent: maybe(-12.5), successRate: maybe(99.7) }),
    'catalogue/usage': () => ({ totalCalls: n(5400), changePercent: maybe(24.8), points: days(30, (k) => ({ calls: n(k * 10) })) }),
    'catalogue/options': () => ({ modules: ['Asset360', 'People360'], methods: ['GET', 'POST', 'PUT', 'PATCH', 'DELETE'], statuses: ['Active', 'Deprecated', 'Draft', 'Retired'], authTypes: ['OAuth2', 'API Key', 'Bearer (JWT)', 'None'], testAvailable: full }),
    'catalogue/resources': () => [{ name: 'API Documentation (OpenAPI / Swagger)', kind: 'link', url: '/api/integration-engine/catalogue/export?format=openapi' }, { name: 'Postman Collection', kind: 'download', url: '/api/integration-engine/catalogue/export?format=postman' }],
    'catalogue/tests': () => list([{ apiName: 'Api a1', method: 'GET', at: AT, statusCode: 200, success: true, durationMs: 12.4, error: null }, { apiName: 'Api a2', method: 'POST', at: AT, statusCode: null, success: false, durationMs: 9, error: 'No answer' }])
  };
  if (path in fixed) return fixed[path]!();
  let m = /^sync\/jobs\/(\w+)\/mapping$/.exec(path);
  if (m) return m[1] === 'j2' ? mapping('j2', { rows: [], keyField: null, read: null, ready: false, missing: ['the field mapping'], direction: 'Bi-directional', conflictRule: 'LatestUpdate' }) : mapping(m[1]!);
  m = /^sync\/jobs\/(\w+)$/.exec(path);
  if (m) return { job: { id: m[1], code: 'JOB-1', name: `Job ${m[1]}`, description: 'Kept', systemId: 's1', direction: 'Inbound', entity: 'Badge Event', recordType: 'Badge', targetModule: 'Site360', endpointCode: 'EP-1', outboundEndpointCode: null, conflictRule: 'LatestUpdate', scheduleTimeZone: 'Asia/Kolkata', watermarkField: 'updatedAt', watermarkParam: null } };
  m = /^catalogue\/(\w+)\/example$/.exec(path);
  if (m) return { language: 'curl', request: `curl ${m[1]}\n-H x`, response: '{}' };
  m = /^catalogue\/(\w+)$/.exec(path);
  if (m) return { api: ENTRIES.find((e) => e.id === m![1]) ?? entry(m[1]!) };
  throw new Error(`No answer for ${path}`);
}

describe('Integration Engine texts', () => {
  it('words runs, figures and systems', () => {
    expect([compact(999), compact(12_300), compact(12_800_000), percent(null), percent(99.65), percent(100)]).toEqual(['999', '12.3K', '12.8M', '–', '99.65%', '100%']);
    expect([logoOf('SAP SE', 'X'), logoOf('Microsoft Dynamics', 'X'), logoOf(null, 'BMS')]).toEqual(['SAP', 'Dynamics', 'BMS']);
    expect([transformLabel(null), transformLabel('ValueMap'), transformLabel('Odd')]).toEqual(['Direct', 'Value Map', 'Odd']);
    expect(runText('A', run({ failed: 2, conflicts: 1 }))).toBe('A: 12 records, 1 conflict, 2 failed');
    expect(runText('A', run({ status: 'Failed', message: 'No answer' }))).toBe('A failed: No answer');
    expect(runText('A', run({ direction: 'Outbound', read: 5, sent: 1 }))).toBe('A: 1 record');
    expect(syncText('HR', { runs: 2, failed: 1, records: 5, failedRecords: 0, problems: ['B: down'], notRun: ['C needs a key'] })).toBe('HR: 2 jobs run, 5 records, 1 job failed – B: down; 1 not run – C needs a key');
  });
});

describe('Integration Engine pages', () => {
  const env = environment as { dataMode: 'mock' | 'api' };
  const before = env.dataMode;
  const API = 'api/integration-engine/';
  let http: HttpTestingController;
  let shown: ComponentFixture<unknown> | null = null;
  const expectCall = (method: string, path: string): TestRequest => http.expectOne((r) => r.method === method && r.url.endsWith(API + path));

  function settle(fixture: ComponentFixture<unknown>, full = true): void {
    for (let i = 0; i < 7; i++) {
      fixture.detectChanges();
      http.match((r) => r.method === 'GET' && r.responseType === 'json').filter((r) => !r.cancelled).forEach((r) => r.flush(structuredClone(answer(r.request.url.split(API)[1]!, full)) as object));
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
    shown = fixture;
    settle(fixture, full);
    return fixture;
  }
  // eslint-disable-next-line @typescript-eslint/no-explicit-any -- reaches the pages' protected members
  const of = (fixture: ComponentFixture<unknown>): any => fixture.componentInstance;
  // eslint-disable-next-line @typescript-eslint/no-explicit-any
  const part = (fixture: ComponentFixture<unknown>, type: Type<unknown>): any => fixture.debugElement.query(By.directive(type)).componentInstance;
  const text = (fixture: ComponentFixture<unknown>): string => ((fixture.nativeElement as HTMLElement).textContent ?? '').replace(/\s+/g, ' ');
  const values = (p: { kpis(): { value: string }[] }): string[] => p.kpis().map((k) => k.value);
  const toast = (): string => TestBed.inject(Toast).message() ?? '';
  const event = { stopPropagation: () => undefined } as Event;
  const refuse = (call: TestRequest, message: string, status = 409) => call.flush({ message }, { status, statusText: 'x' });
  /** Opens the live content of an engine tab */
  function tab(section: string): { fixture: ComponentFixture<unknown>; p: any } {   // eslint-disable-line @typescript-eslint/no-explicit-any
    start('api');
    const fixture = open(DataSyncPage);
    of(fixture).section.set(section);
    settle(fixture);
    return { fixture, p: part(fixture, IeSectionLive) };
  }
  async function pick(p: { importCsv(e: Event): void; live: { saving(): boolean } }, content: string, name: string): Promise<void> {
    const files = new DataTransfer();
    files.items.add(new File([content], name));
    const input = document.createElement('input');
    input.type = 'file';
    input.files = files.files;
    TestBed.inject(Toast).message.set('');
    p.importCsv({ target: input } as unknown as Event);
    for (let i = 0; i < 100 && !toast() && !p.live.saving(); i++) await new Promise((done) => setTimeout(done, 20));
  }
  afterEach(() => { shown?.destroy(); shown = null; env.dataMode = before; http?.verify(); });

  // eslint-disable-next-line @typescript-eslint/no-explicit-any
  const PAGES: [Type<unknown>, (p: any) => (() => void)[]][] = [
    [DataSyncPage, (p) => [...p.jobs().slice(0, 4).flatMap((j: { id: string }) => [() => p.selectedId.set(j.id), () => p.openMenu(j.id, event)]), () => p.showAllRuns.set(true), () => p.openCreate(), () => p.save(), () => p.drawerOpen.set(false),
      ...p.jobs().slice(0, 1).map((j: unknown) => () => p.openEdit(j)), () => p.drawerOpen.set(false)]],
    [ErpIntegrationPage, (p) => [...p.connections().flatMap((c: { id: string }) => [() => p.selectedErp.set(c.id), () => p.openMenu(c.id, event)]), ...p.flows().slice(0, 3).map((f: unknown) => () => p.toggleFlowCheck(f)),
      () => p.openDrawer('erp'), () => p.saveDrawer(), () => p.openDrawer('flow'), () => p.saveDrawer(), () => p.drawer.set(null)]],
    [ThirdPartySystemsPage, (p) => [...p.rows().slice(0, 3).flatMap((r: { id: string }) => [() => p.selectedId.set(r.id), () => p.openMenu(r.id, event), () => p.openEdit(r), () => p.drawerOpen.set(false)]), () => p.filterKind('Other'), () => p.filterKind('Other'),
      () => p.openCreate(), () => p.save(), () => p.drawerOpen.set(false)]],
    [ApisPage, (p) => [...p.apis().slice(0, 3).flatMap((a: { id: string }) => [() => p.select(a), () => p.openMenu(a.id, event)]), () => p.codeMode.set('response'), () => p.toggleIoMenu(event), () => p.openCreate(), () => p.save(), () => p.drawerOpen.set(false),
      ...p.apis().slice(0, 1).map((a: unknown) => () => p.openEdit(a)), () => p.drawerOpen.set(false)]]
  ];
  for (const [page, steps] of PAGES) {
    for (const [mode, full] of [['mock', true], ['api', true], ['api', false]] as const) {
      it(`${page.name} shows every state and tab (${mode}${mode === 'api' ? (full ? ', full' : ', empty') : ''})`, () => {
        start(mode);
        const fixture = open(page, full);
        const p = of(fixture);
        const check = () => {
          settle(fixture, full);
          expect(text(fixture).length).toBeGreaterThan(100);
          if (mode === 'api') expect(text(fixture)).not.toMatch(/Employee Master Sync|SAP S\/4HANA|Maximo|Genetec|Get Asset Details|ServiceNow|18,540,230|256,340|48\.7M|87\.4M|undefined|NaN|null|\[object/);
        };
        check();
        for (const step of steps(p)) { step(); check(); }
        for (const s of ['connectors', 'data-mapping', 'integration-flows', 'message-broker', 'logs', 'settings']) { p.section.set(s); check(); }
        p.section.set(null);
        check();
      });
    }
  }

  it('Data Sync: pages, filters and words the figures of the server', () => {
    start('api');
    const fixture = open(DataSyncPage);
    const p = of(fixture);
    expect(values(p)).toEqual(['12', '9', '1', '40', '3', '12.8M', '93%']);
    expect([p.pageCount(), p.rangeLabel(), p.selected().name]).toEqual([3, 'Showing 1 – 5 of 12', 'Job j1']);
    expect(p.jobs().map((j: unknown) => p.statusOf(j))).toEqual(['Success', 'Setup Needed', 'Disabled', 'Partial']);
    for (const s of ['HR Suite', 'View All Runs (40)', '4,900', '2.3 min', 'Days without runs are drawn at 0%', 'Conflicts to Review (1)', 'Email: a@x.test (Asset360) · empty (SYS-1)']) expect(text(fixture)).toContain(s);
    p.goPage(3);
    p.setFilter('source', 's1');
    p.setFilter('query', ' badge ');
    fixture.detectChanges();
    const call = expectCall('GET', 'sync/board');
    expect(['search', 'source', 'page', 'pageSize', 'status'].map((k) => call.request.params.get(k))).toEqual(['badge', 's1', '1', '5', null]);
    call.flush({ items: [], total: 0, page: 1, pageSize: 5 });
    settle(fixture);
  });

  it('Data Sync: runs, resolves, disables and deletes', () => {
    start('api');
    const fixture = open(DataSyncPage);
    const p = of(fixture);
    const [first, second] = p.jobs();
    p.runNow(first);
    expect(p.jobs()[0].result).toBe('Running');
    expectCall('POST', 'sync/jobs/j1/run').flush(run({ failed: 1 }));
    settle(fixture);
    expect([toast(), p.jobs()[0].result]).toEqual(['Job j1: 12 records, 1 failed', 'Success']);
    p.runNow(second);
    settle(fixture);
    expect([toast(), p.setupFor(), text(fixture).includes('Mapping & API Setup – Job j2')]).toEqual(['Job j2 needs the field mapping, the key field first', 'j2', true]);
    p.setupFor.set(null);
    p.toggleAll();
    p.runChecked();
    expectCall('POST', 'sync/jobs/j1/run').flush(run());
    refuse(expectCall('POST', 'sync/jobs/j4/run'), 'It is running');
    settle(fixture);
    expect(toast()).toBe('1 sync job completed; 1 did not – Job j4: It is running');
    p.resolve(CONFLICT, 'Source');
    const call = expectCall('POST', 'sync/jobs/j4/conflicts/c1');
    expect(call.request.body).toEqual({ keep: 'Source' });
    call.flush({});
    settle(fixture);
    p.toggleEnabled(p.jobs()[2]);
    const on = expectCall('PUT', 'sync/jobs/j3/enabled');
    expect(on.request.body).toEqual({ enabled: true });
    on.flush({});
    settle(fixture);
    p.openMenu('j1', event);
    p.remove(p.jobs()[0]);
    http.expectNone((r) => r.method === 'DELETE');
    p.remove(p.jobs()[0]);
    refuse(expectCall('DELETE', 'sync/jobs/j1'), 'It is running');
    settle(fixture);
    expect(toast()).toBe('It is running');
  });

  it('Data Sync: creates a job, and sends back what the form does not show', () => {
    start('api');
    const fixture = open(DataSyncPage);
    const p = of(fixture);
    p.openCreate();
    p.save();
    expect(Object.keys(p.errors()).sort()).toEqual(['entity', 'name', 'source']);
    p.chooseEntity('Employee Master');
    p.form.source = 's1';
    p.save();
    let call = expectCall('POST', 'sync/jobs');
    expect(call.request.body).toEqual(jasmine.objectContaining({
      name: 'Employee Master Sync', systemId: 's1', direction: 'Inbound', entity: 'Employee Master', recordType: 'Employee', targetModule: 'People360', conflictRule: 'SourceSystem', schedule: 'Hourly', dataScope: 'All Records',
      retryPolicy: '3 Retries (5 min, 15 min, 30 min)', filterText: 'None', enabled: true
    }));
    call.flush({ id: 'j9' });
    settle(fixture);
    expect([p.setupFor(), p.drawerOpen()]).toEqual(['j9', false]);
    p.setupFor.set(null);
    p.openEdit(p.jobs()[0]);
    settle(fixture);
    expect([p.form.entity, p.form.target, p.form.conflictRule]).toEqual(['Badge Event', 'Site360', 'LatestUpdate']);
    p.form.changeParam = 'since';
    p.save();
    call = expectCall('PUT', 'sync/jobs/j1');
    expect(call.request.body).toEqual(jasmine.objectContaining({ code: 'JOB-1', description: 'Kept', endpointCode: 'EP-1', recordType: 'Badge', scheduleTimeZone: 'Asia/Kolkata', watermarkField: 'updatedAt', watermarkParam: 'since', filterText: 'Status = Active' }));
    call.flush({ errors: { Schedule: ['Not that one'] } }, { status: 400, statusText: 'x' });
    settle(fixture);
    expect([toast(), p.drawerOpen()]).toEqual(['Not that one', true]);
  });

  it('job setup: checks the rows and saves mapping, key and calls together', () => {
    start('api');
    const fixture = open(DataSyncPage);
    of(fixture).setupFor.set('j2');
    settle(fixture);
    const p = part(fixture, IeJobSetup);
    expect([p.form.key, p.unmapped().length, text(fixture).includes('Send records to')]).toEqual(['employeeCode', 3, true]);
    p.addAll();
    p.save();
    expect(p.bad().size).toBe(3);
    p.removeRow(2);
    p.rows[0].externalField = ' EMPID ';
    Object.assign(p.rows[1], { transform: 'Formula', value: '{A} {B}' });
    Object.assign(p.form, { readPath: '/e', sendPath: '/e', changeField: 'updatedAt' });
    p.save();
    const call = expectCall('PUT', 'sync/jobs/j2/mapping');
    expect(call.request.body).toEqual({
      rows: [{ asset360Field: 'employeeCode', externalField: 'EMPID', transform: 'None', value: null, required: false }, { asset360Field: 'fullName', externalField: null, transform: 'Formula', value: '{A} {B}', required: false }],
      keyField: 'employeeCode', calls: { readMethod: 'GET', readPath: '/e', listAt: '', sendMethod: 'POST', sendPath: '/e' }, watermarkField: 'updatedAt', watermarkParam: ''
    });
    call.flush(mapping('j2'));
    settle(fixture);
    expect([toast(), of(fixture).setupFor()]).toEqual(['Job j2 is set up', null]);
  });

  it('Connectors: keeps the secret unless a new one is typed, tests, and removes on the second click', () => {
    const { fixture, p } = tab('connectors');
    p.editConnector(p.connectors()[0]);
    settle(fixture);
    expect(text(fixture)).toContain('Edit Connector');
    p.saveConnector();
    let call = expectCall('PUT', 'systems/s1');
    expect(call.request.body).toEqual(jasmine.objectContaining({ code: 'SYS-1', description: 'Kept', contactName: 'Ann', category: 'HR', direction: 'Inbound', secret: null, authType: 'ApiKey', connectorVersion: '' }));
    call.flush({});
    settle(fixture);
    p.newConnector();
    Object.assign(p.conForm, { baseUrl: 'hr.test', authType: 'OAuth2' });
    p.saveConnector();
    expect(Object.keys(p.conErrors()).sort()).toEqual(['name', 'secret', 'token', 'url', 'user']);
    Object.assign(p.conForm, { name: 'New', baseUrl: 'https://hr.test', authType: 'Bearer', secret: 'tok' });
    p.saveConnector();
    call = expectCall('POST', 'systems');
    expect(call.request.body).toEqual(jasmine.objectContaining({ name: 'New', code: null, status: 'Active', secret: 'tok' }));
    call.flush({});
    settle(fixture);
    expect(p.conForm.secret).toBe('');
    p.testConnector(p.connectors()[0]);
    expectCall('POST', 'systems/s1/check').flush({ success: false, statusCode: 503, durationMs: 5, error: null });
    settle(fixture);
    expect(toast()).toBe('Connector s1: answered 503');
    p.toggleConnector(p.connectors()[1]);
    expect(http.match((r) => r.method === 'PUT').map((c) => { const body = c.request.body; c.flush({}); return body; })).toEqual([{ status: 'Active' }]);
    p.removeConnector(p.connectors()[0]);
    p.removeConnector(p.connectors()[0]);
    refuse(expectCall('DELETE', 'systems/s1'), 'Used by 2 sync job(s)');
    settle(fixture);
    expect(toast()).toBe('Used by 2 sync job(s)');
  });

  it('Data Mapping and Flows: add, remove, pause and create', () => {
    const { fixture, p } = tab('data-mapping');
    p.addMapping();
    expect(Object.keys(p.mapErrors()).sort()).toEqual(['job', 'source', 'target']);
    p.chooseMapJob('j1');
    settle(fixture);
    Object.assign(p.mapForm, { field: 'email', external: 'MAIL', transform: 'ValueMap', value: ' a=b ' });
    p.addMapping();
    const add = expectCall('POST', 'sync/jobs/j1/mapping/rows');
    expect(add.request.body).toEqual({ asset360Field: 'email', externalField: 'MAIL', transform: 'ValueMap', value: 'a=b', required: false });
    add.flush({});
    settle(fixture);
    p.removeMapping(p.mappings()[1]);
    p.removeMapping(p.mappings()[1]);
    const del = expectCall('DELETE', 'sync/jobs/j1/mapping/rows');
    expect(del.request.params.keys()).toEqual(['asset360Field']);
    del.flush({});
    of(fixture).section.set('integration-flows');
    settle(fixture);
    p.toggleFlow(p.flows()[0]);
    const pause = expectCall('PUT', 'sync/jobs/j1/enabled');
    expect(pause.request.body).toEqual({ enabled: false });
    pause.flush({});
    settle(fixture);
    p.flowAdding.set(true);
    Object.assign(p.flowForm, { name: 'People', system: 's1', object: 'Employee Master' });
    p.addFlow();
    const made = expectCall('POST', 'sync/jobs');
    expect(made.request.body).toEqual(jasmine.objectContaining({ name: 'People', recordType: 'Employee', targetModule: 'People360', schedule: 'Hourly' }));
    made.flush({ id: 'j8' });
    settle(fixture);
    expect(p.setupFor()).toBe('j8');
  });

  it('Broker, Logs and Settings use the server', () => {
    const { fixture, p } = tab('message-broker');
    expect([p.throughput(), p.stuck(), p.publishable().length]).toEqual([1.5, 2, 2]);
    p.pubTopic = 'sync:j3';
    p.pubPayload = '{bad';
    p.publish();
    expect(p.pubError()).toBe('Payload must be valid JSON');
    p.pubPayload = '{"a":1}';
    p.publish();
    const sent = expectCall('POST', 'broker/sync%3Aj3/publish');
    expect(sent.request.body).toEqual({ payload: { a: 1 } });
    sent.flush({ done: 1, failed: 0, message: '1 record(s) queued.' });
    settle(fixture);
    expect([toast(), p.pubPayload]).toEqual(['1 record(s) queued.', '']);
    p.work('erp:e1', 'retry');
    expectCall('POST', 'broker/erp%3Ae1/retry').flush({ message: 'ok' });
    of(fixture).section.set('logs');
    settle(fixture);
    expect([p.logPages(), p.duration(1500), p.duration(null)]).toEqual([3, '1.5 s', '—']);
    p.logPage.set(2);
    p.filterLogs('level', 'WARN');
    fixture.detectChanges();
    const logs = expectCall('GET', 'logs');
    expect([logs.request.params.get('level'), logs.request.params.get('page')]).toEqual(['WARN', '1']);
    logs.flush(answer('logs', true) as object);
    p.exportLogs();
    http.expectOne((r) => r.url.endsWith('logs/export') && r.params.get('level') === 'WARN').error(new ProgressEvent('error'));
    of(fixture).section.set('settings');
    settle(fixture);
    p.setForm.retries = 20;
    p.setForm.alertEmail = 'no';
    p.saveSettings();
    expect(Object.keys(p.setErrors()).sort()).toEqual(['email', 'retries']);
    Object.assign(p.setForm, { retries: 2, alertEmail: '' });
    p.saveSettings();
    const save = expectCall('PUT', 'settings');
    expect(save.request.body).toEqual(jasmine.objectContaining({ retries: 2, alertEmail: '', deadLetter: true }));
    save.flush({ ...SETTINGS, retries: 2 });
    settle(fixture);
    expect(p.settings().retries).toBe(2);
  });

  it('ERP: words the health, runs what can run, and adds an ERP and a flow', () => {
    start('api');
    const fixture = open(ErpIntegrationPage);
    const p = of(fixture);
    expect(values(p)).toEqual(['1', '2', '8', '9,000', '75%', '12']);
    for (const s of ['Degraded (1 disconnected)', "ERP e2 doesn't answer", 'Push Only', 'Setup Needed', 'EMPID', 'Formula ({FIRST} {LAST})']) expect(text(fixture)).toContain(s);
    p.toggleAllFlows();
    p.runFlows(p.checkedIds());
    expectCall('POST', 'sync/jobs/f1/run').flush(run({ direction: 'Outbound', sent: 3 }));
    settle(fixture);
    expect(toast()).toBe('Flow f1: 3 records');
    p.syncNow(p.connections()[0]);
    expectCall('POST', 'erp/connections/e1/sync').flush({ runs: 1, failed: 0, records: 3, failedRecords: 0, problems: [], notRun: [] });
    settle(fixture);
    expect(toast()).toBe('ERP e1: 1 job run, 3 records');
    p.openDrawer('erp');
    p.onVendorChange('Oracle');
    p.erpForm.name = 'New ERP';
    p.saveDrawer();
    expect(Object.keys(p.errors())).toEqual(['endpoint']);
    p.erpForm.endpoint = 'https://new.test';
    p.saveDrawer();
    let call = expectCall('POST', 'erp/connections');
    expect(call.request.body).toEqual({ vendor: 'Oracle', systemName: 'New ERP', connectionType: 'REST API', endpointUrl: 'https://new.test' });
    call.flush({ id: 'e1' });
    settle(fixture);
    p.openDrawer('flow');
    p.flowForm.name = 'Centers';
    p.saveDrawer();
    call = expectCall('POST', 'erp/flows');
    expect(call.request.body).toEqual(jasmine.objectContaining({ flowName: 'Centers', direction: 'Outbound', dataObject: 'Asset Master', erpId: 'e1', schedule: 'Hourly' }));
    call.flush({ id: 'f2' });
    settle(fixture);
    expect([p.setupFor(), p.mapFlow()]).toEqual(['f2', 'f2']);
  });

  it('Third-party: filters by kind, keeps the type when editing, and syncs', () => {
    start('api');
    const fixture = open(ThirdPartySystemsPage);
    const p = of(fixture);
    expect(values(p)).toEqual(['8', '5', '1', '1', '1.2M', '120', '99.50%']);
    expect([p.kindCount('VMS'), p.kindCount('Other'), p.kindCount('GIS')]).toEqual([2, 3, 0]);
    p.filterKind('Other');
    fixture.detectChanges();
    const list = expectCall('GET', 'third-party-systems');
    expect(list.request.params.get('systemType')).toBe('CRM,Other');
    list.flush(answer('third-party-systems', true) as object);
    p.openEdit(p.rows()[2]);
    p.form.data = '';
    p.save();
    const call = expectCall('PUT', 'third-party-systems/t3');
    expect(call.request.body).toEqual({ systemName: 'System t3', shortCode: 'TT3', systemType: 'CRM', category: 'CRM', integrationType: 'REST API', direction: 'Inbound', dataExchanged: '', status: 'Active', baseUrl: 'https://vms.test' });
    call.flush({ id: 't3' });
    settle(fixture);
    expect(p.selected().statusReason ?? p.selected().row.statusReason).toBe('The last run failed');
    p.syncNow(p.rows()[2]);
    expectCall('POST', 'third-party-systems/t3/sync').flush({ runs: 0, failed: 0, records: 0, failedRecords: 0, problems: [], notRun: ['Job x needs the key field'] });
    settle(fixture);
    expect(toast()).toBe('System t3: 0 jobs run, 0 records; 1 not run – Job x needs the key field');
  });

  it('APIs: shows, tests and edits an API without losing what the form leaves out', () => {
    start('api');
    const fixture = open(ApisPage);
    const p = of(fixture);
    expect(values(p)).toEqual(['11', '8', '2', '3', '5,400', '210', '99.70%']);
    expect([p.selected().name, p.callsGrowth(), p.codeLines(), p.kpis()[5].delta, p.kpis()[5].deltaGood]).toEqual(['Api a1', '+24.8%', ['curl a1', '-H x'], '-12.5%', true]);
    p.lang.set('C#');
    fixture.detectChanges();
    const sample = expectCall('GET', 'catalogue/a1/example');
    expect(sample.request.params.get('language')).toBe('csharp');
    sample.flush({ request: 'c#', response: '{}' });
    p.testApi();
    expect(p.testValues).toEqual([{ name: 'id', value: 'A-1' }]);
    p.testValues[0].value = '';
    p.sendTest();
    expect(p.testError()).toBe('Give a value for id');
    p.testValues[0].value = 'B';
    p.sendTest();
    const test = expectCall('POST', 'catalogue/a1/test');
    expect(test.request.body).toEqual({ values: { id: 'B' }, body: null });
    test.flush({ success: false, statusCode: null, durationMs: 8.2, error: 'No answer within 15 seconds', url: 'x', json: null, body: null });
    settle(fixture);
    expect(text(fixture)).toContain('No answer in 8 ms – No answer within 15 seconds');
    p.testOpen.set(false);
    p.openEdit(p.apis()[0]);
    settle(fixture);
    p.form.sampleResponse = '{';
    p.save();
    expect(p.errors()).toEqual({ sampleResponse: 'Must be valid JSON' });
    p.form.sampleResponse = '{}';
    p.save();
    const call = expectCall('PUT', 'catalogue/a1');
    expect(call.request.body).toEqual(jasmine.objectContaining({ code: 'CAT-a1', tags: ['x'], sampleValues: { id: 'A-1' }, documentationUrl: 'https://docs.test', path: '/api/v1/things/{id}', rateLimitPerMinute: 1000, sampleResponse: '{}' }));
    call.flush({ id: 'a1' });
    settle(fixture);
    p.openResource(p.resources()[1]);
    http.expectOne((r) => r.urlWithParams.endsWith('catalogue/export?format=postman')).error(new ProgressEvent('error'));
  });

  it('APIs: imports CSV and OpenAPI files', async () => {
    start('api');
    const fixture = open(ApisPage);
    const p = of(fixture);
    await pick(p, 'Name,Module\nA,B\n', 'a.csv');
    expect(toast()).toBe('CSV needs at least "Name" and "Endpoint" columns');
    await pick(p, 'Name,Module,Method,Endpoint,Rate Limit\n"Get, all",People360,GET,/api/v1/all,"1,000"\n,,,,\n', 'a.csv');
    let call = expectCall('POST', 'catalogue/import');
    expect(call.request.body).toEqual({ rows: [{ name: 'Get, all', path: '/api/v1/all', module: 'People360', method: 'GET', status: null, auth: null, version: null, description: null, rateLimitPerMinute: 1000 }] });
    call.flush({ created: ['CAT-9'], updated: [], skipped: ['GET /x: already CAT-1'], problems: [] });
    settle(fixture);
    expect(toast()).toBe('1 API imported; 1 skipped – GET /x: already CAT-1');
    await pick(p, '{"openapi":"3.0.0"}', 'a.json');
    call = expectCall('POST', 'catalogue/import');
    expect(call.request.body).toEqual({ document: { openapi: '3.0.0' } });
    call.flush({ created: [], updated: [], skipped: [], problems: [] });
    settle(fixture);
  });

  it('says so when the server cannot be reached, and saves one change at a time', () => {
    start('api');
    const fixture = TestBed.createComponent(ThirdPartySystemsPage);
    shown = fixture;
    fixture.detectChanges();
    http.match(() => true).forEach((r) => r.error(new ProgressEvent('error')));
    fixture.detectChanges();
    expect(text(fixture)).toContain('The Shared Platform service could not be reached.');
    const p = of(fixture);
    p.setStatus(tp('t1'), 'Active');
    p.setStatus(tp('t2'), 'Active');
    expect(toast()).toBe('Still working on the last change – try again in a moment');
    expectCall('PUT', 'third-party-systems/t1/status').flush({});
    settle(fixture);
  });
});
