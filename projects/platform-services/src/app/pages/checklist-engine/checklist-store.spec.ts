import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Type } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { environment } from 'shared-ui';
import { ApiItem, ApiTemplate, draftItems, itemFromApi, itemToApi, newVersionLabel, templateFromApi } from './checklist-api';
import { ChecklistItemsPage } from './checklist-items/checklist-items';
import { configFromLabel, inputTypeLabel } from './checklist-items/checklist-items.data';
import { ReusableAcrossModulesPage } from './reusable-across-modules/reusable-across-modules';
import { ChecklistTemplatesPage } from './templates/templates';

const PAGES: { page: Type<unknown>; tabs: string[] }[] = [
  { page: ChecklistItemsPage, tabs: ['items', 'library', 'categories', 'types', 'io'] },
  { page: ChecklistTemplatesPage, tabs: ['templates', 'library', 'categories', 'versions', 'io'] },
  { page: ReusableAcrossModulesPage, tabs: ['usage', 'mapping', 'analytics', 'versions'] }
];

const definition = {
  text: 'Belt condition', helpText: 'Look closely', responseType: 'Choice', options: ['Good', 'Wear', 'Replace'], passOptions: ['Good', 'Wear'], required: true, weight: 3
};
const apiItem = (over: Partial<ApiItem> = {}): ApiItem => ({
  id: 'i1', code: 'ITM-000001', category: 'Maintenance', tags: [], modules: [], definition, name: 'Belt condition', itemType: 'Single Select', mandatory: true, active: true,
  usedIn: 1, ...over
});
const photo = apiItem({ id: 'i2', code: 'ITM-000002', name: 'Gauge photo', itemType: 'Photo', definition: { text: 'Gauge photo', responseType: 'Photo', required: false } });
const apiTemplate = (over: Partial<ApiTemplate> = {}): ApiTemplate => ({
  id: 't1', code: 'CHK-00001', name: 'Pump check', description: 'd', category: 'Maintenance', modules: ['Maintenance', 'Movement & Custody'], publishedVersion: 2,
  hasUnpublishedChanges: false, itemCount: 1, updatedAt: '2026-12-01T08:00:00Z', displayStatus: 'Active', applicableTo: 'Asset', frequency: 'Daily', version: 'v2.0',
  draftVersion: 'v2.1', assignments: 1, createdAt: '2026-11-01T08:00:00Z', createdBy: 'Asha', ...over
});
const draft = { sections: [{ key: 's1', title: 'General', items: [{ key: 'belt', libraryItemId: 'i1', definition }] }], settings: {} };

describe('Checklist Engine conversion', () => {
  it('keeps the passing options that still exist', () => {
    const f = itemFromApi(apiItem());
    const body = itemToApi({ ...f, options: ['Good', 'Bad'] }, apiItem()) as { inputConfiguration: { passOptions: string[] } };
    expect(body.inputConfiguration.passOptions).toEqual(['Good']);
  });

  it('reads an exported input type back', () => {
    const f = itemFromApi(apiItem());
    expect(configFromLabel('Single Select', inputTypeLabel(f)).options).toEqual(f.options);
    expect(configFromLabel('Numeric', inputTypeLabel({ ...f, type: 'Numeric', min: null, max: 20.5 }))).toEqual({ min: null, max: 20.5 });
    expect(configFromLabel('Text', 'Multiline Text (≤ 200 chars)')).toEqual({ maxLength: 200 });
    expect(configFromLabel('Attachment', 'File (Image / PDF)')).toEqual({ fileTypes: 'Image / PDF' });
  });

  it('labels a new version', () => {
    expect(newVersionLabel(templateFromApi(apiTemplate()))).toBe('v3.0');
    expect(newVersionLabel(templateFromApi(apiTemplate({ draftVersion: 'v5.0' })))).toBeUndefined();
    expect(newVersionLabel(templateFromApi(apiTemplate({ publishedVersion: null, version: 'v1.0', draftVersion: 'v1.0' })))).toBeUndefined();
  });

  it('names items just picked from the library', () => {
    const items = draftItems({ sections: [{ key: 's', title: 'S', items: [{ key: '', libraryItemId: 'i2', definition: null }] }] }, [itemFromApi(photo)]);
    expect([items[0]!.name, items[0]!.type]).toEqual(['Gauge photo', 'Photo']);
  });
});

describe('Checklist pages', () => {
  const env = environment as { dataMode: 'mock' | 'api' };
  const before = env.dataMode;
  let http: HttpTestingController;
  const flush = (path: string, body: object) => http.match((r) => r.method === 'GET' && r.url.endsWith(`api/checklist-engine/${path}`)).forEach((r) => r.flush(body));

  function answer(items: ApiItem[], templates: ApiTemplate[]): void {
    const now = new Date();
    flush('items', { items, total: items.length });
    flush('templates', templates);
    flush('templates/versions', templates.map((t) => ({ templateId: t.id, version: 2, label: 'v2.0', publishedAt: '2026-12-01T08:00:00Z', publishedBy: 'Asha', notes: null, live: true })));
    flush('templates/options', { applicableTo: ['Asset', 'Vehicle'], frequencies: ['Daily', 'Yearly'], modules: ['Maintenance', 'Movement & Custody'] });
    flush('categories', [{ name: 'Maintenance', description: null }]);
    flush('module-usage', templates.map((t) => ({ templateId: t.id, module: 'maintenance', year: now.getUTCFullYear(), month: now.getUTCMonth() + 1, count: 7 })));
    flush('transfers', []);
    flush('items/next-code', { code: 'ITM-000003' });
  }
  function answerDetail(): void {
    flush('templates/t1', { draft });
    flush('templates/t1/usage', [{ module: 'Maintenance', context: 'Work Order Close', assetCategory: null, mandatory: true, nextDue: null }]);
    flush('templates/t1/history', [{ at: '2026-12-01T08:00:00Z', by: 'Asha', text: 'Published v2.0' }]);
  }
  function open<T>(page: Type<T>, items: ApiItem[], templates: ApiTemplate[]) {
    const fixture = TestBed.createComponent(page);
    fixture.detectChanges();
    answer(items, templates);
    fixture.detectChanges();
    answerDetail();
    fixture.detectChanges();
    return fixture;
  }

  function start(mode: 'mock' | 'api'): void {
    env.dataMode = mode;
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
  }
  afterEach(() => { env.dataMode = before; http.verify(); });

  for (const { page, tabs } of PAGES) {
    const eachTab = (fixture: { componentInstance: unknown; detectChanges(): void }, check: () => void) => tabs.forEach((tab) => {
      (fixture.componentInstance as { tab: { set(v: string): void } }).tab.set(tab);
      fixture.detectChanges();
      check();
    });

    it(`${page.name} still shows its sample data in mock mode, on every tab`, () => {
      start('mock');
      const fixture = TestBed.createComponent(page);
      eachTab(fixture, () => expect(fixture.nativeElement.textContent).not.toContain('Loading…'));
    });

    it(`${page.name} shows only what the server has, on every tab`, () => {
      start('api');
      const fixture = open(page, [apiItem(), photo], [apiTemplate()]);
      const text = () => fixture.nativeElement.textContent as string;
      expect(text()).toMatch(/Belt condition|Pump check/);
      eachTab(fixture, () => expect(text()).not.toMatch(/Compressor|Warehouse|Equipment Maintenance|air leakage|legacy_cmms/));
    });

    it(`${page.name} works with nothing on the server`, () => {
      start('api');
      const fixture = open(page, [], []);
      eachTab(fixture, () => expect(fixture.nativeElement.textContent).not.toContain('Loading…'));
    });
  }

  it('shows items, usage and history of the selected template', () => {
    start('api');
    const fixture = open(ChecklistTemplatesPage, [apiItem()], [apiTemplate()]);
    for (const [tab, text] of [['Checklist Items', 'Belt condition'], ['Usage', 'Maintenance › Work Order Close'], ['Versions', 'v2.0'], ['History', 'Published v2.0']] as const) {
      fixture.componentInstance.detailTab.set(tab);
      fixture.detectChanges();
      expect(fixture.nativeElement.querySelector('.detail').textContent).toContain(text);
    }
  });

  it('adds library items to the draft and sends only what changed', () => {
    start('api');
    const fixture = open(ChecklistTemplatesPage, [apiItem(), photo], [apiTemplate()]);
    const page = fixture.componentInstance;
    page.openEdit(page.templates()[0]!);
    flush('templates/t1', { draft });
    fixture.detectChanges();
    expect(page.itemMatches().map((i) => i.id)).toEqual(['i2']);
    page.addItem('i2');
    page.moveItem(0, 1, -1);
    fixture.detectChanges();
    expect(page.formItems().map((i) => i.name)).toEqual(['Gauge photo', 'Belt condition']);
    page.save();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url.endsWith('templates/t1'));
    expect(put.request.body.draft.sections[0].items.map((i: { libraryItemId: string }) => i.libraryItemId)).toEqual(['i2', 'i1']);
    expect([put.request.body.numberOfItems, put.request.body.version, put.request.body.status]).toEqual([2, undefined, undefined]);
    put.flush({ errors: { Draft: ['Library item is inactive.'] } }, { status: 400, statusText: 'Bad Request' });
    answer([apiItem(), photo], [apiTemplate()]);
    answerDetail();
    expect(page.drawer()).toBe('edit');  // refused: the form stays open with the edits
    expect(page.formItems().length).toBe(2);
  });

  it('keeps an item being edited when the items are read again', () => {
    start('api');
    const fixture = open(ChecklistItemsPage, [apiItem(), photo], []);
    const page = fixture.componentInstance;
    page.select(page.items().find((i) => i.id === 'i1')!, 'edit');
    page.patch({ name: 'Edited' });
    page.toggleActive(page.items().find((i) => i.id === 'i2')!);
    http.expectOne((r) => r.method === 'PUT' && r.url.endsWith('items/i2')).flush({});
    answer([apiItem(), photo], []);
    fixture.detectChanges();
    expect([page.form().name, page.mode(), page.selectedId()]).toEqual(['Edited', 'edit', 'i1']);
  });

  it('counts usage under the module names of the server and opens unmapped templates for mapping', () => {
    start('api');
    const fixture = open(ReusableAcrossModulesPage, [], [apiTemplate(), apiTemplate({ id: 't2', code: 'CHK-00002', name: 'Open to all', modules: [] })]);
    const page = fixture.componentInstance;
    expect(page.rows().map((r) => [r.id, r.usage['Maintenance']])).toEqual([['t1', 7]]);
    expect(page.selectedHistory()[0]!.count).toBe(7);
    expect(page.pickable().map((r) => r.id)).toContain('t2');
  });
});
