import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { Type } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { environment } from 'shared-ui';
import { Toast } from '../../kit/toast';
import { CapaPage } from './capa/capa';
import { ClosurePage } from './closure/closure';
import { ApiCapa, ApiFile, ApiOptions, ApiRow, average, fromLocal, localTime, months, recordFromApi, whyFromText } from './iee-api';
import { IeeStore, slaLabel } from './iee-common';
import { IncidentsPage } from './incidents/incidents';
import { InvestigationPage } from './investigation/investigation';
import { RootCausePage } from './root-cause/root-cause';

const ago = (hours: number): string => new Date(Date.now() - hours * 3_600_000).toISOString();
const person = (key: string, name: string | null) => ({ key, name });
const TECH = person('tech', 'Ravi Tech');
const file = (over: Partial<ApiFile> = {}): ApiFile => ({ id: 'f1', fileName: 'photo.JPG', url: 'http://media.test/uploads/issues/a.jpg', sizeBytes: 2_202_010, source: 'Mobile App', addedAt: ago(4), ...over });
const capa = (over: Partial<ApiCapa> = {}): ApiCapa => ({
  id: 'c1', number: 'CAPA-1', title: 'Replace filter', capaType: 'Corrective', priority: 'High', status: 'In Progress', owner: TECH, dueDate: '2026-12-30T23:59:59.999Z', description: 'd',
  tasks: [{ id: 't1', label: 'Order part', owner: TECH, done: false }, { id: 't2', label: 'Fit part', owner: TECH, done: true }], ...over
});
const options: ApiOptions = {
  types: ['Incident', 'Defect', 'Issue'], categories: ['Equipment', 'Sensor'], priorities: ['Low', 'Medium', 'High', 'Critical'], statuses: ['Open', 'In Progress', 'Pending Action', 'Resolved', 'Closed', 'Cancelled'],
  editableStatuses: ['Open', 'In Progress', 'Pending Action', 'Resolved', 'Cancelled'], resolutionHours: { Critical: 4, High: 24, Medium: 72, Low: 168 }, locations: ['Plant 1'],
  escalation: [{ level: 'L1', when: 'When assigned', notify: 'The person it is assigned to' }], investigationTypes: ['Technical', 'Safety'], investigationPhases: ['Evidence Collection', 'Data Analysis'],
  investigationStatuses: ['Investigation', 'In Progress', 'Awaiting Input', 'Analysis', 'Audit', 'Completed', 'Cancelled'], capaTypes: ['Corrective', 'Preventive'],
  capaStatuses: ['Open', 'In Progress', 'Completed', 'Verified', 'Cancelled'], verificationMethods: ['On-site Inspection', 'Functional Test'], observationDays: 30
};

/** Everything done about it, waiting for its last sign-offs */
function worked(): ApiRow {
  return {
    record: {
      id: 'r1', number: 'INC-1', type: 'Incident', category: 'Equipment', title: 'Compressor stopped', priority: 'High', status: 'Resolved', assignedTo: TECH, asset: 'AST-9 (UPS)', location: 'Plant 1',
      reportedBy: person('sue', 'Sue Lee'), createdAt: ago(10), dueAt: ago(-14), slaStatus: 'Within SLA', updatedAt: ago(1), resolvedAt: ago(4), escalationLevel: 1, reopenCount: 1, stage: 'Closure'
    },
    description: 'It stopped', attachments: [file({ id: 'f0', fileName: 'report.pdf' })], history: [{ at: ago(10), by: 'SUE', action: 'Reported', note: null }, { at: ago(9), by: 'gone', action: 'Investigation started', note: 'INV-1' }],
    investigation: {
      id: 'i1', number: 'INV-1', owner: TECH, investigationType: 'Technical', severity: 'High', status: 'Completed', currentPhase: 'Data Analysis', notes: 'n', startedAt: ago(9), completedAt: ago(5), evidence: [file()],
      preliminary: { operatingState: 'Stopped', faultCode: 'E-42', temperature: null, pressure: null, runHours: null, observation: null }
    },
    rootCause: {
      id: 'a1', number: 'RCA-1', owner: TECH, status: 'Under Review', rootCauseText: 'Clogged filter', whys: [{ question: 'Why did it stop?', answer: 'Heat' }], fiveWhys: ['Why did it stop? Heat'],
      fishbone: [{ category: 'Machine', causes: ['Worn part'] }], downtime: '3 h', productionImpact: null, recurrenceRisk: null, createdAt: ago(6), completedAt: null
    },
    rootCauseRecurrence: null,
    capas: [{ capa: capa({ id: 'c0', number: 'CAPA-0', title: 'Clean intake', status: 'Verified' }), overdue: false, recurrence: { after: 1, before: 2, effectiveness: 50 } }, { capa: capa(), overdue: true, recurrence: null }],
    capaStatus: 'In Progress',
    closure: {
      resolutionSummary: 'Filter replaced', verificationMethod: 'Functional Test', verifiedBy: TECH, verificationDate: '2026-12-22T06:00:42.123Z', closureRemarks: 'ok', resolutionStatus: 'Resolved', attachments: [file({ id: 'f2', fileName: 'test.pdf', url: null })]
    },
    signOffs: [{ role: 'Asset Owner', state: 'Approved', by: 'sue', at: ago(3) }, { role: 'Quality / HSE', state: 'Pending', by: null, at: null }], blockers: ['CAPA-1 is not done.'], closedAt: null, totalClosureTime: null
  };
}
/** Only reported, late */
function reported(): ApiRow {
  const w = worked();
  return {
    ...w, record: { ...w.record, id: 'r2', number: 'DEF-2', type: 'Defect', title: 'Sensor off', status: 'Open', priority: 'Critical', asset: null, location: null, dueAt: ago(2), slaStatus: 'Breached', resolvedAt: null, escalationLevel: 3, reopenCount: 0, stage: 'Reported' },
    attachments: [], investigation: null, rootCause: null, capas: [], capaStatus: 'None', closure: null, signOffs: [], blockers: ['There is no resolution yet.']
  };
}

describe('Issue & Exception Engine conversion', () => {
  const name = (key: string | null) => key ?? '–';

  it('shows a record with all that was done about it', () => {
    const r = recordFromApi(worked(), name, 30);
    expect([r.ref, r.slaMins, r.capa!.id, r.capas!.length, r.rca!.status, r.closure!.status]).toEqual(['INC-1', null, 'CAPA-1', 2, 'Awaiting Approval', 'Pending Closure']);
    expect(r.capas![0]).toEqual(jasmine.objectContaining({ effectiveness: 50, recurrence: '1 (-50%)', due: '2026-12-30' }));
    expect(r.evidence![0]).toEqual(jasmine.objectContaining({ name: 'photo.JPG', kind: 'photo', source: 'Mobile App' }));
    expect(r.files![0]).toEqual(jasmine.objectContaining({ kind: 'pdf', size: '2.1 MB' }));
    expect(r.timeline!.map((t) => t.state)).toEqual(['done', 'done', 'done', 'current']);
    expect([r.inv!.age, r.prelim!.faultCode, r.prelim!.pressure, r.rca!.impact]).toEqual(['4h 00m', 'E-42', '–', '–']);
  });

  it('shows one that was only reported, and how late it is', () => {
    const r = recordFromApi(reported(), name, 30);
    expect([r.inv, r.rca, r.capa, r.closure, r.asset]).toEqual([undefined, undefined, undefined, undefined, '–']);
    expect(slaLabel(r.slaMins)).toMatch(/^2h 0\dm late$/);
    const closed = recordFromApi({ ...worked(), blockers: [], record: { ...worked().record, status: 'Closed' } }, name, 30);
    expect([closed.closure!.status, recordFromApi({ ...worked(), blockers: [] }, name, 30).closure!.status]).toEqual(['Closed', 'Ready to Close']);
  });

  it('converts times, whys and figures', () => {
    expect(localTime(fromLocal('2026-12-22T09:15'))).toBe('2026-12-22T09:15');
    expect([whyFromText('Why? Heat'), whyFromText('Heat')]).toEqual([{ q: 'Why?', a: 'Heat' }, { q: 'Heat', a: '' }]);
    expect([average([null, undefined]), average([1, null, 2])]).toEqual([null, 1.5]);
    const m = months(new Date(2026, 1, 28));
    expect(m.labels).toEqual(['Sept', 'Oct', 'Nov', 'Dec', 'Jan', 'Feb']);
    expect(m.count([new Date(2026, 1, 1).toISOString(), new Date(2025, 11, 31).toISOString(), new Date(2025, 1, 5).toISOString(), null])).toEqual([0, 0, 0, 1, 0, 1]);
  });
});

describe('Issue & Exception pages', () => {
  const env = environment as { dataMode: 'mock' | 'api' };
  const before = env.dataMode;
  let http: HttpTestingController;
  let rows: ApiRow[];
  const API = 'api/issue-exception-engine/';
  const gets = (path: string) => http.match((r) => r.method === 'GET' && r.url.endsWith(API + path));
  const expectCall = (method: string, path: string): TestRequest => http.expectOne((r) => r.method === method && r.url.endsWith(API + path));

  function settle(fixture: ComponentFixture<unknown>, full = true): void {
    for (let i = 0; i < 2; i++) {
      fixture.detectChanges();
      gets('records/options').forEach((r) => r.flush(full ? options : { ...options, categories: [], locations: [], escalation: [] }));
      gets('records/people').forEach((r) => r.flush(full ? [{ key: 'tech', name: 'Ravi Tech' }, { key: 'sue', name: 'Sue Lee' }] : []));
      gets('records/board').forEach((r) => {
        const id = r.request.params.get('id');
        const items = structuredClone(full ? rows.filter((x) => !id || x.record.id === id) : []);
        r.flush({ items, total: items.length, page: 1, pageSize: 1000 });
      });
    }
    fixture.detectChanges();
  }
  function start(mode: 'mock' | 'api'): void {
    env.dataMode = mode;
    rows = [worked(), reported()];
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
  const text = (fixture: ComponentFixture<unknown>): string => (fixture.nativeElement as HTMLElement).textContent ?? '';
  const toast = (): string => TestBed.inject(Toast).message() ?? '';
  const kpi = (fixture: ComponentFixture<unknown>): Record<string, unknown> => Object.fromEntries(of(fixture).kpis().map((k: { label: string; value: unknown }) => [k.label, k.value]));
  const pick = (name: string, size = 3): { target: HTMLInputElement } => {
    const data = new DataTransfer();
    data.items.add(new File(['x'.repeat(size)], name));
    const input = document.createElement('input');
    input.type = 'file';
    input.files = data.files;
    return { target: input };
  };
  afterEach(() => { env.dataMode = before; http.verify(); });

  const VIEWS = ['main', 'analysis', 'findings', 'linked', 'reports'];
  const PAGES: [Type<unknown>, string[]][] = [
    [IncidentsPage, ['summary', 'workflow', 'sla', 'attachments']],
    [InvestigationPage, ['overview', 'investigation', 'rca', 'actions', 'closure']],
    [RootCausePage, ['analysis', 'whys', 'factors', 'actions']],
    [CapaPage, ['details', 'tasks', 'effectiveness', 'history']],
    [ClosurePage, ['resolution', 'approvals', 'info', 'history']]
  ];
  for (const [page, details] of PAGES) {
    for (const [mode, full] of [['mock', true], ['api', true], ['api', false]] as const) {
      it(`${page.name} shows every tab (${mode}${mode === 'api' ? (full ? ', full' : ', empty') : ''})`, () => {
        start(mode);
        const fixture = open(page, full);
        const p = of(fixture);
        const check = () => {
          settle(fixture, full);
          expect(text(fixture).length).toBeGreaterThan(100);
          if (mode === 'api') expect(text(fixture)).not.toMatch(/Demo Admin|INC-100|AST-0011 \(UPS|6\.8 hrs|2,410|undefined|NaN|null/);
        };
        for (const d of details) { (p.rcaTab ?? p.detailTab).set(d); check(); }
        p.layout?.set('grid');
        check();
        if (page === IncidentsPage) for (const t of ['Incident', 'Defect', 'Issue', 'All', 'sla', 'reports']) { p.setTab(t); check(); }
        else for (const v of VIEWS) { p.view.set(v); check(); }
        (p.openCreate ?? p.openStart ?? p.openNew)?.call(p);
        check();
      });
    }
  }

  it('counts only what the server has', () => {
    start('api');
    expect(kpi(open(IncidentsPage))).toEqual({ 'Total Records': '2', Open: '1', 'In Progress': '0', Overdue: '1', 'Resolved (7 Days)': '1', 'Avg. Resolution Time': '6.0 hrs' });
    expect(kpi(open(InvestigationPage))).toEqual(jasmine.objectContaining({ 'Under Investigation': '0', 'Avg. Investigation Time': '4.0 hrs' }));
    expect(kpi(open(RootCausePage))).toEqual(jasmine.objectContaining({ 'Awaiting Approval': '1', 'Recurrence Prevented': '–', 'Avg. Closure Time': '–' }));
    expect(kpi(open(CapaPage))).toEqual({ 'Total CAPAs': '2', Open: '0', 'In Progress': '1', Completed: '1', Effectiveness: '50.0%', Overdue: '1' });
    expect(kpi(open(ClosurePage))).toEqual({ 'Total to Close': '1', Closed: '0', 'Pending Closure': '1', 'Avg. Closure Time': '–', 'SLA Closure Rate': '–', Reopened: '1' });
  });

  it('reads further pages, and says when the server could not be reached', () => {
    start('api');
    const store = TestBed.inject(IeeStore);
    store.open();
    gets('records/options')[0]!.flush(options);
    gets('records/people')[0]!.flush([]);
    gets('records/board')[0]!.flush({ items: [worked()], total: 1001, page: 1, pageSize: 1000 });
    const second = gets('records/board');
    expect(second.map((r) => r.request.params.get('page'))).toEqual(['2']);
    second[0]!.flush({ items: [worked(), reported()], total: 1001, page: 2, pageSize: 1000 });
    expect([store.records().map((r) => r.ref), store.note()]).toEqual([['INC-1', 'DEF-2'], 'Showing the newest 2 of 1001 records.']);
  });

  it('reports a record, keeps the form on a refusal, and sends only what changed', () => {
    start('api');
    const fixture = open(IncidentsPage);
    const p = of(fixture);
    p.openCreate();
    p.save();
    Object.assign(p.form, { type: 'Issue', title: ' New ', category: 'Sensor', priority: 'Low', assignee: 'tech' });
    p.save();
    expectCall('POST', 'records').flush({ errors: { AssignedTo: ['Not an active user'] } }, { status: 400, statusText: 'x' });
    settle(fixture);
    expect([p.drawerOpen(), toast()]).toEqual([true, 'Not an active user']);
    p.save();
    const call = expectCall('POST', 'records');
    expect(call.request.body).toEqual({ type: 'Issue', title: 'New', category: 'Sensor', priority: 'Low', assignedTo: 'tech', asset: '', location: '', description: '' });
    const added = reported();
    rows = [{ ...added, record: { ...added.record, id: 'r3', number: 'ISS-3' } }, ...rows];
    call.flush({ id: 'r3', number: 'ISS-3' });
    settle(fixture);
    expect([p.drawerOpen(), p.selected().ref, p.records().map((r: { ref: string }) => r.ref)]).toEqual([false, 'ISS-3', ['ISS-3', 'INC-1', 'DEF-2']]);

    p.openEdit(p.records()[2]);
    expect(p.form.asset).toBe('');
    p.form.status = 'Pending Action';
    p.save();
    const put = expectCall('PUT', 'records/r2');
    expect(put.request.body).toEqual(jasmine.objectContaining({ assignedTo: null, status: 'Pending Action', title: 'Sensor off' }));
    put.flush({});
    settle(fixture);
  });

  it('marks resolved, reopens with a reason and deletes', () => {
    start('api');
    const fixture = open(IncidentsPage);
    const p = of(fixture);
    p.toggleAll(true);
    p.resolveChecked();
    const call = expectCall('PUT', 'records/r2');  // r1 is resolved already
    expect(call.request.body).toEqual({ status: 'Resolved' });
    call.flush({});
    settle(fixture);
    expect([toast(), p.checked().size]).toEqual(['1 record(s) marked resolved', 0]);

    p.menuRef.set('INC-1');
    p.askReopen(p.records()[0]);
    p.reason.set(' Came back ');
    settle(fixture);
    [...(fixture.nativeElement as HTMLElement).querySelectorAll<HTMLButtonElement>('.menu .confirm button')][0]!.click();
    const reopen = expectCall('POST', 'records/r1/reopen');
    expect(reopen.request.body).toEqual({ reason: 'Came back' });
    reopen.flush({});
    settle(fixture);
    expect(p.reopening()).toBeNull();

    p.remove('INC-1');
    expectCall('DELETE', 'records/r1').flush({ message: 'INC-1 has work.' }, { status: 409, statusText: 'x' });
    settle(fixture);
    expect([toast(), p.records().length]).toEqual(['INC-1 has work.', 2]);
    p.remove('DEF-2');
    rows = [rows[0]!];
    expectCall('DELETE', 'records/r2').flush(null);
    settle(fixture);
    expect(p.records().map((r: { ref: string }) => r.ref)).toEqual(['INC-1']);
  });

  it('stores a file first, then adds it; opens only web addresses', () => {
    start('api');
    const fixture = open(IncidentsPage);
    const p = of(fixture);
    const media = () => http.expectOne((r) => r.url.endsWith('api/media/upload'));
    p.addAttachment(pick('a.exe'));
    media().flush({ message: 'Only jpg files are allowed.' }, { status: 400, statusText: 'x' });
    settle(fixture);
    expect(toast()).toBe('a.exe was not uploaded: Only jpg files are allowed.');
    p.addAttachment(pick('a.jpg'));
    const upload = media();
    expect((upload.request.body as FormData).get('category')).toBe('issues');
    upload.flush({ url: 'http://media.test/a.jpg' });
    const call = expectCall('POST', 'records/r1/attachments');
    expect(call.request.body).toEqual({ fileName: 'a.jpg', url: 'http://media.test/a.jpg', sizeBytes: 3, source: 'Upload' });
    call.flush({});
    settle(fixture);
    const opened = spyOn(window, 'open');
    p.downloadFile('x', 'javascript:alert(1)');
    p.downloadFile('x', null);
    expect(opened).not.toHaveBeenCalled();
    p.downloadFile('x', 'https://media.test/x');
    expect(opened).toHaveBeenCalledOnceWith('https://media.test/x', '_blank', 'noopener');
  });

  it('keeps investigation notes being typed while evidence is added', () => {
    start('api');
    const fixture = open(InvestigationPage);
    const p = of(fixture);
    p.form.notes = 'Mine';
    p.setPhase(p.selected(), 'Awaiting Input');
    rows[0]!.investigation!.status = 'Awaiting Input';
    expectCall('PUT', 'investigations/i1').flush({});
    settle(fixture);
    expect([p.form.notes, p.selected().inv.phase]).toEqual(['Mine', 'Awaiting Input']);
    p.saveForm();
    const call = expectCall('PUT', 'investigations/i1');
    expect(call.request.body).toEqual({ owner: null, startedAt: null, investigationType: 'Technical', severity: 'High', currentPhase: 'Data Analysis', notes: 'Mine' });
    rows[0]!.investigation!.notes = 'Mine';
    call.flush({});
    settle(fixture);
    rows[0]!.investigation!.notes = 'Theirs';
    p.advance(p.selected());
    expectCall('PUT', 'investigations/i1').flush({});
    settle(fixture);
    expect(p.form.notes).toBe('Theirs');

    p.editPrelim(p.selected());
    expect([p.prelim.faultCode, p.prelim.pressure]).toEqual(['E-42', '']);
    p.prelim.pressure = '7.6';
    p.savePrelim(p.selected());
    const pre = expectCall('PUT', 'investigations/i1');
    expect(pre.request.body.preliminary).toEqual({ operatingState: 'Stopped', faultCode: 'E-42', temperature: '', pressure: '7.6', runHours: '', observation: '' });
    pre.flush({});
    settle(fixture);
    expect(p.prelimRef()).toBeNull();

    p.openStart();
    expect(p.start).toEqual(jasmine.objectContaining({ ref: 'DEF-2', type: 'Technical' }));
    Object.assign(p.start, { owner: 'sue', severity: 'Critical' });
    p.saveStart();
    const begun = expectCall('POST', 'investigations');
    expect(begun.request.body).toEqual({ record: 'r2', owner: 'sue', investigationType: 'Technical', severity: 'Critical', notes: null });
    begun.flush({});
    settle(fixture);
  });

  it('saves the whys that are filled in, factors, outcome and status of an RCA', async () => {
    start('api');
    const fixture = open(RootCausePage);
    const p = of(fixture);
    const put = () => expectCall('PUT', 'root-causes/a1');
    expect(p.whys.length).toBe(5);
    p.whys[1].q = 'Why hot?';
    p.saveWhys();
    expect(p.whysComplete()).toBeFalse();
    p.whys[1].a = 'Filter';
    p.rootCause = 'Typed';
    p.saveWhys();
    const whys = put();
    expect(whys.request.body).toEqual({ whys: [{ question: 'Why did it stop?', answer: 'Heat' }, { question: 'Why hot?', answer: 'Filter' }] });
    rows[0]!.rootCause!.whys = whys.request.body.whys;
    whys.flush({});
    settle(fixture);
    expect([p.whys[1].a, p.whys.length, p.rootCause]).toEqual(['Filter', 5, 'Typed']);

    p.factorKey = 'Method';
    p.factorText = 'No check';
    p.addFactor();
    const factor = put();
    expect(factor.request.body.fishbone.filter((b: { causes: string[] }) => b.causes.length)).toEqual([{ category: 'Machine', causes: ['Worn part'] }, { category: 'Method', causes: ['No check'] }]);
    factor.flush({});
    settle(fixture);

    p.editOutcome(p.selected());
    p.outcome.risk = 'Low';
    p.saveOutcome(p.selected());
    const outcome = put();
    expect(outcome.request.body).toEqual({ downtime: '3 h', productionImpact: '', recurrenceRisk: 'Low' });
    outcome.flush({});
    settle(fixture);

    await fixture.whenStable();
    const list = [...(fixture.nativeElement as HTMLElement).querySelectorAll('select')].find((s) => s.getAttribute('aria-label') === 'RCA status')!;
    expect(list.value).toBe('Awaiting Approval');
    list.value = 'Completed';
    list.dispatchEvent(new Event('change'));
    const status = put();
    expect(status.request.body).toEqual({ status: 'Completed' });
    status.flush({ message: 'No.' }, { status: 403, statusText: 'x' });
    settle(fixture);
    expect([list.value, toast()]).toEqual(['Awaiting Approval', 'No.']);
  });

  it('has a row for each CAPA and changes the right one', () => {
    start('api');
    const fixture = open(CapaPage);
    const p = of(fixture);
    expect(p.paged().map((r: { capa: { id: string } }) => r.capa.id)).toEqual(['CAPA-0', 'CAPA-1']);
    p.select(p.paged()[1], 'tasks');
    settle(fixture);
    expect([p.selected().capa.id, p.workflowAt(), p.effStatus()]).toEqual(['CAPA-1', 2, 'Pending']);
    const boxes = () => [...(fixture.nativeElement as HTMLElement).querySelectorAll<HTMLInputElement>('.task-list input')];
    boxes()[0]!.click();
    const task = expectCall('PUT', 'capas/c1/tasks/t1');
    expect(task.request.body).toEqual({ done: true });
    task.flush({ message: 'Not yours.' }, { status: 403, statusText: 'x' });
    settle(fixture);
    expect([boxes()[0]!.checked, toast()]).toEqual([false, 'Not yours.']);
    boxes()[0]!.click();
    rows[0]!.capas[1]!.capa.tasks[0]!.done = true;
    expectCall('PUT', 'capas/c1/tasks/t1').flush({});
    settle(fixture);
    expect([boxes()[0]!.checked, p.workflowAt()]).toEqual([true, 3]);

    p.form.description = 'Typed';
    p.newTask = 'Test run';
    p.addTask();
    const add = expectCall('POST', 'capas/c1/tasks');
    expect(add.request.body).toEqual({ label: 'Test run' });
    add.flush({});
    settle(fixture);
    expect([p.form.description, p.newTask]).toEqual(['Typed', '']);
    p.saveDetails();
    const save = expectCall('PUT', 'capas/c1');
    expect(save.request.body).toEqual({ capaType: 'Corrective', priority: 'High', owner: null, dueDate: null, description: 'Typed' });
    save.flush({});
    settle(fixture);
    p.setStatus(p.selected(), 'Verified');
    expectCall('PUT', 'capas/c1').flush({});
    settle(fixture);

    p.openCreate();
    Object.assign(p.create, { ref: 'INC-1', title: 'Third', type: 'Preventive', priority: 'Low', owner: 'sue', due: '2027-01-10' });
    p.saveCreate();
    const create = expectCall('POST', 'capas');
    expect(create.request.body).toEqual({ relatedRecord: 'r1', title: 'Third', capaType: 'Preventive', priority: 'Low', owner: 'sue', dueDate: '2027-01-10', description: null });
    rows[0]!.capas.push({ capa: capa({ id: 'c2', number: 'CAPA-2', title: 'Third' }), overdue: false, recurrence: null });
    create.flush({ capa: { id: 'c2', number: 'CAPA-2' } });
    settle(fixture);
    expect(p.selected().capa.id).toBe('CAPA-2');
    p.removeCapa(p.selected());
    rows[0]!.capas.pop();
    expectCall('DELETE', 'capas/c2').flush(null);
    settle(fixture);
    expect(p.paged().length).toBe(2);
  });

  it('approves by role, says what is in the way, and closes', () => {
    start('api');
    const fixture = open(ClosurePage);
    const p = of(fixture);
    expect(text(fixture)).toContain('CAPA-1 is not done.');
    p.approve(1);
    const approve = expectCall('POST', 'closures/r1/approve');
    expect(approve.request.body).toEqual({ role: 'Quality / HSE' });
    approve.flush({});
    settle(fixture);

    p.closeRecord();  // nothing typed: only closed
    expectCall('POST', 'closures/r1/close').flush({ message: 'INC-1 can\'t be closed yet.', blockers: ['CAPA-1 is not done.'] }, { status: 422, statusText: 'x' });
    settle(fixture);
    expect(toast()).toBe('INC-1 can\'t be closed yet. CAPA-1 is not done.');

    p.form.remarks = 'Typed';
    p.closeRecord();
    const save = expectCall('PUT', 'closures/r1');
    expect(save.request.body).toEqual({
      resolutionSummary: 'Filter replaced', verificationMethod: 'Functional Test', verifiedBy: 'tech', verificationDate: '2026-12-22T06:00:42.123Z', closureRemarks: 'Typed'
    });
    save.flush({});
    rows[0]!.record.status = 'Closed';
    rows[0]!.closedAt = ago(0);
    rows[0]!.blockers = [];
    expectCall('POST', 'closures/r1/close').flush({});
    settle(fixture);
    expect([toast(), p.selected().closure.status, kpi(fixture)['SLA Closure Rate']]).toEqual(['INC-1 closed', 'Closed', '100.0%']);
    p.askReopen(p.selected());
    p.reason.set('Again');
    p.reopen(p.selected());
    expectCall('POST', 'records/r1/reopen').flush({});
    settle(fixture);
  });

  it('closes another record from its menu with that record\'s own form (mock)', () => {
    start('mock');
    const fixture = open(ClosurePage);
    const p = of(fixture);
    const other = p.withClosure().find((r: { ref: string }) => r.ref === 'INC-100276');
    p.select(other);
    p.closeRecord();
    expect(p.selected().closure).toEqual(jasmine.objectContaining({ status: 'Closed', summary: other.closure.summary }));
  });
});
