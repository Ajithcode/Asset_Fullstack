import { isModuleEnabled, isSubModuleEnabled, loadRuntime, parseRuntimeConfig } from './runtime-config';

const base = { dataMode: 'mock', authMode: 'backend' };

describe('runtime-config', () => {
  it('rejects a config with an unknown dataMode or authMode', () => {
    expect(() => parseRuntimeConfig({ ...base, dataMode: 'live' })).toThrow();
    expect(() => parseRuntimeConfig({ ...base, authMode: 'x' })).toThrow();
    expect(() => parseRuntimeConfig(null)).toThrow();
  });

  it('rejects a non-boolean module entry', () => {
    expect(() => parseRuntimeConfig({ ...base, modules: { Assets: 'no' } })).toThrow();
    expect(() => parseRuntimeConfig({ ...base, modules: { Assets: { sub: { x: 1 } } } })).toThrow();
  });

  it('defaults: apiBaseUrl empty, unlisted modules on', () => {
    const c = parseRuntimeConfig(base);
    expect(c.apiBaseUrl).toBe('');
    expect(c.modulesDefault).toBe(true);
  });

  describe('module map', () => {
    beforeEach(() => {
      const config = parseRuntimeConfig({
        ...base,
        modules: { Inspection: false, Assets: { sub: { 'custom-fields': false, 'a/b': false, a: true } } }
      });
      spyOn(window, 'fetch').and.resolveTo(new Response(JSON.stringify(config)));
    });

    it('switches modules and pages off, longest key wins', async () => {
      await loadRuntime();
      expect(isModuleEnabled('Inspection')).toBeFalse();
      expect(isModuleEnabled('Assets')).toBeTrue();
      expect(isModuleEnabled('Dashboard')).toBeTrue();
      expect(isSubModuleEnabled('Assets', 'custom-fields')).toBeFalse();
      expect(isSubModuleEnabled('Assets', 'custom-fields/new')).toBeFalse();
      expect(isSubModuleEnabled('Assets', 'list')).toBeTrue();
      expect(isSubModuleEnabled('Assets', 'a/b/c')).toBeFalse();
      expect(isSubModuleEnabled('Assets', 'a/x')).toBeTrue();
      expect(isSubModuleEnabled('Inspection', 'plans-schedules')).toBeFalse();
    });
  });
});
