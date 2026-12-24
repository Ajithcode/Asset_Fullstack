import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Type } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { environment } from 'shared-ui';
import { Toast } from '../../../kit/toast';
import { BreachAlertsPage } from '../breach-alerts/breach-alerts';
import { MonitoringPage } from '../monitoring/monitoring';
import { ReportingPage } from '../reporting/reporting';
import { SlaDefinitionPage } from '../sla-definition/sla-definition';
import {
  ApiBreach, ApiCounts, ApiOverview, ApiPolicy, ApiSetup, ApiTracker, apiRanges, nextStatuses, noticesFromApi, policyFromApi, policyToApi, rangeDates, repeatRun, trendLabels
} from './sla-api';
import { changeText, percentMin } from './sla-common.data';
import { SlaStore } from './sla-store';

const PAGES: Type<unknown>[] = [SlaDefinitionPage, MonitoringPage, BreachAlertsPage, ReportingPage];
const VIEWS = [null, 'rules', 'applicability', 'escalation', 'calendar'];

const policy = (over: Partial<ApiPolicy> = {}): ApiPolicy => ({
  id: 'p1', code: 'SLA-9', name: 'Pump SLA', description: 'd', status: 'Active', sourceModule: 'Maintenance', recordType: 'WorkOrder', conditions: [{ field: 'site' }], priority: 7,
  targets: [{ key: 'response', targetMinutes: 90 }, { key: 'resolution', targetMinutes: 2880 }], calendarCode: 'CAL-1', alerts: { warnAtRisk: true }, businessService: 'Maintenance',
  priorityLevel: 'Critical', applicableTo: ['WorkOrder', 'Incident'], updatedAt: '2026-12-01T08:00:00Z', ...over
});
const counts = (label: string, over: Partial<ApiCounts> = {}): ApiCounts => ({
  key: label, label, total: 8, withinSla: 5, atRisk: 1, breached: 2, excluded: 1, compliancePercent: 75, averageResolutionHours: 3.5, averageBreachedResolutionHours: 9, breachedPercent: 25, ...over
});
const none: Partial<ApiCounts> = {
  total: 0, withinSla: 0, atRisk: 0, breached: 0, excluded: 0, compliancePercent: null, averageResolutionHours: null, averageBreachedResolutionHours: null, breachedPercent: null
};
const overview: ApiOverview = {
  from: '2026-12-01T00:00:00Z', to: '2026-12-02T00:00:00Z', status: counts('All'), previous: counts('Before', { compliancePercent: 70, averageResolutionHours: 7, breached: 4 }),
  trend: [{ from: '2026-12-01T00:00:00Z', total: 0, breached: 0, compliancePercent: null }, { from: '2026-12-02T00:00:00Z', total: 8, breached: 2, compliancePercent: 75 }],
  byBusinessService: [counts('Maintenance')], byPriority: [counts('Critical')], aging: [{ bucket: '> 4 hrs', count: 1 }], openRecords: 1, truncated: false
};
const emptyOverview: ApiOverview = {
  ...overview, status: counts('All', none), previous: counts('Before', none), trend: overview.trend.map((t) => ({ ...t, total: 0, breached: 0, compliancePercent: null })),
  byBusinessService: [], byPriority: [], aging: [{ bucket: '> 4 hrs', count: 0 }], openRecords: 0
};
const tracker = (over: Partial<ApiTracker> = {}): ApiTracker => ({
  id: 't1', number: 'SLT-1', recordType: 'WorkOrder', recordId: '1', reference: 'WO-77', title: 'Pump leaking', assetId: 'A-1', status: 'Running', startedAt: '2026-12-02T08:00:00Z',
  minutesToNextDue: -12.4, assignedUsers: ['dan', 'eve'], assignedRoles: ['Crew'], businessService: 'Maintenance', priority: 'Critical', slaStatus: 'Breached', owner: 'dan', ownerName: 'Dan Tech',
  escalationLevel: 1, ...over
});
const breach = (over: Partial<ApiBreach> = {}): ApiBreach => ({
  id: 'b1', number: 'SLB-1', kind: 'Breached', recordType: 'WorkOrder', recordId: '1', reference: 'WO-77', dueAt: '2026-12-02T09:00:00Z', raisedAt: '2026-12-02T09:00:30Z',
  businessService: 'Maintenance', priority: 'Critical', boardStatus: 'Open', summary: 'SLA breached – WorkOrder not resolved', slaTarget: 'Resolution within 1 hr', breachByMinutes: 12,
  description: 'Pump leaking.', assignedTo: 'dan', assignedToName: 'Dan Tech', targetMinutes: 60, escalationLevel: 1, escalatedAt: '2026-12-02T09:30:00Z', ...over
});
const run = {
  id: 'r1', name: 'Pump report', reportType: 'service-wise', from: '2026-12-01T00:00:00Z', to: '2026-12-02T00:00:00Z', period: '01 Dec 2026 – 02 Dec 2026', generatedOn: '2026-12-02T10:00:00Z',
  generatedBy: 'Asha', format: 'Excel', fileName: 'sla.xlsx', filters: { businessServices: 'Maintenance; Defect Management' }
};
const setup: ApiSetup = {
  targets: ['Critical', 'High'].map((priority) => ({ priority, responseMinutes: 15, resolutionMinutes: 120, atRiskPercent: 80, pauseOnHold: true })), targetsSaved: false,
  escalation: [{ level: 1, trigger: 100, notify: 'Shift Boss', channel: 'Email', action: 'Look at it' }],
  week: ['Monday', 'Tuesday'].map((day) => ({ day, working: true, start: '09:00', end: '17:00' })), holidays: [{ date: '2027-01-26', name: 'Republic Day' }], pauseOutsideHours: false, timeZone: 'Asia/Kolkata'
};

describe('SLA Engine conversion', () => {
  it('keeps what the form does not show when an SLA is saved', () => {
    const p = policyFromApi(policy());
    expect(policyToApi({ ...p, name: ' New ' }, policy())).toEqual(jasmine.objectContaining({
      name: 'New', code: 'SLA-9', sourceModule: 'Maintenance', recordType: 'WorkOrder', conditions: [{ field: 'site' }], priority: 7, calendarCode: 'CAL-1', alerts: { warnAtRisk: true },
      priorityLevel: 'Critical', responseTarget: { value: 90, unit: 'min' }, resolutionTarget: { value: 2, unit: 'days' }
    }));
    expect((policyToApi({ ...p, applicableTo: ['Incident'] }, policy()) as { recordType: string | null }).recordType).toBeNull();
  });

  it('counts periods in whole UTC days', () => {
    const now = new Date('2026-12-22T23:30:00Z');
    expect(rangeDates('today', now)).toEqual({ from: '2026-12-22T00:00:00Z', to: '2026-12-22T00:00:00Z' });
    expect([rangeDates('7d', now).from, rangeDates('30d', now).from, rangeDates('mtd', now).from]).toEqual(['2026-12-16T00:00:00Z', '2026-11-23T00:00:00Z', '2026-12-01T00:00:00Z']);
    expect(apiRanges(now)[0]!.label).toBe('Today (22 Dec 2026)');
    expect(trendLabels(overview.trend)).toEqual(['01 Dec', '02 Dec']);
    expect(trendLabels([{ from: '2026-12-01T00:00:00Z' }, { from: '2026-12-01T04:00:00Z' }])[1]).toMatch(/^\d\d:\d\d$/);
  });

  it('compares with the previous period only when there was one', () => {
    expect([changeText(75, 70, 'pts'), changeText(3.5, 7, '%'), changeText(5, 0, '%'), changeText(null, 7, '%')]).toEqual(['+5 pts', '-50%', undefined, undefined]);
    expect([percentMin([96, 90]), percentMin([96, 89.9])]).toEqual([90, 0]);
  });

  it('offers only the statuses an alert can still get', () => {
    expect(nextStatuses('At Risk')).toEqual(['At Risk', 'Acknowledged', 'In Progress', 'Resolved']);
    expect(nextStatuses('In Progress')).toEqual(['In Progress', 'Resolved']);
    expect(nextStatuses('Resolved')).toEqual(['Resolved']);
  });

  it('lists alerts and escalations as notifications, newest first, and repeats a report as it was', () => {
    expect(noticesFromApi([breach()]).map((n) => n.title)).toEqual(['SLA Escalated L1 – WO-77', 'SLA Breach – WO-77']);
    expect(repeatRun(run)).toEqual(jasmine.objectContaining({ type: 'service-wise', format: 'Excel', from: run.from, businessServices: ['Maintenance', 'Defect Management'] }));
  });
});

describe('SLA pages', () => {
  const env = environment as { dataMode: 'mock' | 'api' };
  const before = env.dataMode;
  let http: HttpTestingController;
  const flush = (path: string, body: object) => http.match((r) => r.method === 'GET' && r.url.endsWith(`api/sla-engine/${path}`)).forEach((r) => r.flush(body));
  const expectCall = (method: string, path: string) => http.expectOne((r) => r.method === method && r.url.endsWith(`api/sla-engine/${path}`));

  function answer(full = true, own: ApiPolicy[] = [policy()]): void {
    flush('definitions', full ? own : []);
    flush('definitions/options', { statuses: ['Draft', 'Active', 'Inactive', 'Expired'], businessServices: ['Maintenance', 'Defect Management'], priorities: ['Critical', 'High'], applicableTo: ['Incident'] });
    flush('setup', full ? setup : { ...setup, escalation: [], holidays: [], timeZone: null });
    flush('setup/options', { roles: ['Assigned Technician', 'Shift Boss'], channels: ['Email'], people: [{ key: 'dan', name: 'Dan Tech' }, { key: 'sue', name: 'Sue' }], complianceTargetPercent: 95 });
    flush('trackers/overview', full ? overview : emptyOverview);
    flush('trackers', full ? [tracker(), tracker({ id: 't2', reference: 'WO-78', minutesToNextDue: null, slaStatus: 'Within SLA', escalationLevel: 0 })] : []);
    flush('breaches', full ? [breach(), breach({ id: 'b2', number: 'SLB-2', kind: 'AtRisk', boardStatus: 'At Risk', breachByMinutes: -5, escalatedAt: null })] : []);
    flush('reports/runs', { items: full ? [run] : [], total: 1 });
  }
  function answerDetail(): void {
    for (const id of ['b1', 'b2']) {
      flush(`breaches/${id}`, {
        details: breach({ id }), tracker: { number: 'SLT-1', status: 'Running', slaStatus: 'Breached' },
        timeline: [{ at: '2026-12-02T08:00:00Z', source: 'SLA clock', action: 'Started', by: 'Maintenance', remarks: null }], relatedRecords: { otherAlerts: [breach({ id: 'b9', number: 'SLB-9' })] }
      });
    }
  }
  function settle(fixture: ComponentFixture<unknown>, full = true): void {
    answer(full);
    fixture.detectChanges();
    answerDetail();
    fixture.detectChanges();
  }
  function open<T>(page: Type<T>, full = true): ComponentFixture<T> {
    const fixture = TestBed.createComponent(page);
    fixture.detectChanges();
    settle(fixture, full);
    return fixture;
  }
  function start(mode: 'mock' | 'api'): void {
    env.dataMode = mode;
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
  }
  const eachView = (fixture: ComponentFixture<unknown>, check: () => void) => VIEWS.forEach((view) => {
    (fixture.componentInstance as { view: { set(v: string | null): void } }).view.set(view);
    fixture.detectChanges();
    check();
  });
  afterEach(() => { env.dataMode = before; http.verify(); });

  for (const page of PAGES) {
    it(`${page.name} still shows its sample data in mock mode, on every tab`, () => {
      start('mock');
      const fixture = TestBed.createComponent(page);
      fixture.detectChanges();
      expect(fixture.nativeElement.textContent).toMatch(/96\.4%|1,243/);
      eachView(fixture, () => expect(fixture.nativeElement.textContent).not.toMatch(/Loading…|undefined|NaN/));
    });

    it(`${page.name} shows only what the server has, on every tab`, () => {
      start('api');
      const fixture = open(page);
      expect(fixture.nativeElement.textContent).toMatch(/Pump SLA|WO-77|SLB-1|Pump report/);
      eachView(fixture, () => expect(fixture.nativeElement.textContent)
        .not.toMatch(/96\.4|1,243|INC –|Isha|Demo Admin|Team Lead|Foundation Day|Service Request|INC-1|undefined|NaN|Loading…/));
    });

    it(`${page.name} works with nothing on the server`, () => {
      start('api');
      const fixture = open(page, false);
      eachView(fixture, () => expect(fixture.nativeElement.textContent).not.toMatch(/undefined|NaN|null|Loading…/));
    });
  }

  it('shows every panel of the selected SLA and alert', () => {
    start('api');
    const definition = open(SlaDefinitionPage);
    for (const [tab, text] of [['details', 'Critical'], ['targets', '1.5 hrs'], ['applicability', 'WorkOrder'], ['escalation', 'Shift Boss']] as const) {
      definition.componentInstance['detailTab'].set(tab);
      definition.detectChanges();
      expect(definition.nativeElement.querySelector('.detail').textContent).toContain(text);
    }
    const alerts = open(BreachAlertsPage);
    for (const [tab, text] of [['details', 'Dan Tech'], ['timeline', 'SLA clock started'], ['escalation', 'Shift Boss'], ['related', 'SLB-9']] as const) {
      alerts.componentInstance['detailTab'].set(tab);
      alerts.detectChanges();
      expect(alerts.nativeElement.querySelector('.detail').textContent).toContain(text);
    }
    expect(alerts.nativeElement.textContent).not.toContain('Work Order');  // nothing invented
  });

  it('keeps edits when a save is refused and shows the saved SLA afterwards', () => {
    start('api');
    const fixture = open(SlaDefinitionPage);
    const page = fixture.componentInstance;
    page.startEdit();
    page.patchDetail({ name: 'Renamed' });
    page.saveDetail();
    expectCall('PUT', 'definitions/p1').flush({ errors: { Name: ['Taken'] } }, { status: 400, statusText: 'Bad Request' });
    settle(fixture);
    expect([page['detailEditing'](), page['detailForm']().name]).toEqual([true, 'Renamed']);
    page.saveDetail();
    const put = expectCall('PUT', 'definitions/p1');
    expect([put.request.body.name, put.request.body.code]).toEqual(['Renamed', 'SLA-9']);
    put.flush(policy({ name: 'Renamed' }));
    answer(true, [policy({ name: 'Renamed' })]);
    fixture.detectChanges();
    expect([page['detailEditing'](), page['selected']()!.name]).toEqual([false, 'Renamed']);
  });

  it('never moves an unsaved edit to another record', () => {
    start('api');
    const definition = open(SlaDefinitionPage).componentInstance;
    definition.startEdit();
    definition.patchDetail({ name: 'Mine' });
    TestBed.inject(SlaStore).refresh();
    answer(true, [policy({ id: 'p0', name: 'Newer' }), policy()]);
    expect([definition['selected']()!.id, definition['detailForm']().name]).toEqual(['p1', 'Mine']);
    TestBed.inject(SlaStore).refresh();
    answer(true, [policy({ id: 'p0', name: 'Newer' })]);
    expect([definition['detailEditing'](), definition['detailForm']().name]).toEqual([false, 'Newer']);
    const fixture = open(BreachAlertsPage);
    const alerts = fixture.componentInstance;
    alerts.editDescription('b1', 'Mine');
    alerts.select('b2');
    fixture.detectChanges();
    answerDetail();
    expect(alerts['descDraft']()).toBe('Pump leaking.');
  });

  it('saves the configuration tabs, keeping other unsaved edits', () => {
    start('api');
    const fixture = open(MonitoringPage);
    fixture.componentInstance['view'].set('applicability');
    fixture.detectChanges();
    const boxes = () => [...fixture.nativeElement.querySelectorAll('sla-config tbody input[type=checkbox]')] as HTMLInputElement[];
    expect(boxes().map((b) => b.checked)).toEqual([true, true]);  // Incident, WorkOrder
    boxes()[0]!.click();
    TestBed.inject(SlaStore).refresh();
    settle(fixture);
    expect(boxes().map((b) => b.checked)).toEqual([false, true]);
    ([...fixture.nativeElement.querySelectorAll('sla-config button')] as HTMLButtonElement[]).find((b) => b.textContent!.includes('Save'))!.click();
    const put = expectCall('PUT', 'definitions/applicability');
    expect(put.request.body).toEqual({ items: [{ id: 'p1', applicableTo: ['WorkOrder'] }] });
    put.flush({ saved: 1 });
    settle(fixture);
  });

  it('reassigns the owner only, and escalates through the server', () => {
    start('api');
    const fixture = open(MonitoringPage);
    const page = fixture.componentInstance;
    expect(fixture.nativeElement.textContent).toContain('12 min over');
    page.open(page['records']()[0]!);
    page['ownerDraft'].set('sue');
    page.saveOwner();
    const post = expectCall('POST', 'trackers/t1/reassign');
    expect(post.request.body).toEqual({ users: ['sue', 'eve'], roles: ['Crew'] });
    post.flush({});
    settle(fixture);
    expect(page['detail']()).toBeNull();
    const said = spyOn(TestBed.inject(Toast), 'show');
    page.escalate(['t1', 't2']);
    expectCall('POST', 'trackers/t1/escalate').flush({ message: 'Top level' }, { status: 409, statusText: 'Conflict' });
    expectCall('POST', 'trackers/t2/escalate').flush({ level: 1, notify: 'Shift Boss' });
    settle(fixture);
    expect(said.calls.mostRecent().args[0]).toMatch(/^1 records escalated; 1 refused – WO-77: /);
  });

  it('asks how an alert was resolved and puts the status back when it is refused', () => {
    start('api');
    const fixture = open(BreachAlertsPage);
    const page = fixture.componentInstance;
    page.setStatus(['b1'], 'Resolved');
    page.confirmResolve();
    http.expectNone((r) => r.method === 'PUT');
    expect(page['remarksError']()).not.toBe('');
    page.cancelResolve();
    expect(page['statusDraft']()).toBe('Open');
    page.setStatus(['b1'], 'Resolved');
    page['remarks'].set('Seal replaced');
    page.confirmResolve();
    const put = expectCall('PUT', 'breaches/b1');
    expect(put.request.body).toEqual({ status: 'Resolved', remarks: 'Seal replaced' });
    put.flush({ message: 'No' }, { status: 409, statusText: 'Conflict' });
    settle(fixture);
    expect([page['statusDraft'](), page['resolving']()]).toEqual(['Open', ['b1']]);
  });

  it('generates reports for the chosen services only', () => {
    start('api');
    const fixture = open(ReportingPage);
    const page = fixture.componentInstance;
    const generate = (change: object) => {
      page.patchCustom({ name: 'Mine', type: 'Breach', format: 'PDF', ...change });
      page.generateCustom();
      const post = expectCall('POST', 'reports/generate');
      post.flush(run);
      settle(fixture);
      expectCall('GET', 'reports/runs/r1/download').flush(new Blob(['x']));
      return post.request.body;
    };
    spyOn(HTMLAnchorElement.prototype, 'click');
    expect(generate({})).toEqual(jasmine.objectContaining({ type: 'breach-analysis', format: 'PDF', businessServices: undefined }));
    expect(generate({ services: ['Maintenance'] }).businessServices).toEqual(['Maintenance']);
    expect(HTMLAnchorElement.prototype.click).toHaveBeenCalledTimes(2);
  });
});
