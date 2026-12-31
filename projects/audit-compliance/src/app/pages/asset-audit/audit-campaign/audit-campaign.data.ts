import { rdIso, mockOnly } from 'shared-ui';
/** Sample data of the Audit Campaigns page */

export type CampaignStatus = 'Planned' | 'In Progress' | 'Completed' | 'Overdue' | 'Draft';
export type AuditType = 'Physical Audit' | 'Stock Audit' | 'Condition Audit' | 'Compliance Audit' | 'Cycle Count';

export interface Campaign {
  code: string;
  name: string;
  type: AuditType;
  scope: string;
  locations: string;
  start: string;
  end: string;
  progress: number;
  status: CampaignStatus;
  owner: string;
  /** Audit accuracy of a completed campaign (%) */
  accuracy?: number;
  notes?: string;
  /** Live data only */
  totalAssets?: number;
  checkedAssets?: number;
}

export const AUDIT_TYPES: AuditType[] = ['Physical Audit', 'Stock Audit', 'Condition Audit', 'Compliance Audit', 'Cycle Count'];
export const CAMPAIGN_STATUSES: CampaignStatus[] = ['Planned', 'In Progress', 'Completed', 'Overdue', 'Draft'];
export const LOCATION_OPTIONS = ['Riverside Plant', 'Central Warehouse', 'Tech Park Office', 'All Locations'];
export const CATEGORY_OPTIONS = ['IT', 'Office', 'AV', 'Spares', 'Consumables', 'Plant', 'Vehicles', 'Field Tools', 'All Assets'];
export const OWNERS = ['Demo Admin', 'Rohan Desai', 'Isha Verma', 'Meera Iyer', 'Isha Verma'];
export const PERIODS = ['This Year', 'This Quarter', 'This Month', 'All Time'] as const;
export type Period = (typeof PERIODS)[number];

/** Pill colour of each audit type */
export const TYPE_TONES: Record<AuditType, string> = {
  'Physical Audit': 'purple', 'Stock Audit': 'blue', 'Condition Audit': 'amber', 'Compliance Audit': 'purple', 'Cycle Count': 'green'
};

const c = (
  code: number, name: string, type: AuditType, scope: string, locations: string, start: string, end: string, progress: number,
  status: CampaignStatus, owner: string, accuracy?: number
): Campaign => ({ code: `AUD-2026-${String(code).padStart(3, '0')}`, name, type, scope, locations, start, end, progress, status, owner, accuracy });

export const SEED_CAMPAIGNS: Campaign[] = mockOnly(() => [
  c(1, 'Annual Asset Verification – Tech Park Office', 'Physical Audit', 'IT, Office, AV', 'Tech Park Office', rdIso('2026-11-01'), rdIso('2026-11-07'), 100, 'Completed', 'Demo Admin', 98.6),
  c(2, 'Warehouse Stock Audit – Q4', 'Stock Audit', 'Spares & Consumables', 'Central Warehouse', rdIso('2026-11-10'), rdIso('2026-11-15'), 80, 'In Progress', 'Rohan Desai'),
  c(3, 'Critical Equipment Audit', 'Condition Audit', 'Plant & Operations Assets', 'Riverside Plant, Tech Park Office', rdIso('2026-11-15'), rdIso('2026-11-20'), 60, 'In Progress', 'Meera Iyer'),
  c(4, 'Compliance Audit – ISO 55001', 'Compliance Audit', 'All Assets (Selected)', 'All Locations', rdIso('2026-11-20'), rdIso('2026-11-30'), 0, 'Planned', 'Isha Verma'),
  c(5, 'Mobile Assets Audit – All Sites', 'Physical Audit', 'Vehicles, Field Tools', 'Central Warehouse, Tech Park Office', rdIso('2026-12-01'), rdIso('2026-12-10'), 0, 'Planned', 'Isha Verma'),
  c(6, 'Q1 Asset Verification – All Sites', 'Physical Audit', 'IT, Office, AV', 'All Locations', rdIso('2027-01-10'), rdIso('2027-01-25'), 0, 'Draft', 'Demo Admin'),
  c(7, 'IT Asset Verification – Floor 1', 'Physical Audit', 'IT', 'Tech Park Office', rdIso('2026-10-05'), rdIso('2026-10-09'), 100, 'Completed', 'Rohan Desai', 99.2),
  c(8, 'Spare Parts Cycle Count – Oct', 'Cycle Count', 'Spares', 'Central Warehouse', rdIso('2026-10-12'), rdIso('2026-10-14'), 100, 'Completed', 'Meera Iyer', 98.1),
  c(9, 'Fleet Condition Audit', 'Condition Audit', 'Vehicles', 'Riverside Plant, Central Warehouse', rdIso('2026-10-15'), rdIso('2026-10-25'), 100, 'Completed', 'Isha Verma', 98.9),
  c(10, 'Fire Safety Compliance Audit', 'Compliance Audit', 'Plant', 'Riverside Plant', rdIso('2026-09-01'), rdIso('2026-09-10'), 100, 'Completed', 'Isha Verma', 97.8),
  c(11, 'Office Furniture Verification', 'Physical Audit', 'Office', 'Tech Park Office', rdIso('2026-08-03'), rdIso('2026-08-07'), 100, 'Completed', 'Demo Admin', 99.4),
  c(12, 'Consumables Stock Count – Q3', 'Stock Audit', 'Consumables', 'Central Warehouse', rdIso('2026-07-06'), rdIso('2026-07-10'), 100, 'Completed', 'Rohan Desai', 98.6),
  c(13, 'Generator Condition Review', 'Condition Audit', 'Plant', 'Riverside Plant', rdIso('2026-06-08'), rdIso('2026-06-12'), 100, 'Completed', 'Meera Iyer', 98.3),
  c(14, 'Branch Asset Verification – Tech Park Office', 'Physical Audit', 'IT, Office', 'Tech Park Office', rdIso('2026-05-11'), rdIso('2026-05-15'), 100, 'Completed', 'Isha Verma', 99.0),
  c(15, 'ISO 9001 Asset Records Audit', 'Compliance Audit', 'All Assets (Selected)', 'All Locations', rdIso('2026-04-06'), rdIso('2026-04-17'), 100, 'Completed', 'Isha Verma', 98.2),
  c(16, 'Spares Stock Audit – Q1', 'Stock Audit', 'Spares', 'Central Warehouse', rdIso('2026-03-09'), rdIso('2026-03-13'), 100, 'Completed', 'Rohan Desai', 98.7),
  c(17, 'AV Equipment Verification', 'Physical Audit', 'AV', 'Tech Park Office', rdIso('2026-02-16'), rdIso('2026-02-18'), 100, 'Completed', 'Demo Admin', 98.5),
  c(18, 'Field Tools Physical Count', 'Physical Audit', 'Field Tools', 'Riverside Plant', rdIso('2026-02-02'), rdIso('2026-02-06'), 100, 'Completed', 'Isha Verma', 98.8),
  c(19, 'Year-start Stock Audit', 'Stock Audit', 'Spares & Consumables', 'Central Warehouse', rdIso('2026-01-12'), rdIso('2026-01-16'), 100, 'Completed', 'Meera Iyer', 98.4),
  c(20, 'Central Warehouse Verification', 'Physical Audit', 'IT, Office, Vehicles', 'Central Warehouse', rdIso('2026-11-18'), rdIso('2026-12-05'), 45, 'In Progress', 'Isha Verma'),
  c(21, 'Warehouse Racking Condition Audit', 'Condition Audit', 'Plant', 'Central Warehouse', rdIso('2026-11-24'), rdIso('2026-12-08'), 35, 'In Progress', 'Rohan Desai'),
  c(22, 'Network Equipment Verification', 'Physical Audit', 'IT', 'Riverside Plant, Tech Park Office', rdIso('2026-11-25'), rdIso('2026-12-04'), 70, 'In Progress', 'Demo Admin'),
  c(23, 'Consumables Cycle Count – Nov', 'Cycle Count', 'Consumables', 'Central Warehouse', rdIso('2026-11-26'), rdIso('2026-12-03'), 50, 'In Progress', 'Rohan Desai'),
  c(24, 'Environmental Permit Asset Audit', 'Compliance Audit', 'Plant', 'Riverside Plant', rdIso('2026-11-02'), rdIso('2026-11-20'), 65, 'Overdue', 'Isha Verma'),
  c(25, 'Vehicle Stock Audit – Central Warehouse', 'Stock Audit', 'Vehicles', 'Central Warehouse', rdIso('2026-11-05'), rdIso('2026-11-25'), 40, 'Overdue', 'Isha Verma')
], []);

export interface CampaignTemplate {
  name: string;
  type: AuditType;
  scope: string;
  days: number;
  description: string;
}

export const TEMPLATES: CampaignTemplate[] = [
  { name: 'Annual Asset Verification', type: 'Physical Audit', scope: 'IT, Office, AV', days: 7, description: 'Tag scan and condition check of all tagged assets at a site.' },
  { name: 'Quarterly Stock Audit', type: 'Stock Audit', scope: 'Spares & Consumables', days: 5, description: 'Count of store items against the inventory ledger.' },
  { name: 'Critical Equipment Condition Audit', type: 'Condition Audit', scope: 'Plant & Operations Assets', days: 5, description: 'Condition rating and photo evidence for critical equipment.' },
  { name: 'ISO 55001 Compliance Audit', type: 'Compliance Audit', scope: 'All Assets (Selected)', days: 10, description: 'Checks asset records and lifecycle evidence against ISO 55001.' },
  { name: 'Monthly Cycle Count', type: 'Cycle Count', scope: 'Spares', days: 3, description: 'Rolling count of high-value spare parts.' }
];

export interface Finding {
  id: string;
  campaign: string;
  finding: string;
  severity: 'High' | 'Medium' | 'Low';
  action: string;
  owner: string;
  due: string;
  status: 'Open' | 'In Progress' | 'Resolved';
}

export const SEED_FINDINGS: Finding[] = mockOnly(() => [
  { id: 'FND-0141', campaign: 'AUD-2026-001', finding: '38 assets not found at Riverside Plant', severity: 'High', action: 'Investigate and raise write-off requests', owner: 'Rohan Desai', due: rdIso('2026-12-10'), status: 'In Progress' },
  { id: 'FND-0142', campaign: 'AUD-2026-001', finding: '56 assets at a different location than registered', severity: 'Medium', action: 'Update locations in the asset register', owner: 'Demo Admin', due: rdIso('2026-12-06'), status: 'Open' },
  { id: 'FND-0143', campaign: 'AUD-2026-002', finding: 'Bin card mismatch for 12 spare part SKUs', severity: 'Medium', action: 'Recount and adjust stock ledger', owner: 'Rohan Desai', due: rdIso('2026-12-08'), status: 'Open' },
  { id: 'FND-0144', campaign: 'AUD-2026-003', finding: 'Pump P-204 vibration above limit', severity: 'High', action: 'Raise corrective maintenance work order', owner: 'Meera Iyer', due: rdIso('2026-12-04'), status: 'In Progress' },
  { id: 'FND-0145', campaign: 'AUD-2026-010', finding: 'Two extinguishers past inspection date', severity: 'Low', action: 'Schedule re-inspection', owner: 'Isha Verma', due: rdIso('2026-09-20'), status: 'Resolved' },
  { id: 'FND-0146', campaign: 'AUD-2026-024', finding: 'Permit evidence missing for 4 assets', severity: 'High', action: 'Collect permits from site office', owner: 'Isha Verma', due: rdIso('2026-12-05'), status: 'Open' }
], []);

export interface CampaignForm {
  name: string;
  type: AuditType;
  scope: string;
  locations: string;
  start: string;
  end: string;
  owner: string;
  status: CampaignStatus;
  notes: string;
}

export const EMPTY_FORM: CampaignForm = {
  name: '', type: 'Physical Audit', scope: '', locations: 'Riverside Plant', start: rdIso('2026-12-07'), end: rdIso('2026-12-14'), owner: 'Demo Admin', status: 'Planned', notes: ''
};
