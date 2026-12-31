import { mockOnly, sampleDMY } from 'shared-ui';
import { Binary, FileClock, Hash, LayoutGrid, ListOrdered, LucideIconData, Network, Receipt, Settings, SlidersHorizontal, SquareAsterisk } from 'lucide-angular';
import { ResetPolicy, SequenceScope } from './numbering-format';

/** Numbering Engine seed data shared by the Auto Numbering, Configurable Format and All Modules pages */

export interface EngineTab {
  key: string;
  label: string;
  icon: LucideIconData;
  /** Sibling menu page; tabs without a route switch content in-page */
  route?: string;
}

export const NUMBERING_TABS: EngineTab[] = [
  { key: 'auto-numbering', label: 'Auto Numbering', icon: Binary, route: '/platform-services/numbering-engine/auto-numbering' },
  { key: 'rules', label: 'Numbering Rules', icon: ListOrdered },
  { key: 'series', label: 'Number Series', icon: Hash },
  { key: 'sequence', label: 'Sequence Control', icon: Network },
  { key: 'prefixes', label: 'Prefixes & Suffixes', icon: SquareAsterisk },
  { key: 'configurable-format', label: 'Configurable Format', icon: SlidersHorizontal, route: '/platform-services/numbering-engine/configurable-format' },
  { key: 'all-modules', label: 'All Modules', icon: LayoutGrid, route: '/platform-services/numbering-engine/all-modules' },
  { key: 'issued', label: 'Issued Numbers', icon: Receipt },
  { key: 'audit', label: 'Reset & Audit', icon: FileClock },
  { key: 'settings', label: 'Settings', icon: Settings }
];


export type RuleStatus = 'Active' | 'Inactive';

export interface NumberingRule {
  id: string;
  name: string;
  module: string;
  format: string;
  /** Last number issued; the next number is current + 1 */
  current: number;
  start: number;
  padding: number;
  reset: ResetPolicy;
  scope: SequenceScope;
  status: RuleStatus;
  site: string;
  description?: string;
  /** Leading zeros; left out means yes */
  zeros?: boolean;
  manual?: boolean;
  lock?: boolean;
  /** Api mode: how many numbers its sequence has given, in which steps, the next one, and the codes used when a module passes none */
  server?: { issued: number; step: number; next: string | null; codes: Record<string, string> };
}

const rule = (id: number, name: string, module: string, format: string, current: number, padding: number, status: RuleStatus = 'Active', reset: ResetPolicy = 'Yearly', site = 'S03', scope: SequenceScope = 'By Site'): NumberingRule => ({
  id: `NR-${String(id).padStart(3, '0')}`, name, module, format, current, start: 1, padding, reset, scope, status, site
});

export const NUMBERING_RULES: NumberingRule[] = [
  rule(1, 'Asset Registration No.', 'Asset360 – Asset', 'AST-{YYYY}-{####}', 4561, 6),
  rule(2, 'Work Order No.', 'Maintenance', 'WO-{SITE}-{####}', 1244, 6),
  rule(3, 'Inspection No.', 'Inspection', 'INSP-{YYYYMM}-{####}', 397, 5, 'Active', 'Monthly'),
  rule(4, 'Inventory Issue No.', 'Inventory', 'ISS-{WH}-{####}', 7520, 6, 'Active', 'Yearly', 'MA1'),
  rule(5, 'Job Order No.', 'WIP / Operations', 'JOB-{YYYY}-{####}', 872, 6),
  rule(6, 'Employee ID', 'People360 – People', 'EMP-{####}', 15762, 6, 'Active', 'Continuous', 'S03', 'Global'),
  rule(7, 'Visitor Pass No.', 'Visitor Management', 'VIS-{YYYYMMDD}-{####}', 63, 4, 'Active', 'Daily'),
  rule(8, 'Access Card No.', 'Access Control', 'CARD-{####}', 8941, 6, 'Active', 'Continuous', 'S03', 'Global'),
  rule(9, 'Purchase Order No.', 'Procurement', 'PO-{YYYY}-{####}', 1872, 6),
  rule(10, 'Service Request No.', 'Service Desk', 'SR-{DEPT}-{####}', 561, 6, 'Active', 'Continuous', 'S03', 'By Department'),
  rule(11, 'Incident No.', 'Issue & Exception', 'INC-{SITE}-{####}', 230, 6),
  rule(12, 'Goods Receipt No.', 'Inventory', 'GRN-{YYYY}-{####}', 3311, 6),
  rule(13, 'Stock Transfer No.', 'Inventory', 'STR-{WH}-{####}', 918, 6, 'Active', 'Yearly', 'MA1'),
  rule(14, 'Invoice No.', 'Financial', 'INV-{YYYY}-{####}', 6402, 6),
  rule(15, 'Payment Voucher No.', 'Financial', 'PV-{YYYYMM}-{####}', 148, 5, 'Active', 'Monthly'),
  rule(16, 'Contract No.', 'Procurement', 'CTR-{YYYY}-{####}', 211, 5),
  rule(17, 'PM Schedule No.', 'Maintenance', 'PM-{SITE}-{####}', 2033, 6),
  rule(18, 'Permit to Work No.', 'Maintenance', 'PTW-{SITE}-{YYYY}-{####}', 389, 5),
  rule(19, 'Asset Transfer No.', 'Asset360 – Asset', 'ATR-{YYYY}-{####}', 452, 5),
  rule(20, 'Calibration Certificate No.', 'Inspection', 'CAL-{YYYY}-{####}', 77, 5),
  rule(21, 'Asset Disposal No.', 'Asset360 – Asset', 'DSP-{YYYY}-{####}', 34, 5, 'Inactive'),
  rule(22, 'Checklist Run No.', 'Inspection', 'CHK-{YYYYMM}-{####}', 0, 6, 'Inactive', 'Monthly'),
  rule(23, 'Credit Note No.', 'Financial', 'CN-{YYYY}-{####}', 12, 5, 'Inactive'),
  rule(24, 'Meter Reading No.', 'WIP / Operations', 'MTR-{SITE}-{####}', 0, 6, 'Inactive')
];

export const NUMBERING_MODULES = ['Asset360 – Asset', 'Maintenance', 'Inspection', 'Inventory', 'WIP / Operations', 'People360 – People', 'Visitor Management', 'Access Control', 'Procurement', 'Service Desk', 'Issue & Exception', 'Financial'];

export interface NumberSeries {
  code: string;
  rule: string;
  scopeValue: string;
  start: number;
  end: number;
  current: number;
  status: 'Active' | 'Exhausted' | 'Reserved';
}

export const NUMBER_SERIES: NumberSeries[] = [
  { code: 'WO-S03-2026', rule: 'Work Order No.', scopeValue: 'Site: S03', start: 1, end: 999999, current: 1244, status: 'Active' },
  { code: 'WO-S03-2026', rule: 'Work Order No.', scopeValue: 'Site: S03', start: 1, end: 999999, current: 866, status: 'Active' },
  { code: 'AST-2026', rule: 'Asset Registration No.', scopeValue: 'Global', start: 1, end: 999999, current: 4561, status: 'Active' },
  { code: 'INSP-202611', rule: 'Inspection No.', scopeValue: 'Site: S03', start: 1, end: 99999, current: 397, status: 'Active' },
  { code: 'ISS-MA1', rule: 'Inventory Issue No.', scopeValue: 'Warehouse: MA1', start: 1, end: 999999, current: 7520, status: 'Active' },
  { code: 'VIS-20261127', rule: 'Visitor Pass No.', scopeValue: 'Site: S03', start: 1, end: 9999, current: 63, status: 'Active' },
  { code: 'CARD', rule: 'Access Card No.', scopeValue: 'Global', start: 1, end: 9999, current: 8941, status: 'Active' },
  { code: 'WO-S03-2025', rule: 'Work Order No.', scopeValue: 'Site: S03', start: 1, end: 999999, current: 14820, status: 'Exhausted' },
  { code: 'PO-2027', rule: 'Purchase Order No.', scopeValue: 'Global', start: 1, end: 999999, current: 0, status: 'Reserved' }
];

export interface SequenceRow {
  name: string;
  scope: string;
  current: number;
  lastGenerated: string;
  locked: boolean;
  /** Api mode */
  ruleId?: string;
  counter?: string;
  start?: number;
}

export const SEQUENCES: SequenceRow[] = [
  { name: 'Work Order No.', scope: 'S03', current: 1244, lastGenerated: `${sampleDMY(0)}, 16:42`, locked: true },
  { name: 'Work Order No.', scope: 'S03', current: 866, lastGenerated: `${sampleDMY(0)}, 15:10`, locked: true },
  { name: 'Asset Registration No.', scope: 'Global', current: 4561, lastGenerated: `${sampleDMY(0)}, 12:05`, locked: false },
  { name: 'Inspection No.', scope: 'S03', current: 397, lastGenerated: `${sampleDMY(-1)}, 18:22`, locked: false },
  { name: 'Inventory Issue No.', scope: 'MA1', current: 7520, lastGenerated: `${sampleDMY(0)}, 09:47`, locked: true },
  { name: 'Visitor Pass No.', scope: 'S03', current: 63, lastGenerated: `${sampleDMY(0)}, 17:01`, locked: false }
];

export interface PrefixRow {
  id?: string;
  module: string;
  prefix: string;
  suffix: string;
  separator: string;
}

export const PREFIXES: PrefixRow[] = [
  { module: 'Maintenance', prefix: 'WO', suffix: '', separator: '-' },
  { module: 'Asset360 – Asset', prefix: 'AST', suffix: '', separator: '-' },
  { module: 'Inspection', prefix: 'INSP', suffix: '', separator: '-' },
  { module: 'Inventory', prefix: 'ISS', suffix: '', separator: '-' },
  { module: 'Procurement', prefix: 'PO', suffix: '', separator: '-' },
  { module: 'Financial', prefix: 'INV', suffix: '-F', separator: '-' },
  { module: 'Visitor Management', prefix: 'VIS', suffix: '', separator: '-' },
  { module: 'Access Control', prefix: 'CARD', suffix: '', separator: '-' }
];

export interface NumberingSettings {
  padding: number;
  reset: ResetPolicy;
  scope: SequenceScope;
  threshold: number;
  manual: boolean;
  lock: boolean;
  gapFree: boolean;
  notify: boolean;
}

export const NUMBERING_SETTINGS: NumberingSettings = { padding: 6, reset: 'Yearly', scope: 'By Site', threshold: 90, manual: false, lock: true, gapFree: true, notify: true };

export interface AuditRow {
  when: string;
  user: string;
  action: string;
  target: string;
  detail: string;
}

export const NUMBERING_AUDIT: AuditRow[] = mockOnly<AuditRow[]>(() => [
  { when: `${sampleDMY(0)}, 16:42`, user: 'Demo Admin', action: 'Format Updated', target: 'Work Order No.', detail: 'Padding 5 → 6' },
  { when: `${sampleDMY(0)}, 11:15`, user: 'Aarav Mehta Raj', action: 'Rule Created', target: 'Visitor Pass No.', detail: 'VIS-{YYYYMMDD}-{####}' },
  { when: `${sampleDMY(-1)}, 18:30`, user: 'System', action: 'Sequence Reset', target: 'Visitor Pass No.', detail: 'Daily reset to 1' },
  { when: `${sampleDMY(-2)}, 09:05`, user: 'Neha Kulkarni', action: 'Manual Override', target: 'Asset Registration No.', detail: 'AST-2026-004500 issued manually' },
  { when: `${sampleDMY(-3)}, 14:48`, user: 'Demo Admin', action: 'Rule Deactivated', target: 'Asset Disposal No.', detail: 'Status Active → Inactive' },
  { when: `${sampleDMY(-26)}, 00:00`, user: 'System', action: 'Sequence Reset', target: 'Inspection No.', detail: 'Monthly reset to 1' },
  { when: `${sampleDMY(-30)}, 10:20`, user: 'Vikram Joshi', action: 'Series Reserved', target: 'Purchase Order No.', detail: 'PO-2027 reserved' }
], []);
