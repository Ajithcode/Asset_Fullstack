import { SAMPLE_ASSETS, SAMPLE_PEOPLE, SAMPLE_SITES, SAMPLE_VENDORS, mockOnly } from 'shared-ui';
export type FieldScope = 'asset' | 'component' | 'category';
export type FieldType =
  | 'Text'
  | 'Text Area'
  | 'Number'
  | 'Decimal'
  | 'Date'
  | 'Date-Time'
  | 'Dropdown'
  | 'Multi-select'
  | 'Checkbox'
  | 'Unit-based Numeric'
  | 'Lookup'
  | 'Asset Reference'
  | 'File'
  | 'Calculated'
  | 'Read-only Integration'
  | 'Compound';
export type FieldStatus = 'Active' | 'Inactive';
/** Data-source codes (review "Common rules"): FE frontend input, LM linked master, BE backend processing, FD field device, EXT external integration. */
export type DataSource = 'FE' | 'LM' | 'BE' | 'FD' | 'EXT';

export interface CustomField {
  id: number;
  scope: FieldScope;
  /** Asset category (scope 'category') or component type (scope 'component'); empty for asset fields. */
  appliesTo: string;
  /** Machine name: lowercase letters, digits and underscores. */
  name: string;
  label: string;
  type: FieldType;
  /** Field group name (shown as "Category" in the field lists); empty when unassigned. */
  group: string;
  required: boolean;
  showInDetails: boolean;
  searchable: boolean;
  defaultValue: string;
  /** Choices for Dropdown and Multi-select fields. */
  options: string[];
  /** Sub-field labels for Compound fields, e.g. Length / Width / Height. */
  parts: string[];
  /** Record list a Lookup field picks from. */
  lookupSource: string;
  description: string;
  /** Help text shown next to the input on the form. */
  tooltip: string;
  status: FieldStatus;
  /** Position within its group. */
  order: number;
  /** Unit for Unit-based Numeric fields, e.g. kVA. */
  unit: string;
  /** Expression for Calculated fields, e.g. {fuel_tank_capacity} / {fuel_burn_rate}. */
  formula: string;
  /** Owner system for Read-only Integration fields (ERP, Tracking & IoT…). */
  integrationSource: string;
  /** Key the field is exposed under in the Assets API and integrations. */
  apiKey: string;
  /** Category fields: also apply to the category's sub-categories and asset types. */
  inherit: boolean;
  /** Validation rules: numeric min / max, text max length and pattern. */
  minValue: string;
  maxValue: string;
  maxLength: string;
  pattern: string;
  /** Conditional visibility: show only when another field (by name) has this value; empty = always visible. */
  visibleWhenField: string;
  visibleWhenValue: string;
  /** Roles allowed to edit the value (other roles see it read-only); empty = all editors. */
  editRoles: string[];
  /** Schema version this field definition was last changed in. */
  schemaVersion: number;
}

export interface FieldGroup {
  name: string;
  description: string;
  status: FieldStatus;
  /** Whether the group organises the asset form or the component form (default Asset). */
  kind?: 'Asset' | 'Component';
  /** Position in the groups list. */
  order: number;
}

export interface LayoutSection {
  /** Field group name the section is for. */
  group: string;
  fieldIds: number[];
}

export interface FieldLayout {
  id: number;
  name: string;
  assetType: string;
  description: string;
  status: FieldStatus;
  sections: LayoutSection[];
}

export const ASSET_TYPES = ['Generator', 'Electrical', 'HVAC', 'IT Asset', 'Vehicle', 'All Assets'];

/** Asset category whose category-specific fields a layout's asset type can use. */
export const ASSET_TYPE_CATEGORY: Record<string, string> = {
  Generator: 'Power Generation',
  Electrical: 'Electrical Equipment',
  HVAC: 'HVAC',
  'IT Asset': 'IT Equipment',
  Vehicle: 'Material Handling',
  'All Assets': '',
};

/** Sample records for each lookup source, used for default values and form previews. */
export const LOOKUP_SOURCES: Record<string, string[]> = mockOnly(
  () => ({
    Suppliers: SAMPLE_VENDORS,
    Manufacturers: [...new Set(SAMPLE_ASSETS.map((x) => x.manufacturer))],
    Locations: SAMPLE_SITES.map((x) => x.name),
    Users: SAMPLE_PEOPLE.map((x) => x.name),
  }),
  { Suppliers: [], Manufacturers: [], Locations: [], Users: [] } as Record<string, string[]>,
);

function systemField(id: number, name: string, label: string): CustomField {
  return {
    id, scope: 'asset', appliesTo: '', name, label, type: 'Text', group: 'General Information', required: true,
    showInDetails: true, searchable: true, defaultValue: '', options: [], parts: [], lookupSource: '',
    description: 'Built-in asset field', tooltip: '', status: 'Active', order: 0,
    unit: '', formula: '', integrationSource: '', apiKey: 'asset.' + name, inherit: false, minValue: '', maxValue: '',
    maxLength: '', pattern: '', visibleWhenField: '', visibleWhenValue: '', editRoles: [], schemaVersion: 1,
  };
}

/** Built-in asset fields every layout must include; negative ids keep them apart from custom fields. */
export const SYSTEM_FIELDS: CustomField[] = [systemField(-1, 'asset_name', 'Asset Name'), systemField(-2, 'asset_tag', 'Asset Tag / ID')];

export function typeClass(type: FieldType): string {
  return 'type--' + type.toLowerCase().replace(/[^a-z]+/g, '-');
}

/** Review 4.10 names for the existing types; other types show as-is. */
const TYPE_LABELS: Partial<Record<FieldType, string>> = {
  Checkbox: 'Boolean',
  Lookup: 'Master Reference',
  'Read-only Integration': 'Read-only Integration Field',
};

export function typeLabel(type: FieldType): string {
  return TYPE_LABELS[type] ?? type;
}

/** Where a field's value comes from, for the data-source tag. */
export function fieldSource(f: CustomField): DataSource {
  if (f.type === 'Calculated') return 'BE';
  if (f.type === 'Read-only Integration') return /iot|sensor|plc|telemetry/i.test(f.integrationSource) ? 'FD' : 'EXT';
  if (f.type === 'Lookup' || f.type === 'Asset Reference') return 'LM';
  return 'FE';
}

export const DATA_SOURCE_LEGEND: { code: DataSource; label: string }[] = [
  { code: 'FE', label: 'Frontend Input (manual / configured)' },
  { code: 'LM', label: 'Linked Master (selected from another module)' },
  { code: 'BE', label: 'Backend Processing (generated / calculated)' },
  { code: 'FD', label: 'Field Device (RFID / BLE / GPS / sensors / PLC)' },
  { code: 'EXT', label: 'External Integration (ERP / HRMS / MES / BMS)' },
];

/**
 * Standard asset-master fields owned by other services. They must not be recreated as custom fields
 * (review §11: Warranty Expiry and Asset Condition were wrongly configured as custom fields).
 */
export const STANDARD_FIELDS: { pattern: RegExp; label: string; owner: string }[] = [
  { pattern: /warranty.*(expir|end)|expir.*warranty/, label: 'Warranty Expiry', owner: 'Warranty & Contracts' },
  { pattern: /(asset|physical|current) condition|^condition$/, label: 'Asset Condition', owner: 'Condition Service (Status & Condition)' },
  { pattern: /install(ation|ed)? date|date.*install/, label: 'Installation Date', owner: 'Asset Registration / Lifecycle' },
  { pattern: /operational status/, label: 'Operational Status', owner: 'Asset Status & Condition' },
  { pattern: /health score/, label: 'Health Score', owner: 'Health Calculation Engine' },
  { pattern: /lifecycle stage/, label: 'Lifecycle Stage', owner: 'Asset Lifecycle' },
  { pattern: /book value/, label: 'Book Value', owner: 'Financial / ERP' },
];

/** The standard field a name or label collides with, if any. */
export function standardFieldMatch(text: string): { label: string; owner: string } | null {
  const t = text.toLowerCase().replace(/\(.*?\)/g, ' ').replace(/[_\s]+/g, ' ').trim();
  if (!t) return null;
  return STANDARD_FIELDS.find((s) => s.pattern.test(t)) ?? null;
}
