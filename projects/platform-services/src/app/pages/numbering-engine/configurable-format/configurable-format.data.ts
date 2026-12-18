import { Building2, Calendar, Hash, Layers, LucideIconData, Network, Type, User } from 'lucide-angular';
import { ResetPolicy, SequenceScope, TokenKind } from '../numbering-format';

export interface FormatTemplate {
  id: string;
  name: string;
  module: string;
  description: string;
  format: string;
  start: number;
  padding: number;
  reset: ResetPolicy;
  scope: SequenceScope;
  zeros: boolean;
  manual: boolean;
  lock: boolean;
  status: 'Active' | 'Inactive';
}

const tpl = (id: number, name: string, module: string, description: string, format: string, padding = 6, status: 'Active' | 'Inactive' = 'Active', reset: ResetPolicy = 'Yearly'): FormatTemplate => ({
  id: `FT-${String(id).padStart(2, '0')}`, name, module, description, format, start: 1, padding, reset, scope: 'By Site', zeros: true, manual: false, lock: true, status
});

export const FORMAT_TEMPLATES: FormatTemplate[] = [
  tpl(1, 'Work Order No.', 'Maintenance', 'Auto numbering for maintenance work orders.', 'WO-{SITE}-{YYYY}-{MM}-{####}'),
  tpl(2, 'Asset No.', 'Asset360 – Asset', 'Unique number for every registered asset.', 'AST-{YYYY}-{####}'),
  tpl(3, 'Inspection No.', 'Inspection', 'Inspection and audit records.', 'INSP-{YYYY}{MM}-{####}', 5, 'Active', 'Monthly'),
  tpl(4, 'Inventory Issue No.', 'Inventory', 'Material issue slips per warehouse.', 'ISS-{SITE}-{####}'),
  tpl(5, 'Job Order No.', 'WIP / Operations', 'Job orders for operations and WIP.', 'JOB-{YYYY}-{####}'),
  tpl(6, 'Employee ID', 'People360 – People', 'Permanent employee identifier.', 'EMP-{####}', 6, 'Active', 'Continuous'),
  tpl(7, 'Visitor Pass No.', 'Visitor Management', 'Daily visitor passes.', 'VIS-{YYYY}{MM}{DD}-{####}', 4, 'Active', 'Daily'),
  tpl(8, 'Access Card No.', 'Access Control', 'Physical access cards.', 'CARD-{####}', 6, 'Active', 'Continuous'),
  tpl(9, 'Purchase Order No.', 'Procurement', 'Purchase orders raised to suppliers.', 'PO-{ORG}-{YYYY}-{####}', 6, 'Inactive'),
  tpl(10, 'Service Request No.', 'Service Desk', 'Service requests by department.', 'SR-{DEPT}-{####}', 6, 'Inactive', 'Continuous')
];

export interface TokenDef {
  kind: TokenKind;
  code: string;
  label: string;
  /** Short name shown under a chip in the builder */
  short: string;
  icon: LucideIconData;
}

/** "Available Tokens (Drag & Drop)" */
export const TOKEN_CATALOG: TokenDef[] = [
  { kind: 'YYYY', code: '{YYYY}', label: 'Year (4-digit)', short: 'Year', icon: Calendar },
  { kind: 'YY', code: '{YY}', label: 'Year (2-digit)', short: 'Year (2)', icon: Calendar },
  { kind: 'MM', code: '{MM}', label: 'Month (01–12)', short: 'Month', icon: Calendar },
  { kind: 'DD', code: '{DD}', label: 'Day (01–31)', short: 'Day', icon: Calendar },
  { kind: 'SITE', code: '{SITE}', label: 'Site Code', short: 'Site Code', icon: Building2 },
  { kind: 'ORG', code: '{ORG}', label: 'Org Code', short: 'Org Code', icon: Network },
  { kind: 'DEPT', code: '{DEPT}', label: 'Department', short: 'Department', icon: Layers },
  { kind: 'TYPE', code: '{TYPE}', label: 'Type Code', short: 'Type Code', icon: User },
  { kind: 'SEQ', code: '{####}', label: 'Sequence (Variable)', short: 'Sequence', icon: Hash },
  { kind: 'TEXT', code: '{TEXT}', label: 'Custom Text', short: 'Text', icon: Type }
];

export const SAMPLE_ORG = { org: 'PIQ', dept: 'MNT', type: 'PM' };
