import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component, Type, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { environment } from 'shared-ui';
import { Toast } from '../../kit/toast';
import { AccessControlPage } from './access-control/access-control';
import { ApiDocument, actionLabel, failedText, fieldApplies, previewType, settingsFromApi, settingsToApi } from './document-engine-api';
import { DocEngineStore, MetaField } from './document-engine-common';
import { DocEngineExtras } from './document-engine-extras';
import { DocPreview } from './document-engine-parts';
import { DocumentStoragePage } from './document-storage/document-storage';
import { LinkToRecordsPage } from './link-to-records/link-to-records';
import { VersionControlPage } from './version-control/version-control';

const AT = '2026-12-20T08:30:00Z';
const doc = (over: Partial<ApiDocument> = {}): ApiDocument => ({
  id: 'd1', code: 'DOC-1', title: 'Pump Manual', tags: ['Pump'], fileName: 'Pump Manual.zip', size: 2048, status: 'Active', owner: 'Ed', expired: false, checkedOutBy: null, linkCount: 1,
  updatedAt: AT, myLevel: 'Manage', documentType: 'Manual', folderId: 'f2', folderPath: 'Org / SOPs', currentVersionLabel: 'v1.1', approvalStatus: 'Approved', createdAt: AT, createdBy: 'Ed', ...over
});
const DOCS = [doc(), doc({ id: 'd2', code: 'DOC-2', fileName: 'Plan.zip', status: 'Draft', linkCount: 0, size: 5, createdAt: '2026-12-21T08:30:00Z', folderId: null, folderPath: null, documentType: null })];
const version = (number: number, over = {}) => ({
  number, displayLabel: `v1.${number - 1}`, fileName: 'Pump Manual.zip', size: 2048, uploadedAt: AT, uploadedBy: 'Ed', changeSummary: `Change ${number}`, comment: null, added: [`A${number}`], removed: [],
  modified: [], effectiveApproval: 'Approved', archived: false, ...over
});
const details = (id: string) => ({
  summary: DOCS.find((d) => d.id === id) ?? doc(), description: 'About pumps', metadata: [{ fieldId: 'm1', name: 'Serial', value: 'SN-7' }],
  details: { pages: null, owner: 'Operations', currentVersion: 'v1.1', effectiveDate: '2026-12-01T00:00:00Z', nextReviewDate: null, approvalStatus: 'Approved' },
  versions: [version(3, { effectiveApproval: 'Pending' }), version(2), version(1, { archived: true })]
});
const SETTINGS = {
  provider: 'Built-in store (database)', maxFileSizeMb: 50, maxFileSizeLimitMb: 100, fileTypes: ['PDF', 'ZIP'], availableFileTypes: ['PDF', 'ZIP', 'PNG'], maxFilesPerUpload: 2, keepHistory: true,
  approvalRequired: true, virusScanAvailable: false, textRecognitionAvailable: false, defaultRetentionYears: 0, canEdit: true
};
const GROUP = {
  id: 'g1', name: 'Technicians', description: null, status: 'Active', members: [{ type: 'User', principal: 'ann', name: 'Ann' }],
  permissions: [{ scope: 'all', actions: ['View'] }, { scope: 'f2', actions: ['View', 'Edit'] }]
};
const POLICY = { id: 'p1', name: 'SOPs', description: null, groupId: 'g1', status: 'Active', scopeType: 'Folder / Document Type', scopes: [{ type: 'Folder', value: 'f2', label: 'SOPs' }], permissions: ['View', 'Upload'] };

/** What the server answers to GET; empty: a client that has nothing yet */
function answer(path: string, full: boolean, id: string | null): unknown {
  const list = (rows: unknown[]) => (full ? rows : []);
  const fixed: Record<string, unknown> = {
    documents: list(DOCS),
    'documents/summary': full
      ? { totalDocuments: 2, totalVersions: 4, activePolicies: 1, storageUsed: '2 KB', storageQuota: '2 TB', storageUsedPercent: 0.1, fileTypes: 1 }
      : { totalDocuments: 0, totalVersions: 0, activePolicies: 0, storageUsed: '0 bytes', storageQuota: '2 TB', storageUsedPercent: 0, fileTypes: 0 },
    'documents/options': { documentTypes: ['Manual', 'Policy'] },
    folders: {
      folders: list([{ id: 'f1', name: 'Org', status: 'Active', totalDocuments: 1, children: [
        { id: 'f2', name: 'SOPs', status: 'Active', totalDocuments: 1, children: [] }, { id: 'f3', name: 'Old', status: 'Inactive', totalDocuments: 0, children: [] }] }])
    },
    'metadata/fields': list([{ id: 'm1', name: 'Serial', type: 'Text', required: true, indexed: true, usedIn: 'Manual' }, { id: 'm2', name: 'Cost', type: 'Number', required: false, indexed: false, usedIn: 'All' }]),
    'metadata/index': full ? { total: 2, indexed: 1, lastIndexedAt: AT } : { total: 0, indexed: 0, lastIndexedAt: null },
    retention: list([{ id: 'r1', name: 'Contracts', documentType: 'Contract', years: 7, after: 'Archive', legalHold: true, status: 'Active' }]),
    'retention/summary': { archived: full ? 3 : 0, dueToArchive: full ? 2 : 0, dueToDelete: full ? 1 : 0, dueForReview: 0, archiveWithin30Days: full ? 4 : 0, held: 0, skipped: 0 },
    audit: { items: list([{ id: 'a1', at: AT, by: 'Ed', action: 'VersionAdded', subject: 'Plan.zip', documentCode: 'DOC-2', detail: null }]), limited: full },
    settings: SETTINGS,
    'version-control/summary': full
      ? { totalDocuments: 2, documentsWithVersions: 1, totalVersions: 4, latestUpdate: AT, compliancePercent: 50 } : { totalDocuments: 0, documentsWithVersions: 0, totalVersions: 0, latestUpdate: null, compliancePercent: null },
    'links/modules': [{ label: 'Asset360 – Assets', module: 'Asset360', recordType: 'Asset' }, { label: 'Maintenance – Work Orders', module: 'Maintenance', recordType: 'Work Order' }],
    'links/summary': { totalLinkedDocuments: full ? 1 : 0, businessRecordsLinked: full ? 1 : 0, modulesCovered: full ? 1 : 0, linkCompliancePercent: 100 },
    'links/records': list([{ module: 'Asset360', recordType: 'Asset', recordId: 'x1', reference: 'AST-1', title: 'Pump', category: 'Pumps', location: null }]),
    links: { documents: list([{ link: { id: 'l1', linkedAt: AT, linkedBy: 'Ed', status: null }, document: doc(), linkedFrom: 'Assets', status: 'Active' }]), hidden: full ? 1 : 0 },
    'links/history': list([{ action: 'Linked', by: 'Ed', at: AT, subject: 'Pump Manual.zip', documentCode: 'DOC-1', detail: null }]),
    'links/related': list([
      { module: 'Maintenance', recordType: 'Work Order', recordId: 'w1', reference: 'WO-1', title: 'Service', status: 'Open', sharedDocuments: [{ title: 'Pump Manual' }] },
      { module: 'Elsewhere', recordType: 'Thing', recordId: 't1', reference: null, title: null, status: null, sharedDocuments: [{ title: 'a' }, { title: 'b' }] }]),
    'access/options': {
      permissions: [{ key: 'View', label: 'View / Read' }, { key: 'Upload', label: 'Upload' }, { key: 'Edit', label: 'Edit / Update' }],
      scopes: [{ scope: 'all', name: 'All Documents', path: 'All Documents' }, ...list([{ scope: 'f2', name: 'SOPs', path: 'Org / SOPs' }]) as object[]], documentTypes: ['Manual'], tags: list(['Pump']), modules: ['Asset360']
    },
    'access/people': { users: list([{ key: 'ann', name: 'Ann', role: 'Technician' }, { key: 'bob', name: 'Bob', role: 'Manager' }]), roles: list(['Manager', 'Technician']) },
    'access/summary': { users: full ? 1 : 0, policies: full ? 1 : 0, controlledFolders: full ? 1 : 0, compliantAccessPercent: full ? 100 : null },
    policies: list([POLICY])
  };
  if (path === 'groups') return { items: list([{ id: 'g1', groupName: 'Technicians', users: 1, status: 'Active', description: null }, { id: 'g2', groupName: 'Office', users: 0, status: 'Inactive', description: 'x' }]), page: 1, pages: 1 };
  if (/^groups\/g\d$/.test(path)) return { group: { ...GROUP, id: path.slice(7), ...(path.endsWith('g2') ? { name: 'Office', members: [], permissions: [{ scope: 'all', actions: ['View', 'Upload'] }] } : {}) } };
  if (/^documents\/d\d\/versions\/next$/.test(path)) return { minor: 'v1.4', major: 'v2.0' };
  if (/^documents\/d\d$/.test(path)) return details(path.slice(10));
  if (!(path in fixed)) throw new Error(`No answer for ${path} ${id ?? ''}`);
  return fixed[path];
}

describe('Document Engine conversion', () => {
  it('names actions, and knows what can be shown in the page', () => {
    expect(['VersionAdded', 'DetailsChanged', 'Viewed'].map(actionLabel)).toEqual(['New Version', 'Details Changed', 'Viewed']);
    expect(['a.PDF', 'a.jpeg', 'a.svg', 'a.html', 'a'].map(previewType)).toEqual(['application/pdf', 'image/jpeg', null, null, null]);
    expect([failedText([]), failedText([{ fileName: 'a', error: 'no' }, { error: 'x' }])]).toEqual(['', 'a: no (and 1 more)']);
  });

  it('knows which fields a document has', () => {
    const f = (modules: string) => ({ name: 'x', type: 'Text', required: true, indexed: true, modules }) as MetaField;
    expect([fieldApplies(f('All'), '', ''), fieldApplies(f('hr, Contract'), 'Org / HR', ''), fieldApplies(f('Contract'), 'Org', 'contract'), fieldApplies(f('HR'), 'Org / SOPs', 'Manual')]).toEqual([true, true, true, false]);
  });

  it('takes settings there and back', () => {
    expect(settingsFromApi({ ...SETTINGS, defaultRetentionYears: 1 }).defaultRetention).toBe('1 year');
    expect(settingsToApi(settingsFromApi(SETTINGS))).toEqual({ maxFileSizeMb: 50, fileTypes: ['PDF', 'ZIP'], keepHistory: true, approvalRequired: true, defaultRetentionYears: 0 });
  });
});

describe('Document Engine pages', () => {
  const env = environment as { dataMode: 'mock' | 'api' };
  const before = env.dataMode;
  const API = 'api/document-engine/';
  let http: HttpTestingController;
  const isDownload = (url: string) => url.endsWith('/download');
  const expectCall = (method: string, path: string): TestRequest => http.expectOne((r) => r.method === method && r.url.endsWith(API + path));

  function settle(fixture: ComponentFixture<unknown>, full = true): void {
    for (let i = 0; i < 6; i++) {
      fixture.detectChanges();
      http.match((r) => r.method === 'GET' && !isDownload(r.url)).filter((r) => !r.cancelled)
        .forEach((r) => r.flush(structuredClone(answer(r.request.url.split(API)[1]!, full, r.request.params.get('folderId'))) as object));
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
  const text = (fixture: ComponentFixture<unknown>): string => ((fixture.nativeElement as HTMLElement).textContent ?? '').replace(/\s+/g, ' ');
  const kpis = (fixture: ComponentFixture<unknown>): string[] => [...(fixture.nativeElement as HTMLElement).querySelectorAll('.kpi-value')].map((e) => e.textContent!.trim());
  const toast = (): string => TestBed.inject(Toast).message() ?? '';
  const files = (...names: string[]): FileList => {
    const data = new DataTransfer();
    names.forEach((n) => data.items.add(new File(['abc'], n)));
    return data.files;
  };
  const refuse = (call: TestRequest, message: string, status = 409) => call.flush({ message }, { status, statusText: 'x' });
  afterEach(() => { env.dataMode = before; http.verify(); });

  const PAGES: [Type<unknown>, (p: any) => (() => void)[]][] = [ // eslint-disable-line @typescript-eslint/no-explicit-any
    [DocumentStoragePage, (p) => [() => p.mode.set('grid'), () => p.openUpload(), () => p.saveUpload(), () => { if (p.docs()[0]) p.openDoc(p.docs()[0]); }]],
    [VersionControlPage, (p) => [() => { if (p.docs()[0]) { p.openMenu(p.latest(), new Event('x')); p.openPreview(p.history()[0]); } }, () => { if (p.docs()[0]) p.openDrawer('upload'); }, () => { if (p.docs()[0]) p.openDetails(); }]],
    [LinkToRecordsPage, (p) => [() => p.tab.set('history'), () => p.tab.set('related'), () => p.linkDocuments()]],
    [AccessControlPage, (p) => [() => p.openGroupDrawer(), () => p.addingScope.set(true), () => ['module', 'group', 'metadata'].forEach((k) => p.setScopeKind(k)), () => p.savePolicy()]]
  ];
  for (const [page, steps] of PAGES) {
    for (const [mode, full] of [['mock', true], ['api', true], ['api', false]] as const) {
      it(`${page.name} shows every tab (${mode}${mode === 'api' ? (full ? ', full' : ', empty') : ''})`, () => {
        start(mode);
        const fixture = open(page, full);
        const p = of(fixture);
        const check = () => {
          settle(fixture, full);
          expect(text(fixture).length).toBeGreaterThan(100);
          if (mode === 'api') expect(text(fixture)).not.toMatch(/12,680|HR_Policy|Azure|AST-0002|System Administrators|Aarav|undefined|NaN|null|\[object/);
          http.match((r) => isDownload(r.url)).forEach((r) => { if (!r.cancelled) r.flush(new Blob(['x'])); });
        };
        check();
        for (const step of steps(p)) { step(); check(); }
        for (const v of ['metadata', 'retention', 'audit', 'settings', 'main']) { p.view.set(v); check(); }
      });
    }
  }

  it('shows only the figures of the server', () => {
    start('api');
    expect(kpis(open(DocumentStoragePage))).toEqual(['2', '2 KB / 2 TB', '1', '4', '1']);
    expect(kpis(open(VersionControlPage))).toEqual(['2', '1', '4', jasmine.stringMatching(/^20 Dec 2026/), '50%'] as unknown as string[]);
    expect(kpis(open(LinkToRecordsPage))).toEqual(['1', '1', '1', '100%']);
    expect(kpis(open(AccessControlPage))).toEqual(['1', '2', '1', '1', '100%']);
    expect(kpis(open(AccessControlPage, false))).toEqual(['0', '0', '0', '0', '–']);
  });

  it('uploads files with their metadata and keeps the refused ones', () => {
    start('api');
    const fixture = open(DocumentStoragePage);
    const p = of(fixture);
    expect(p.leafFolders().map((f: { label: string }) => f.label)).toEqual(['Org', 'Org / SOPs']);
    p.openUpload();
    p.addFiles(files('a.zip', 'b.zip', 'c.exe'));
    p.patchForm({ folder: 'f2', docType: 'Manual', tags: 'x' });
    expect(p.filesError()).toBe('At most 2 files at a time');
    p.removeFile('b.zip');
    expect(p.filesError()).toContain('c.exe');
    p.removeFile('c.exe');
    p.addFiles(files('b.zip'));
    p.saveUpload();
    settle(fixture);
    expect(text(fixture)).toContain('Serial is required');
    p.meta.set({ Serial: 'SN-1' });
    p.saveUpload();
    const call = expectCall('POST', 'documents/upload');
    const body = call.request.body as FormData;
    expect([body.getAll('Files').length, body.get('FolderId'), body.get('Metadata.Serial'), body.get('Metadata.Cost'), body.get('DocumentType')]).toEqual([2, 'f2', 'SN-1', '', 'Manual']);
    p.saveUpload();  // still saving: not sent twice
    call.flush({ uploaded: [doc()], failed: [{ fileName: 'b.zip', error: 'Too large' }] });
    settle(fixture);
    expect([p.uploadOpen(), p.picked().map((f: File) => f.name), toast(), p.selectedFolder()]).toEqual([true, ['b.zip'], '1 document uploaded to Org / SOPs; b.zip: Too large', 'f2']);
    p.saveUpload();
    expectCall('POST', 'documents/upload').flush({ uploaded: [], failed: [{ fileName: 'b.zip', error: 'Too large' }] }, { status: 400, statusText: 'x' });
    settle(fixture);
    expect([p.uploadOpen(), toast()]).toEqual([true, 'b.zip: Too large']);
  });

  it('publishes, archives, deletes with unlinking, and downloads a ZIP', () => {
    start('api');
    const fixture = open(DocumentStoragePage);
    const p = of(fixture);
    expect(p.filtered().map((d: { id: string }) => d.id)).toEqual(['d2', 'd1']);
    p.setStatus(['d2'], 'Active');
    expectCall('POST', 'documents/d2/reactivate').flush({});
    expect(toast()).toBe('Plan.zip published');
    settle(fixture);
    p.setStatus(['d1', 'd2'], 'Archived');
    refuse(expectCall('POST', 'documents/d1/archive'), 'Not yours');
    expectCall('POST', 'documents/d2/archive').flush({});
    expect(toast()).toBe('1 archived; 1 refused – Pump Manual.zip: Not yours');
    settle(fixture);
    p.askDelete(['d1']);
    settle(fixture);
    expect(text(fixture)).toContain('It is linked to business records and will be unlinked.');
    p.doDelete();
    const gone = expectCall('DELETE', 'documents/d1');
    expect(gone.request.params.get('unlink')).toBe('true');
    refuse(gone, 'Under legal hold');
    expect(toast()).toContain('Under legal hold');
    settle(fixture);
    const clicked = spyOn(HTMLAnchorElement.prototype, 'click');
    p.download(p.docs());
    const zip = expectCall('POST', 'documents/zip');
    expect(zip.request.body).toEqual({ ids: ['d1', 'd2'] });
    zip.flush(new Blob(['x']));
    expect([clicked.calls.count(), toast()]).toEqual([1, '2 documents downloaded as ZIP']);
  });

  it('works on versions by their number', () => {
    start('api');
    const fixture = open(VersionControlPage);
    const p = of(fixture);
    expect(p.doc().versions.map((v: { v: string; status: string }) => `${v.v} ${v.status}`)).toEqual(['v1.0 Archived', 'v1.1 Approved', 'v1.2 Pending']);
    p.restore('v1.0');
    expectCall('POST', 'documents/d1/versions/1/set-current').flush({});
    settle(fixture);
    p.restore('v1.2');
    const approve = expectCall('POST', 'documents/d1/versions/3/approve');
    expect(approve.request.body).toEqual({ setAsCurrent: true });
    refuse(approve, 'Ask an approver', 403);
    expect(toast()).toBe('Ask an approver');
    settle(fixture);
    p.deleteVersion('v1.0');
    expectCall('DELETE', 'documents/d1/versions/1').flush({});
    settle(fixture);

    p.openDrawer('upload');
    settle(fixture);
    expect([p.nextVersion(), p.form().status]).toEqual(['v1.4', 'Pending']);
    const input = document.createElement('input');
    input.type = 'file';
    input.files = files('new.zip');
    p.onFile({ target: input });
    p.patchForm({ summary: 'More', added: 'one\n\ntwo', bump: 'major' });
    p.saveVersion();
    const call = expectCall('POST', 'documents/d1/versions/new');
    const body = call.request.body as FormData;
    expect([body.getAll('Added'), body.get('VersionType'), body.get('Status'), body.get('SetAsCurrent'), (body.get('File') as File).name]).toEqual([['one', 'two'], 'Major', 'Pending', 'false', 'new.zip']);
    refuse(call, 'Checked out');
    settle(fixture);
    expect([p.drawer(), p.form().summary]).toEqual(['upload', 'More']);
    p.saveVersion();
    expectCall('POST', 'documents/d1/versions/new').flush({ version: version(4) });
    settle(fixture);
    expect([p.drawer(), toast()]).toEqual([null, 'v1.3 created']);
  });

  it('changes details with metadata, and follows the chosen document', () => {
    start('api');
    const fixture = open(VersionControlPage);
    const p = of(fixture);
    p.openDetails();
    p.patchDetails({ nextReview: '2027-12-01' });
    p.meta.set({ Serial: '' });
    p.saveDetails();
    http.expectNone((r) => r.method === 'PUT');
    p.meta.set({ Serial: 'SN-8' });
    p.saveDetails();
    const put = expectCall('PUT', 'documents/d1');
    expect(put.request.body).toEqual({ department: 'Operations', effectiveDate: '2026-12-01', nextReviewDate: '2027-12-01', description: 'About pumps', metadata: { Serial: 'SN-8', Cost: '' } });
    put.flush({});
    settle(fixture);
    expect(p.details()).toBeNull();
    p.selectDoc('d2');
    refuse(expectCall('GET', 'documents/d2'), 'Gone', 404);
    settle(fixture);
    expect([p.docs().length, text(fixture).includes('Gone')]).toEqual([0, true]);
    p.selectDoc('d1');
    settle(fixture);
    expect([p.doc().code, p.selectedV(), p.compareFrom()]).toEqual(['DOC-1', 'v1.1', 'v1.0']);
  });

  it('links files to the chosen record and changes its links', () => {
    start('api');
    const fixture = open(LinkToRecordsPage);
    const p = of(fixture);
    expect([p.record().no, p.recordLinks().length, p.recordEvents().length, p.related().map((r: { relation: string }) => r.relation)]).toEqual(['AST-1', 1, 1, ['Shares Pump Manual', 'Shares 2 documents']]);
    p.addFiles(files('a.zip', 'b.zip'));
    p.linkDocuments();
    http.expectNone((r) => r.method === 'POST');
    p.patchForm({ docType: 'Manual', tags: ['x', 'y'] });
    p.linkDocuments();
    const call = expectCall('POST', 'links/upload');
    const body = call.request.body as FormData;
    expect(['Module', 'RecordId', 'Reference', 'Title', 'Tags', 'LinkedFrom', 'Info.Category', 'Info.Location'].map((k) => body.get(k))).toEqual(['Asset360 – Assets', 'x1', 'AST-1', 'Pump', 'x,y', 'Assets', 'Pumps', null]);
    call.flush({ linked: [{ newVersion: 'v1.2', approvalStatus: 'Pending' }], failed: [{ fileName: 'b.zip', error: 'Same file' }] });
    expect([toast(), p.form().files.length]).toEqual(['AST-1: 1 updated to a new version (1 waiting for approval), b.zip: Same file', 1]);
    settle(fixture);
    p.setStatus('l1', 'Inactive');
    const put = expectCall('PUT', 'links/l1/status');
    expect(put.request.body).toEqual({ status: 'Inactive' });
    put.flush({});
    settle(fixture);
    p.unlink(['l1']);
    refuse(expectCall('DELETE', 'links/l1'), 'No');
    settle(fixture);
    expect([toast(), p.recordLinks().length]).toEqual(['0 unlinked; 1 refused – Pump Manual.zip: No', 1]);

    p.openRelated('t1');
    expect(toast()).toBe('t1 lives in another module and opens there');
    p.openRelated('w1');
    settle(fixture);
    expect([p.form().module, p.record().no, p.form().files.length]).toEqual(['Maintenance – Work Orders', 'WO-1', 1]);
    p.searchRecords(' pu ');
    const search = expectCall('GET', 'links/records');
    expect([search.request.params.get('search'), search.request.params.get('module')]).toEqual(['pu', 'Maintenance – Work Orders']);
    search.flush([]);
    expect(p.moduleRecords().map((r: { id: string }) => r.id)).toEqual(['w1']);
  });

  it('saves group permissions, members and copies', () => {
    start('api');
    const fixture = open(AccessControlPage);
    const p = of(fixture);
    expect(p.matrix()).toEqual([[true, true], [false, false], [false, true]]);
    p.startEdit();
    p.toggleCell(0, 0);
    p.toggleCell(1, 1);
    p.savePermissions();
    const call = expectCall('PUT', 'groups/g1/permissions');
    expect(call.request.body).toEqual({ permissions: [{ scope: 'f2', actions: ['View', 'Upload', 'Edit'] }] });
    refuse(call, 'No');
    settle(fixture);
    expect([p.editing(), p.matrix()[1][1]]).toEqual([true, true]);
    p.cancelEdit();
    p.copyFrom('g2');
    settle(fixture);
    expect([p.editing(), p.matrix()]).toEqual([true, [[true, false], [true, false], [false, false]]]);
    p.cancelEdit();

    p.editGroup();
    p.patchGroup({ description: 'Field staff' });
    p.saveGroup();
    const kept = expectCall('PUT', 'groups/g1');
    expect(kept.request.body).toEqual({ name: 'Technicians', description: 'Field staff', status: 'Active' });
    kept.flush({ group: GROUP });
    settle(fixture);
    p.openGroupDrawer();
    p.patchGroup({ name: 'office' });
    p.saveGroup();
    p.patchGroup({ name: 'New' });
    p.addMember('Role:Manager');
    p.addMember('User:ann');
    expect(p.memberChoices()).toEqual({ roles: ['Technician'], users: [{ key: 'bob', name: 'Bob', role: 'Manager' }] });
    p.saveGroup();
    const added = expectCall('POST', 'groups');
    expect(added.request.body).toEqual({ name: 'New', description: '', status: 'Active', members: [{ type: 'Role', principal: 'Manager' }, { type: 'User', principal: 'ann' }], permissions: [{ scope: 'all', actions: ['View'] }] });
    added.flush({ group: { ...GROUP, id: 'g2', name: 'New' } });
    settle(fixture);
    expect([p.groupDrawer(), p.selectedId()]).toEqual([false, 'g2']);
    p.toggleCheck('g1');
    p.setCheckedStatus('Inactive');
    expectCall('PUT', 'groups/g1').flush({ group: GROUP });
    settle(fixture);
    p.editGroup();
    p.deleteGroup();
    p.deleteGroup();
    refuse(expectCall('DELETE', 'groups/g2'), 'Used by policies');
    settle(fixture);
    expect([p.groupDrawer(), toast()]).toEqual([true, 'Used by policies']);
  });

  it('opens, changes, adds and deletes access policies', () => {
    start('api');
    const fixture = open(AccessControlPage);
    const p = of(fixture);
    p.openPolicy('p1');
    settle(fixture);
    expect([p.policy().scopes, p.scopeLabel('Folder:f2'), p.policyPerms()]).toEqual([['Folder:f2'], 'Org / SOPs', ['View', 'Upload']]);
    p.scopeChoice.set('DocumentType:Manual');
    p.addScope();
    p.togglePolicyPerm('Upload');
    p.savePolicy();
    const put = expectCall('PUT', 'policies/p1');
    expect(put.request.body).toEqual({
      name: 'SOPs', description: '', appliesTo: 'g1', status: 'Active', scopeType: 'Folder / Document Type', permissions: ['View'], scopes: [{ type: 'Folder', value: 'f2' }, { type: 'DocumentType', value: 'Manual' }]
    });
    put.flush(POLICY);
    settle(fixture);
    p.deletePolicy();
    p.deletePolicy();
    expectCall('DELETE', 'policies/p1').flush(null);
    settle(fixture);
    expect([p.policyId(), p.policy().name]).toEqual(['', '']);
    p.patchPolicy({ name: 'Tags', appliesTo: 'g1' });
    p.setScopeKind('metadata');
    p.scopeChoice.set('Tag:Pump');
    p.addScope();
    p.savePolicy();
    const post = expectCall('POST', 'policies');
    expect(post.request.body).toEqual(jasmine.objectContaining({ scopeType: 'Metadata', scopes: [{ type: 'Tag', value: 'Pump' }], permissions: ['View'] }));
    refuse(post, 'Tag taken');
    settle(fixture);
    expect([p.policy().name, toast()]).toEqual(['Tags', 'Tag taken']);
  });

  function extras(view: string): ComponentFixture<unknown> {
    @Component({ standalone: true, imports: [DocEngineExtras], template: '<sps-doc-extras [view]="view()" />' })
    class Host { view = signal(view as 'metadata'); }
    return open(Host);
  }
  const inner = (fixture: ComponentFixture<unknown>): any => fixture.debugElement.children[0]!.componentInstance; // eslint-disable-line @typescript-eslint/no-explicit-any

  it('changes metadata fields and re-indexes', () => {
    start('api');
    const fixture = extras('metadata');
    const p = inner(fixture);
    expect(text(fixture)).toContain('1 of 2 documents');
    const box = (fixture.nativeElement as HTMLElement).querySelector<HTMLInputElement>('table input[type=checkbox]')!;
    box.click();
    const put = expectCall('PUT', 'metadata/fields/m1');
    expect(put.request.body).toEqual({ required: false });
    refuse(put, 'No');
    settle(fixture);
    expect([box.checked, toast()]).toEqual([true, 'No']);
    p.patchField({ name: ' Colour ', type: 'Text' });
    p.addField();
    const post = expectCall('POST', 'metadata/fields');
    expect(post.request.body).toEqual(jasmine.objectContaining({ name: 'Colour', usedIn: 'All' }));
    refuse(post, 'Taken');
    settle(fixture);
    expect(p.newField().name).toBe(' Colour ');
    p.removeField('Serial');
    p.removeField('Serial');
    expectCall('DELETE', 'metadata/fields/m1').flush(null);
    settle(fixture);
    p.reindex();
    expectCall('POST', 'metadata/index').flush({ total: 2, indexed: 2, lastIndexedAt: AT });
    expect(toast()).toBe('2 documents indexed');
    settle(fixture);
  });

  it('asks before the archival runs, and changes policies', () => {
    start('api');
    const fixture = extras('retention');
    const p = inner(fixture);
    p.runArchival();
    settle(fixture);
    expect(text(fixture)).toContain('This archives 2, deletes 1 and marks 0 for review.');
    p.runArchival();
    expectCall('POST', 'retention/run').flush({ archived: 2, deleted: 0, reviews: 0, skipped: 1, problems: ['DOC-9 is checked out'] });
    expect([p.confirmRun(), toast()]).toEqual([false, '2 archived, 0 deleted, 0 marked for review, 1 skipped – DOC-9 is checked out']);
    settle(fixture);
    p.toggleHold('Contracts');
    const put = expectCall('PUT', 'retention/r1');
    expect(put.request.body).toEqual({ legalHold: false });
    put.flush({ id: 'r1', name: 'Contracts', documentType: 'Contract', years: 7, after: 'Archive', legalHold: false, status: 'Active' });
    settle(fixture);
  });

  it('keeps settings being typed when they are read again, and shows the saved ones', () => {
    start('api');
    const fixture = extras('settings');
    const p = inner(fixture);
    expect([p.draft().maxSizeMb, p.fileTypes(), p.providers()]).toEqual([50, ['PDF', 'ZIP', 'PNG'], ['Built-in store (database)']]);
    p.draft.update((d: object) => ({ ...d, maxSizeMb: 101 }));
    TestBed.inject(DocEngineStore).readSettings();
    settle(fixture);
    expect(p.draft().maxSizeMb).toBe(101);
    p.saveSettings();
    http.expectNone((r) => r.method === 'PUT');
    p.draft.update((d: object) => ({ ...d, maxSizeMb: 20 }));
    p.saveSettings();
    const put = expectCall('PUT', 'settings');
    expect(put.request.body.maxFileSizeMb).toBe(20);
    put.flush({ ...SETTINGS, maxFileSizeMb: 20, defaultRetentionYears: 4 });
    settle(fixture);
    expect([p.draft().maxSizeMb, p.draft().defaultRetention, p.retentionOptions().includes('4 years'), toast()]).toEqual([20, '4 years', true, 'Document settings saved']);
  });

  it('previews only safe types, as the type of the name', () => {
    start('api');
    const fixture = TestBed.createComponent(DocPreview);
    fixture.componentRef.setInput('doc', 'd1');
    fixture.componentRef.setInput('name', 'page.html');
    fixture.detectChanges();
    http.expectNone((r) => isDownload(r.url));
    expect(text(fixture)).toContain('HTML files have no preview');
    const made = spyOn(URL, 'createObjectURL').and.callThrough();
    fixture.componentRef.setInput('name', 'notes.txt');
    fixture.detectChanges();
    const call = expectCall('GET', 'documents/d1/download');
    expect(call.request.params.get('inline')).toBe('true');
    call.flush(new Blob(['<script>'], { type: 'text/html' }));
    fixture.detectChanges();
    expect([(made.calls.mostRecent().args[0] as Blob).type, !!(fixture.nativeElement as HTMLElement).querySelector('iframe')]).toEqual(['text/plain', true]);
  });
});
