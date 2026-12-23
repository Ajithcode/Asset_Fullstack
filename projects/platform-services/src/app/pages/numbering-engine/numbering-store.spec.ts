import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { environment } from 'shared-ui';
import { AllModulesPage } from './all-modules/all-modules';
import { AutoNumberingPage } from './auto-numbering/auto-numbering';
import { ConfigurableFormatPage } from './configurable-format/configurable-format';
import { ApiRule, moduleToApi, patternFromApi, ruleFromApi, ruleToApi } from './numbering-api';
import { nextNumber, numberAt } from './numbering-common';
import { NumberingStore } from './numbering-store';

const year = new Date().getFullYear();

function apiRule(over: Partial<ApiRule> = {}): ApiRule {
  return {
    id: 'r1', code: 'NF-001', ruleName: 'Work Order No.', module: 'Maintenance', entity: 'Work Order', numberFormat: 'WO-{SITE}-{YYYY}-{####}', nextNumber: `WO-S03-${year}-000015`,
    status: 'Active', startingNumber: 10, incrementBy: 5, paddingLength: 6, resetPolicy: 'Never', sequenceScope: 'By Organization', siteCode: 'S03', contextDefaults: { site: 'S03' },
    issued: 1, leadingZeros: true, allowManualOverride: false, lockAfterGeneration: true, ...over
  };
}

describe('Numbering Engine conversion', () => {
  it('previews the number the server would give next', () => {
    const r = ruleFromApi(apiRule());
    expect(nextNumber(r)).toBe(`WO-S03-${year}-000015`);
    expect(nextNumber({ ...r, start: 100 })).toBe(`WO-S03-${year}-000105`);
    expect(numberAt({ ...r, site: '', zeros: false }, 7)).toBe(`WO-X-${year}-7`);
  });

  it('uses the names of the API and sends the status only when changed', () => {
    const r = ruleFromApi(apiRule());
    expect([r.reset, r.scope]).toEqual(['Continuous', 'By Organisation']);
    const body = ruleToApi(r, r);
    expect([body.resetPolicy, body.sequenceScope, body.status]).toEqual(['Never', 'By Organization', undefined]);
    expect(ruleToApi({ ...r, status: 'Inactive' }, r).status).toBe('Inactive');
  });

  it('understands the longer token spellings', () => {
    expect(patternFromApi('PO-{CTX:site}-{CTX:line}-{SEQ:5}', 5)).toBe('PO-{SITE}-{CTX:line}-{#####}');
  });

  it('puts the site code in {WH} when the format has no {SITE}', () => {
    const f = { module: 'Issue', group: 'Inventory', padding: 5, reset: 'Continuous' as const, status: 'Disabled' as const, site: 'MA1' };
    const body = moduleToApi({ ...f, format: 'ISS-{WH}-{#####}' });
    expect([body.contextDefaults, body.scopeCode, body.status]).toEqual([{ wh: 'MA1' }, '', 'Inactive']);
  });
});

describe('Numbering pages in api mode', () => {
  const env = environment as { dataMode: 'mock' | 'api' };
  const before = env.dataMode;
  let http: HttpTestingController;
  const flush = (path: string, body: object) => http.match((r) => r.url.endsWith(`api/numbering-engine/${path}`)).forEach((r) => r.flush(body));
  const sequence = {
    ruleId: 'r1', counter: 'numbering-format:r1', ruleName: 'Work Order No.', module: 'Maintenance', series: 'WO-S03', scope: 'Site: S03', inPeriod: true, start: 10, end: null,
    current: 10, lastIssuedAt: null, locked: false, status: 'Active'
  };

  function answer(rules: ApiRule[]): void {
    flush('rules', { items: rules, pages: 1 });
    flush('modules/configuration', {
      items: [
        ...rules.map((r) => ({ id: r.id, entity: r.entity, moduleGroup: r.module, numberFormat: r.numberFormat, nextNumber: r.nextNumber, status: 'Active', source: 'Format' })),
        { id: null, entity: 'Project', moduleGroup: 'WIP / Operations', nextNumber: 'PRJ-0001', status: 'Pending', source: 'Default' }
      ], pages: 1
    });
    flush('rules/summary', { numberSeries: 1, numbersGenerated: 42 });
    flush('sequences', [sequence]);
    flush('audit', []);
    flush('modules/configuration/groups', { groups: ['Maintenance', 'WIP / Operations'] });
    flush('prefixes', []);
    flush('settings', { paddingLength: 6, resetPolicy: 'Yearly', sequenceScope: 'By Site', alertPercent: 90, allowManualOverride: false, lockAfterGeneration: true, gapFree: false, notifyOnReset: false });
  }

  beforeEach(() => {
    env.dataMode = 'api';
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { env.dataMode = before; http.verify(); });

  for (const page of [AutoNumberingPage, ConfigurableFormatPage, AllModulesPage]) {
    it(`${page.name} shows only what the server has, on every tab`, () => {
      const fixture = TestBed.createComponent<AutoNumberingPage | ConfigurableFormatPage | AllModulesPage>(page);
      fixture.detectChanges();
      expect(fixture.nativeElement.textContent).toContain('Loading…');
      answer([apiRule()]);
      fixture.detectChanges();
      const text = () => fixture.nativeElement.textContent as string;
      expect(text()).toContain('Work Order');
      expect(text()).not.toContain('Visitor Pass');
      for (const tab of ['rules', 'series', 'sequence', 'prefixes', 'audit', 'settings']) {
        (fixture.componentInstance as unknown as { tab: { set(v: string): void } }).tab.set(tab);
        fixture.detectChanges();
        expect(text()).not.toContain('Visitor');
      }
    });

    it(`${page.name} works with no rules at all`, () => {
      const fixture = TestBed.createComponent<AutoNumberingPage | ConfigurableFormatPage | AllModulesPage>(page);
      fixture.detectChanges();
      answer([]);
      expect(() => fixture.detectChanges()).not.toThrow();
    });
  }

  it('keeps edits in progress when the rules are read again', () => {
    const fixture = TestBed.createComponent(AutoNumberingPage);
    fixture.detectChanges();
    answer([apiRule()]);
    fixture.detectChanges();
    const page = fixture.componentInstance as unknown as { setDraft(k: string, v: unknown): void; draft(): { name: string; status: string }; dirty(): boolean; toggleStatus(): void };
    expect(page.dirty()).toBeFalse();
    page.setDraft('name', 'Edited');
    page.toggleStatus();
    http.expectOne((r) => r.url.endsWith('rules/r1/deactivate')).flush({});
    answer([apiRule({ status: 'Inactive' })]);
    fixture.detectChanges();
    expect([page.draft().name, page.draft().status, page.dirty()]).toEqual(['Edited', 'Inactive', true]);
  });

  it('shows a refusal and does not report success', () => {
    const store = TestBed.inject(NumberingStore);
    let done = false;
    store.setRuleStatus(['r2', 'r3'], 'Active', () => (done = true));
    http.expectOne((r) => r.url.endsWith('rules/r2/activate')).flush({ message: 'Already numbered' }, { status: 409, statusText: 'Conflict' });
    answer([]);
    expect(done).toBeFalse();
    expect(store.saving()).toBeFalse();
  });
});
