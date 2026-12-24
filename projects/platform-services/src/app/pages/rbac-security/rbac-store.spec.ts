import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { Type } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { provideRouter } from '@angular/router';
import { environment } from 'shared-ui';
import { Toast } from '../../kit/toast';
import { AuditLogPage } from './audit-log/audit-log';
import { ModuleAccessPage } from './module-access/module-access';
import { RbacExtra } from './rbac-common';
import { bulkText, orgScopeText, parts, rowsToSend, setCell, words } from './rbac-store';
import { RolesPermissionsPage } from './roles-permissions/roles-permissions';
import { UsersPage } from './users/users';

const AT = '2026-12-20T08:30:00Z';
const HOURS = { mode: 'Custom', days: [1, 2], start: '08:00', end: '16:00', timeZone: 'Asia/Kolkata' };
const row = (id: string, over = {}) => ({
  id, number: `U-${id}`, userName: `user.${id}`, fullName: `Person ${id}`, email: `${id}@x.test`, department: 'Stores', designation: 'Clerk', phone: '123', timeZone: 'UTC', roleCodes: ['CLERK', 'VIEWER'],
  roleNames: ['Clerk', 'Viewer'], status: 'Active', mfaRequired: true, lastLoginAt: AT, createdAt: AT, ...over
});
const BARE = { department: null, designation: null, phone: null, timeZone: null, roleCodes: [], roleNames: [], mfaRequired: false, lastLoginAt: null, createdAt: null };
const USER_ROWS = [row('u1'), row('u2', { status: 'Locked', ...BARE }), row('u3', { status: 'Inactive' })];
const entity = (id: string) => {
  const u = USER_ROWS.find((r) => r.id === id) ?? row(id);
  return { ...u, jobTitle: u.designation, externalRef: 'EMP-7', siteIds: ['s1', 'gone'], allSites: false, validFrom: null, validUntil: '2027-12-31T00:00:00Z', sessionsEndedAt: id === 'u1' ? AT : null };
};
const SCOPE = { organizationScope: 'SpecificSites', siteIds: ['s1'], dataScope: 'HrData', ipRestriction: '10.0.0.0/8', timeAccess: '24 × 7' };
const role = (id: string, over = {}) => ({
  id, code: id.toUpperCase(), name: `Role ${id}`, description: `What ${id} does`, status: 'Active', isSystem: false, fullAccess: false, users: 2, permissions: { granted: 5, total: 40 }, updatedAt: AT, ...over
});
const ROLES = [role('admin', { fullAccess: true, isSystem: true }), role('clerk'), role('old', { status: 'Inactive', users: 0, description: null, updatedAt: null })];
const STANDARD = ['view', 'create', 'edit', 'delete', 'approve', 'export'];
const module = (key: string, parentKey: string | null, granted: string[], lacks: string[] = []) => ({ key, name: `Module ${key}`, parentKey, moduleEnabled: key !== 'gate', granted, lacks });
const MODULES = [module('people', null, ['view', 'edit', 'export']), module('master', 'people', ['view', 'edit']), module('cards', 'people', ['view', 'edit'], ['delete']), module('gate', null, [])];
const entry = (id: string, over = {}) => ({
  id, sequence: 41, timestamp: AT, user: 'ann', actorIsService: false, action: 'LoginFailed', outcome: 'Failed', area: 'Authentication', entityName: 'ann', details: 'Wrong word', changes: null, ipAddress: '10.0.0.9', userAgent: 'Firefox', ...over
});
const ENTRIES = [entry('a1'), entry('a2', { details: null, action: 'RolesAssigned', outcome: 'Success', ipAddress: null, userAgent: null, actorIsService: true, changes: [{ field: 'Roles', before: 'Viewer', after: null }] })];
const AUTH = {
  password: { minLength: 10, requireUppercase: true, requireLowercase: true, requireDigit: true, requireSymbol: false, disallowUserName: true, expiryDays: 90, historyCount: 5 },
  mfa: { enforcement: 'Roles', roleCodes: ['ADMIN'], methods: ['Email'], rememberDeviceDays: 30 }, sso: { enabled: false, provider: null, metadataUrl: null, clientIdentifier: null, domains: ['x.test'] },
  session: { idleTimeoutMinutes: 30, absoluteTimeoutHours: 12, maxConcurrentSessions: 0 }, lockout: { enabled: true, maxFailedAttempts: 5, resetAfterMinutes: 15, lockoutMinutes: 0 }
};
const SECURITY = { session: AUTH.session, trustedNetworks: ['10.0.0.0/8'], approveNewDevices: true, notifyPrivilegeChange: false, maskPersonalData: true, auditRetentionDays: 0 };
const POLICIES = [
  { id: 'p1', code: 'PR-1', name: 'Office', type: 'IpRestriction', typeLabel: 'IP Restriction', effect: 'Allow', appliesTo: 'All Roles', enabled: true, ipRanges: ['10.0.0.0/8'], timeLabel: null, moduleKey: null, fields: [], maxSessions: null },
  { id: 'p2', code: 'PR-2', name: 'Pay', type: 'DataScope', typeLabel: 'Data Scope', effect: 'Deny', appliesTo: 'Role clerk', enabled: false, ipRanges: [], timeLabel: null, moduleKey: 'people', fields: ['salary'], maxSessions: null },
  { id: 'p3', code: 'PR-3', name: 'One', type: 'Session', typeLabel: 'Session', effect: 'Allow', appliesTo: 'All Roles', enabled: true, ipRanges: [], timeLabel: null, moduleKey: null, fields: [], maxSessions: 1 }
];
const FIELDS = [{ key: 'people', name: 'Module people', fields: [{ key: 'salary', label: 'Basic salary' }, { key: 'mobile', label: 'Mobile' }] }];

/** What the server answers to GET; empty: a client that has nothing yet */
function answer(path: string, full: boolean, params: { get(name: string): string | null }): unknown {
  const list = <T>(rows: T[]): T[] => (full ? rows : []);
  const page = (rows: unknown[], total = rows.length) => ({ items: list(rows), total: full ? total : 0, page: 1, pageSize: 10 });
  const n = (v: number) => (full ? v : 0);
  const fixed: Record<string, () => unknown> = {
    users: () => page(USER_ROWS, 20),
    'users/summary': () => ({ total: n(20), active: n(15), inactive: n(3), locked: n(2), pendingInvitations: 0, mfaRequired: n(5), newLast30Days: n(4) }),
    'users/options': () => ({ departments: list(['Stores']), roles: [], timeZones: [{ id: 'UTC', name: '(UTC) Coordinated Universal Time' }], defaultTimeZone: 'UTC' }),
    roles: () => page(ROLES),
    'roles/summary': () => ({ totalRoles: n(3), activeRoles: n(2), inactiveRoles: n(1), roleAssignments: n(9), permissionItems: n(40), securedModules: n(3) }),
    'modules/summary': () => ({ totalModules: 2, subModules: 2, configuredPercent: n(66.7), rolesWithAccess: n(2), restrictedModules: 1, policyRules: n(3) }),
    'access/sites': () => list([{ id: 'o1', name: 'Acme', sites: [{ id: 's1', code: 'N', name: 'North' }, { id: 's2', code: null, name: 'South' }] }]),
    'access-policies': () => ({ items: list(POLICIES), total: n(3), enabled: n(2) }),
    'access-policies/options': () => ({
      types: [['IpRestriction', 'IP Restriction'], ['TimeAccess', 'Time Access'], ['DataScope', 'Data Scope'], ['Session', 'Session'], ['Device', 'Device']].map(([value, label]) => ({ value, label })),
      roles: ROLES.map((r) => ({ code: r.code, name: r.name, status: r.status })), modules: [...FIELDS, { key: 'gate', name: 'Module gate', fields: [] }]
    }),
    'authentication/settings': () => AUTH, 'security-settings': () => SECURITY,
    'audit-log': () => page(ENTRIES, 17),
    'audit-log/options': () => ({ actions: list(['LoginFailed', 'RolesAssigned']), areas: list(['Users', 'Authentication']), archived: n(6) }),
    'audit-log/summary': () => ({ tiles: { totalLogEntries: n(17), successfulEvents: n(12), successfulPercent: n(70.6), failedOrDenied: n(5), failedOrDeniedPercent: n(29.4), uniqueUsers: n(3), adminActions: n(4), securityEvents: n(2) } }),
    'audit-log/insights': () => ({
      total: n(17), success: n(12), failed: n(5), successPercent: full ? 70.6 : null, changePercent: full ? -10.5 : null, topActivities: list([{ action: 'LoginFailed', count: 9, percent: 52.9 }]),
      securityEvents: ['failed', 'denied', 'privilege', 'device'].map((key, i) => ({ key, count: n(i + 1) }))
    }),
    'audit-log/retention': () => ({ enabled: full, retentionDays: 400, minimumDays: 30, archiveEnabled: full, archiveAfterDays: 90, lastAppliedAt: full ? AT : null, archived: n(6) })
  };
  if (path in fixed) return fixed[path]!();
  const [kind, id, part] = path.split('/');
  if (kind === 'users') {
    if (part === 'access') return { modules: [{ moduleKey: 'people', moduleName: 'Module people', enabled: true, actions: { view: 'All', 'bulk-import': 'All' }, fullAccess: false }, { moduleKey: 'gate', moduleName: 'Module gate', enabled: false, actions: {}, fullAccess: false }] };
    if (part === 'activity') return { items: ENTRIES, failedOrDenied30Days: 7 };
    return {
      user: entity(id!), roles: ROLES.slice(1, 2).map((r) => ({ ...r, code: 'CLERK', name: 'Clerk', accessScope: SCOPE })), invitation: null, blocked: id === 'u2' ? 'The user is locked.' : null,
      devices: [{ id: 'd1', userAgent: null, ipAddresses: [], firstSeenAt: AT, lastSeenAt: AT, approved: false, approvedBy: null, canApprove: true }, { id: 'd2', userAgent: 'Edge', ipAddresses: ['10.0.0.1'], firstSeenAt: AT, lastSeenAt: AT, approved: true, approvedBy: 'ann', canApprove: false }]
    };
  }
  if (kind === 'roles') {
    const r = ROLES.find((x) => x.id === id) ?? role(id!);
    switch (part) {
      case undefined: return { role: { ...r, dataAccess: id === 'old' ? null : { organizationScope: 'SpecificSites', siteIds: ['s1'], dataScope: 'HrData', ipRanges: ['10.0.0.0/8'], timeAccess: HOURS } }, users: r.users, permissions: r.permissions, lastUpdated: AT, accessScope: SCOPE };
      case 'permissions': return { fullAccess: r.fullAccess, rows: list(MODULES).map((m) => ({ key: m.key, name: m.name, parentKey: m.parentKey, moduleEnabled: m.moduleEnabled, actions: Object.fromEntries(STANDARD.map((a) => [a, { available: !m.lacks.includes(a), granted: m.granted.includes(a) }])) })) };
      case 'module-access': return { fullAccess: r.fullAccess, modules: list(MODULES).map((m) => ({ key: m.key, name: m.name, parentKey: m.parentKey, moduleEnabled: m.moduleEnabled, granted: m.granted.length > 0, actions: m.granted, available: [...STANDARD, 'configure'].filter((a) => !m.lacks.includes(a)) })) };
      case 'action-rights': return { modules: list([['people', null], ['master', 'people']]).map(([key, parentKey]) => ({ key, name: `Module ${key}`, parentKey, rights: [{ action: 'bulk-import', label: 'Bulk import records', note: null, granted: false }, { action: 'export-personal', label: 'Export personal data', note: 'Personal fields', granted: true }] })) };
      case 'field-rules': return { rules: [{ moduleKey: 'people', field: 'salary', access: 'Masked' }], modules: list(FIELDS) };
      case 'users': return list([{ id: 'u1', userName: 'user.u1', fullName: 'Person u1', department: null, status: 'Active', lastLoginAt: null, assignedAt: AT }, { id: 'u2', userName: 'user.u2', fullName: 'Person u2', department: 'Stores', status: 'Locked', lastLoginAt: AT, assignedAt: null }]);
    }
  }
  throw new Error(`No answer for ${path} ${params.get('page') ?? ''}`);
}

describe('RBAC texts and grids', () => {
  it('writes names, sites and results', () => {
    expect(['LoginFailed', 'MfaFailed', 'Created', 'SessionsEnded'].map(words)).toEqual(['Login Failed', 'MFA Failed', 'Created', 'Sessions Ended']);
    expect([orgScopeText('AllSites', []), orgScopeText('SpecificSites', ['a']), orgScopeText('SpecificSites', ['a', 'b'])]).toEqual(['All Sites', '1 site', '2 sites']);
    expect(parts(' 10.0.0.0/8, 1.2.3.4;5.6.7.8\n')).toEqual(['10.0.0.0/8', '1.2.3.4', '5.6.7.8']);
    expect(bulkText({ succeeded: 1, failed: 1, results: [{ id: 'a', ok: true, message: null, userName: 'ann' }, { id: 'b', ok: false, message: 'No', userName: 'bob' }] }, 'locked')).toBe('1 user locked; 1 refused – bob: No');
  });

  it('sets sub-modules with their module, and sends those that would follow it', () => {
    const rows = [{ key: 'a', name: 'A', parent: null, available: [true, true] }, { key: 'b', name: 'B', parent: 'a', available: [true, false] }, { key: 'c', name: 'C', parent: null, available: [true, true] }];
    const saved = [[false, false], [false, false], [true, false]];
    const both = setCell(rows, setCell(rows, saved, 0, 0, true), 0, 1, true);
    expect(both).toEqual([[true, true], [true, false], [true, false]]);
    expect(rowsToSend(rows, saved, both)).toEqual([0, 1]);
    expect(rowsToSend(rows, saved, setCell(rows, saved, 1, 0, true))).toEqual([1]);
    expect(rowsToSend(rows, saved, setCell(rows, setCell(rows, saved, 0, 0, true), 1, 0, false))).toEqual([0, 1]);   // the sub-module stays closed
  });
});

describe('RBAC & Security pages', () => {
  const env = environment as { dataMode: 'mock' | 'api' };
  const before = env.dataMode;
  const API = 'api/rbac-engine/';
  let http: HttpTestingController;
  let shown: ComponentFixture<unknown> | null = null;
  const expectCall = (method: string, path: string): TestRequest => http.expectOne((r) => r.method === method && r.url.endsWith(API + path));

  function settle(fixture: ComponentFixture<unknown>, full = true): void {
    for (let i = 0; i < 7; i++) {
      fixture.detectChanges();
      http.match((r) => r.method === 'GET' && r.responseType === 'json').filter((r) => !r.cancelled)
        .forEach((r) => r.flush(structuredClone(answer(r.request.url.split(API)[1]!, full, r.request.params)) as object));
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
  const extra = (fixture: ComponentFixture<unknown>): any => fixture.debugElement.query(By.directive(RbacExtra)).componentInstance;
  const el = (fixture: ComponentFixture<unknown>) => fixture.nativeElement as HTMLElement;
  const text = (fixture: ComponentFixture<unknown>): string => (el(fixture).textContent ?? '').replace(/\s+/g, ' ');
  const values = (p: { kpis(): { value: string }[] }): string[] => p.kpis().map((k) => k.value);
  const toast = (): string => TestBed.inject(Toast).message() ?? '';
  const refuse = (call: TestRequest, message: string, status = 409) => call.flush({ message }, { status, statusText: 'x' });
  afterEach(() => { shown?.destroy(); shown = null; env.dataMode = before; http.verify(); });

  // eslint-disable-next-line @typescript-eslint/no-explicit-any
  const PAGES: [Type<unknown>, (p: any) => (() => void)[]][] = [
    [UsersPage, (p) => [...p.users().slice(0, 3).map((u: unknown) => () => p.select(u)), ...p.detailTabs.map((t: string) => () => p.detailTab.set(t)), () => p.openAdd(), () => p.save(), () => p.drawerOpen.set(false),
      ...p.users().slice(0, 1).map((u: unknown) => () => p.openEdit(u)), () => p.drawerOpen.set(false)]],
    [RolesPermissionsPage, (p) => [...p.roles().slice(0, 3).flatMap((r: unknown) => [() => p.select(r), ...p.roleTabs.map((t: string) => () => p.roleTab.set(t))]), () => p.openCreate(), () => p.save(), () => p.drawerOpen.set(false)]],
    [ModuleAccessPage, (p) => [...p.roles().map((r: { id: string }) => () => p.setRole(r.id)), () => p.toggleExpand(0), () => p.openAssign(), () => p.assign(), () => p.assignOpen.set(false)]],
    [AuditLogPage, (p) => [...p.logs().slice(0, 2).map((l: unknown) => () => p.detail.set(l)), () => p.detail.set(null), () => p.openRetention(), () => p.retentionOpen.set(false)]]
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
          if (mode === 'api') expect(text(fixture)).not.toMatch(/rex\.kumar|demo\.admin|isha\.verma|Security Operator|Riverside|1,248|undefined|NaN|null|\[object/);
        };
        check();
        for (const step of steps(p)) { step(); check(); }
        for (const t of ['access-policy', 'authentication', 'security-settings']) {
          p.tab.set(t);
          check();
          if (t !== 'access-policy') continue;
          const x = extra(fixture);
          x.startRule();
          for (const type of ['Time Access', 'Data Scope', 'Session', 'Device', 'IP Restriction']) { x.ruleDraft.type = type; x.ruleMore.hours = 'Custom'; x.ruleMore.moduleKey = 'people'; x.ruleTried = true; check(); }
        }
        p.tab.set(main);
        check();
      });
    }
  }

  it('pages and filters users on the server and shows the one selected', () => {
    start('api');
    const fixture = open(UsersPage);
    const p = of(fixture);
    expect(values(p)).toEqual(['20', '15', '3', '2', '4', '5']);
    expect([p.pageCount(), p.showing(), p.selected().username]).toEqual([3, 'Showing 1 – 7 of 20', 'user.u1']);
    p.goTo(2);
    fixture.detectChanges();
    expectCall('GET', 'users').flush({ items: USER_ROWS, total: 20, page: 2, pageSize: 7 });
    p.setFilter('role', 'CLERK');
    p.setFilter('search', ' ann ');
    fixture.detectChanges();
    const call = expectCall('GET', 'users');
    expect(['search', 'role', 'page', 'status'].map((k) => call.request.params.get(k))).toEqual(['ann', 'CLERK', '1', null]);
    call.flush({ items: [], total: 0, page: 1, pageSize: 7 });
    settle(fixture);
    p.detailTab.set('Access & Roles');
    settle(fixture);
    for (const s of ['1 site', 'HR Data', '10.0.0.0/8', 'View, Bulk import', 'Module switched off']) expect(text(fixture)).toContain(s);
    p.detailTab.set('Activity');
    settle(fixture);
    expect(text(fixture)).toContain('Roles Assigned · Authentication ann: changed Roles');
  });

  it('gives several roles, asks why somebody is locked, and acts on the chosen users', () => {
    start('api');
    const fixture = open(UsersPage);
    const p = of(fixture);
    const [first, second] = p.users();
    p.rolesDraft.set(p.toggled(p.rolesDraft(), 'VIEWER'));
    expect(p.rolesChanged()).toBeTrue();
    p.saveRoles(first);
    let call = expectCall('PUT', 'users/u1/roles');
    expect(call.request.body).toEqual({ roleCodes: ['CLERK'] });
    refuse(call, 'Somebody must stay administrator');
    settle(fixture);
    expect([toast(), p.rolesChanged()]).toEqual(['Somebody must stay administrator', false]);

    p.setStatus(first, 'Locked');
    fixture.detectChanges();
    expect(text(fixture)).toContain('Why is Person u1 locked?');
    p.lock();   // nothing without a reason
    p.lockReason = ' Left ';
    p.lock();
    call = expectCall('POST', 'users/bulk');
    expect(call.request.body).toEqual({ userIds: ['u1'], action: 'Lock', remarks: 'Left' });
    call.flush({ succeeded: 1, failed: 0, results: [{ id: 'u1', ok: true, message: null, userName: 'user.u1' }] });
    settle(fixture);
    p.setStatus(second, 'Active');
    call = expectCall('POST', 'users/bulk');
    expect(call.request.body.action).toBe('Unlock');
    call.flush({ succeeded: 1, failed: 0, results: [] });
    settle(fixture);

    p.togglePage();
    p.bulkStatus('Inactive');
    call = expectCall('POST', 'users/bulk');
    expect(call.request.body).toEqual({ userIds: ['u1', 'u2', 'u3'], action: 'Deactivate', remarks: undefined });
    call.flush({ succeeded: 2, failed: 1, results: [{ id: 'u1', ok: false, message: 'Not yourself', userName: 'user.u1' }] });
    settle(fixture);
    expect([toast(), p.checked().size]).toEqual(['2 users deactivated; 1 refused – user.u1: Not yourself', 0]);
    p.remove(first);
    http.expectNone((r) => r.method === 'DELETE');
    p.remove(first);
    expectCall('DELETE', 'users/u1').flush(null);
    settle(fixture);
  });

  it('sends links, ends sessions, switches MFA and approves devices', () => {
    start('api');
    const fixture = open(UsersPage);
    const p = of(fixture);
    const u = p.selected();
    for (const [what, path] of [['invite', 'invitation'], ['reset', 'password-reset'], ['sessions', 'sessions/end']]) {
      p.sendLink(u, what);
      expectCall('POST', `users/u1/${path}`).flush({});
      settle(fixture);
    }
    p.toggleMfa(u);
    const call = expectCall('PUT', 'users/u1/mfa');
    expect(call.request.body).toEqual({ required: false });
    call.flush({});
    settle(fixture);
    p.detailTab.set('Security');
    settle(fixture);
    expect(text(fixture)).toContain('Edge10.0.0.1 · last seen');
    p.device(u, p.detail().devices[0], true);
    expectCall('POST', 'users/u1/devices/d1/approve').flush([]);
    settle(fixture);
    p.device(u, p.detail().devices[1], false);
    expectCall('DELETE', 'users/u1/devices/d2').flush([]);
    settle(fixture);
    expect(toast()).toBe('Device removed');
  });

  it('adds and edits users without losing what the form does not show', () => {
    start('api');
    const fixture = open(UsersPage);
    const p = of(fixture);
    p.openAdd();
    p.save();
    expect(Object.keys(p.errors()).sort()).toEqual(['department', 'email', 'fullName', 'role', 'username']);
    Object.assign(p.form, { username: ' New.One ', fullName: 'New One', email: 'n@x.test', department: 'Yard', roleCodes: ['VIEWER'], siteIds: ['s2'] });
    p.save();
    let call = expectCall('POST', 'users');
    expect(call.request.body).toEqual({
      userName: 'New.One', fullName: 'New One', email: 'n@x.test', phone: null, department: 'Yard', jobTitle: null, externalRef: null, validFrom: null, validUntil: null, roleCodes: ['VIEWER'], siteIds: ['s2'],
      allSites: false, mfaRequired: true, timeZone: 'UTC', sendInvitation: true
    });
    refuse(call, 'n@x.test is already used', 400);
    expect([toast(), p.drawerOpen()]).toEqual(['n@x.test is already used', true]);
    p.save();
    expectCall('POST', 'users').flush({ ...entity('u9'), userName: 'New.One' });
    settle(fixture);
    expect([p.drawerOpen(), p.selected().id]).toEqual([false, 'u9']);

    p.openEdit(p.users()[0]);
    settle(fixture);
    p.form.fullName = 'Renamed';
    p.save();
    call = expectCall('PUT', 'users/u1');
    expect(call.request.body).toEqual(jasmine.objectContaining({ fullName: 'Renamed', externalRef: 'EMP-7', validUntil: '2027-12-31T00:00:00Z', siteIds: ['s1', 'gone'], jobTitle: 'Clerk' }));
    expect('sendInvitation' in call.request.body).toBeFalse();
    call.flush(entity('u1'));
    settle(fixture);
  });

  it('asks before it imports a file and says what was refused', async () => {
    start('api');
    const fixture = open(UsersPage);
    const p = of(fixture);
    const pick = async (content: string) => { TestBed.inject(Toast).message.set(null); p.importCsv({ files: [new File([content], 'users.csv')], value: 'x' }); for (let i = 0; i < 100 && !p.importing() && !toast(); i++) await new Promise((r) => setTimeout(r, 20)); };
    await pick('User Name,Full Name,Email,Department,Role\n');
    expect([p.importing(), toast()]).toEqual([null, jasmine.stringContaining('No users found') as unknown as string]);
    await pick('ann,"Ann, A.",ann@x.test,Yard,Viewer\nbob,Bob,bob@x.test');
    fixture.detectChanges();
    expect(text(fixture)).toContain('Add the 2 user(s) of users.csv?');
    p.runImport(p.importing());
    const call = expectCall('POST', 'users/import');
    expect(call.request.body).toEqual({ sendInvitation: false, rows: [{ userName: 'ann', fullName: 'Ann, A.', email: 'ann@x.test', department: 'Yard', role: 'Viewer' }, { userName: 'bob', fullName: 'Bob', email: 'bob@x.test', department: '', role: '' }] });
    call.flush({ added: 1, refused: 1, results: [{ row: 1, userName: 'ann', ok: true, message: null }, { row: 2, userName: 'bob', ok: false, message: 'already used' }] });
    settle(fixture);
    expect([toast(), p.importing()]).toEqual(['1 user(s) imported; 1 refused – bob: already used', null]);
  });

  it('changes the permissions of a role: only what changed is sent', () => {
    start('api');
    const fixture = open(RolesPermissionsPage);
    const p = of(fixture);
    expect(values(p)).toEqual(['3', '2', '1', '9', '40', '3']);
    expect([p.selected().id, p.fullAccess()]).toEqual(['admin', true]);
    p.select(p.roles()[1]);
    settle(fixture);
    expect([p.fullAccess(), p.granted(), p.dirty(), p.selected().dataScope]).toEqual([false, 5, false, 'HR Data']);
    p.toggleCell(0, 3);   // delete on the module: also on the sub-module that has it
    expect(p.matrix().map((m: boolean[]) => m[3])).toEqual([true, true, false, false]);
    expect(p.granted()).toBe(7);
    p.roleTab.set('Data Access');
    settle(fixture);
    p.roleTab.set('Permissions');
    settle(fixture);
    expect(p.dirty()).toBeTrue();   // still there after a look at another tab
    p.savePermissions();
    const call = expectCall('PUT', 'roles/clerk/permissions');
    expect(call.request.body).toEqual({ permissions: [{ moduleKey: 'people', actions: ['view', 'edit', 'delete', 'export'] }, { moduleKey: 'master', actions: ['view', 'edit', 'delete'] }, { moduleKey: 'cards', actions: ['view', 'edit'] }] });
    call.flush({});
    settle(fixture);
    expect(p.dirty()).toBeFalse();
    p.toggleColumn(0);
    expect(p.matrix().map((m: boolean[]) => m[0])).toEqual([true, true, true, true]);
    p.resetPermissions();
  });

  it('saves the other tabs of a role', () => {
    start('api');
    const fixture = open(RolesPermissionsPage);
    const p = of(fixture);
    p.select(p.roles()[1]);
    p.roleTab.set('Module Access');
    settle(fixture);
    expect(p.moduleRows()).toEqual([{ key: 'people', name: 'Module people', subs: 'Module master, Module cards', on: true, off: false }, { key: 'gate', name: 'Module gate', subs: '', on: false, off: true }]);
    p.toggleModule(1);
    let call = expectCall('PUT', 'roles/clerk/module-access');
    expect(call.request.body).toEqual({ modules: [{ moduleKey: 'gate', enabled: true }] });
    call.flush({});
    settle(fixture);

    p.roleTab.set('Data Access');
    settle(fixture);
    expect([p.dataAccess.timeAccess, p.ranges]).toEqual([HOURS, '10.0.0.0/8']);
    p.dataAccess.organizationScope = 'AssignedSites';
    p.dataAccess.timeAccess.mode = 'BusinessHours';
    p.ranges = '';
    p.saveScope();
    call = expectCall('PUT', 'roles/clerk/data-access');
    expect(call.request.body).toEqual({ organizationScope: 'AssignedSites', siteIds: [], dataScope: 'HrData', ipRanges: [], timeAccess: { mode: 'BusinessHours', days: [] } });
    call.flush({});
    settle(fixture);

    p.roleTab.set('Action Rights');
    settle(fixture);
    expect(text(fixture)).toContain('Module people › Module master · Personal fields');
    p.toggleRightRow(p.rightRows()[0]);
    p.saveRights();
    call = expectCall('PUT', 'roles/clerk/action-rights');
    expect(call.request.body).toEqual({ rights: [{ moduleKey: 'people', actions: ['bulk-import', 'export-personal'] }, { moduleKey: 'master', actions: ['bulk-import', 'export-personal'] }] });
    call.flush({});
    settle(fixture);

    p.roleTab.set('Field Rules');
    settle(fixture);
    expect(p.fieldRows().map((f: { access: string }) => f.access)).toEqual(['Masked', '']);
    p.setFieldAccess(p.fieldRows()[0], '');
    p.setFieldAccess(p.fieldRows()[1], 'Editable');
    p.saveRights();
    call = expectCall('PUT', 'roles/clerk/field-rules');
    expect(call.request.body).toEqual({ rules: [{ moduleKey: 'people', field: 'mobile', access: 'Editable' }] });
    call.flush({});
    settle(fixture);
  });

  it('makes, copies, switches off and deletes roles', () => {
    start('api');
    const fixture = open(RolesPermissionsPage);
    const p = of(fixture);
    const made = { ...role('new'), dataAccess: null };
    p.openCreate();
    p.form = { name: ' Guard ', description: 'At the gate', status: 'Active', copyFrom: '' };
    p.save();
    let call = expectCall('POST', 'roles');
    expect(call.request.body).toEqual({ name: 'Guard', description: 'At the gate', status: 'Active', permissions: [] });
    refuse(call, 'There is already a role named Guard', 400);
    expect([toast(), p.drawerOpen()]).toEqual(['There is already a role named Guard', true]);
    p.form.copyFrom = 'clerk';
    p.save();
    call = expectCall('POST', 'roles/clerk/clone');
    expect(call.request.body).toEqual({ name: 'Guard', description: 'At the gate', status: 'Active' });
    call.flush(made);
    settle(fixture);
    expect([toast(), p.selectedId()]).toEqual(['Role Role new created with permissions of Role clerk', 'new']);
    p.duplicate(p.roles()[1]);
    expectCall('POST', 'roles/clerk/clone').flush(made);
    settle(fixture);
    p.toggleStatus(p.roles()[1]);
    call = expectCall('PUT', 'roles/clerk');
    expect(call.request.body).toEqual({ name: 'Role clerk', description: 'What clerk does', status: 'Inactive' });
    call.flush({});
    settle(fixture);
    p.remove(p.roles()[1]);   // still held
    expect(toast()).toContain('Reassign the 2 user(s)');
    p.remove(p.roles()[2]);
    http.expectNone((r) => r.method === 'DELETE');
    p.remove(p.roles()[2]);
    expectCall('DELETE', 'roles/old').flush(null);
    settle(fixture);
  });

  it('saves the module access grid with the sites', () => {
    start('api');
    const fixture = open(ModuleAccessPage);
    const p = of(fixture);
    expect(values(p)).toEqual(['2', '2', '66.7%', '2', '1', '3']);
    expect([p.role().name, p.dirty(), p.current().mode, p.siteCount()]).toEqual(['Role clerk', false, 'specific', 1]);
    expect(p.effective()).toEqual({ modules: 1, subs: 2, perms: 7, scope: '1 site' });
    p.toggleGroupOpen(0);
    expect(p.dirty()).toBeFalse();
    p.toggleSubCell(0, 0, 2);
    p.toggleSite(0, 1);
    p.save();
    let call = expectCall('PUT', 'roles/clerk/access-grid');
    expect(call.request.body).toEqual({ rows: [{ moduleKey: 'master', actions: ['view'] }], organizationScope: 'SpecificSites', siteIds: ['s1', 's2'] });
    call.flush({});
    settle(fixture);
    p.toggleModuleCell(0, 4);
    p.setMode('assigned');
    p.save();
    call = expectCall('PUT', 'roles/clerk/access-grid');
    expect(call.request.body).toEqual({
      rows: ['people', 'master', 'cards'].map((moduleKey) => ({ moduleKey, actions: ['view', 'edit', 'configure'] })), organizationScope: 'AssignedSites', siteIds: []
    });
    refuse(call, 'No');
    p.toggleAll();
    p.bulk(false);
    expect(p.effective()).toEqual(jasmine.objectContaining({ modules: 0, subs: 0, perms: 0 }));
    p.reset();
    p.setRole('admin');
    settle(fixture);
    expect(p.fullAccess()).toBeTrue();
    p.setMode('all');
    p.save();
    call = expectCall('PUT', 'roles/admin/access-grid');
    expect(call.request.body).toEqual({ rows: [], organizationScope: 'AllSites', siteIds: [] });
    call.flush({});
    settle(fixture);
  });

  it('assigns users to a role and takes them off', () => {
    start('api');
    const fixture = open(ModuleAccessPage);
    const p = of(fixture);
    expect(p.roleUsers().map((u: { assignedOn: string }) => u.assignedOn)).toEqual(['20 Dec 2026', '–']);
    p.openAssign();
    settle(fixture);
    expect(p.candidates().map((u: { username: string }) => u.username)).toEqual(['user.u3']);
    p.togglePick('user.u3');
    p.pickSearch.set('zz');
    fixture.detectChanges();
    const search = expectCall('GET', 'users');
    expect(search.request.params.get('search')).toBe('zz');
    search.flush({ items: [], total: 0, page: 1, pageSize: 100 });
    p.assign();
    const call = expectCall('POST', 'roles/clerk/users');
    expect(call.request.body).toEqual({ userIds: ['u3'] });
    call.flush({ succeeded: 0, failed: 1, results: [{ id: 'u3', ok: false, message: 'Clerk and Buyer may not be held together', userName: 'user.u3' }] });
    settle(fixture);
    expect(toast()).toContain('may not be held together');
    p.unassign(['user.u1', 'user.u2']);
    expectCall('DELETE', 'roles/clerk/users/u1').flush(null);
    refuse(expectCall('DELETE', 'roles/clerk/users/u2'), 'Last administrator');
    settle(fixture);
    expect(toast()).toBe('1 user(s) removed from Role clerk; 1 refused – user.u2: Last administrator');
  });

  it('filters, sorts and exports the audit log on the server', () => {
    start('api');
    const fixture = open(AuditLogPage);
    const p = of(fixture);
    expect(p.kpis().map((k: { value: string; suffix?: string }) => [k.value, k.suffix])).toEqual([['17', undefined], ['12', '(70.6%)'], ['5', '(29.4%)'], ['3', undefined], ['4', undefined], ['2', undefined]]);
    expect(text(fixture)).toContain('-10.5% vs. previous 7 days');
    expect(p.actionOptions()).toEqual([{ value: 'LoginFailed', name: 'Login Failed' }, { value: 'RolesAssigned', name: 'Roles Assigned' }]);
    p.setFilter('module', 'Users');
    p.sortBy('ip');
    fixture.detectChanges();
    let call = expectCall('GET', 'audit-log');
    expect(['area', 'sort', 'descending', 'page', 'pageSize', 'from'].map((k) => call.request.params.get(k))).toEqual(['Users', 'ip_address', 'false', '1', '8', null]);
    call.flush(answer('audit-log', true, call.request.params) as object);
    p.showEvent('device');
    fixture.detectChanges();
    call = expectCall('GET', 'audit-log');
    expect([call.request.params.get('event'), call.request.params.get('area')]).toEqual(['device', null]);
    expect(Date.now() - Date.parse(call.request.params.get('from')!)).toBeGreaterThan(6.9 * 86_400_000);
    call.flush(answer('audit-log', true, call.request.params) as object);
    p.exportCsv(false);
    call = expectCall('GET', 'audit-log/export');
    expect([call.request.params.get('event'), call.request.params.has('sort')]).toEqual(['device', false]);
    refuseBlob(call);
    p.clearFilters();
    p.setArchived(true);
    fixture.detectChanges();
    call = expectCall('GET', 'audit-log');
    expect(call.request.params.get('archived')).toBe('true');
    call.flush(answer('audit-log', true, call.request.params) as object);
    p.detail.set(p.logs()[1]);
    settle(fixture);
    expect(text(fixture)).toContain('Log Entry #41');
    expect(text(fixture)).toContain('RolesViewer–');
  });
  const refuseBlob = (call: TestRequest) => call.flush(new Blob(['{}']), { status: 403, statusText: 'x' });

  it('saves the retention policy', () => {
    start('api');
    const fixture = open(AuditLogPage);
    const p = of(fixture);
    p.openRetention();
    settle(fixture);
    expect([p.retention, p.retentionDays.includes('400')]).toEqual([{ days: '400', archive: true, archiveAfter: 90 }, true]);
    p.retention.archiveAfter = 400;
    p.saveRetention();
    expect(p.retentionError()).toBe('Archive after 30 – 399 days');
    Object.assign(p.retention, { days: '0', archiveAfter: 60 });
    p.saveRetention();
    const call = expectCall('PUT', 'audit-log/retention');
    expect(call.request.body).toEqual({ enabled: false, archiveEnabled: true, archiveAfterDays: 60 });
    call.flush({});
    expect([p.retentionOpen(), toast()]).toEqual([false, 'Retention policy saved: keep all logs']);
  });

  it('adds, switches and deletes policy rules', () => {
    start('api');
    const fixture = open(UsersPage);
    of(fixture).tab.set('access-policy');
    settle(fixture);
    const x = extra(fixture);
    for (const s of ['PR-1 · 10.0.0.0/8', 'PR-2 · Module people: Basic salary', 'PR-3 · At most 1 at once']) expect(text(fixture)).toContain(s);
    x.startRule();
    x.ruleDraft = { ...x.ruleDraft, name: ' Shift ', type: 'Time Access', effect: 'Allow' };
    x.ruleMore.role = 'CLERK';
    x.ruleMore.hours = 'Custom';
    x.ruleMore.custom.days = [];
    x.saveRule();   // no day chosen
    expect(x.ruleError()).toBe('Choose the days and hours');
    x.ruleMore.custom = HOURS;
    x.saveRule();
    let call = expectCall('POST', 'access-policies');
    expect(call.request.body).toEqual({ name: 'Shift', type: 'TimeAccess', effect: 'Allow', enabled: true, allRoles: false, roleCodes: ['CLERK'], ipRanges: [], timeWindow: HOURS });
    call.flush({});
    settle(fixture);
    x.toggleRule(x.rules()[0]);
    call = expectCall('PUT', 'access-policies/p1/enabled');
    expect(call.request.body).toEqual({ enabled: false });
    call.flush({});
    settle(fixture);
    x.deleteRule(x.rules()[0]);
    fixture.detectChanges();
    expect(text(fixture)).toContain('Delete the rule "Office"?');
    x.deleteRule(x.rules()[0]);
    expectCall('DELETE', 'access-policies/p1').flush(null);
    settle(fixture);
  });

  it('saves sign-in and security settings without losing what the form does not show', () => {
    start('api');
    const fixture = open(AuditLogPage);
    const p = of(fixture);
    p.tab.set('authentication');
    settle(fixture);
    const x = extra(fixture);
    expect([x.auth.mfaRequired, x.auth.emailOtp, x.auth.complexity, x.auth.sso, x.auth.lockoutMinutes]).toEqual([false, true, false, 'None', 0]);
    Object.assign(x.auth, { biometric: true, minLength: 12, sso: 'Okta' });
    x.saveAuth();
    expect(x.authErrors().sso).toContain('https');
    x.ssoUrl = 'https://okta.test/meta';
    x.ssoClient = 'abc';
    x.saveAuth();
    let call = expectCall('PUT', 'authentication/settings');
    expect(call.request.body).toEqual({
      password: { ...AUTH.password, minLength: 12 }, mfa: { ...AUTH.mfa, methods: ['Email', 'Biometric'] }, sso: { enabled: true, provider: 'Okta', metadataUrl: 'https://okta.test/meta', clientIdentifier: 'abc', domains: ['x.test'] },
      session: AUTH.session, lockout: AUTH.lockout
    });
    call.flush(AUTH);
    expect(x.auth.minLength).toBe(10);   // as the server answered

    p.tab.set('security-settings');
    settle(fixture);
    const s = extra(fixture);
    expect([s.sec.retentionDays, s.sec.concurrentSessions]).toEqual(['0', 0]);
    s.newIp = '2001:db8::/32';
    s.addIp();
    s.newIp = 'office';
    s.addIp();
    expect(s.ipError).toContain('IPv4');
    s.sec.concurrentSessions = 3;
    s.saveSec();
    call = expectCall('PUT', 'security-settings');
    expect(call.request.body).toEqual({
      session: { ...AUTH.session, maxConcurrentSessions: 3 }, trustedNetworks: ['10.0.0.0/8', '2001:db8::/32'], approveNewDevices: true, notifyPrivilegeChange: false, maskPersonalData: true
    });
    call.flush(SECURITY);
  });
});
