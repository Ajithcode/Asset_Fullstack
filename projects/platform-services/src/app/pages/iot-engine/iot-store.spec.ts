import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { Type } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { environment } from 'shared-ui';
import { Toast } from '../../kit/toast';
import { DataProcessingPage } from './data-processing/data-processing';
import { DeviceIntegrationPage } from './device-integration/device-integration';
import { EventManagementPage } from './event-management/event-management';
import { change, daysLabel, figure, names, secondsLabel, sizeLabel, withCurrent } from './iot-store';

const AT = '2026-12-20T08:30:00Z';
const integration = (id: string, over = {}) => ({
  id, code: `IOC-${id}`, name: `Line ${id}`, description: 'Kept', protocol: 'Modbus TCP', status: 'Active', autoRegister: false, siteId: 's1', siteName: 'North', deviceType: 'Environment',
  manufacturer: 'Acme', syncMode: 'Polling (1 min)', plannedDevices: 12, devices: 9, online: 6, offline: 2, pending: 1, devicesWithIssues: 1, rejected24h: 0, health: 'Healthy', lastMessageAt: AT, ...over
});
const INTEGRATIONS = [
  integration('c1'), integration('c2', { health: 'No traffic', protocol: 'MQTT', deviceType: null, manufacturer: null, syncMode: null, plannedDevices: null, siteId: null, siteName: null, lastMessageAt: null }),
  integration('c3', { health: 'Inactive', status: 'Inactive', deviceType: 'Own type' }), integration('c4', { health: 'Degraded' }), integration('c5', { health: 'Down' })
];
const device = (id: string, over = {}) => ({ id, deviceId: `SER-${id}`, name: `Sensor ${id}`, integration: 'Line c1', siteName: 'North', firmwareVersion: 'v1', lastSeenAt: AT, status: 'Active', connectivity: 'Online', ...over });
const MAPPINGS = { mappings: [{ id: 'm1', sourceField: 'temp', platformField: 'Telemetry.Temperature (°C)', transform: 'Scale', options: { factor: 0.1 } }] };
const rule = (id: string, over = {}) => ({
  id, code: `IOR-${id}`, name: `Rule ${id}`, condition: 'temperature > 40 °C', action: 'Create Alert', eventType: 'High Temperature', severity: 'High', correlation: 'Same asset, 10 min', enabled: true, hits24h: 3,
  assignTo: null, notify: ['Manager'], canChange: true, ...over
});
const event = (n: number, over = {}) => ({
  id: `e${n}`, number: `IOE-${n}`, eventType: 'High Temperature', kind: 'Threshold', title: 'Too hot', deviceNumber: 'IOD-1', deviceKey: 'k', deviceName: 'Oven sensor', assetCode: 'AST-1', location: null, siteName: 'North',
  severity: 'High', status: 'Open', raisedAt: AT, occurrences: 2, condition: 'temperature > 40 °C', lastValue: '44', ruleName: 'Rule r1', followUp: null, relatedDevices: ['IOD-2'], escalationLevel: 0, acknowledgedBy: null,
  resolvedBy: null, resolution: null, canAct: true, ...over
});
const EVENTS = [
  event(1), event(2, { status: 'Escalated', eventType: null, deviceName: null, assetCode: null, siteName: null, severity: 'Info', occurrences: 1, relatedDevices: null, condition: null, ruleName: null }),
  event(3, { status: 'In Progress', acknowledgedBy: 'Ann', followUp: { action: 'Create Work Order', status: 'Requested', reference: null, note: null, assignTo: null } }),
  event(4, { status: 'Resolved', resolvedBy: 'Ann', resolution: 'Fan replaced', followUp: { action: 'Raise Incident', status: 'Done', reference: 'INC-7', note: null, assignTo: 'ann' } }), event(5, { canAct: false })
];
const TYPES = [{ name: 'High Temperature', severity: 'Critical' }, { name: 'Low Battery', severity: 'Medium' }];
const EVENT_SETTINGS = {
  types: TYPES, recipients: [{ key: 'Manager', name: 'Manager' }, { key: 'ann', name: 'Ann' }], escalation: [{ level: 1, afterMinutes: 5, notify: [{ key: 'ann', name: 'Ann' }] }],
  channels: [{ key: 'email', name: 'Email', enabled: true, available: true, note: 'No mail server is set up' }, { key: 'sms', name: 'SMS', enabled: false, available: true, note: null }, { key: 'inApp', name: 'In-app alert', enabled: true, available: true, note: null },
    { key: 'teams', name: 'Microsoft Teams', enabled: false, available: false, note: 'Not offered by the platform yet' }],
  liveSeconds: 20, dedupeMinutes: 0, autoAcknowledgeLow: false, autoClose: true, onlineDays: 45, archiveDays: 1095
};
const PROCESSING = {
  transformations: [{ key: 'parse', name: 'Parsing & Validation', detail: '', enabled: true, required: true }, { key: 'enrich', name: 'Enrichment', detail: '(Asset, Location)', enabled: true, required: false }],
  outputs: [{ key: 'apiOutput', icon: 'api', name: 'API / Data Feeds', detail: 'Over REST', active: true, available: true }, { key: 'external', icon: 'external', name: 'External Systems', detail: 'None connected', active: false, available: false }],
  tiers: [{ key: 'hotDays', tier: 'Hot', store: 'Every reading', days: 45, records: 1200, bytes: 2048, options: [7, 30, 90] }, { key: 'warmDays', tier: 'Warm', store: 'Hourly', days: 365, records: 10, bytes: 100, options: [90, 365] }],
  settings: { batchSize: 500, maxLatencyMs: 1000, dedupeSeconds: 0, dropInvalid: false, backpressure: true }, limits: { maxBatchSize: 500, dedupeOptions: [0, 10, 30, 60, 300] }
};

/** What the server answers to GET; empty: a client that has nothing yet */
function answer(path: string, full: boolean, params: { get(name: string): string | null }): unknown {
  const list = (rows: unknown[]) => (full ? rows : []);
  const page = (rows: unknown[], total = rows.length) => ({ items: list(rows), total: full ? total : 0, page: 1, pages: full ? Math.ceil(total / Number(params.get('pageSize') ?? 20)) : 0 });
  const fixed: Record<string, unknown> = {
    'integration/summary': { detail: full ? { totalIntegrations: 5, connectedDevices: 30, offlineDevices: 4, devicesWithIssues: 2, dataIngestion24hDisplay: '1.2M', integrationHealthPercent: 98.5 }
      : { totalIntegrations: 0, connectedDevices: 0, offlineDevices: 0, devicesWithIssues: 0, dataIngestion24hDisplay: '0', integrationHealthPercent: null } },
    integrations: list(INTEGRATIONS), 'connections/options': { protocols: ['HTTP', 'MQTT', 'Modbus TCP', 'Other'], syncModes: ['Real-time (Push)', 'Polling (1 min)'] },
    'onboarding/options': { sites: list([{ id: 's1', code: 'N', name: 'North' }]), deviceTypes: list(['Own type']) },
    'data-mappings/options': { platformFields: [{ field: 'Device.Device ID', description: 'Which device' }], transforms: [{ transform: 'None', description: 'As sent' }, { transform: 'Scale', description: 'Times' }] },
    'data-mappings/c1': MAPPINGS, 'data-mappings/c2': { mappings: [] },
    settings: { heartbeatSeconds: 60, missedHeartbeats: 15, autoRetry: false, requireTls: false, logLevel: 'Info' },
    'devices/registry': page([device('d1'), device('d2', { status: 'Pending', connectivity: 'Never seen', lastSeenAt: null, firmwareVersion: null, siteName: null, integration: null }), device('d3', { connectivity: 'Offline' })], 45),
    'integration-logs': page([{ id: 'l1', at: AT, connectionId: 'c1', connectionCode: 'IOC-c1', level: 'Warning', message: '2 refused', detail: 'x' }, { id: 'l2', at: AT, connectionId: null, connectionCode: null, level: 'Info', message: 'Saved', detail: null }], 60),
    people: { users: list([{ key: 'ann', name: 'Ann', role: 'Manager' }]), roles: list(['Manager']) },
    'processing/overview': {
      processed24h: full ? 5400 : 0, ingestPerSecond: full ? 0.45 : 0, processedPerSecond: full ? 0.4 : 0, receivedChangePercent: full ? 12.5 : null, processedChangePercent: full ? -3 : null, latencyMs: full ? 42 : null,
      latencyChangePercent: full ? -8 : null, health: full ? 'Degraded' : 'No traffic', reasons: list(['Enrichment is bypassed']), stages: [{ key: 'ingest', perSecond: 0.45, latencyMs: full ? 1.25 : null }],
      series: [{ at: AT, received: 0.5, processed: 0.4 }, { at: AT, received: full ? 0.6 : 0, processed: full ? 0.5 : 0 }]
    },
    'processing/windows': list([{ metric: 'temperature', name: 'Temperature', unit: '°C', window: 'Last hour', average: 23.456, highest: 30, devices: 4 }, { metric: 'door', name: 'Door', unit: null, window: 'Last hour', average: 0, highest: 1, devices: 1 }]),
    'processing/settings': PROCESSING,
    'rules/screen': list([rule('r1'), rule('r2', { action: 'Raise Incident', assignTo: 'Ann', notify: [], correlation: null, eventType: null, enabled: false, canChange: false })]),
    'events/page': page(EVENTS, 12),
    'events/overview': full ? { total: 12, open: 2, escalated: 1, acknowledged: 3, inProgress: 1, resolved24h: 4, responseMinutes: 6.5, responseChangePercent: -20, live: 12, archived: 7,
      byType: [{ name: 'High Temperature', total: 9, open: 1, critical: 1 }], bySite: [{ key: 's1', name: 'North', total: 8, open: 2, critical: 1 }, { key: null, name: 'No site', total: 4, open: 1, critical: 0 }] }
      : { total: 0, open: 0, escalated: 0, acknowledged: 0, inProgress: 0, resolved24h: 0, responseMinutes: null, responseChangePercent: null, live: 0, archived: 0, byType: [], bySite: [] },
    'events/trend': Array.from({ length: Number(params.get('days') ?? 7) }, (_, i) => ({ day: `2026-12-${String(i + 1).padStart(2, '0')}`, critical: full ? i : 0, high: 1, medium: 0, low: 0 })),
    'event-settings': EVENT_SETTINGS
  };
  if (!(path in fixed)) throw new Error(`No answer for ${path}`);
  return fixed[path];
}

describe('IoT Engine texts', () => {
  it('writes amounts and reads names', () => {
    expect([1, 45, 365, 1095, 400].map(daysLabel)).toEqual(['1 day', '45 days', '1 year', '3 years', '400 days']);
    expect([0, 30, 60, 90, 300].map(secondsLabel)).toEqual(['Off', '30 sec', '1 min', '90 sec', '5 min']);
    expect([100, 2048, 5_242_880, 3_221_225_472].map(sizeLabel)).toEqual(['100 B', '2.0 KB', '5.0 MB', '3.0 GB']);
    expect([change(null), change(12), change(-3.5), figure(0.456), figure(12)]).toEqual([undefined, '+12%', '-3.5%', '0.46', '12']);
    expect(names(' Shift Lead, ann;; b@x.test ')).toEqual(['Shift Lead', 'ann', 'b@x.test']);
    expect([withCurrent([7, 90], 30), withCurrent([7, 90], 7)]).toEqual([[7, 30, 90], [7, 90]]);
  });
});

describe('IoT Engine pages', () => {
  const env = environment as { dataMode: 'mock' | 'api' };
  const before = env.dataMode;
  const API = 'api/iot-engine/';
  let http: HttpTestingController;
  let shown: ComponentFixture<unknown> | null = null;
  const expectCall = (method: string, path: string): TestRequest => http.expectOne((r) => r.method === method && r.url.endsWith(API + path));

  function settle(fixture: ComponentFixture<unknown>, full = true): void {
    for (let i = 0; i < 6; i++) {
      fixture.detectChanges();
      http.match((r) => r.method === 'GET').filter((r) => !r.cancelled).forEach((r) => r.flush(structuredClone(answer(r.request.url.split(API)[1]!, full, r.request.params)) as object));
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
  const el = (fixture: ComponentFixture<unknown>) => fixture.nativeElement as HTMLElement;
  const text = (fixture: ComponentFixture<unknown>): string => (el(fixture).textContent ?? '').replace(/\s+/g, ' ');
  const kpis = (fixture: ComponentFixture<unknown>): string[] => [...el(fixture).querySelectorAll('.kpi-value')].map((e) => e.textContent!.trim());
  const toast = (): string => TestBed.inject(Toast).message() ?? '';
  const refuse = (call: TestRequest, message: string, status = 409) => call.flush({ message }, { status, statusText: 'x' });
  afterEach(() => { shown?.destroy(); shown = null; env.dataMode = before; http.verify(); });

  const PAGES: [Type<unknown>, (p: any) => (() => void)[]][] = [ // eslint-disable-line @typescript-eslint/no-explicit-any
    [DeviceIntegrationPage, (p) => [() => p.openAdd(), () => p.save(), () => p.cancel(), ...p.integrations().map((i: unknown) => () => { p.select(i); p.openEdit(i); }), () => p.cancel(), () => p.tab.set('onboarding'), () => p.submitOnboard()]],
    [DataProcessingPage, (p) => [...['normalize', 'enrich', 'process', 'distribute'].map((k) => () => p.stageKey.set(k)), () => p.tab.set('rules'), () => p.ruleOpen.set(true), () => { p.ruleForm.action = 'Raise Incident'; }, () => p.saveRule()]],
    [EventManagementPage, (p) => [...p.events().slice(0, 5).map((e: { id: string }) => () => p.select(e.id)), ...['types', 'rules', 'notifications', 'escalation'].map((k) => () => p.openConfig(k)), () => p.cancelConfig(), () => p.tab.set('rules'), () => p.ruleOpen.set(true),
      () => { p.ruleForm.correlateBy = 'Same asset'; }, () => p.saveRule(), () => p.trendDays.set(14)]]
  ];
  for (const [page, steps] of PAGES) {
    for (const [mode, full] of [['mock', true], ['api', true], ['api', false]] as const) {
      it(`${page.name} shows every state and tab (${mode}${mode === 'api' ? (full ? ', full' : ', empty') : ''})`, () => {
        start(mode);
        const fixture = open(page, full);
        const p = of(fixture);
        const main = p.tab();
        const check = () => {
          settle(fixture, full);
          expect(text(fixture).length).toBeGreaterThan(100);
          if (mode === 'api') expect(text(fixture)).not.toMatch(/Riverside|Central Warehouse|Tech Park|32,4|EVT-|People Terminals|undefined|NaN|null|\[object/);
        };
        check();
        for (const step of steps(p)) { step(); check(); }
        for (const t of [...p.tabs.filter((x: { route?: string }) => !x.route).map((x: { key: string }) => x.key), main]) { p.tab.set(t); check(); }
      });
    }
  }

  it('shows integrations with their state and adds one, whose key is shown once', () => {
    start('api');
    const fixture = open(DeviceIntegrationPage);
    const p = of(fixture);
    expect(kpis(fixture).map((k) => k.replace(/\s.*/, ''))).toEqual(['5', '30', '4', '2', '1.2M', '98.5%'].map((k) => jasmine.stringContaining(k) as unknown as string));
    expect(p.integrations().map((i: { status: string }) => i.status)).toEqual(['Connected', 'No Data', 'Disconnected', 'Degraded', 'Disconnected']);
    p.openAdd();
    settle(fixture);
    Object.assign(p.form, { name: ' New line ', deviceType: 'Energy', protocol: 'MQTT', site: 's1' });
    p.save();
    const call = expectCall('POST', 'connections');
    expect(call.request.body).toEqual({ name: 'New line', protocol: 'MQTT', defaultDeviceType: 'Energy', manufacturer: '', plannedDevices: null, syncMode: 'Real-time (Push)', site: 's1', description: null });
    call.flush({ connection: { id: 'c9', name: 'New line' }, key: 'iot_secret', header: 'X-IoT-Key', ingestPath: '/ingest' });
    settle(fixture);
    expect(text(fixture)).toContain('iot_secret');
    p.newKey.set(null);
    fixture.detectChanges();
    expect(text(fixture)).not.toContain('iot_secret');
  });

  it('edits without losing what the form does not show, switches off, tests and deletes after asking', () => {
    start('api');
    const fixture = open(DeviceIntegrationPage);
    const p = of(fixture);
    const [first, second, third] = p.integrations();
    p.openEdit(second);
    expect([p.form.deviceType, p.form.manufacturer, p.form.devices, p.form.syncMode, p.form.site]).toEqual(['', '', null, '', '']);
    p.openEdit(first);
    p.form.name = 'Renamed';
    p.save();
    const put = expectCall('PUT', 'connections/c1');
    expect(put.request.body).toEqual({ name: 'Renamed', protocol: 'Modbus TCP', defaultDeviceType: 'Environment', manufacturer: 'Acme', plannedDevices: 12, syncMode: 'Polling (1 min)', site: 's1', description: 'Kept' });
    refuse(put, 'Name is taken');
    expect([toast(), p.drawerOpen()]).toEqual(['Name is taken', true]);
    p.cancel();

    p.toggleEnabled(third);
    const on = expectCall('POST', 'connections/c3/status');
    expect(on.request.body).toEqual({ status: 'Active' });
    on.flush({});
    settle(fixture);
    p.testConnection(first);
    expectCall('POST', 'connections/c1/test').flush({ level: 'error', message: 'Nothing was ever received', checks: [{ name: 'Last message', level: 'error', message: 'Nothing was ever received' }] });
    settle(fixture);
    expect(text(fixture)).toContain('Problem');
    p.remove(first);
    fixture.detectChanges();
    expect(text(fixture)).toContain('Delete Line c1?');
    http.expectNone((r) => r.method === 'DELETE');
    p.confirm();
    refuse(expectCall('DELETE', 'connections/c1'), 'IOC-c1 still has 9 device(s)');
    settle(fixture);
    expect([toast(), p.integrations().length]).toEqual(['IOC-c1 still has 9 device(s)', 5]);
  });

  it('pages the registry, approves and onboards devices', () => {
    start('api');
    const fixture = open(DeviceIntegrationPage);
    const p = of(fixture);
    p.tab.set('registry');
    settle(fixture);
    expect(p.registry().map((d: { state: string }) => d.state)).toEqual(['Online', 'Pending', 'Offline']);
    p.regPage.set(2);
    fixture.detectChanges();
    expect(expectCall('GET', 'devices/registry').request.params.get('page')).toBe('2');
    p.setRegSearch('oven');
    fixture.detectChanges();
    const found = http.match((r) => r.url.endsWith('devices/registry')).pop()!;
    expect([found.request.params.get('search'), found.request.params.get('page')]).toEqual(['oven', '1']);
    found.flush(answer('devices/registry', true, found.request.params) as object);
    p.approve(p.registry()[1]);
    expectCall('POST', 'devices/d2/approve').flush({});
    settle(fixture);

    p.tab.set('onboarding');
    settle(fixture);
    expect(p.onboardChoices().map((c: { value: string }) => c.value)).not.toContain('c3');
    p.onboard = { serial: 'SER-9', name: 'New', integration: 'c1', site: '', firmware: '' };
    p.submitOnboard();
    const call = expectCall('POST', 'onboarding');
    expect(call.request.body).toEqual({ deviceId: 'SER-9', deviceName: 'New', integration: 'c1', site: null, firmwareVersion: null });
    call.flush({ sendData: { path: '/raw', header: 'X-IoT-Key' }, nextSteps: 'Approve it.' });
    settle(fixture);
    expect(text(fixture)).toContain('It sends to /raw');
  });

  it('saves a mapping with its options, and the settings', () => {
    start('api');
    const fixture = open(DeviceIntegrationPage);
    const p = of(fixture);
    p.addMapping();
    p.mappings[1] = { source: ' id ', target: 'Device.Device ID', transform: 'None' };
    p.saveMappings();
    const call = expectCall('PUT', 'data-mappings/c1');
    expect(call.request.body.mappings).toEqual([MAPPINGS.mappings[0], { sourceField: 'id', platformField: 'Device.Device ID', transform: 'None', options: null }]);
    call.flush(MAPPINGS);
    expect(p.mappings.length).toBe(1);
    p.pickMapping('c2');
    settle(fixture);
    expect(p.mappings).toEqual([]);
    p.settings.offlineAfter = 5;
    p.saveSettings();
    const put = expectCall('PUT', 'settings');
    expect(put.request.body).toEqual({ heartbeatSeconds: 60, missedHeartbeats: 5, autoRetry: false, requireTls: false, logLevel: 'Info' });
    put.flush({});
  });

  it('shows what processing does and changes steps, storage and settings', () => {
    start('api');
    const fixture = open(DataProcessingPage);
    const p = of(fixture);
    expect(p.kpis().map((k: { value: string; deltaGood?: boolean }) => [k.value, k.deltaGood])).toEqual([['0.45', true], ['0.40', false], ['42 ms', true], ['5,400', undefined], ['Degraded', undefined]]);
    expect(text(fixture)).toContain('Enrichment is bypassed.');
    p.toggleTransformation(p.transformations()[1]);
    let call = expectCall('PUT', 'processing/settings');
    expect(call.request.body).toEqual({ enrich: false });
    call.flush(PROCESSING);
    settle(fixture);
    expect(p.storage.map((s: { retention: string; choices: string[] }) => [s.retention, s.choices.length])).toEqual([['45 days', 4], ['1 year', 2]]);
    p.storage[0].retention = '30 days';
    p.saveStorage();
    call = expectCall('PUT', 'processing/settings');
    expect(call.request.body).toEqual({ hotDays: 30, warmDays: 365 });
    refuse(call, 'No');
    p.settings.dedupeWindow = '1 min';
    p.saveSettings();
    call = expectCall('PUT', 'processing/settings');
    expect(call.request.body).toEqual({ batchSize: 500, maxLatencyMs: 1000, dedupeSeconds: 60, dropInvalid: false, backpressure: true });
    call.flush(PROCESSING);
    settle(fixture);
  });

  it('checks, adds, switches and deletes rules', () => {
    start('api');
    const fixture = open(DataProcessingPage);
    const p = of(fixture);
    p.tab.set('rules');
    p.ruleOpen.set(true);
    p.ruleForm = { name: 'Hot', condition: 'Temp > hot', action: 'Raise Incident', notify: 'Manager, ann', assignTo: '' };
    p.checkCondition();
    expectCall('POST', 'rules/condition').flush({ error: '"hot" isn\'t a number', warning: null });
    settle(fixture);
    expect(text(fixture)).toContain('"hot" isn\'t a number');
    p.saveRule();   // nobody to assign it to
    p.ruleForm.assignTo = 'ann';
    p.saveRule();
    const call = expectCall('POST', 'rules');
    expect(call.request.body).toEqual({ name: 'Hot', condition: 'Temp > hot', action: 'Raise Incident', notify: ['Manager', 'ann'], assignTo: 'ann' });
    call.flush({});
    settle(fixture);
    expect(p.ruleOpen()).toBeFalse();
    p.toggleRule(p.rules()[0]);
    const off = expectCall('POST', 'rules/r1/status');
    expect(off.request.body).toEqual({ status: 'Inactive' });
    refuse(off, 'Not allowed', 403);
    settle(fixture);
    expect([p.rules()[0].enabled, toast()]).toEqual([true, 'Not allowed']);
    p.removeRule(p.rules()[0]);
    http.expectNone((r) => r.method === 'DELETE');
    p.deleteRule();
    expectCall('DELETE', 'rules/r1').flush(null);
    settle(fixture);
  });

  it('pages and filters events on the server', () => {
    start('api');
    const fixture = open(EventManagementPage);
    const p = of(fixture);
    expect(p.kpis().map((k: { value: string }) => k.value)).toEqual(['12', '3', '3', '1', '4', '6.50 min']);
    expect([p.pageCount(), p.events()[0].status, p.selected().id]).toEqual([3, 'Active', 'IOE-1']);
    p.tab.set('stream');
    settle(fixture);
    el(fixture).querySelector<HTMLElement>('tr.clickable')!.click();
    fixture.detectChanges();
    const call = expectCall('GET', 'events/page');
    expect(['site', 'page', 'pageSize'].map((k) => call.request.params.get(k))).toEqual(['s1', '1', '5']);
    call.flush(answer('events/page', true, call.request.params) as object);
    p.goPage(3);
    fixture.detectChanges();
    expectCall('GET', 'events/page').flush({ items: [], total: 6, page: 3, pages: 2 });
    fixture.detectChanges();
    expect(p.page()).toBe(2);
    settle(fixture);
  });

  it('takes events on, resolves with a reason and records a work order', () => {
    start('api');
    const fixture = open(EventManagementPage);
    const p = of(fixture);
    p.setStatus(p.events()[0], 'Acknowledged');
    expectCall('POST', 'events/e1/acknowledge').flush({});
    settle(fixture);
    p.setStatus(p.events()[0], 'Resolved');
    fixture.detectChanges();
    expect(text(fixture)).toContain('What was done?');
    p.saveResolution(p.events()[0]);
    http.expectNone((r) => r.method === 'POST');
    p.resolution = 'Door closed';
    p.saveResolution(p.events()[0]);
    const done = expectCall('POST', 'events/e1/resolve');
    expect(done.request.body).toEqual({ remarks: 'Door closed' });
    done.flush({});
    settle(fixture);
    expect(p.resolving()).toBeNull();
    p.select('IOE-3');
    settle(fixture);
    expect(text(fixture)).toContain('Work order number');
    p.reference = 'WO-5';
    p.saveReference(p.selected());
    const ref = expectCall('POST', 'events/e3/follow-up');
    expect(ref.request.body).toEqual({ reference: 'WO-5' });
    ref.flush({});
    settle(fixture);
    p.select('IOE-5');
    settle(fixture);
    expect(el(fixture).querySelector('.ev-actions')).toBeNull();
  });

  it('saves notifications, escalation, types, storage and settings', () => {
    start('api');
    const fixture = open(EventManagementPage);
    const p = of(fixture);
    const saved = (body: object) => {
      const call = expectCall('PUT', 'event-settings');
      expect(call.request.body).toEqual(body);
      call.flush(structuredClone(EVENT_SETTINGS));
      settle(fixture);
    };
    p.openConfig('notifications');
    expect(p.recipients).toBe('Manager, Ann');
    p.channels[1].enabled = true;
    p.recipients = 'Manager, ops@x.test';
    p.saveConfig();
    saved({ inApp: true, email: true, sms: true, recipients: ['Manager', 'ops@x.test'] });
    expect(p.config()).toBeNull();

    p.openConfig('escalation');
    p.addLevel();
    p.saveConfig();   // nobody named on level 2
    p.escalation[1].notify = 'Manager';
    p.saveConfig();
    saved({ escalation: [{ afterMinutes: 5, notify: ['Ann'] }, { afterMinutes: 15, notify: ['Manager'] }] });

    p.openConfig('types');
    p.newType = { name: 'Leak', severity: 'High' };
    p.addType();
    const add = expectCall('POST', 'event-settings/types');
    expect(add.request.body).toEqual({ name: 'Leak', severity: 'High' });
    add.flush([...TYPES, { name: 'Leak', severity: 'High' }]);
    p.removeType(p.types()[0]);
    p.confirmRemove();
    refuse(expectCall('DELETE', 'event-settings/types/High%20Temperature'), 'High Temperature is used by 1 rule(s)');
    settle(fixture);
    expect([toast(), p.types().length]).toEqual(['High Temperature is used by 1 rule(s)', 3]);

    p.retention.hot = '7 days';
    p.saveRetention();
    saved({ onlineDays: 7, archiveDays: 1095 });
    expect(p.onlineChoices()).toEqual(['7 days', '30 days', '45 days', '90 days']);
    p.settings.liveSeconds = 30;
    p.saveSettings();
    saved({ liveSeconds: 30, dedupeMinutes: 0, autoAcknowledgeLow: false, autoClose: true });
    p.archiveResolved();
    expectCall('POST', 'events/archive-resolved').flush({ archived: 4 });
    settle(fixture);
    expect(toast()).toBe('4 resolved events archived');
  });

  it('adds an event rule with a correlation', () => {
    start('api');
    const fixture = open(EventManagementPage);
    const p = of(fixture);
    p.ruleForm = { name: 'Hot', type: 'High Temperature', threshold: 'Temp > 40°C', correlation: '', correlateBy: 'Same asset', correlateMinutes: 10 };
    p.saveRule();
    const call = expectCall('POST', 'rules');
    expect(call.request.body).toEqual({ name: 'Hot', eventType: 'High Temperature', condition: 'Temp > 40°C', correlateBy: 'Same asset', correlateMinutes: 10 });
    call.flush({});
    settle(fixture);
  });
});
