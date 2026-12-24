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
/** Data-source codes: FE frontend input, LM linked master, BE backend processing, FD field device, EXT external integration. */
export type DataSource = 'FE' | 'LM' | 'BE' | 'FD' | 'EXT';

export interface CompoundPart {
  key: string;
  label: string;
  unit: string;
}

export interface CustomField {
  /** API id (Mongo ObjectId); built-in asset fields use "builtin:<name>". */
  id: string;
  scope: FieldScope;
  /** Asset category name (scope 'category') or component type (scope 'component'); empty for asset fields. */
  appliesTo: string;
  /** Asset category id for category fields; empty otherwise. */
  appliesToId: string;
  /** Machine name: lowercase letters, digits and underscores. */
  name: string;
  label: string;
  type: FieldType;
  /** Field group name (shown as "Category" in the field lists); empty when unassigned. */
  group: string;
  /** Field group id; empty when unassigned. */
  groupId: string;
  required: boolean;
  showInDetails: boolean;
  searchable: boolean;
  defaultValue: string;
  /** Choices for Dropdown and Multi-select fields. */
  options: string[];
  /** Sub-field labels for Compound fields, e.g. Length / Width / Height. */
  parts: string[];
  /** Stored sub-field definitions (keys and units are kept across edits). */
  partDefs: CompoundPart[];
  /** Record list a Lookup field picks from. */
  lookupSource: string;
  description: string;
  /** Help text shown next to the input on the form. */
  tooltip: string;
  status: FieldStatus;
  /** Position within its group. */
  order: number;
  // The settings below are optional so callers that only read fields (e.g. the asset detail tab) can build a CustomField.
  /** Unit for Unit-based Numeric fields, e.g. kVA. */
  unit?: string;
  /** Expression for Calculated fields, e.g. {fuel_tank_capacity} / {fuel_burn_rate}. */
  formula?: string;
  /** Owner system for Read-only Integration fields. */
  integrationSource?: string;
  /** Key the field is exposed under in the Assets API and integrations. */
  apiKey?: string;
  /** Category fields: also apply to the category's sub-categories and asset types. */
  inherit?: boolean;
  /** Validation rules: numeric min / max, text max length and pattern. */
  minValue?: string;
  maxValue?: string;
  maxLength?: string;
  pattern?: string;
  /** Conditional visibility: show only when another field (by name) has this value; empty = always visible. */
  visibleWhenField?: string;
  visibleWhenValue?: string;
  /** Roles allowed to edit the value (other roles see it read-only); empty = all editors. */
  editRoles?: string[];
  /** Schema version this field definition was last changed in. */
  schemaVersion?: number;
  /** When and by whom the definition was last saved (from the API; empty when unknown). */
  updatedAt?: string;
  updatedBy?: string;
}

export interface FieldGroup {
  id: string;
  name: string;
  description: string;
  status: FieldStatus;
  /** Whether the group organises the asset form or the component form (default Asset). */
  kind: 'Asset' | 'Component';
  /** Position in the groups list. */
  order: number;
}

export interface LayoutSection {
  /** Field group id the section is for. */
  groupId: string;
  /** Field group name the section is for. */
  group: string;
  fieldIds: string[];
}

export interface FieldLayout {
  id: string;
  name: string;
  /** Asset type id; empty for a layout that applies to all assets. */
  assetTypeId: string;
  /** Asset type name, or "All Assets". */
  assetType: string;
  description: string;
  status: FieldStatus;
  sections: LayoutSection[];
}

export const ALL_ASSETS = 'All Assets';

/** Lookup sources a field can read from; their records are empty until a master data API serves them. */
export const LOOKUP_SOURCES: Record<string, string[]> = {
  Suppliers: [],
  Manufacturers: [],
  Locations: [],
  Users: [],
};

export const BUILT_IN_PREFIX = 'builtin:';

export function isBuiltIn(f: Pick<CustomField, 'id'>): boolean {
  return f.id.startsWith(BUILT_IN_PREFIX);
}

/** A standard (built-in) asset field as a CustomField, so layouts can place it like any other. */
export function builtInField(name: string, label: string, type: FieldType = 'Text', required = false): CustomField {
  return {
    id: BUILT_IN_PREFIX + name, scope: 'asset', appliesTo: '', appliesToId: '', name, label, type, group: '', groupId: '', required,
    showInDetails: true, searchable: true, defaultValue: '', options: [], parts: [], partDefs: [], lookupSource: '',
    description: 'Built-in asset field', tooltip: '', status: 'Active', order: 0,
    unit: '', formula: '', integrationSource: '', apiKey: 'asset.' + name, inherit: false, minValue: '', maxValue: '',
    maxLength: '', pattern: '', visibleWhenField: '', visibleWhenValue: '', editRoles: [], schemaVersion: 0, updatedAt: '', updatedBy: '',
  };
}

/** Built-in asset fields every layout must include. */
export const SYSTEM_FIELDS: CustomField[] = [builtInField('asset_name', 'Asset Name', 'Text', true), builtInField('asset_tag', 'Asset Tag / ID', 'Text', true)];

/** Standard asset fields layouts can place (the API's list; replaced by GET available-fields once loaded). */
export const BUILT_IN_FIELDS: CustomField[] = [
  ...SYSTEM_FIELDS,
  builtInField('barcode', 'Barcode / QR Code'),
  builtInField('rfid_tag_id', 'RFID Tag ID'),
  builtInField('model', 'Model'),
  builtInField('manufacturer', 'Manufacturer'),
];

export function typeClass(type: FieldType): string {
  return 'type--' + type.toLowerCase().replace(/[^a-z]+/g, '-');
}

/** Display names for some types; other types show as-is. */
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
  if (f.type === 'Read-only Integration') return /iot|sensor|plc|telemetry/i.test(f.integrationSource ?? '') ? 'FD' : 'EXT';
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

/** Standard asset-master fields owned by other services; they must not be recreated as custom fields. */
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
