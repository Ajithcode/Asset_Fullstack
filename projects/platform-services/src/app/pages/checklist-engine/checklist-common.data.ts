/** Seed data shared by the Checklist Engine pages (templates, categories, item types). */

export type TemplateStatus = 'Active' | 'Draft' | 'Inactive';
export type ApplicableTo = 'Asset' | 'Location' | 'Project';
export type ItemType = 'Numeric' | 'Single Select' | 'Yes / No' | 'Text' | 'Attachment' | 'Signature';

/** Icon keys resolved to lucide icons in checklist-common.ts */
export type TemplateIconKey = 'gear' | 'shield' | 'hardhat' | 'clipboard' | 'leaf' | 'file' | 'box' | 'briefcase' | 'zap' | 'building';

export interface VersionEntry { version: string; date: string; by: string; note: string; }
export interface HistoryEntry { at: string; by: string; text: string; }

export interface ChecklistTemplate {
  id: string;
  name: string;
  category: string;
  applicableTo: ApplicableTo;
  items: number;
  version: string;
  status: TemplateStatus;
  /** ISO local date-time, "2026-11-27T10:24" */
  updated: string;
  icon: TemplateIconKey;
  createdBy: string;
  createdOn: string;
  frequency: string;
  description: string;
  /** Active assignments to assets / locations */
  assignments: number;
  versions: VersionEntry[];
  history: HistoryEntry[];
}

export interface TemplateItem { name: string; type: ItemType; mandatory: boolean; }

export const CATEGORIES: { name: string; description: string }[] = [
  { name: 'Maintenance', description: 'Preventive and corrective maintenance checks' },
  { name: 'Compliance', description: 'Regulatory and statutory inspections' },
  { name: 'Safety', description: 'HSE, permits and safety audits' },
  { name: 'Environment', description: 'Environmental monitoring and waste' },
  { name: 'Operations', description: 'Daily operations, handovers and WIP' },
  { name: 'Inventory', description: 'Receipt, storage and stock checks' },
  { name: 'Quality', description: 'Quality inspections and release' },
  { name: 'Calibration', description: 'Instrument calibration records' },
  { name: 'Facility', description: 'Housekeeping and facility upkeep' },
  { name: 'Security', description: 'Patrols and access control' },
  { name: 'Fleet', description: 'Vehicle and mobile equipment checks' },
  { name: 'Project', description: 'Commissioning, snagging and handover' }
];

/** Pill colour per category (mnt-base .pill--*) */
export const CATEGORY_TONE: Record<string, string> = {
  Maintenance: 'purple', Compliance: 'blue', Safety: 'red', Environment: 'green', Operations: 'amber', Inventory: 'sky',
  Quality: 'green', Calibration: 'blue', Facility: 'amber', Security: 'red', Fleet: 'sky', Project: 'purple'
};

export const ITEM_TYPES: ItemType[] = ['Numeric', 'Single Select', 'Yes / No', 'Text', 'Attachment', 'Signature'];
export const APPLICABLE_TO: ApplicableTo[] = ['Asset', 'Location', 'Project'];
export const FREQUENCIES = ['Daily', 'Weekly', 'Monthly', 'Quarterly', 'Annually', 'On Demand'];
export const PEOPLE = ['Ananth S.', 'Priya M.', 'Rahul K.', 'Fatima A.', 'Omar H.', 'Demo Admin'];

type Seed = [name: string, category: string, applicableTo: ApplicableTo, items: number, version: string, status: TemplateStatus, updated: string, icon: TemplateIconKey, assignments: number, frequency: string];

// First 10 rows are the design; the rest bring the totals to the design KPIs (36 templates, 1,286 items, 128 assignments).
const SEEDS: Seed[] = [
  ['Compressor – Daily Inspection', 'Maintenance', 'Asset', 18, 'v3.0', 'Active', '2026-11-27T10:24', 'gear', 14, 'Daily'],
  ['Fire Pump – Monthly Checklist', 'Compliance', 'Asset', 26, 'v2.1', 'Active', '2026-11-26T16:10', 'shield', 8, 'Monthly'],
  ['Workplace HSE Inspection', 'Safety', 'Location', 34, 'v1.5', 'Active', '2026-11-25T14:32', 'hardhat', 6, 'Weekly'],
  ['Preventive Maintenance (HVAC)', 'Maintenance', 'Asset', 22, 'v4.0', 'Active', '2026-11-24T11:08', 'clipboard', 9, 'Monthly'],
  ['Water Quality – Tank Inspection', 'Environment', 'Asset', 16, 'v1.3', 'Active', '2026-11-23T15:27', 'leaf', 4, 'Weekly'],
  ['Facility – Daily Housekeeping', 'Operations', 'Location', 20, 'v2.0', 'Active', '2026-11-22T09:40', 'file', 7, 'Daily'],
  ['Warehouse Safety Audit', 'Safety', 'Location', 28, 'v1.2', 'Draft', '2026-11-21T16:05', 'box', 0, 'Monthly'],
  ['Tool Calibration Checklist', 'Compliance', 'Asset', 14, 'v1.1', 'Draft', '2026-11-20T11:50', 'briefcase', 0, 'Quarterly'],
  ['Electrical Panel Inspection', 'Maintenance', 'Asset', 32, 'v3.2', 'Active', '2026-11-19T14:10', 'zap', 6, 'Monthly'],
  ['Office Fitout – Handover Checklist', 'Operations', 'Project', 40, 'v1.0', 'Active', '2026-11-18T10:25', 'building', 2, 'On Demand'],
  ['Generator – Weekly Run Test', 'Maintenance', 'Asset', 30, 'v2.4', 'Active', '2026-11-17T09:15', 'zap', 5, 'Weekly'],
  ['Chiller Plant Inspection', 'Maintenance', 'Asset', 48, 'v3.1', 'Active', '2026-11-16T14:40', 'gear', 4, 'Weekly'],
  ['Fire Alarm Panel Test', 'Compliance', 'Asset', 24, 'v1.8', 'Active', '2026-11-15T11:05', 'shield', 4, 'Monthly'],
  ['Lift / Elevator Monthly Check', 'Compliance', 'Asset', 36, 'v2.0', 'Active', '2026-11-14T16:20', 'building', 3, 'Monthly'],
  ['Confined Space Entry Permit', 'Safety', 'Location', 56, 'v1.4', 'Active', '2026-11-13T10:30', 'hardhat', 3, 'On Demand'],
  ['Forklift Pre-Use Check', 'Safety', 'Asset', 22, 'v2.2', 'Active', '2026-11-12T08:45', 'box', 5, 'Daily'],
  ['Air Quality Monitoring', 'Environment', 'Location', 28, 'v1.1', 'Active', '2026-11-11T13:10', 'leaf', 3, 'Weekly'],
  ['Waste Segregation Audit', 'Environment', 'Location', 26, 'v1.0', 'Draft', '2026-11-10T15:55', 'leaf', 0, 'Monthly'],
  ['Goods Receipt Inspection', 'Inventory', 'Location', 34, 'v1.6', 'Active', '2026-11-09T12:00', 'box', 4, 'On Demand'],
  ['Cycle Count Verification', 'Inventory', 'Location', 30, 'v1.2', 'Active', '2026-11-08T10:10', 'clipboard', 3, 'Monthly'],
  ['Spare Parts Storage Audit', 'Inventory', 'Location', 38, 'v1.0', 'Inactive', '2026-11-07T09:00', 'box', 0, 'Quarterly'],
  ['Shift Handover Checklist', 'Operations', 'Location', 32, 'v2.5', 'Active', '2026-11-06T17:30', 'file', 4, 'Daily'],
  ['Production Line Start-Up', 'Operations', 'Asset', 54, 'v3.0', 'Active', '2026-11-05T07:50', 'gear', 3, 'Daily'],
  ['Quality Inspection – Incoming Material', 'Quality', 'Asset', 40, 'v1.9', 'Active', '2026-11-04T11:25', 'clipboard', 3, 'On Demand'],
  ['Product Quality Release', 'Quality', 'Asset', 52, 'v2.1', 'Active', '2026-11-03T14:05', 'file', 3, 'On Demand'],
  ['Instrument Calibration Record', 'Calibration', 'Asset', 36, 'v1.3', 'Active', '2026-11-02T10:45', 'briefcase', 3, 'Annually'],
  ['Pressure Gauge Calibration', 'Calibration', 'Asset', 28, 'v1.0', 'Draft', '2026-11-01T16:15', 'briefcase', 0, 'Annually'],
  ['Facility – Weekly Deep Cleaning', 'Facility', 'Location', 64, 'v1.7', 'Active', '2026-10-31T09:30', 'building', 3, 'Weekly'],
  ['Pest Control Inspection', 'Facility', 'Location', 24, 'v1.2', 'Active', '2026-10-30T13:40', 'leaf', 3, 'Monthly'],
  ['Security Patrol Checklist', 'Security', 'Location', 40, 'v2.0', 'Active', '2026-10-29T22:10', 'shield', 3, 'Daily'],
  ['Access Control Audit', 'Security', 'Location', 40, 'v1.1', 'Inactive', '2026-10-28T11:00', 'shield', 0, 'Quarterly'],
  ['Vehicle Daily Inspection', 'Fleet', 'Asset', 38, 'v2.3', 'Active', '2026-10-27T07:20', 'gear', 4, 'Daily'],
  ['Fleet Tyre & Brake Check', 'Fleet', 'Asset', 30, 'v1.4', 'Active', '2026-10-26T15:35', 'gear', 1, 'Weekly'],
  ['Project Snagging Checklist', 'Project', 'Project', 72, 'v1.0', 'Active', '2026-10-25T10:00', 'building', 2, 'On Demand'],
  ['Asset Commissioning Checklist', 'Project', 'Project', 68, 'v1.5', 'Active', '2026-10-24T12:30', 'clipboard', 3, 'On Demand'],
  ['HVAC Filter Replacement', 'Maintenance', 'Asset', 46, 'v1.6', 'Active', '2026-10-23T09:05', 'gear', 3, 'Quarterly']
];

/** "v3.2" → earlier versions down to v1.0 (newest first), the latest three kept */
function versionTrail(version: string, updated: string, createdOn: string, by: string): VersionEntry[] {
  const [major, minor] = version.replace('v', '').split('.').map(Number) as [number, number];
  const list: VersionEntry[] = [{ version, date: updated.slice(0, 10), by, note: 'Current published version' }];
  if (minor > 0) list.push({ version: `v${major}.${minor - 1}`, date: createdOn, by, note: 'Updated items and thresholds' });
  if (major > 1) list.push({ version: `v${major - 1}.0`, date: createdOn, by, note: 'Previous major version' });
  if (version !== 'v1.0' && !list.some((v) => v.version === 'v1.0')) list.push({ version: 'v1.0', date: createdOn, by, note: 'Initial version' });
  return list.slice(0, 3);
}

const DESCRIPTIONS: Record<string, string> = {
  'Compressor – Daily Inspection': 'Daily operational inspection checklist for air compressors including performance, safety and leakage checks.'
};

export const TEMPLATES: ChecklistTemplate[] = SEEDS.map(([name, category, applicableTo, items, version, status, updated, icon, assignments, frequency], i) => {
  const createdBy = i === 0 ? 'Ananth S.' : PEOPLE[i % PEOPLE.length]!;
  const createdOn = i === 0 ? '2026-10-12' : `2026-${String(4 + (i % 6)).padStart(2, '0')}-${String(3 + (i % 25)).padStart(2, '0')}`;
  return {
    id: `TPL-${String(i + 1).padStart(4, '0')}`,
    name, category, applicableTo, items, version, status, updated, icon, assignments, frequency,
    createdBy, createdOn,
    description: DESCRIPTIONS[name] ?? `${frequency} ${category.toLowerCase()} checklist for ${applicableTo.toLowerCase()} level inspections – ${name.toLowerCase()}.`,
    versions: versionTrail(version, updated, createdOn, createdBy),
    history: [
      { at: `${updated.slice(0, 10)} ${updated.slice(11)}`, by: createdBy, text: `Published ${version}` },
      { at: `${createdOn} 09:00`, by: createdBy, text: 'Template created' }
    ]
  };
});

/** Items of the Compressor template (the design's preview shows the first five) */
const COMPRESSOR_ITEMS: TemplateItem[] = [
  { name: 'Check operating pressure (bar)', type: 'Numeric', mandatory: true },
  { name: 'Check for abnormal noise / vibration', type: 'Single Select', mandatory: true },
  { name: 'Inspect for air leakage', type: 'Yes / No', mandatory: true },
  { name: 'Record discharge temperature (°C)', type: 'Numeric', mandatory: true },
  { name: 'Compressor running status', type: 'Single Select', mandatory: true },
  { name: 'Check oil level', type: 'Single Select', mandatory: true },
  { name: 'Inspect belt condition', type: 'Single Select', mandatory: true },
  { name: 'Drain condensate from receiver', type: 'Yes / No', mandatory: true },
  { name: 'Check air filter differential pressure', type: 'Numeric', mandatory: false },
  { name: 'Verify safety valve operation', type: 'Yes / No', mandatory: true },
  { name: 'Record running hours', type: 'Numeric', mandatory: true },
  { name: 'Check cooling fan operation', type: 'Yes / No', mandatory: false },
  { name: 'Inspect hoses and fittings', type: 'Single Select', mandatory: false },
  { name: 'Check motor current (A)', type: 'Numeric', mandatory: false },
  { name: 'Take equipment photo', type: 'Attachment', mandatory: false },
  { name: 'Confirm safe for operation', type: 'Yes / No', mandatory: true },
  { name: 'Enter remarks / observations', type: 'Text', mandatory: false },
  { name: 'Capture signature', type: 'Signature', mandatory: true }
];

const GENERIC_ITEMS: TemplateItem[] = [
  { name: 'Verify area is safe to inspect', type: 'Yes / No', mandatory: true },
  { name: 'Record reading / measurement', type: 'Numeric', mandatory: true },
  { name: 'Overall condition', type: 'Single Select', mandatory: true },
  { name: 'Check for visible damage', type: 'Yes / No', mandatory: true },
  { name: 'Check labels and signage', type: 'Yes / No', mandatory: false },
  { name: 'Cleanliness rating', type: 'Single Select', mandatory: false },
  { name: 'Record temperature (°C)', type: 'Numeric', mandatory: false },
  { name: 'Take photo evidence', type: 'Attachment', mandatory: false },
  { name: 'Enter remarks / observations', type: 'Text', mandatory: false },
  { name: 'Capture signature', type: 'Signature', mandatory: true }
];

/** The checklist items of a template (Compressor has its own list, others use the generic pattern) */
export function templateItems(t: ChecklistTemplate): TemplateItem[] {
  const pool = t.name === 'Compressor – Daily Inspection' ? COMPRESSOR_ITEMS : GENERIC_ITEMS;
  return Array.from({ length: t.items }, (_, i) => {
    const base = pool[i % pool.length]!;
    const round = Math.floor(i / pool.length);
    return round ? { ...base, name: `${base.name} (${round + 1})` } : base;
  });
}
