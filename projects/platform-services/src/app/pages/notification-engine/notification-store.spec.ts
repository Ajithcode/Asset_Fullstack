import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { Type } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { environment } from 'shared-ui';
import { Toast } from '../../kit/toast';
import { ChannelsPage } from './channels/channels';
import { EscalationPage } from './escalation/escalation';
import { EventBasedPage, conditionSummary } from './event-based/event-based';
import { NotificationTemplatesPage } from './templates/templates';
import {
  ApiEscalationRule, ApiEventRule, ApiMessage, ApiOptions, ApiRule, ApiSchedule, ApiSetup, ApiTemplate, conditionsFromText, escalationFromApi, escalationToApi, eventRuleFromApi, eventRuleToApi,
  logFromApi, ruleFromApi, ruleToApi, settingsFromApi, settingsToApi, templateFromApi, throttleLabel, throttleMinutes
} from './notification-api';

const RETRY = '3 retries (5 min, 15 min, 30 min)';
const options: ApiOptions = {
  modules: ['Maintenance', 'Movement & Custody'],
  events: [
    { module: 'Maintenance', code: 'maintenance.work-order-created', label: 'Work Order – Created', category: 'Status Change', published: false },
    { module: 'Movement & Custody', code: 'movement-custody.check-out-overdue', label: 'Check-out Overdue', category: 'Time Exceeded', published: true }
  ],
  eventCategories: ['Status Change', 'Time Exceeded'], conditionFields: [{ key: 'assetType', label: 'Asset Type' }], groups: ['Assignee', 'Inventory Team'], teams: ['Inventory Team'],
  people: [{ key: 'dan', name: 'Dan Tech', email: 'dan@x.test', role: 'Technician' }], roles: ['Technician', 'inventory team'], templates: [{ code: 'TPL-EMAIL-001', name: 'Late', channels: ['Email'], status: 'Active' }],
  categories: [{ name: 'Maintenance', description: 'd' }], placeholders: [{ token: 'WO_No', label: 'Work Order No.', description: 'd', sample: 's', module: 'Maintenance' }],
  executions: [{ value: 'Realtime', label: 'Real-time (immediate)' }, { value: 'Batched', label: 'Batched (every 15 min)' }], retryPolicies: [RETRY, 'No retry'],
  escalationTypes: ['Time-Based', 'Hybrid'], resetOn: ['Acknowledgement', 'Resolution'], workHours: [{ value: 'Business Hours', label: 'Business Hours (Plant)' }, { value: '24 x 7', label: '24 x 7' }]
};
const rule = (over: Partial<ApiRule> = {}): ApiRule => ({
  id: 'n1', number: 'NR-001', name: 'Late alert', event: 'movement-custody.check-out-overdue', eventLabel: 'Check-out Overdue', module: 'Movement & Custody', channelLabels: ['Email', 'In-App'],
  template: 'TPL-EMAIL-001', recipients: ['Assignee', 'dan'], executionLabel: 'Real-time (immediate)', retryPolicy: RETRY, status: 'Active', lastExecutedAt: '2026-12-22T06:00:00Z', description: null, ...over
});
const setup: ApiSetup = {
  saved: false, emailEnabled: true, senderName: null, senderAddress: null, smsEnabled: true, smsSenderId: null, smsDailyLimit: null, inAppEnabled: true, retentionDays: null, quietStart: null,
  quietEnd: null, timeZone: 'UTC', updatedAt: null, updatedBy: null,
  server: { emailConfigured: false, smtpHost: null, smtpPort: null, senderName: 'A360', senderAddress: 'no-reply@x.test', smsConfigured: true, smsProvider: 'Log', smsSenderId: null }
};
const message = (over: Partial<ApiMessage> = {}): ApiMessage => ({
  id: 'm1', number: 'DL-AB12CD34', channel: 'Email', to: 'dan@x.test', recipient: 'Dan Tech', status: 'Failed', attempts: 3, lastError: 'mailbox full', provider: null, queuedAt: '2026-12-22T06:00:00Z',
  sentAt: null, holdUntil: null, nextAttemptAt: null, ruleName: 'Late alert', origin: 'Event', combined: false, subject: 's', ...over
});
const schedule = (over: Partial<ApiSchedule> = {}): ApiSchedule => ({
  id: 's1', number: 'SCH-001', name: 'Morning check', module: 'Maintenance', frequency: 'Weekly', time: '08:00', dayOfWeek: 'Friday', dayOfMonth: null, channels: ['Email'], recipients: ['dan'], template: null,
  message: 'x', status: 'Active', nextRunAt: '2026-12-25T08:00:00Z', lastRunAt: null, lastResult: null, ...over
});
const template = (over: Partial<ApiTemplate> = {}): ApiTemplate => ({
  id: 't1', code: 'TPL-EMAIL-001', name: 'Late', channelLabel: 'Email', category: 'Maintenance', subject: 'Late: {{WO_No}}', message: '<p>Late <b>now</b></p>', status: 'Active',
  updatedAt: '2026-12-22T06:00:00Z', version: 2, usedBy: ['Late alert'], sentLast30Days: 4, ...over
});
const eventRule = (over: Partial<ApiEventRule> = {}): ApiEventRule => ({
  id: 'e1', number: 'ER-001', name: 'Vehicle late', module: 'Movement & Custody', event: 'movement-custody.check-out-overdue', eventLabel: 'Check-out Overdue', eventType: 'Time Exceeded', status: 'Active',
  priority: 'High', description: 'd', conditions: [{ field: 'assetType', fieldLabel: 'Asset Type', symbol: '=', value: 'Vehicle', window: '5 min' }],
  actions: [{ channelLabel: 'SMS', enabled: true, recipients: ['+15550001', 'dan'] }], executionLabel: 'Batched (every 15 min)', template: 'TPL-EMAIL-001', retryPolicy: 'Default (outbox retries)', throttleMinutes: 90,
  lastExecutedAt: null, executions7Days: 3, failures7Days: 1, ...over
});
const escalation = (over: Partial<ApiEscalationRule> = {}): ApiEscalationRule => ({
  id: 'x1', code: 'ESC-001', name: 'Late', module: 'Movement & Custody', priority: 'High', triggerCondition: 'Late back', triggeringEvent: 'movement-custody.check-out-overdue',
  triggeringEventLabel: 'Check-out Overdue', waitTimeUnit: 'Hours', status: 'Active', description: 'keep',
  levels: [{ escalateTo: ['dan', 'Assignee'], channelLabels: ['Email'], from: 0, to: 4, templateCode: 'TPL-EMAIL-001' }, { escalateTo: ['Technician'], channelLabels: ['SMS'], from: 4, to: null, templateCode: null }],
  settings: { type: 'Hybrid', resetOn: 'Resolution', workHours: '24 x 7', skipWeekends: false, notifyPrevious: true }, ...over
});

describe('Notification Engine conversion', () => {
  it('sends a rule back as it came, but no retry policy the server has no name for', () => {
    expect(ruleToApi(ruleFromApi(rule()), options)).toEqual({
      name: 'Late alert', event: 'Check-out Overdue', template: 'TPL-EMAIL-001', channels: ['Email', 'In-App'], recipients: ['Assignee', 'dan'], execution: 'Real-time (immediate)', retryPolicy: RETRY,
      status: 'Active', description: null
    });
    expect(ruleToApi(ruleFromApi(rule({ retryPolicy: '2 retries (1 min, 2 min)' })), options)).toEqual(jasmine.objectContaining({ retryPolicy: null }));
  });

  it('keeps what the event page does not show', () => {
    expect(eventRuleToApi(eventRuleFromApi(eventRule()), options)).toEqual({
      name: 'Vehicle late', module: 'Movement & Custody', event: 'Check-out Overdue', eventType: 'Time Exceeded', priority: 'High', description: 'd', status: 'Active',
      conditions: [{ field: 'Asset Type', operator: '=', value: 'Vehicle', window: '5 min' }],
      actions: [{ channel: 'Email', enabled: false, recipients: [] }, { channel: 'SMS', enabled: true, recipients: ['+15550001', 'dan'] }, { channel: 'In-App', enabled: false, recipients: [] }],
      throttleMinutes: 90, execution: 'Batched (every 15 min)', template: 'TPL-EMAIL-001', retryPolicy: null
    });
    for (const m of [0, 15, 60, 90, 240, 1440]) expect(throttleMinutes(throttleLabel(m))).toBe(m);
  });

  it('reads back the conditions it exports', () => {
    const list = [{ field: 'Asset Type', op: '=' as const, value: 'Vehicle', window: '' }, { field: 'Usage', op: '>=' as const, value: '80%', window: '1 hr' }];
    expect(conditionsFromText(conditionSummary(list))).toEqual(list);
    expect([conditionsFromText(''), conditionsFromText('whenever')]).toEqual([[], null]);
  });

  it('keeps an escalation rule, and shows days as hours', () => {
    const sent = escalationToApi(escalationFromApi(escalation())) as { levels: object[] };
    expect(sent).toEqual(jasmine.objectContaining({ waitTimeUnit: 'Hours', triggeringEvent: 'Check-out Overdue', description: 'keep', settings: escalation().settings }));
    expect(sent.levels).toEqual([
      { escalateTo: ['dan', 'Assignee'], channels: ['Email'], from: 0, to: 4, templateCode: 'TPL-EMAIL-001' }, { escalateTo: ['Technician'], channels: ['SMS'], from: 4, to: null, templateCode: null }]);
    const days = escalationFromApi(escalation({ waitTimeUnit: 'Days', levels: escalation().levels.map((l, i) => ({ ...l, from: i * 2 })) }));
    expect([days.unit, days.levels[0]!.until, days.levels[1]!.until]).toEqual(['hours', 48, null]);
  });

  it('says what became of a message and what can be done', () => {
    const shown = (over: Partial<ApiMessage>) => { const l = logFromApi(message(over)); return [l.status, l.again, l.detail]; };
    expect(shown({})).toEqual(['Failed', 'Retry', 'mailbox full']);
    expect(shown({ status: 'Skipped', lastError: 'switched off' })).toEqual(['Failed', 'Retry', 'switched off']);
    expect(shown({ status: 'Held', holdUntil: '2026-12-22T06:00:00Z' }).slice(0, 2)).toEqual(['Pending', 'Send now']);
    expect(shown({ status: 'Queued', lastError: null })).toEqual(['Pending', null, 'Waiting to be sent']);
    expect(shown({ status: 'Sent', combined: true })).toEqual(['Delivered', null, 'Sent in a combined message']);
  });

  it('leaves empty settings to the server', () => {
    expect(settingsToApi(settingsFromApi(setup))).toEqual({
      emailEnabled: true, senderName: null, senderAddress: null, smsEnabled: true, smsSenderId: null, smsDailyLimit: null, inAppEnabled: true, retentionDays: null, quietStart: null, quietEnd: null
    });
    expect(templateFromApi(template({ status: 'Inactive', category: null }))).toEqual(jasmine.objectContaining({ status: 'Archived', category: '' }));
  });
});

describe('Notification pages', () => {
  const env = environment as { dataMode: 'mock' | 'api' };
  const before = env.dataMode;
  let http: HttpTestingController;
  const flush = (path: string, body: object) => http.match((r) => r.method === 'GET' && r.url.endsWith(`api/notification-engine/${path}`)).forEach((r) => r.flush(body));
  const expectCall = (method: string, path: string): TestRequest => http.expectOne((r) => r.method === method && r.url.endsWith(`api/notification-engine/${path}`));
  let served: { setup: ApiSetup; templates: ApiTemplate[]; events: ApiEventRule[]; escalations: ApiEscalationRule[] };

  function answer(full: boolean): void {
    const page = (items: object[]) => ({ items: full ? [...items] : [] });
    flush('options', full ? options : { ...options, modules: [], events: [], people: [], roles: [], groups: [], teams: [], templates: [], categories: [], placeholders: [] });
    flush('notification-rules', page([rule(), rule({ id: 'n2', number: 'NR-002', name: 'Second', status: 'Draft' })]));
    flush('notification-rules/summary', { totalNotifications: full ? 10 : 0, delivered: full ? 6 : 0, failed: 1, skipped: 2, pending: 1, scheduled: 3, templates: 5, activeRules: 1 });
    flush('messages/daily', { days: ['2026-12-21', '2026-12-22'], channels: { Email: full ? [1, 2] : [0, 0], SMS: [0, 0], 'In-App': [0, full ? 4 : 0] }, statuses: full ? { Sent: 5, Failed: 1, Skipped: 1 } : {} });
    flush('channels/setup', served.setup);
    flush('templates/board', page(served.templates));
    flush('templates/versions', full ? [2, 1].map((version) => ({ templateId: 't1', code: 'TPL-EMAIL-001', version, note: 'n', changedBy: 'Sue', changedAt: '2026-12-22T06:00:00Z' })) : []);
    flush('event-rules', page(served.events));
    flush('event-rules/summary', { totalRules: 2, activeRules: 2, pausedRules: 0, failedExecutions: 1, eventsLast7Days: 9, notificationsSent: 7 });
    flush('escalation-rules', page(served.escalations));
    flush('escalation-rules/summary', { totalEscalationRules: 1, activeRules: 1, pausedRules: 0, breached: 2, averageMinutes: full ? 12.5 : null, autoResolvedPercent: null });
    flush('schedules', full ? [schedule(), schedule({ id: 's2', number: 'SCH-002', name: 'Paused one', status: 'Paused', nextRunAt: null })] : []);
    flush('messages', full ? [message(), message({ id: 'm2', number: 'DL-2', status: 'Held', holdUntil: '2026-12-23T08:00:00Z' }), message({ id: 'm3', number: 'DL-3', status: 'Sent', channel: 'InApp' })] : []);
    flush('event-rules/e1/history', { entries: [{ at: '2026-12-22T06:00:00Z', text: 'Rule created by Sue', ok: true }] });
  }
  function settle(fixture: ComponentFixture<unknown>, full = true): void {
    for (let i = 0; i < 2; i++) { fixture.detectChanges(); answer(full); }
    fixture.detectChanges();
  }
  function open<T>(page: Type<T>, full = true): ComponentFixture<T> {
    const fixture = TestBed.createComponent(page);
    settle(fixture, full);
    return fixture;
  }
  function start(mode: 'mock' | 'api'): void {
    env.dataMode = mode;
    served = { setup, templates: [template(), template({ id: 't2', code: 'TPL-SMS-002', name: 'Short', channelLabel: 'SMS', subject: null, message: 'x' })], events: [eventRule(), eventRule({ id: 'e2', name: 'Other' })], escalations: [escalation()] };
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
  }
  // eslint-disable-next-line @typescript-eslint/no-explicit-any -- reaches the pages' protected members
  const of = (fixture: ComponentFixture<unknown>): any => fixture.componentInstance;
  const text = (fixture: ComponentFixture<unknown>): string => (fixture.nativeElement as HTMLElement).textContent ?? '';
  const toast = (): string => TestBed.inject(Toast).message() ?? '';
  afterEach(() => { env.dataMode = before; http.verify(); });

  const PAGES: [Type<unknown>, string[], string[]][] = [
    [ChannelsPage, ['channels', 'rules', 'settings', 'delivery', 'reports'], ['General', 'Template', 'Recipients', 'Delivery']],
    [NotificationTemplatesPage, ['templates', 'library', 'categories', 'placeholders', 'versions', 'import'], ['General', 'Content', 'Placeholders', 'Usage']],
    [EventBasedPage, ['event-based', 'schedule', 'logs'], ['General', 'Conditions', 'Actions', 'Execution', 'History']],
    [EscalationPage, ['escalation', 'schedule', 'logs'], []]
  ];
  for (const [page, tabs, details] of PAGES) {
    for (const [mode, full] of [['mock', true], ['api', true], ['api', false]] as const) {
      it(`${page.name} shows every tab (${mode}${mode === 'api' ? (full ? ', full' : ', empty') : ''})`, () => {
        start(mode);
        const fixture = open(page, full);
        for (const d of details) { of(fixture).detailTab.set(d); settle(fixture, full); }
        for (const t of tabs) {
          of(fixture).selectTab(t);
          settle(fixture, full);
          expect(text(fixture).length).toBeGreaterThan(100);
          if (mode === 'api') expect(text(fixture)).not.toMatch(/Demo Admin|WO_Created_v1|DL-104|company\.com|undefined|NaN/);
        }
        of(fixture).startCreate?.();
        of(fixture).openCreate?.();
        settle(fixture, full);
      });
    }
  }

  it('creates a rule, keeps the form on a refusal and switches one off', () => {
    start('api');
    const fixture = open(ChannelsPage);
    const page = of(fixture);
    expect(text(fixture)).toContain('Check-out Overdue');
    page.openCreate();
    Object.assign(page.form, { name: 'New', event: 'Work Order – Created', template: 'TPL-EMAIL-001' });
    fixture.detectChanges();
    expect(text(fixture)).toContain('No module sends this event yet');
    page.saveRule();
    expectCall('POST', 'notification-rules').flush({ errors: { Name: ['A rule named "New" already exists'] } }, { status: 400, statusText: 'x' });
    settle(fixture);
    expect([page.drawerOpen(), toast()]).toEqual([true, 'A rule named "New" already exists']);
    page.saveRule();
    const call = expectCall('POST', 'notification-rules');
    expect(call.request.body).toEqual(jasmine.objectContaining({ name: 'New', event: 'Work Order – Created', recipients: ['Assignee'], channels: ['Email'] }));
    call.flush({ id: 'n2' });
    settle(fixture);
    expect([page.drawerOpen(), page.selected().id]).toEqual([false, 'n2']);
    page.toggleActive(page.rules()[0], false);
    const off = expectCall('POST', 'notification-rules/n1/status');
    expect(off.request.body).toEqual({ status: 'Inactive' });
    off.flush({});
    settle(fixture);
  });

  it('reports a bulk change with its refusals', () => {
    start('api');
    const fixture = open(ChannelsPage);
    of(fixture).toggleAll(true);
    of(fixture).bulk('delete');
    expectCall('DELETE', 'notification-rules/n1').flush(null);
    expectCall('DELETE', 'notification-rules/n2').flush({ message: 'No.' }, { status: 409, statusText: 'x' });
    settle(fixture);
    expect(toast()).toBe('1 rule(s) deleted; 1 refused – Second: No.');
  });

  it('keeps edited settings while other things are read again, and saves only its own', () => {
    start('api');
    const fixture = open(ChannelsPage);
    const page = of(fixture);
    page.selectTab('settings');
    settle(fixture);
    expect(text(fixture)).toContain('no email goes out');
    page.settings.senderName = 'Plant';
    served.setup = { ...setup, smsDailyLimit: 9 };
    page.store.refresh();
    settle(fixture);
    expect([page.settings.senderName, page.settings.smsDailyLimit]).toEqual(['Plant', null]);
    page.saveSettings();
    const call = expectCall('PUT', 'channels/setup');
    expect(Object.keys(call.request.body)).not.toContain('smtpHost');
    served.setup = { ...setup, saved: true, senderName: 'Plant', updatedAt: '2026-12-22T06:00:00Z', updatedBy: 'Sue' };
    call.flush({});
    settle(fixture);
    expect(page.lastSaved()).toContain('by Sue');
  });

  it('sends failed messages again and held ones now', () => {
    start('api');
    const fixture = open(ChannelsPage);
    of(fixture).selectTab('delivery');
    settle(fixture);
    const buttons = [...(fixture.nativeElement as HTMLElement).querySelectorAll<HTMLButtonElement>('ne-delivery-logs td button')];
    expect(buttons.map((b) => b.textContent!.trim())).toEqual(['Retry', 'Send now']);
    buttons[1]!.click();
    expectCall('POST', 'messages/m2/retry').flush({});
    settle(fixture);
    expect(toast()).toContain('DL-2');
  });

  it('puts only harmless template HTML on the page and keeps unsaved wording', () => {
    start('api');
    served.templates[0] = template({ message: '<p align="center">Hi</p><img src="data:," onerror="window.hacked=1"><script>1</script>' });
    const fixture = open(NotificationTemplatesPage);
    const page = of(fixture);
    const editor = (fixture.nativeElement as HTMLElement).querySelector<HTMLElement>('.ne-editor')!;
    expect(editor.innerHTML).not.toMatch(/onerror|script/);
    expect(editor.querySelector('p')!.getAttribute('align')).toBe('center');
    editor.innerHTML = '<div style="text-align: right;">Mine</div>';
    page.onEditorInput(editor);
    page.store.refresh();
    settle(fixture);
    expect(page.contentBody()).toBe('<div align="right">Mine</div>');
    page.sendTest();
    expect(toast()).toContain('Save the message first');
    page.saveContent();
    const call = expectCall('PUT', 'templates/t1');
    expect(call.request.body).toEqual(jasmine.objectContaining({ channel: 'Email', message: '<div align="right">Mine</div>', status: 'Active' }));
    served.templates[0] = template({ message: '<div align="right">Mine</div>', version: 3 });
    call.flush({ id: 't1', code: 'TPL-EMAIL-001' });
    settle(fixture);
    expect(toast()).toBe('TPL-EMAIL-001 saved as version 3');
    page.sendTest();
    expectCall('POST', 'templates/t1/test').flush({ sent: 1, skipped: 0, text: '1 notification(s) sent (Email)' });
    settle(fixture);
    page.restore(page.versions()[1]);
    expectCall('POST', 'templates/t1/versions/1/restore').flush({ code: 'TPL-EMAIL-001', revision: 4 });
    settle(fixture);
    expect(toast()).toContain('draft v4');
  });

  it('keeps an event rule being edited, and its new status, through a re-read', () => {
    start('api');
    const fixture = open(EventBasedPage);
    const page = of(fixture);
    expect(page.draft.name).toBe('Vehicle late');
    served.events[0] = eventRule({ name: 'Renamed' });
    page.store.refresh();
    settle(fixture);
    expect(page.draft.name).toBe('Renamed');
    page.draft.name = 'Mine';
    page.setStatus(page.rules()[0], 'Paused');
    served.events[0] = eventRule({ name: 'Renamed', status: 'Paused' });
    expectCall('POST', 'event-rules/e1/status').flush({});
    settle(fixture);
    expect([page.draft.name, page.draft.status]).toEqual(['Mine', 'Paused']);
    page.draft.conditions = [];
    page.save();
    const call = expectCall('PUT', 'event-rules/e1');
    expect(call.request.body).toEqual(jasmine.objectContaining({ name: 'Mine', status: 'Paused', conditions: [], execution: 'Batched (every 15 min)' }));
    call.flush({ id: 'e1' });
    settle(fixture);
    page.select(page.rules()[0], 'History');
    settle(fixture);
    expect(text(fixture)).toContain('Rule created by Sue');
  });

  it('creates an event rule while others are read, and moves on when one is deleted', () => {
    start('api');
    const fixture = open(EventBasedPage);
    const page = of(fixture);
    page.startCreate();
    page.store.refresh();
    settle(fixture);
    expect([page.selectedId(), page.draft.id]).toEqual([null, 'new']);
    page.onModuleChange('Movement & Custody');
    Object.assign(page.draft, { name: 'N', event: 'Check-out Overdue' });
    page.draft.actions.Email.to = 'Assignee; ops@x.test';
    page.save();
    const call = expectCall('POST', 'event-rules');
    expect(call.request.body).toEqual(jasmine.objectContaining({ eventType: 'Time Exceeded', throttleMinutes: 15 }));
    expect(call.request.body.actions[0]).toEqual({ channel: 'Email', enabled: true, recipients: ['Assignee', 'ops@x.test'] });
    call.flush({ id: 'e2' });
    settle(fixture);
    expect(page.selectedId()).toBe('e2');
    page.remove('e2');
    served.events = [eventRule()];
    expectCall('DELETE', 'event-rules/e2').flush(null);
    settle(fixture);
    expect([page.selectedId(), page.draft.id]).toEqual(['e1', 'e1']);
  });

  it('saves a new escalation level only once it is complete', () => {
    start('api');
    const fixture = open(EscalationPage);
    const page = of(fixture);
    page.addLevel();
    settle(fixture);
    expect(page.selected().levels.length).toBe(3);
    page.saveLevel();
    expect(page.levelError()).toBe('Escalate To is required');
    page.cancelLevel();
    expect(page.selected().levels.length).toBe(2);
    page.addLevel();
    page.setEdit({ escalateTo: 'dan' });
    page.saveLevel();
    const call = expectCall('PUT', 'escalation-rules/x1');
    expect(call.request.body.levels.map((l: { from: number; to: number | null }) => [l.from, l.to])).toEqual([[0, 4], [4, 8], [8, null]]);
    call.flush({ message: 'No.' }, { status: 409, statusText: 'x' });
    settle(fixture);
    expect([page.selected().levels.length, page.levelEdit().escalateTo, toast()]).toEqual([3, 'dan', 'No.']);
    page.cancelLevel();
    page.settingsDraft.workHours = 'Business Hours';
    page.store.refresh();
    settle(fixture);
    page.saveSettings();
    const settings = expectCall('PUT', 'escalation-rules/x1');
    expect(settings.request.body).toEqual(jasmine.objectContaining({ description: 'keep', settings: { ...escalation().settings, workHours: 'Business Hours' } }));
    settings.flush({ id: 'x1' });
    settle(fixture);
  });

  it('offers a schedule only people who are known without an event', async () => {
    start('api');
    const fixture = open(EscalationPage);
    of(fixture).selectTab('schedule');
    settle(fixture);
    const root = fixture.nativeElement as HTMLElement;
    root.querySelector<HTMLButtonElement>('ne-schedules .btn-primary')!.click();
    fixture.detectChanges();
    expect([...root.querySelectorAll('select[name=recipients] option')].map((o) => o.textContent)).toEqual(['Inventory Team', 'Technician', 'Dan Tech (Technician)']);
    await fixture.whenStable();
    const name = root.querySelector<HTMLInputElement>('ne-schedules input[name=name]')!;
    name.value = 'Weekly';
    name.dispatchEvent(new Event('input'));
    root.querySelector<HTMLFormElement>('ne-schedules form')!.dispatchEvent(new Event('submit'));
    const call = expectCall('POST', 'schedules');
    expect(call.request.body).toEqual(jasmine.objectContaining({ name: 'Weekly', frequency: 'Daily', recipients: ['Inventory Team'], message: null, dayOfWeek: null }));
    call.flush({ id: 's3' });
    settle(fixture);
  });
});
