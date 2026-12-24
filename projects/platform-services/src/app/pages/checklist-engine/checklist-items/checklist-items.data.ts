import { BookOpen, LayoutGrid, List, Shapes, Upload } from 'lucide-angular';
import { EngineTab, ItemType } from '../checklist-common';

export const PAGE_TITLE = 'Checklist Items';
export const PAGE_SUBTITLE = 'Create and manage reusable checklist items used in templates across inspections, maintenance and compliance.';

export const ITEM_TABS: EngineTab[] = [
  { key: 'items', label: 'Checklist Items', icon: List },
  { key: 'library', label: 'Item Library', icon: BookOpen },
  { key: 'categories', label: 'Item Categories', icon: LayoutGrid },
  { key: 'types', label: 'Item Types', icon: Shapes },
  { key: 'io', label: 'Import / Export', icon: Upload }
];

export type DataType = 'Number' | 'Decimal' | 'Options' | 'Boolean' | 'Text' | 'File' | 'Signature' | 'Integer' | 'Date';

export interface ChecklistItem {
  id: string;
  code: string;
  name: string;
  category: string;
  type: ItemType;
  mandatory: boolean;
  active: boolean;
  /** Captures a measured / variable value (numbers, free text) rather than a fixed answer */
  variable: boolean;
  usedIn: number;
  dataType: DataType;
  min: number | null;
  max: number | null;
  unit: string;
  /** Dropdown options for Single Select */
  options: string[];
  /** Text max length / accepted file types */
  maxLength: number | null;
  fileTypes: string;
  description: string;
}

/** Default input configuration per item type */
export const TYPE_DEFAULTS: Record<ItemType, Pick<ChecklistItem, 'dataType' | 'min' | 'max' | 'unit' | 'options' | 'maxLength' | 'fileTypes' | 'variable'>> = {
  Numeric: { dataType: 'Number', min: 0, max: 100, unit: '', options: [], maxLength: null, fileTypes: '', variable: true },
  'Single Select': { dataType: 'Options', min: null, max: null, unit: '', options: ['Good', 'Fair', 'Poor'], maxLength: null, fileTypes: '', variable: false },
  'Yes / No': { dataType: 'Boolean', min: null, max: null, unit: '', options: [], maxLength: null, fileTypes: '', variable: false },
  Text: { dataType: 'Text', min: null, max: null, unit: '', options: [], maxLength: 500, fileTypes: '', variable: true },
  Attachment: { dataType: 'File', min: null, max: null, unit: '', options: [], maxLength: null, fileTypes: 'Image / PDF', variable: false },
  Signature: { dataType: 'Signature', min: null, max: null, unit: '', options: [], maxLength: null, fileTypes: '', variable: false },
  'Pass / Fail': { dataType: 'Boolean', min: null, max: null, unit: '', options: [], maxLength: null, fileTypes: '', variable: false },
  Date: { dataType: 'Date', min: null, max: null, unit: '', options: [], maxLength: null, fileTypes: '', variable: true },
  Photo: { dataType: 'File', min: null, max: null, unit: '', options: [], maxLength: null, fileTypes: '', variable: false }
};

export const TYPE_INFO: Record<ItemType, string> = {
  Numeric: 'Measured value with min / max limits and a unit',
  'Single Select': 'One answer from a dropdown list',
  'Yes / No': 'Toggle answer, can raise a finding on "No"',
  Text: 'Free text remarks with a character limit',
  Attachment: 'Photo or document upload',
  Signature: 'Digital signature capture',
  'Pass / Fail': 'Pass or fail answer',
  Date: 'A date',
  Photo: 'One or more photos'
};

/** Shown until an item is selected */
export const BLANK_ITEM: ChecklistItem = { id: '', code: '', name: '', category: '', type: 'Numeric', mandatory: true, active: true, usedIn: 0, description: '', ...TYPE_DEFAULTS.Numeric };

export const DATA_TYPES: DataType[] = ['Number', 'Decimal', 'Options', 'Boolean', 'Text', 'File', 'Signature'];

/** "Number (0 – 20)", "Dropdown (Good / Wear / Replace)" … derived from the configuration */
export function inputTypeLabel(i: Pick<ChecklistItem, 'type' | 'min' | 'max' | 'options' | 'maxLength' | 'fileTypes'>): string {
  switch (i.type) {
    case 'Numeric': return i.min === null && i.max === null ? 'Number' : `Number (${i.min ?? '−∞'} – ${i.max ?? '∞'})`;
    case 'Single Select': return `Dropdown (${i.options.join(' / ')})`;
    case 'Yes / No': return 'Yes / No';
    case 'Text': return `Multiline Text (≤ ${i.maxLength ?? 500} chars)`;
    case 'Attachment': return `File (${i.fileTypes || 'Any'})`;
    case 'Signature': return 'Digital Signature';
    default: return i.type;
  }
}

/** The configuration an exported "Input Type" describes, so that an export can be imported again */
export function configFromLabel(type: ItemType, label: string): Partial<ChecklistItem> {
  const inner = /\((.*)\)$/.exec(label.trim())?.[1] ?? '';
  const parts = inner.split(' / ').map((p) => p.trim()).filter(Boolean);
  switch (type) {
    case 'Numeric': {
      if (label.trim() === 'Number') return { min: null, max: null };
      const m = /^(-?[\d.]+|−∞) – (-?[\d.]+|∞)$/.exec(inner);
      return m ? { min: m[1] === '−∞' ? null : Number(m[1]), max: m[2] === '∞' ? null : Number(m[2]) } : {};
    }
    case 'Single Select': return parts.length > 1 ? { options: parts } : {};
    case 'Text': { const n = Number(/≤ (\d+)/.exec(inner)?.[1]); return n ? { maxLength: n } : {}; }
    case 'Attachment': return inner ? { fileTypes: inner === 'Any' ? '' : inner } : {};
    default: return {};
  }
}

type Seed = [name: string, category: string, type: ItemType, mandatory: boolean, usedIn: number, config: Partial<ChecklistItem>, description: string];

// The ten rows of the design
const DESIGN: Seed[] = [
  ['Check operating pressure (bar)', 'Maintenance', 'Numeric', true, 12, { min: 0, max: 20, unit: 'bar' }, 'Measure and record the operating pressure of the equipment in bar.'],
  ['Check for abnormal noise / vibration', 'Maintenance', 'Single Select', true, 12, { options: ['Normal', 'Abnormal'] }, 'Listen and feel for abnormal noise or vibration during operation.'],
  ['Inspect for air leakage', 'Maintenance', 'Yes / No', true, 11, {}, 'Check joints, hoses and fittings for air leakage.'],
  ['Record discharge temperature (°C)', 'Operations', 'Numeric', true, 10, { min: 0, max: 200, unit: '°C' }, 'Record the discharge air temperature.'],
  ['Inspect belt condition', 'Maintenance', 'Single Select', true, 8, { options: ['Good', 'Wear', 'Replace'] }, 'Inspect drive belt tension and wear.'],
  ['Check oil level', 'Maintenance', 'Single Select', true, 10, { options: ['Low', 'Normal', 'High'] }, 'Check the oil level on the sight glass.'],
  ['Take equipment photo', 'Compliance', 'Attachment', false, 6, { fileTypes: 'Image / PDF' }, 'Attach a photo of the equipment as evidence.'],
  ['Enter remarks / observations', 'Operations', 'Text', false, 14, { maxLength: 500 }, 'Any remarks or observations from the inspection.'],
  ['Confirm safe for operation', 'Safety', 'Yes / No', true, 9, {}, 'Confirm the equipment is safe to return to operation.'],
  ['Capture signature', 'Compliance', 'Signature', false, 7, {}, 'Inspector signs off the checklist.']
];

const VERBS = ['Check', 'Inspect', 'Verify', 'Record', 'Clean', 'Test', 'Measure', 'Confirm'];
const SUBJECTS = [
  'motor bearing', 'coupling alignment', 'drive belt', 'filter element', 'pump seal', 'valve position', 'control panel', 'earthing connection',
  'fire extinguisher', 'emergency light', 'exit signage', 'first aid kit', 'guard rails', 'floor condition', 'drainage', 'lighting level',
  'cable trays', 'insulation', 'gauge reading', 'tank level', 'chemical dosing', 'water pH', 'air filter', 'refrigerant charge',
  'battery voltage', 'fuel level', 'tyre pressure', 'brake function', 'door interlock', 'alarm panel', 'CCTV coverage', 'PPE availability'
];
const AREAS = ['Pump', 'HVAC', 'Electrical', 'Fire System', 'Utility'];
const CATS = ['Maintenance', 'Operations', 'Safety', 'Compliance', 'Environment', 'Inventory', 'Quality', 'Facility'];
const FIXED_TYPES: ItemType[] = ['Single Select', 'Yes / No', 'Single Select', 'Yes / No', 'Attachment', 'Yes / No'];

export const TOTAL_ITEMS = 1286;
// Design KPIs: 56 inactive, 842 mandatory, 298 variable. The generated rows are spread with coprime strides so these counts are exact.
const GEN = TOTAL_ITEMS - DESIGN.length;

function buildItems(): ChecklistItem[] {
  const design = DESIGN.map(([name, category, type, mandatory, usedIn, config, description], i): ChecklistItem => ({
    id: `ITM-${String(154 + i).padStart(6, '0')}`, code: `ITM-${String(154 + i).padStart(6, '0')}`, name, category, type, mandatory, active: true, usedIn, description,
    ...TYPE_DEFAULTS[type], ...config
  }));
  const designMandatory = design.filter((d) => d.mandatory).length;
  const designVariable = design.filter((d) => d.variable).length;
  const generated = Array.from({ length: GEN }, (_, j): ChecklistItem => {
    const verb = VERBS[j % VERBS.length]!;
    const subject = SUBJECTS[Math.floor(j / VERBS.length) % SUBJECTS.length]!;
    const area = AREAS[Math.floor(j / (VERBS.length * SUBJECTS.length)) % AREAS.length]!;
    const variable = (j * 13) % GEN < 298 - designVariable;
    // Variable items are numeric / text; the others fixed-answer types
    const type: ItemType = variable ? (j % 5 === 0 ? 'Text' : 'Numeric') : FIXED_TYPES[j % FIXED_TYPES.length]!;
    return {
      id: `ITM-${String(164 + j).padStart(6, '0')}`, code: `ITM-${String(164 + j).padStart(6, '0')}`,
      name: `${verb} ${subject} (${area})`,
      category: CATS[(j * 3 + Math.floor(j / 7)) % CATS.length]!,
      type, mandatory: (j * 17) % GEN < 842 - designMandatory, active: (j * 7) % GEN >= 56,
      usedIn: 1 + ((j * 5) % 14), description: `${verb} the ${subject} on ${area.toLowerCase()} equipment and record the result.`,
      ...TYPE_DEFAULTS[type], variable
    };
  });
  return [...design, ...generated];
}

export const ITEMS: ChecklistItem[] = buildItems();

export const CSV_HEADERS = ['Item Code', 'Checklist Item', 'Category', 'Type', 'Mandatory', 'Input Type', 'Status', 'Used In'];
