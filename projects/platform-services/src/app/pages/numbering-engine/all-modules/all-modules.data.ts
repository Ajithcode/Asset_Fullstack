import {
  ArrowLeftRight, Box, Calendar, ClipboardCheck, CreditCard, Factory, FileText, Gauge, Headset, IdCard, LucideIconData, Package, Receipt, ShieldCheck,
  ShoppingCart, Trash2, TriangleAlert, Truck, Users, Wrench
} from 'lucide-angular';
import { ResetPolicy } from '../numbering-format';

export type ModuleStatus = 'Active' | 'Pending' | 'Disabled';

export interface ModuleConfig {
  id: number;
  module: string;
  group: string;
  icon: LucideIconData;
  format: string;
  /** Last issued sequence value */
  current: number;
  padding: number;
  /** null: numbered without a format (api mode) */
  reset: ResetPolicy | null;
  status: ModuleStatus;
  site: string;
  /** Api mode: its format's id, the next number, and what numbers it when it has no format */
  ruleId?: string;
  next?: string;
  source?: string;
}

export const MODULE_GROUPS = ['Maintenance', 'Assets', 'Inspection', 'Inventory', 'Operations', 'Procurement', 'Service Desk', 'Security', 'Financial', 'People', 'Quality', 'Documents'];

const m = (id: number, module: string, group: string, icon: LucideIconData, format: string, current: number, padding: number, reset: ResetPolicy, status: ModuleStatus = 'Active', site = 'S03'): ModuleConfig =>
  ({ id, module, group, icon, format, current, padding, reset, status, site });

export const MODULE_CONFIGS: ModuleConfig[] = [
  m(1, 'Work Order (Maintenance)', 'Maintenance', Wrench, 'WO-{SITE}-{YYYY}-{#####}', 4561, 6, 'Yearly'),
  m(2, 'Asset Registration', 'Assets', Box, 'AST-{YYYY}-{####}', 872, 6, 'Yearly'),
  m(3, 'Inspection', 'Inspection', ClipboardCheck, 'INSP-{SITE}-{#####}', 397, 6, 'Yearly', 'Active', 'S03'),
  m(4, 'Inventory Issue', 'Inventory', Package, 'ISS-{WH}-{#####}', 7520, 6, 'Yearly', 'Active', 'MA1'),
  m(5, 'Job Order (WIP)', 'Operations', Factory, 'JOB-{YYYY}-{#####}', 244, 6, 'Yearly'),
  m(6, 'Purchase Order', 'Procurement', ShoppingCart, 'PO-{YYYY}-{#####}', 1872, 6, 'Yearly'),
  m(7, 'Service Request', 'Service Desk', Headset, 'SR-{DEPT}-{#####}', 561, 6, 'Continuous'),
  m(8, 'Visitor Pass', 'Security', IdCard, 'VIS-{YYYYMMDD}-{#####}', 63, 4, 'Daily'),
  m(9, 'Access Card', 'Security', CreditCard, 'CARD-{#####}', 8941, 6, 'Continuous'),
  m(10, 'Incident / Exception', 'Quality', TriangleAlert, 'INC-{SITE}-{#####}', 230, 6, 'Yearly', 'Pending'),
  m(11, 'Goods Receipt', 'Inventory', Truck, 'GRN-{YYYY}-{#####}', 3311, 6, 'Yearly'),
  m(12, 'Stock Transfer', 'Inventory', ArrowLeftRight, 'STR-{WH}-{#####}', 918, 6, 'Yearly', 'Active', 'MA1'),
  m(13, 'Invoice', 'Financial', Receipt, 'INV-{YYYY}-{#####}', 6402, 6, 'Yearly'),
  m(14, 'Payment Voucher', 'Financial', Receipt, 'PV-{YYYYMM}-{#####}', 148, 5, 'Monthly'),
  m(15, 'Contract', 'Procurement', FileText, 'CTR-{YYYY}-{#####}', 211, 5, 'Yearly'),
  m(16, 'PM Schedule', 'Maintenance', Calendar, 'PM-{SITE}-{#####}', 2033, 6, 'Yearly'),
  m(17, 'Permit to Work', 'Maintenance', ShieldCheck, 'PTW-{SITE}-{YYYY}-{#####}', 0, 5, 'Yearly', 'Pending'),
  m(18, 'Asset Transfer', 'Assets', ArrowLeftRight, 'ATR-{YYYY}-{#####}', 452, 5, 'Yearly'),
  m(19, 'Asset Disposal', 'Assets', Trash2, 'DSP-{YYYY}-{#####}', 34, 5, 'Yearly', 'Disabled'),
  m(20, 'Calibration Certificate', 'Inspection', Gauge, 'CAL-{YYYY}-{#####}', 77, 5, 'Yearly'),
  m(21, 'Employee', 'People', Users, 'EMP-{#####}', 15762, 6, 'Continuous'),
  m(22, 'Checklist Run', 'Inspection', ClipboardCheck, 'CHK-{YYYYMM}-{#####}', 0, 6, 'Monthly', 'Pending'),
  m(23, 'Meter Reading', 'Operations', Gauge, 'MTR-{SITE}-{#####}', 5120, 6, 'Yearly'),
  m(24, 'Controlled Document', 'Documents', FileText, 'DOC-{DEPT}-{#####}', 689, 5, 'Continuous')
];

export const PAGE_SIZES = [10, 25];
