import { FileText } from 'lucide-angular';
import { dateTimeLabel } from '../../kit';
import type { ModuleConfig, ModuleStatus } from './all-modules/all-modules.data';
import type { AuditRow, NumberSeries, NumberingRule, NumberingSettings, PrefixRow, SequenceRow } from './numbering-common.data';
import { ResetPolicy, SequenceScope } from './numbering-format';

/** Numbering Engine responses (/api/numbering-engine/…) and their conversion to and from what the pages show. */

export interface ApiRule {
  id: string; code: string; ruleName: string; module: string; entity: string; description?: string | null; numberFormat: string; nextNumber?: string | null; status: string;
  startingNumber: number; incrementBy: number; paddingLength?: number | null; resetPolicy: string; sequenceScope: string; siteCode?: string | null;
  contextDefaults: Record<string, string>; issued: number; leadingZeros: boolean; allowManualOverride: boolean; lockAfterGeneration: boolean;
}
export interface ApiModuleRow {
  id?: string | null; entity: string; moduleGroup: string; numberFormat?: string | null; nextNumber?: string | null; sequence?: number | null; resetPolicy?: string | null;
  scopeCode?: string | null; status: string; source: 'Format' | 'Sequence' | 'Default';
}
export interface ApiSequence {
  ruleId: string; counter: string; ruleName: string; module: string; series: string; scope: string; inPeriod: boolean; start: number; end?: number | null; current: number;
  lastIssuedAt?: string | null; locked: boolean; status: NumberSeries['status'];
}
export interface ApiAudit { at?: string | null; by?: string | null; action: string; target: string; detail: string; }
export interface ApiNumberingSettings {
  paddingLength: number; resetPolicy: string; sequenceScope: string; alertPercent: number; allowManualOverride: boolean; lockAfterGeneration: boolean; gapFree: boolean;
  notifyOnReset: boolean;
}
export interface ApiSummary { numberSeries: number; numbersGenerated: number; }

const resetFromApi = (r: string): ResetPolicy => (r === 'Never' ? 'Continuous' : (r as ResetPolicy));
const resetToApi = (r: ResetPolicy): string => (r === 'Continuous' ? 'Never' : r);
const scopeFromApi = (s: string): SequenceScope => (s === 'By Organization' ? 'By Organisation' : (s as SequenceScope));
/** 'By Context' (formats older than scopes) can't be chosen: left out, so it stays as it is */
const scopeToApi = (s: SequenceScope): string | undefined => (s === 'By Context' ? undefined : s === 'By Organisation' ? 'By Organization' : s);

export const API_SCOPES: SequenceScope[] = ['By Site', 'By Warehouse', 'By Organisation', 'By Department', 'By Type', 'Global'];

const SHORT: Record<string, string> = { site: '{SITE}', wh: '{WH}', org: '{ORG}', dept: '{DEPT}', type: '{TYPE}' };

/** The API's longer spellings as the tokens the pages know: {SEQ:5} → {#####}, {CTX:site} → {SITE} */
export function patternFromApi(pattern: string, padding: number): string {
  return pattern.replace(/\{SEQ(?::\d+)?\}/gi, `{${'#'.repeat(Math.max(1, padding))}}`).replace(/\{CTX:(\w+)\}/gi, (all, name: string) => SHORT[name.toLowerCase()] ?? all);
}

/** The codes a format falls back to when a module passes none. The one "Site Code" field fills {WH} when the format has no {SITE}. */
export function codesOf(format: string, site: string, kept: Record<string, string>): Record<string, string> {
  const codes = { ...kept };
  const key = format.includes('{SITE}') ? 'site' : format.includes('{WH}') ? 'wh' : null;
  if (key) { if (site.trim()) codes[key] = site.trim(); else delete codes[key]; }
  return codes;
}
const siteOf = (format: string, codes: Record<string, string>): string => (format.includes('{SITE}') ? codes['site'] : codes['wh']) ?? '';

export function ruleFromApi(r: ApiRule): NumberingRule {
  const padding = r.paddingLength ?? 1;
  const format = patternFromApi(r.numberFormat, padding);
  return {
    id: r.id, name: r.ruleName, module: r.module, format, start: r.startingNumber, padding, reset: resetFromApi(r.resetPolicy), scope: scopeFromApi(r.sequenceScope),
    current: r.issued ? r.startingNumber + (r.issued - 1) * r.incrementBy : 0, status: r.status === 'Active' ? 'Active' : 'Inactive', site: siteOf(format, r.contextDefaults),
    description: r.description ?? '', zeros: r.leadingZeros, manual: r.allowManualOverride, lock: r.lockAfterGeneration,
    server: { issued: r.issued, step: r.incrementBy, next: r.nextNumber ?? null, codes: r.contextDefaults }
  };
}

/** Body of POST / PUT rules. `was`: the rule as it is on the server; its status is only sent when changed. */
export function ruleToApi(r: Omit<NumberingRule, 'id'>, was?: NumberingRule) {
  const codes = codesOf(r.format, r.site, r.server?.codes ?? {});
  return {
    ruleName: r.name.trim(), module: r.module, numberFormat: r.format, description: r.description ?? '', siteCode: codes['site'] ?? '', contextDefaults: codes,
    status: was && was.status === r.status ? undefined : r.status, startingNumber: r.start, paddingLength: r.padding, resetPolicy: resetToApi(r.reset),
    sequenceScope: scopeToApi(r.scope), leadingZeros: r.zeros, allowManualOverride: r.manual, lockAfterGeneration: r.lock
  };
}

/** `id`: a number that stays with the module + entity while the page is open; `rule`: its format, when it has one. */
export function moduleFromApi(m: ApiModuleRow, id: number, rule?: NumberingRule): ModuleConfig {
  const status: ModuleStatus = m.status === 'Active' ? 'Active' : m.status === 'Inactive' ? 'Disabled' : 'Pending';
  return {
    id, module: m.entity, group: m.moduleGroup, icon: FileText, ruleId: m.id ?? undefined, format: rule?.format ?? '', current: rule?.current ?? 0, padding: rule?.padding ?? 0,
    reset: rule?.reset ?? null, status, site: rule?.site ?? '', next: (status === 'Active' ? m.nextNumber : rule?.server?.next ?? m.nextNumber) ?? '',
    source: m.source === 'Sequence' ? 'Administration sequence' : 'Module default'
  };
}

export type ModuleInput = { module: string; group: string; format: string; padding: number; reset: ResetPolicy | null; status: ModuleStatus; site: string };

export function moduleToApi(f: ModuleInput, rule?: NumberingRule) {
  const codes = codesOf(f.format, f.site, rule?.server?.codes ?? {});
  return {
    moduleEntity: f.module.trim(), moduleGroup: f.group, numberFormat: f.format, paddingLength: f.padding, resetPolicy: resetToApi(f.reset ?? 'Continuous'),
    scopeCode: codes['site'] ?? '', contextDefaults: codes, status: f.status === 'Disabled' ? 'Inactive' : f.status
  };
}

export const seriesFromApi = (s: ApiSequence): NumberSeries => ({
  code: s.series, rule: s.ruleName, scopeValue: s.scope, start: s.start, end: s.end ?? 0, current: s.current, status: s.status
});

export const sequenceFromApi = (s: ApiSequence): SequenceRow => ({
  name: s.ruleName, scope: s.scope, current: s.current, lastGenerated: s.lastIssuedAt ? dateTimeLabel(new Date(s.lastIssuedAt)) : '–', locked: s.locked, ruleId: s.ruleId,
  counter: s.counter, start: s.start
});

export const auditFromApi = (a: ApiAudit): AuditRow => ({
  when: a.at ? dateTimeLabel(new Date(a.at)) : '–', user: a.by ?? 'System', action: a.action, target: a.target, detail: a.detail
});

export const prefixFromApi = (p: PrefixRow): PrefixRow => ({ id: p.id, module: p.module, prefix: p.prefix, suffix: p.suffix, separator: p.separator });

export const settingsFromApi = (s: ApiNumberingSettings): NumberingSettings => ({
  padding: s.paddingLength, reset: resetFromApi(s.resetPolicy), scope: scopeFromApi(s.sequenceScope), threshold: s.alertPercent, manual: s.allowManualOverride,
  lock: s.lockAfterGeneration, gapFree: s.gapFree, notify: s.notifyOnReset
});

export const settingsToApi = (s: NumberingSettings) => ({
  paddingLength: s.padding, resetPolicy: resetToApi(s.reset), sequenceScope: scopeToApi(s.scope), alertPercent: Number(s.threshold), allowManualOverride: s.manual,
  lockAfterGeneration: s.lock, gapFree: s.gapFree, notifyOnReset: s.notify
});
