import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component, Type, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, provideRouter } from '@angular/router';
import { environment } from 'shared-ui';
import { Toast } from '../../kit/toast';
import { ApprovalPage } from './approval/approval';
import { DigitalSignaturePage } from './digital-signature/digital-signature';
import { SignatureExtra } from './signature-common';
import { ApiRequestRow, ApiRequestSigner, copyName, historyText, hoursLabel, principalOf } from './signature-store';
import { StampPage } from './stamp/stamp';
import { ApiStamp, stampFromApi, stampToApi } from './stamp/stamp.data';

const AT = '2026-12-20T08:30:00Z';
const row = (id: string, over: Partial<ApiRequestRow> = {}): ApiRequestRow => ({
  id, requestId: `DSR-${id}`, title: 'Contract', module: 'Asset360', document: 'Contract.pdf', documentId: null, relatedRecord: 'AST-1 (Asset)', workflow: 'Contract', status: 'In Progress', approver: 'Ann',
  signers: [{ order: 1, name: 'Ann', email: 'ann@x.test', roleLabel: 'Provider', status: 'Pending' }], dueAt: AT, createdBy: 'Ed', createdOn: AT, ...over
});
const ROWS = [row('r1'), row('r2', { status: 'Draft' }), row('r3', { status: 'Completed', documentId: 'd1' }), row('r4', { status: 'Voided' })];
const APPROVALS = [row('a1', { requestId: 'APR-a1', status: 'Pending' }), row('a2', { requestId: 'APR-a2', status: 'Sent Back' }), row('a3', { requestId: 'APR-a3', status: 'Approved', documentId: 'd1' }), row('a4', { requestId: 'APR-a4', status: 'Rejected' })];
const signer = (over: Partial<ApiRequestSigner> = {}): ApiRequestSigner => ({
  order: 1, name: 'Ann', email: 'ann@x.test', type: 'User', roleLabel: 'Provider', meaning: 'Approved', status: 'Pending', actedBy: null, actedAt: null, reason: null, fromWorkflow: false, myTurn: false, ...over
});
const LOOK = { text: 'APPROVED', color: '#15803D', borderColor: null, borderStyle: 'Double', font: 'Arial', fontSize: 24, stampKind: 'Text' };

function details(id: string, mine: boolean): unknown {
  const r = [...ROWS, ...APPROVALS].find((x) => x.id === id) ?? row(id);
  const open = r.status === 'In Progress' || r.status === 'Pending';
  const done = r.status === 'Completed' || r.status === 'Approved';
  const first = done ? signer({ status: 'Signed', actedBy: 'Ann', actedAt: AT }) : r.status === 'Sent Back' ? signer({ status: 'Waiting', actedBy: 'Ann', actedAt: AT, reason: 'Add the budget' })
    : r.status === 'Rejected' ? signer({ status: 'Declined', actedBy: 'Ann', actedAt: AT, reason: 'Too dear' }) : signer({ status: open ? 'Pending' : 'Waiting', myTurn: open && mine });
  return {
    details: r, request: { subject: { contentHash: 'ab'.repeat(32), contentBound: !!r.documentId, documentId: r.documentId }, dueAt: AT, closedAt: done || r.status === 'Rejected' ? AT : null, message: null },
    signers: [first, signer({ order: 2, name: 'Managers', email: null, type: 'Role', roleLabel: null, status: done ? 'Signed' : 'Waiting', actedBy: done ? 'Bob' : null, actedAt: done ? AT : null })],
    myTurn: open && mine, stamp: LOOK, appliedStamp: done ? { number: 'STI-1', appliedAt: AT } : null, file: r.documentId ? { name: 'Contract.pdf', size: 10 } : null,
    canRemind: open, canCancel: open, canResubmit: r.status === 'Sent Back', canSendDraft: r.status === 'Draft',
    history: [{ at: AT, by: 'Ed', action: 'Drafted', remark: '2 signer(s)' }, ...(done ? [{ at: AT, by: 'Ann', action: 'Completed', remark: null }] : [])]
  };
}
const STAMP: ApiStamp = {
  id: 's1', code: 'APPROVED', name: 'Approved', type: 'Approval', text: 'APPROVED', subText: 'Site 4', ringText: null, shape: 'Rounded', color: '#15803D', allowedUsers: ['ann'], allowedRoles: ['QA'], category: 'Approval',
  stampKind: 'Text', borderColor: null, borderStyle: 'Double', font: 'Verdana', fontSize: 15, includeSignerName: true, includeDateTime: true, status: 'Active'
};
const SEAL: ApiStamp = { ...STAMP, id: 's2', code: 'SEAL', name: 'Seal', text: 'SEAL', stampKind: 'Image', status: 'Inactive' };
const PNG = 'data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==';
const SETTINGS = { retentionYears: 10, expiryDays: 14, reminderDays: 2, auditCertificate: true, saved: false, canEdit: true, signatureType: 'Electronic signature', hashAlgorithm: 'SHA-256' };
let mine = true;

/** What the server answers to GET; empty: a client that has nothing yet */
function answer(path: string, full: boolean): unknown {
  const list = (rows: unknown[]) => (full ? rows : []);
  const page = (rows: unknown[]) => ({ items: list(rows), total: full ? rows.length : 0, page: 1, pages: full ? 1 : 0 });
  const options = {
    modules: ['Asset360', 'Inventory'],
    workflows: [{ id: 'w1', name: 'Contract', modules: ['Asset360'], steps: [{ order: 1, label: 'Lead', filledBy: 'bob' }, { order: 2, label: 'Provider', filledBy: 'form' }], mode: 'Sequential', dueDays: 7 },
      { id: 'w2', name: 'Any', modules: [], steps: [], mode: 'Parallel', dueDays: null }]
  };
  const fixed: Record<string, unknown> = {
    'signing-requests': page(ROWS), 'approval-requests': page(APPROVALS), 'signing-requests/options': options, 'approval-requests/options': options,
    'signing-requests/summary': { totalEnvelopes: full ? 9 : 0, completed: full ? 4 : 0, inProgress: full ? 2 : 0, declined: full ? 1 : 0, voided: full ? 1 : 0, averageHours: full ? 60 : null },
    'approval-requests/summary': { totalApprovalRequests: full ? 8 : 0, approved: full ? 5 : 0, rejected: full ? 1 : 0, pending: full ? 2 : 0, averageHours: full ? 4.2 : null },
    people: { users: list([{ key: 'ann', name: 'Ann', email: 'ann@x.test', role: 'Manager' }, { key: 'bob', name: 'Bob', email: null, role: null }]), roles: list(['Manager']) },
    providers: {
      providers: [{ name: 'Asset360 seal', type: 'Electronic signature, HMAC-SHA256', status: 'Connected', signatures: 3, key: 'Key kept in the database' }], certificates: [],
      details: { type: 'Electronic signature', provider: 'Asset360 seal', method: 'Signed in', timestamp: 'Server time (UTC)', compliance: 'Sealed' }
    },
    settings: SETTINGS,
    templates: list([{ id: 't1', name: 'AMC', documentType: null, module: 'Asset360', fields: null, signers: [{ name: 'Ann' }], useCount: 3, status: 'Active' }]),
    workflows: list([{ workflow: { id: 'w1', name: 'Contract', kind: 'Signing', mode: null, status: 'Active', dueDays: 7, steps: [{ label: 'Lead', principal: null }] }, shared: false, requests: 3, canChange: true },
      { workflow: { id: 'w3', name: 'Standard', kind: 'Approval', mode: null, status: 'Active', dueDays: 3, steps: [{ label: 'Approver', principal: null }] }, shared: true, requests: 0, canChange: false }]),
    signers: page([
      { key: 'User|ann', name: 'Ann', email: 'ann@x.test', type: 'User', contactId: null, organisation: null, role: null, verified: false, verifiedBy: null, requests: 2, pending: 1, signed: 1 },
      { key: 'Contact|c1', name: 'Zoe', email: 'zoe@x.test', type: 'Contact', contactId: 'c1', organisation: 'Apex', role: 'Supplier', verified: true, verifiedBy: 'Ed', requests: 0, pending: 0, signed: 0 }]),
    'stamps/summary': { totalStamps: full ? 2 : 0, activeStamps: full ? 1 : 0, usedThisMonth: full ? 3 : 0, documentsStamped: full ? 2 : 0, lastUsedAt: full ? AT : null },
    'stamps/options': { categories: ['Approval', 'Review'], fonts: ['Arial'], fontSizes: [12, 28] },
    stamps: list([{ stamp: STAMP, canApply: true, canChange: true, shared: false, used: 3 }, { stamp: SEAL, canApply: false, canChange: false, shared: true, used: 0 }]),
    'stamps/s2': { stamp: SEAL, imageData: PNG },
    'stamp-impressions': list([{ id: 'i1', number: 'STI-1', text: 'APPROVED', page: null, appliedBy: 'Ed', appliedAt: AT, status: 'Valid' }, { id: 'i2', number: 'STI-2', text: 'VOID', page: 1, appliedBy: 'Ed', appliedAt: AT, status: 'Revoked' }]),
    documents: list([{ id: 'd1', code: 'DOC-1', title: 'Contract', fileName: 'Contract.pdf', size: 10, status: 'Active' }, { id: 'd2', code: 'DOC-2', title: 'Old', fileName: 'Old.zip', size: 10, status: 'Archived' }])
  };
  const one = /^(?:signing|approval)-requests\/([ra]\d)$/.exec(path);
  if (one) return details(one[1]!, mine);
  if (!(path in fixed)) throw new Error(`No answer for ${path}`);
  return fixed[path];
}

describe('Signature Engine conversion', () => {
  it('says how long, who and what happened', () => {
    expect([null, 0.5, 4.2, 60].map(hoursLabel)).toEqual(['–', '30 min', '4.2 Hours', '2.5 Days']);
    expect(principalOf('Role:QA: site')).toEqual({ type: 'Role', principal: 'QA: site' });
    expect([historyText({ at: AT, by: 'Ed', action: 'SentBack', remark: 'Ann: no' }), historyText({ at: AT, by: 'Ed', action: 'Other', remark: null })]).toEqual(['Sent back by Ann: no', 'Other by Ed']);
    expect(copyName('AMC Agreement (2).pdf', 'signed')).toBe('AMC_Agreement_2__signed.pdf');
  });

  it('keeps what the stamp editor does not show', () => {
    const d = stampFromApi({ stamp: STAMP });
    expect(stampToApi(d)).toEqual(jasmine.objectContaining({ subText: 'Site 4', shape: 'Rounded', type: 'Approval', allowedUsers: ['ann'], allowedRoles: ['QA'], borderStyle: 'Double', borderColor: '#15803D' }));
    expect(stampToApi({ ...d, includeDate: false, category: 'Review' })).toEqual(jasmine.objectContaining({ subText: null, type: null }));
  });
});

describe('Signature Engine pages', () => {
  const env = environment as { dataMode: 'mock' | 'api' };
  const before = env.dataMode;
  const API = 'api/signature-engine/';
  let http: HttpTestingController;
  const isFile = (r: { responseType: string }) => r.responseType === 'blob';
  const expectCall = (method: string, path: string): TestRequest => http.expectOne((r) => r.method === method && r.url.endsWith(API + path));

  function settle(fixture: ComponentFixture<unknown>, full = true): void {
    for (let i = 0; i < 6; i++) {
      fixture.detectChanges();
      http.match((r) => r.method === 'GET' && !isFile(r)).filter((r) => !r.cancelled).forEach((r) => r.flush(structuredClone(answer(r.request.url.split(/api\/[a-z]+-engine\//)[1]!, full)) as object));
    }
    fixture.detectChanges();
  }
  function start(mode: 'mock' | 'api', id?: string): void {
    env.dataMode = mode;
    mine = true;
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: new Map(id ? [['id', id]] : []) } } }]
    });
    http = TestBed.inject(HttpTestingController);
  }
  function open<T>(page: Type<T>, full = true): ComponentFixture<T> {
    const fixture = TestBed.createComponent(page);
    settle(fixture, full);
    return fixture;
  }
  const files = () => http.match(isFile).filter((r) => !r.cancelled);
  // eslint-disable-next-line @typescript-eslint/no-explicit-any -- reaches the pages' protected members
  const of = (fixture: ComponentFixture<unknown>): any => fixture.componentInstance;
  const text = (fixture: ComponentFixture<unknown>): string => ((fixture.nativeElement as HTMLElement).textContent ?? '').replace(/\s+/g, ' ');
  const kpis = (fixture: ComponentFixture<unknown>): string[] => [...(fixture.nativeElement as HTMLElement).querySelectorAll('.kpi-value')].map((e) => e.textContent!.trim());
  const toast = (): string => TestBed.inject(Toast).message() ?? '';
  const refuse = (call: TestRequest, message: string, status = 409) => call.flush({ message }, { status, statusText: 'x' });
  afterEach(() => { env.dataMode = before; files(); http.verify(); });

  const PAGES: [Type<unknown>, (p: any) => (() => void)[]][] = [ // eslint-disable-line @typescript-eslint/no-explicit-any
    [DigitalSignaturePage, (p) => [() => p.openNew(), () => p.create(true), () => p.drawerOpen.set(false), ...['r2', 'r3', 'r4'].map((id) => () => { if (p.requests().length > 2 && p.api) p.select(id); }),
      () => { if (p.requests().length) { p.historyOpen.set(true); p.confirmCancel.set(true); p.declining.set(true); } }]],
    [ApprovalPage, (p) => [() => p.openNew(), () => p.create(), () => p.drawerOpen.set(false), ...['a2', 'a3', 'a4'].map((id) => () => { if (p.api && p.requests().length) p.select(id); })]],
    [StampPage, (p) => [() => p.createNew(), () => p.set('type', 'image'), () => p.save(), () => { if (p.api && p.stamps().length) { p.select('s2'); p.chooseDoc('d1'); } }]]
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
          if (mode === 'api') expect(text(fixture)).not.toMatch(/3,428|Aarav|Neha|Vikram|National PASS|eIDAS|AMC_Agreement|undefined|NaN|null|\[object/);
          files().forEach((r) => r.flush(new Blob(['x'])));
        };
        check();
        for (const step of steps(p)) { step(); check(); }
        for (const t of ['templates', 'signers', 'workflows', 'certs', 'compliance', main]) { p.tab.set(t); check(); }
      });
    }
  }

  it('shows only the figures of the server', () => {
    start('api');
    expect(kpis(open(DigitalSignaturePage))).toEqual(['9', '4', '2', '2', '2.5 Days']);
    expect(kpis(open(ApprovalPage))).toEqual(['8', '5', '1', '2', '4.2 Hours']);
    expect(kpis(open(StampPage))).toEqual(['2', '1', '3', '2', jasmine.stringMatching(/^20 Dec 2026/) as unknown as string]);
  });

  it('signs, declines with a reason, reminds and cancels', () => {
    start('api');
    const fixture = open(DigitalSignaturePage);
    const p = of(fixture);
    expect([p.req().no, p.req().hash, p.req().signers[1].email]).toEqual(['DSR-r1', '', 'Any member of the role']);
    p.sign(0);
    p.sign(0);  // still saving: not sent twice
    expectCall('POST', 'signing-requests/r1/sign').flush({});
    expect(toast()).toBe('You signed DSR-r1');
    settle(fixture);
    p.declining.set(true);
    p.decline();
    http.expectNone((r) => r.method === 'POST');
    p.reason.set('Wrong site');
    p.decline();
    const call = expectCall('POST', 'signing-requests/r1/decline');
    expect(call.request.body).toEqual({ reason: 'Wrong site' });
    refuse(call, 'Not your turn');
    expect([p.declining(), p.reason(), toast()]).toEqual([true, 'Wrong site', 'Not your turn']);
    settle(fixture);
    p.sendForSignature();
    refuse(expectCall('POST', 'signing-requests/r1/remind'), 'Signers were asked less than an hour ago');
    settle(fixture);
    p.cancelRequest();
    settle(fixture);
    expect(text(fixture)).toContain('Cancel DSR-r1? Nobody can sign it any more.');
    p.doCancel();
    expectCall('POST', 'signing-requests/r1/void').flush({});
    settle(fixture);

    // Someone else's turn: no Sign button
    mine = false;
    p.select('r1');
    settle(fixture);
    expect([...(fixture.nativeElement as HTMLElement).querySelectorAll('button')].filter((b) => b.textContent!.trim() === 'Sign').length).toBe(0);
  });

  it('sends or deletes a draft, and previews and downloads the signed copy', () => {
    start('api', 'r2');
    const fixture = open(DigitalSignaturePage);
    const p = of(fixture);
    expect([p.req().no, p.req().status]).toEqual(['DSR-r2', 'Draft']);
    p.sendForSignature();
    expectCall('POST', 'signing-requests/r2/send').flush({});
    settle(fixture);
    p.cancelRequest();
    p.doCancel();
    expectCall('DELETE', 'signing-requests/r2').flush(null);
    settle(fixture);
    expect([toast(), p.selectedId()]).toEqual(['Draft DSR-r2 deleted', 'r1']);
    p.select('r3');
    settle(fixture);
    const preview = files();
    expect(preview.map((r) => [r.request.url.split(API)[1], r.request.params.get('inline')])).toEqual([['signing-requests/r3/signed-copy', 'true']]);
    preview[0]!.flush(new Blob(['x']));
    expect([p.req().signers.map((s: { status: string }) => s.status), p.req().audit.length]).toEqual([['Signed', 'Signed'], 2]);
    const clicked = spyOn(HTMLAnchorElement.prototype, 'click');
    p.downloadSigned();
    files()[0]!.flush(new Blob(['x']));
    expect([clicked.calls.count(), toast()]).toEqual([1, 'Contract_signed.pdf downloaded']);
  });

  it('starts a signing request with people and a stored file', () => {
    start('api');
    const fixture = open(DigitalSignaturePage);
    const p = of(fixture);
    p.openNew();
    settle(fixture);
    p.setModule('Asset360');
    expect(p.workflows()).toEqual(['Contract', 'Any']);
    p.setForm('workflow', 'Contract');
    expect([p.part(0), p.part(1)]).toEqual(['Provider', 'Signer']);
    p.setForm('title', ' AMC ');
    p.setDocument('d1');
    p.setSigner(0, 'email', 'User:bob');
    p.create(true);
    http.expectNone((r) => r.method === 'POST');
    settle(fixture);
    expect(text(fixture)).toContain('Choose who signs');
    p.setSigner(1, 'email', 'Role:Manager');
    p.create(true);
    const call = expectCall('POST', 'signing-requests');
    expect(call.request.body).toEqual({
      title: 'AMC', module: 'Asset360', workflow: 'Contract', documentId: 'd1', document: 'Contract', relatedRecord: null, send: true,
      signers: [{ type: 'User', principal: 'bob' }, { type: 'Role', principal: 'Manager' }]
    });
    refuse(call, 'No workflow');
    settle(fixture);
    expect([p.drawerOpen(), p.form().title]).toEqual([true, ' AMC ']);
    p.setModule('Inventory');
    expect(p.form().workflow).toBe('');
    p.create(false);
    expectCall('POST', 'signing-requests').flush({ request: { id: 'r7', number: 'DSR-7' } });
    settle(fixture);
    expect([p.drawerOpen(), p.req().id, toast()]).toEqual([false, 'r7', 'DSR-7 saved as draft']);
  });

  it('decides approvals only on the turn, and resubmits', () => {
    start('api');
    const fixture = open(ApprovalPage);
    const p = of(fixture);
    expect(p.req().steps.map((s: { label: string; state: string }) => `${s.label} ${s.state}`)).toEqual(['Submitted done', 'Provider current', 'Approval todo', 'Completed todo']);
    p.startDecision('back');
    p.confirmDecision();
    http.expectNone((r) => r.method === 'POST');
    p.comment.set('Add the budget');
    p.confirmDecision();
    const back = expectCall('POST', 'approval-requests/a1/send-back');
    expect(back.request.body).toEqual({ comment: 'Add the budget' });
    refuse(back, 'Changed meanwhile');
    settle(fixture);
    expect(p.decision()).toBe('back');
    p.approve();
    expectCall('POST', 'approval-requests/a1/approve').flush({});
    expect(toast()).toBe('APR-a1 approved');
    settle(fixture);
    mine = false;
    p.select('a1');
    settle(fixture);
    expect(text(fixture)).toContain('Waiting for Ann to decide.');
    p.select('a2');
    settle(fixture);
    expect([p.req().comment, p.req().steps[1].note]).toEqual(['Add the budget', 'Returned']);
    p.resubmit();
    expectCall('POST', 'approval-requests/a2/resubmit').flush({});
    settle(fixture);
    p.select('a4');
    settle(fixture);
    expect(text(fixture)).toContain('Rejected by Ann on 20 Dec 2026');
    p.select('a3');
    settle(fixture);
    expect([p.req().approver, p.req().stamped, files().map((r) => r.request.url.split(API)[1])]).toEqual(['Bob', true, ['approval-requests/a3/signed-copy']]);
  });

  it('pages and searches approvals on the server, and submits one', () => {
    start('api');
    const fixture = open(ApprovalPage);
    const p = of(fixture);
    p.setStatus('Sent Back');
    p.setQuery(' plan ');
    const calls = http.match((r) => r.url.endsWith(API + 'approval-requests'));
    expect(['search', 'status', 'page', 'pageSize'].map((k) => calls.at(-1)!.request.params.get(k))).toEqual(['plan', 'Sent Back', '1', '6']);
    calls.at(-1)!.flush({ items: [APPROVALS[1]], total: 9, page: 1, pages: 2 });
    calls[0]!.flush({ items: [], total: 0, page: 1, pages: 0 });  // the older answer comes late and is dropped
    expect([p.pageRows().length, p.pageCount(), p.rangeLabel()]).toEqual([1, 2, 'Showing 1 – 6 of 9']);
    p.openNew();
    settle(fixture);
    p.setModule('Asset360');
    p.setDocument('d1');
    p.setForm('workflow', 'Any');
    p.setForm('approver', 'Role:Manager');
    p.setForm('due', '2027-01-05T10:00');
    p.create();
    const call = expectCall('POST', 'approval-requests');
    expect(call.request.body).toEqual({ title: 'Contract.pdf', module: 'Asset360', workflow: 'Any', approver: 'Manager', approverType: 'Role', dueDate: new Date('2027-01-05T10:00').toISOString(), documentId: 'd1' });
    call.flush({ request: { id: 'a9', number: 'APR-9' } });
    settle(fixture);
    expect([p.drawerOpen(), p.req().id, toast()]).toEqual([false, 'a9', 'APR-9 submitted to Manager']);
  });

  it('saves stamps without losing what is typed or hidden', () => {
    start('api');
    const fixture = open(StampPage);
    const p = of(fixture);
    expect([p.draft().name, p.changed(), p.fonts(), p.fontSizes()]).toEqual(['Approved', false, ['Arial', 'Verdana'], [12, 15, 28]]);
    p.setName('Checked');
    expect(p.changed()).toBe(true);
    p.applyStamp();
    expect(toast()).toBe('Choose the document to stamp');
    p.save();
    const put = expectCall('PUT', 'stamps/s1');
    expect(put.request.body).toEqual(jasmine.objectContaining({ name: 'Checked', text: 'APPROVED', subText: 'Site 4', allowedUsers: ['ann'] }));
    refuse(put, 'No');
    settle(fixture);
    expect(p.draft().name).toBe('Checked');
    p.cancel();
    expect(p.draft().name).toBe('Approved');
    p.createNew();
    p.setName('Seen');
    p.set('type', 'image');
    p.save();
    http.expectNone((r) => r.method === 'POST');
    p.set('image', PNG);
    p.save();
    const post = expectCall('POST', 'stamps');
    expect(post.request.body).toEqual(jasmine.objectContaining({ name: 'Seen', text: 'SEEN', stampType: 'Image', imageData: PNG }));
    post.flush({ ...STAMP, id: 's1', name: 'Seen' });
    settle(fixture);
    expect([p.selectedId(), toast()]).toEqual(['s1', 'Stamp Seen created']);
    p.duplicate('s2');
    settle(fixture);
    const copy = expectCall('POST', 'stamps');
    expect(copy.request.body).toEqual(jasmine.objectContaining({ name: 'Seal COPY', imageData: PNG }));
    refuse(copy, 'No');
    settle(fixture);
    p.toggleMenu('s1');
    p.remove('s1');
    http.expectNone((r) => r.method === 'POST');
    p.remove('s1');
    const bulk = expectCall('POST', 'stamps/bulk');
    expect(bulk.request.body).toEqual({ ids: ['s1'], action: 'Delete' });
    bulk.flush({ done: [], failed: [{ error: 'Shared stamps are changed by an administrator' }] });
    expect(toast()).toBe('Shared stamps are changed by an administrator');
    settle(fixture);
  });

  it('stamps a chosen document and shows the stamped copy', () => {
    start('api');
    const fixture = open(StampPage);
    const p = of(fixture);
    expect(p.store.documents().length).toBe(1);
    p.chooseDoc('d1');
    settle(fixture);
    expect(p.impressions().map((i: { id: string }) => i.id)).toEqual(['i1']);
    expect(files().at(-1)!.request.urlWithParams).toContain('stamps/stamped-copy?documentId=d1&n=1');
    p.docPage.set(2);
    p.applyStamp();
    const call = expectCall('POST', 'stamps/apply');
    expect(call.request.body).toEqual({ stampId: 's1', documentId: 'd1', page: 2 });
    call.flush({});
    expect(toast()).toBe('Approved applied to Contract.pdf (page 2)');
    settle(fixture);
  });

  function extra(tab: string): ComponentFixture<unknown> {
    @Component({ standalone: true, imports: [SignatureExtra], template: '<sps-signature-extra [tab]="tab()" />' })
    class Host { tab = signal(tab); }
    return open(Host);
  }
  const inner = (fixture: ComponentFixture<unknown>): any => fixture.debugElement.children[0]!.componentInstance; // eslint-disable-line @typescript-eslint/no-explicit-any

  it('adds a template and starts a request from one', () => {
    start('api');
    const fixture = extra('templates');
    const p = inner(fixture);
    p.saveTemplate();
    http.expectNone((r) => r.method === 'POST');
    p.setTpl({ name: 'Permit', module: 'Asset360', documentName: 'Permit to Work', fields: '4', workflowId: 'w1' });
    p.addTplSigner('User:ann');
    expect(p.tplPeople().users.map((u: { key: string }) => u.key)).toEqual(['bob']);
    p.saveTemplate();
    const post = expectCall('POST', 'templates');
    expect(post.request.body).toEqual({ name: 'Permit', documentType: '', module: 'Asset360', workflowId: 'w1', documentName: 'Permit to Work', fields: 4, signers: [{ type: 'User', principal: 'ann' }] });
    refuse(post, 'Taken');
    settle(fixture);
    expect(p.tpl().name).toBe('Permit');
    const go = spyOn(TestBed.inject(Router), 'navigateByUrl').and.resolveTo(true);
    p.useApiTemplate(p.apiTemplates()[0]);
    expectCall('POST', 'templates/t1/use').flush({ request: { id: 'r2', number: 'DSR-2' } });
    expect([go.calls.count(), p.store.openRequest()]).toEqual([1, 'r2']);
    const page = open(DigitalSignaturePage);
    expect([of(page).req().no, p.store.openRequest()]).toEqual(['DSR-r2', null]);
    p.deleteTemplate(p.apiTemplates()[0]);
    p.deleteTemplate(p.apiTemplates()[0]);
    expectCall('DELETE', 'templates/t1').flush(null);
    settle(fixture);
  });

  it('keeps signers, workflows and settings on the server', () => {
    start('api');
    let fixture = extra('signers');
    let p = inner(fixture);
    p.verifyApi(p.signerRows()[0]);
    const verify = expectCall('POST', 'signers/verify');
    expect(verify.request.body).toEqual({ name: 'Ann', email: 'ann@x.test', role: null });
    refuse(verify, 'Somebody else has to check your identity', 403);
    settle(fixture);
    p.signerDraft.set({ name: 'Max', email: 'max@x.test', organisation: '', role: '' });
    p.addSigner();
    expectCall('POST', 'signers').flush({});
    expect(toast()).toBe('Max added');
    settle(fixture);

    fixture = extra('workflows');
    p = inner(fixture);
    const box = (fixture.nativeElement as HTMLElement).querySelector<HTMLInputElement>('input[type=checkbox]')!;
    box.click();
    const put = expectCall('PUT', 'workflows/w1');
    expect(put.request.body).toEqual({ status: 'Inactive' });
    refuse(put, 'No');
    settle(fixture);
    expect(box.checked).toBe(true);
    p.setFlow({ name: 'Handover', steps: 'Issuer, , Receiver', mode: 'Parallel' });
    p.saveFlow();
    const post = expectCall('POST', 'workflows');
    expect(post.request.body).toEqual({ name: 'Handover', kind: 'Signing', mode: 'Parallel', dueDays: null, steps: [{ label: 'Issuer' }, { label: 'Receiver' }] });
    post.flush({});
    settle(fixture);

    fixture = extra('compliance');
    p = inner(fixture);
    expect(text(fixture)).toContain('Reminders and expiry start once these settings are saved.');
    p.setSetting('expiryDays', 20);
    p.saveSettings();
    const save = expectCall('PUT', 'settings');
    expect(save.request.body).toEqual({ retentionYears: 10, expiryDays: 20, reminderDays: 2, auditCertificate: true });
    save.flush({ ...SETTINGS, expiryDays: 20, saved: true });
    settle(fixture);
    p.setSetting('expiryDays', 3);
    p.cancelSettings();
    expect(p.settings().expiryDays).toBe(20);
    expect(text(fixture)).not.toContain('Reminders and expiry start once');
  });
});
