import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { Type } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, provideRouter } from '@angular/router';
import { environment } from 'shared-ui';
import { Toast } from '../../kit/toast';
import { ApprovalsPage } from './approvals/approvals';
import { SlaEscalationPage } from './sla-escalation/sla-escalation';
import { TasksInstancesPage } from './tasks-instances/tasks-instances';
import { makeNode } from './workflow-builder/workflow-builder.data';
import { WorkflowBuilderPage } from './workflow-builder/workflow-builder';
import {
  ApiBreach, ApiDefinition, ApiDefinitionRow, ApiGraph, ApiOptions, ApiRule, ApiRunRow, ApiSetup, ApiTask, BY_RULE, approvalFromApi, definitionRow, dueHours, graphFromApi, graphToApi, ruleFromApi,
  ruleToApi, runToInstance, settingsFromApi, settingsToApi, taskToInstance, weekOf, withRejections
} from './workflow-api';
import { WorkflowStore } from './workflow-store';

const NOW = new Date('2026-12-22T12:00:00Z').getTime();
const graph: ApiGraph = {
  steps: [
    { key: 'start', name: 'Start', type: 'Start', x: 360, y: 10 },
    {
      key: 'approval', name: 'Approval', type: 'Approval', slaHours: 24, slaCalendarCode: 'CAL-1', x: 360, y: 100, assignees: [{ type: 'Role', value: 'Approver' }, { type: 'User', value: 'dan' }],
      escalations: [{ afterHours: 2, action: 'Notify', to: [{ type: 'Role', value: 'Boss' }] }, { afterHours: 5, action: 'Reassign', to: [{ type: 'Role', value: 'Head' }] }]
    },
    { key: 'done', name: 'Approved', type: 'End', endResult: 'Completed', x: 360, y: 190 }, { key: 'rejected', name: 'Rejected', type: 'End', endResult: 'Rejected', x: 640, y: 190 }
  ],
  transitions: [{ from: 'start', to: 'approval' }, { from: 'approval', to: 'done', outcome: 'Approved' }, { from: 'approval', to: 'rejected', outcome: 'Rejected' }]
};
const row = (over: Partial<ApiDefinitionRow> = {}): ApiDefinitionRow => ({
  id: 'd1', code: 'WF-1', name: 'Pump approval', module: 'Maintenance', status: 'Published', publishedVersion: 2, latestVersion: 2, hasUnpublishedChanges: false, updatedAt: '2026-12-01T08:00:00Z',
  workflowType: 'Approval Workflow', instances: 3, ...over
});
const definition = (over: Partial<ApiDefinition> = {}): ApiDefinition => ({ ...row(), description: 'd', recordType: 'WorkOrder', triggerEvent: 'wo.created', priority: 'High', draft: graph, issues: [], ...over });
const setup: ApiSetup = {
  saved: true, defaultSla: '2 Business Days', defaultSlaHours: 16, calendarCode: 'CAL-1', numberPrefix: 'WI-', retainDays: 365, allowParallelVersions: false, autoArchive: true, notifyOnStart: true,
  notifyOnComplete: true, auditTrail: true
};
const options: ApiOptions = {
  me: ['asha'], name: 'Asha', modules: ['Maintenance', 'Financial'], people: [{ key: 'asha', name: 'Asha', role: null }, { key: 'dan', name: 'Dan Tech', role: 'Technician' }], roles: ['Approver', 'Boss'],
  groups: [{ id: 'g1', name: 'Crew' }], calendars: [{ code: 'CAL-1', name: 'Plant week', isDefault: true }],
  workflows: [{ id: 'd1', code: 'WF-1', name: 'Pump approval', module: 'Maintenance', workflowType: 'Approval Workflow', status: 'Published' }]
};
const run = (over: Partial<ApiRunRow> = {}): ApiRunRow => ({
  id: 'r1', number: 'WI-1', definitionCode: 'WF-1', workflow: 'Pump approval', workflowType: 'Approval Workflow', title: 'Replace pump', module: 'Maintenance', recordType: null, sourceNumber: null, assetCode: 'AST-1',
  location: null, requester: 'Rey', startedAt: '2026-12-22T06:00:00Z', priority: 'Critical', status: 'Running', sentBack: false, currentStep: 'Approval', requiredBy: '2026-12-30T00:00:00Z', estimatedCost: 900,
  description: 'x', completedAt: null, mine: true, canCancel: true, attachments: [{ id: 'f1', name: 'a.pdf', by: 'Rey', at: '2026-12-22T06:00:00Z' }], comments: [],
  task: {
    id: 't1', number: 'WT-1', kind: 'Approval', outcomes: ['Approved', 'Rejected'], actions: ['Approve', 'Reject'], assignees: ['Approver'], assignedAt: '2026-12-22T08:00:00Z', dueAt: '2026-12-22T16:00:00Z',
    slaState: 'OnTrack', canAct: true, canSendBack: false, canHandOn: true, actingFor: null
  },
  trail: [{ label: 'Request Submitted', by: 'Rey', at: '2026-12-22T06:00:00Z', state: 'done', remarks: null }, { label: 'Approval', by: 'Approver', at: null, state: 'current', remarks: null }, { label: 'Closed', by: null, at: null, state: 'todo', remarks: null }],
  ...over
});
const task = (over: Partial<ApiTask> = {}): ApiTask => ({
  id: 'k1', number: 'WI-9', workflow: 'Pump approval', task: 'Check seal', module: 'Maintenance', priority: 'High', relatedCode: null, relatedName: null, assignee: 'dan', assigneeName: 'Dan Tech',
  assigneeRole: 'Technician', slaDue: '2026-12-21T12:00:00Z', description: null, status: 'Overdue', storedStatus: 'Pending', completedAt: null, createdAt: '2026-12-20T12:00:00Z', createdBy: 'Asha', canEdit: true,
  mine: false, workOrder: null, stages: ['Task Created', 'Check seal', 'Closed'], stageIndex: 1, stageLog: [{ stage: 'Task Created', at: '2026-12-20T12:00:00Z', by: 'Asha' }], attachments: [], comments: [], ...over
});
const rule = (over: Partial<ApiRule> = {}): ApiRule => ({
  id: 's1', code: 'WSR-1', name: 'Pump SLA', module: 'Maintenance', description: 'keep', workflowCode: 'WF-1', workflowName: 'Pump approval', slaHours: 8, escalationTemplateCode: 'ESC-1', calendarCode: null,
  status: 'Active', warnAtPercent: null, autoEscalation: true, notifyOnBreach: true, channels: ['InApp', 'Sms'], recipients: ['Boss'], levels: [], icon: null, ...over
});
const templates = [{ code: 'ESC-1', name: 'Plant ladder', status: 'Active', levels: [{ level: 1, name: 'Boss', toHours: 4 }, { level: 2, name: 'Head', toHours: null }] }];
const breach = (over: Partial<ApiBreach> = {}): ApiBreach => ({
  taskId: 't1', number: 'WT-1', runNumber: 'WI-1', workflow: 'Pump approval', step: 'Approval', title: null, dueAt: '2026-12-22T06:00:00Z', completedAt: null, level: 6, levelName: 'Board', status: 'Breached',
  canEscalate: true, canResolve: true, ...over
});

describe('Workflow Engine conversion', () => {
  it('sends a drawing back as it came, with what the canvas does not show', () => {
    const { nodes, edges } = graphFromApi(graph);
    const sent = graphToApi(nodes, edges, null);
    expect(sent.steps.map((s) => [s.key, s.type, s.x, s.y])).toEqual(graph.steps.map((s) => [s.key, s.type, s.x, s.y]));
    expect(sent.steps[1]).toEqual(jasmine.objectContaining({ slaHours: 24, slaCalendarCode: 'CAL-1', assignees: graph.steps[1]!.assignees, escalations: graph.steps[1]!.escalations }));
    expect(sent.steps[3]!.endResult).toBe('Rejected');
    expect(sent.transitions.map((t) => [t.from, t.to, t.outcome])).toEqual([['start', 'approval', null], ['approval', 'done', 'Approved'], ['approval', 'rejected', 'Rejected']]);
  });

  it('gives an approval a way on after a rejection, and a plain task none', () => {
    const nodes = [makeNode('a', 'user', 'A', '', 360, 100, 270, 52, { actions: ['Approve'] }), makeNode('e', 'end', 'End', '', 360, 190)];
    const drawn = withRejections(nodes, [{ from: 'a', to: 'e', fromSide: 'bottom', toSide: 'top' }]);
    expect(graphToApi(drawn.nodes, drawn.edges, null).transitions.map((t) => t.outcome)).toEqual(['Approved', 'Rejected']);
    const again = withRejections(drawn.nodes.map((n) => (n.id === 'a' ? { ...n, actions: [] } : n)), drawn.edges);
    expect([again.nodes.length, again.edges.length]).toEqual([2, 1]);
    expect(graphToApi(again.nodes, again.edges, null).steps[0]!.type).toBe('Task');
  });

  it('lays out designs that were not drawn on this canvas', () => {
    const { nodes } = graphFromApi({ ...graph, steps: graph.steps.map((s) => ({ ...s, x: 0, y: 0 })) });
    expect(new Set(nodes.map((n) => `${n.x}/${n.y}`)).size).toBe(4);
    expect(nodes[1]!.y).toBeGreaterThan(nodes[0]!.y);
  });

  it('reads due times, versions and settings', () => {
    expect([dueHours('4 Hours', 'C'), dueHours('2 Business Days', 'C'), dueHours('1 Business Day', null), dueHours(BY_RULE, 'C')]).toEqual([
      { hours: 4, calendar: null }, { hours: 16, calendar: 'C' }, { hours: 24, calendar: null }, { hours: null, calendar: null }]);
    expect(definitionRow(row())).toEqual(jasmine.objectContaining({ version: 'v2.0', status: 'Published' }));
    expect(definitionRow(row({ hasUnpublishedChanges: true }))).toEqual(jasmine.objectContaining({ version: 'v3.0', status: 'Draft' }));
    expect(definitionRow(row({ status: 'Archived' })).status).toBe('Inactive');
    expect(settingsToApi(settingsFromApi(setup))).toEqual(jasmine.objectContaining({ defaultSla: '2 Business Days', defaultSlaHours: 16, calendarCode: 'CAL-1' }));
  });

  it('shows runs as requests and instances with what the user may do', () => {
    expect(approvalFromApi(run(), NOW)).toEqual(jasmine.objectContaining({ status: 'Pending', slaHrs: 8, stepHrs: 4, agingHrs: 6, can: { approve: true, reject: true, back: false, resubmit: false } }));
    expect(approvalFromApi(run({ sentBack: true }), NOW).can).toEqual({ approve: false, reject: false, back: false, resubmit: true });
    expect(approvalFromApi(run({ status: 'Cancelled', task: null }), NOW)).toEqual(jasmine.objectContaining({ status: 'Cancelled', slaHrs: null, stage: 'Closed' }));
    const seen = runToInstance(run(), NOW);
    expect([seen.status, seen.can!.decide, seen.can!.complete, seen.mine]).toEqual(['In Progress', true, false, true]);
    expect(runToInstance(run({ task: { ...run().task!, kind: 'Task', outcomes: ['Done'] } }), NOW).can).toEqual(jasmine.objectContaining({ decide: false, complete: true }));
    const k = taskToInstance(task());
    expect([k.status, k.can!.advance, k.steps!.map((s) => s.state).join()]).toEqual(['Overdue', true, 'done,current,todo']);
  });

  it('keeps a rule\'s template unless its levels were changed', () => {
    const shown = ruleFromApi(rule(), templates, []);
    expect([shown.levels, shown.channels, shown.recipients]).toEqual([[{ role: 'Boss', upTo: 4 }, { role: 'Head', upTo: null }], ['In-App', 'SMS'], 'Assignee, Boss']);
    expect(ruleToApi(shown, rule(), shown)).toEqual(jasmine.objectContaining({ escalationTemplate: 'ESC-1', levels: [], channels: ['InApp', 'Sms'], recipients: ['Boss'], description: 'keep' }));
    expect(ruleToApi({ ...shown, levels: [{ role: 'Boss', upTo: 9 }] }, rule(), shown)).toEqual(jasmine.objectContaining({ escalationTemplate: null, levels: [{ role: 'Boss', upToHours: null }] }));
  });

  it('counts ISO weeks', () => {
    expect([weekOf(new Date(2026, 11, 22)).label, weekOf(new Date(2027, 0, 1)).label, weekOf(new Date(2026, 0, 1)).label]).toEqual(['W52', 'W53', 'W01']);
  });
});

describe('Workflow pages', () => {
  const env = environment as { dataMode: 'mock' | 'api' };
  const before = env.dataMode;
  let http: HttpTestingController;
  const flush = (path: string, body: object) => http.match((r) => r.method === 'GET' && r.url.endsWith(`api/workflow-engine/${path}`)).forEach((r) => r.flush(body));
  const expectCall = (method: string, path: string): TestRequest => http.expectOne((r) => r.method === method && r.url.endsWith(`api/workflow-engine/${path}`));

  function answer(full = true, runs: ApiRunRow[] = [run(), run({ id: 'r2', number: 'WI-2', sentBack: true }), run({ id: 'r3', number: 'WI-3', status: 'Rejected', task: null, completedAt: '2026-12-22T07:00:00Z' })]): void {
    flush('setup/options', full ? options : { ...options, people: [], roles: [], groups: [], calendars: [], workflows: [] });
    flush('definitions', full ? [row(), row({ id: 'd2', code: 'WF-2', name: 'Second' })] : []);
    flush('setup', full ? setup : { ...setup, saved: false, defaultSla: null, defaultSlaHours: null, calendarCode: null });
    flush('instances/rows', full ? runs : []);
    flush('approvals/history', full ? [{ runId: 'r3', number: 'WI-3', title: 'x', step: 'Approval', action: 'Rejected', by: 'Asha', at: '2026-12-22T07:00:00Z', comment: null }] : []);
    flush('approvals/summary', { pending: 1, approvedThisMonth: 4, rejectedThisMonth: 1, averageApprovalHours: full ? 2.5 : null, slaCompliantPercent: full ? 90 : null });
    flush('delegations', full ? [{ id: 'g1', to: 'Dan Tech', workflow: null, from: '2026-12-22', until: '2026-12-24', reason: null, status: 'Active' }] : []);
    flush('task-instances', { items: full ? [task(), task({ id: 'k2', number: 'WI-8', status: 'Completed', storedStatus: 'Completed', completedAt: '2026-12-21T10:00:00Z', stageIndex: 2 })] : [] });
    flush('sla-rules', full ? [rule(), rule({ id: 's2', name: 'Second SLA' })] : []);
    flush('escalation-templates', full ? templates : []);
    flush('sla/overview', {
      compliance: full ? 88 : null, completedWithin: 7, breached: 1, atRisk: 1, averageResolutionHours: null, improvement: full ? -2 : null,
      trend: [{ month: 'Nov', compliance: null, breaches: 0 }, { month: 'Dec', compliance: full ? 88 : null, breaches: 1 }]
    });
    flush('sla/breaches', full ? [breach(), breach({ taskId: 't2', runNumber: 'WI-2', status: 'At Risk', dueAt: '2099-01-01T00:00:00Z', canEscalate: false })] : []);
  }
  function settle(fixture: ComponentFixture<unknown>, full = true): void {
    answer(full);
    flush('definitions/d1', definition());
    fixture.detectChanges();
  }
  function open<T>(page: Type<T>, full = true): ComponentFixture<T> {
    const fixture = TestBed.createComponent(page);
    fixture.detectChanges();
    settle(fixture, full);
    return fixture;
  }
  function start(mode: 'mock' | 'api', id: string | null = null): void {
    env.dataMode = mode;
    const providers = [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), ...(id ? [{ provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: new Map([['id', id]]) } } }] : [])];
    TestBed.configureTestingModule({ providers });
    http = TestBed.inject(HttpTestingController);
  }
  // eslint-disable-next-line @typescript-eslint/no-explicit-any -- reaches the pages' protected members
  const of = (fixture: ComponentFixture<unknown>): any => fixture.componentInstance;
  const text = (fixture: ComponentFixture<unknown>): string => (fixture.nativeElement as HTMLElement).textContent ?? '';
  const toast = (): string => TestBed.inject(Toast).message() ?? '';
  afterEach(() => { env.dataMode = before; http.verify(); });

  const PAGES: [Type<unknown>, string[]][] = [
    [WorkflowBuilderPage, ['builder', 'list', 'settings']], [ApprovalsPage, ['my', 'team', 'all', 'history', 'delegation']],
    [TasksInstancesPage, ['my', 'instances', 'list', 'sla', 'workflow', 'asset', 'reports']], [SlaEscalationPage, ['rules', 'escalation', 'monitor', 'breaches', 'reports']]
  ];
  const DETAILS: Record<string, string[]> = { ApprovalsPage: ['request', 'trail', 'sla', 'files'], TasksInstancesPage: ['details', 'progress', 'files', 'comments'], SlaEscalationPage: ['general', 'target', 'escalation', 'notifications'] };
  function walk(fixture: ComponentFixture<unknown>, tabs: string[]): void {
    const page = of(fixture);
    for (const tab of tabs) {
      page.tab.set(tab);
      fixture.detectChanges();
      if (['my', 'instances', 'escalation'].includes(tab)) for (const d of DETAILS[page.constructor.name.replace(/^_/, '')] ?? []) { page.detailTab.set(d); fixture.detectChanges(); }
      expect(text(fixture)).not.toMatch(/undefined|NaN|Invalid Date/);
    }
  }
  for (const [page, tabs] of PAGES) {
    it(`${page.name} still shows its sample data in mock mode, on every tab`, () => {
      start('mock');
      const fixture = TestBed.createComponent(page);
      fixture.detectChanges();
      walk(fixture, tabs);
      expect(text(fixture)).not.toContain('Loading');
    });
    it(`${page.name} shows the server's data on every tab, and works without any`, () => {
      start('api');
      walk(open(page), tabs);
      TestBed.inject(WorkflowStore);
      TestBed.resetTestingModule();
      start('api');
      walk(open(page, false), tabs);
    });
  }

  it('says why a page could not be read', () => {
    start('api');
    const fixture = TestBed.createComponent(TasksInstancesPage);
    fixture.detectChanges();
    http.match(() => true).forEach((r, i) => { if (!r.cancelled) { if (i) r.flush([]); else r.flush({ message: 'No access' }, { status: 403, statusText: 'x' }); } });
    fixture.detectChanges();
    expect(text(fixture)).toContain('No access');
  });

  it('edits, saves and publishes the opened workflow, keeping changes made while saving', () => {
    start('api');
    const fixture = open(WorkflowBuilderPage);
    const page = of(fixture);
    expect([page.form.name, page.versionLabel(), page.selectedId()]).toEqual(['Pump approval', 'v2.0 (Published)', 'approval']);
    page.addNode({ kind: 'decision', label: 'Decision' });
    expect(page.versionLabel()).toBe('v3.0 (Draft)');
    page.setCondition({ field: 'estimatedCost' });
    page.setCondition({ value: '500' });
    page.setNo('rejected');
    fixture.detectChanges();
    page.save();
    const call = expectCall('PUT', 'definitions/d1');
    const sent = call.request.body as { triggerEvent: string; draft: ApiGraph };
    expect(sent.triggerEvent).toBe('wo.created');
    expect(sent.draft.transitions.filter((t) => t.from === 'n1').map((t) => [t.to, t.condition ?? null])).toEqual([['done', { field: 'estimatedCost', operator: 'gt', value: '500' }], ['rejected', null]]);
    expect(sent.draft.transitions.find((t) => t.to === 'n1')!.outcome).toBe('Approved');
    page.patch('description', 'typed meanwhile');
    call.flush(definition({ hasUnpublishedChanges: true, draft: sent.draft }));
    settle(fixture);
    expect([page.selected().description, toast()]).toEqual(['typed meanwhile', '"Pump approval" saved']);
    page.publish();
    expectCall('PUT', 'definitions/d1').flush(definition());
    expectCall('POST', 'definitions/d1/publish').flush({});
    flush('definitions/d1', definition({ publishedVersion: 3, latestVersion: 3 }));
    settle(fixture);
    expect(page.versionLabel()).toBe('v3.0 (Published)');
  });

  it('adds and removes an approval with its rejected way', () => {
    start('api');
    const page = of(open(WorkflowBuilderPage));
    page.selectedId.set('start');
    page.addNode({ kind: 'user', label: 'User Task' });
    expect(page.edges().filter((e: { from: string }) => e.from === 'n1').length).toBe(2);
    page.deleteSelected();
    expect([page.nodes().length, page.edges().length]).toEqual([4, 3]);
  });

  it('decides, sends back and resubmits, and keeps the comment when refused', () => {
    start('api');
    const fixture = open(ApprovalsPage);
    const page = of(fixture);
    expect(page.selected().no).toBe('WI-1');
    page.startDecision('Rejected');
    page.reason = 'Too dear';
    page.confirmDecision();
    const call = expectCall('POST', 'approvals/decide');
    expect(call.request.body).toEqual({ taskIds: ['t1'], outcome: 'Rejected', remarks: 'Too dear' });
    call.flush({ results: [{ taskId: 't1', done: false, error: 'Already decided' }] });
    settle(fixture);
    expect([page.decision(), page.reason]).toEqual(['Rejected', 'Too dear']);
    expect(toast()).toContain('Already decided');
    page.approve(page.selected());
    expectCall('POST', 'approvals/decide').flush({ results: [{ taskId: 't1', done: true, error: null }] });
    settle(fixture);
    expect([page.decision(), toast()]).toEqual([null, 'WI-1 approved']);
    page.select(page.rows()[1]);
    page.startDecision('Resubmit');
    page.reason = 'Cheaper';
    page.confirmDecision();
    expectCall('POST', 'approvals/r2/resubmit').flush({});
    settle(fixture);
    expect(toast()).toContain('sent for approval again');
  });

  it('opens the linked instance, finishes tasks of both kinds and reassigns by key', () => {
    start('api', 'WI-9');
    const fixture = open(TasksInstancesPage);
    const page = of(fixture);
    expect(page.selected().id).toBe('k1');
    page.startReassign(page.selected());
    expect(page.reassignTo).toBe('dan');
    page.saveReassign();
    const call = expectCall('POST', 'task-instances/k1/reassign');
    expect(call.request.body).toEqual({ assignee: 'dan' });
    call.flush(task());
    settle(fixture);
    expect(page.reassigning()).toBeFalse();
    page.complete(runToInstance(run({ task: { ...run().task!, kind: 'Task', outcomes: ['Fixed'] } }), NOW));
    const done = expectCall('POST', 'tasks/t1/decide');
    expect(done.request.body).toEqual({ outcome: 'Fixed' });
    done.flush({});
    settle(fixture);
    page.comment = 'for WI-9';
    page.select(page.rows().find((r: { id: string }) => r.id === 'r1'));
    expect(page.comment).toBe('');
  });

  it('saves the rule that was edited, keeps the form when refused, and escalates past the fifth level', () => {
    start('api');
    const fixture = open(SlaEscalationPage);
    const page = of(fixture);
    page.startEdit();
    page.draft.targetHrs = 6;
    page.setCalendar('CAL-1');
    page.saveEdit();
    const call = expectCall('PUT', 'sla-rules/s1');
    expect(call.request.body).toEqual(jasmine.objectContaining({ slaHours: 6, workflow: 'WF-1', calendarCode: 'CAL-1', escalationTemplate: 'ESC-1' }));
    call.flush({ message: 'Another rule is active' }, { status: 409, statusText: 'x' });
    settle(fixture);
    expect([page.editing(), page.draft.targetHrs, toast()]).toEqual([true, 6, 'Another rule is active']);
    page.escalate(page.violations()[0]);
    expectCall('POST', 'sla/tasks/t1/escalate').flush({ level: 7, levelName: 'Owner' });
    settle(fixture);
    expect(toast()).toBe('WI-1 escalated to L7 – Owner');
  });
});
