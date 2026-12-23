import { sampleDay } from 'shared-ui';
import {
  BriefcaseBusiness, Boxes, ChartColumn, FileText, GitFork, Layers, LucideIconData, RadioTower, Search, Settings, Shield, ShieldCheck, Wrench
} from 'lucide-angular';
import { EngineTab, TEMPLATES } from '../checklist-common';

export const PAGE_TITLE = 'Reusable Across Modules';
export const PAGE_SUBTITLE = 'Create once, reuse everywhere – build standard checklist templates and deploy them across multiple Asset360 modules.';

export const REUSE_TABS: EngineTab[] = [
  { key: 'usage', label: 'Template Usage', icon: Layers },
  { key: 'mapping', label: 'Module Mapping', icon: GitFork },
  { key: 'analytics', label: 'Usage Analytics', icon: ChartColumn },
  { key: 'versions', label: 'Version Management', icon: Layers }
];

export interface ModuleCard { key: string; label: string; sub: string; icon: LucideIconData; }

/** The eight module cards of the "Reuse Across Asset360 Modules" diagram */
export const MODULE_CARDS: ModuleCard[] = [
  { key: 'Maintenance', label: 'Maintenance', sub: 'Work Orders, PM', icon: Wrench },
  { key: 'Inspection', label: 'Inspection', sub: 'Site, Equipment', icon: Search },
  { key: 'Inventory', label: 'Inventory', sub: 'Receipt, Storage', icon: Boxes },
  { key: 'Operations', label: 'Operations / WIP', sub: 'Process, Stage', icon: Settings },
  { key: 'Compliance', label: 'Compliance', sub: 'Regulatory, HSE', icon: Shield },
  { key: 'Audit', label: 'Audit & Verification', sub: 'Internal, External', icon: ShieldCheck },
  { key: 'IoT', label: 'IoT & Tracking', sub: 'Device, Installation', icon: RadioTower },
  { key: 'Project', label: 'Other Modules', sub: 'Project, Handover', icon: FileText }
];

/** Module chips in the "Reusable In" column (WIP is shown as its own chip) */
export const MODULES = ['Maintenance', 'Inspection', 'Inventory', 'Operations', 'WIP', 'Compliance', 'Audit', 'IoT', 'Project'];

export const MODULE_ICONS: Record<string, LucideIconData> = {
  Maintenance: Wrench, Inspection: Search, Inventory: Boxes, Operations: Settings, WIP: Layers, Compliance: Shield, Audit: ShieldCheck,
  IoT: RadioTower, Project: BriefcaseBusiness
};

export const moduleIcon = (module: string): LucideIconData => MODULE_ICONS[module] ?? Boxes;

export const KEY_BENEFITS = [
  'Single source of checklist templates',
  'Consistent standards across modules',
  'Faster deployment and updates',
  'Reduced duplication and effort',
  'Full traceability and version control'
];

export interface ReusableTemplate {
  id: string;
  code: string;
  name: string;
  category: string;
  modules: string[];
  status: 'Active' | 'Draft' | 'Inactive';
  updated: string;
  version: string;
  /** Checklists generated from this template, per module */
  usage: Record<string, number>;
}

/** Default modules a category is reused in */
const CATEGORY_MODULES: Record<string, string[]> = {
  Maintenance: ['Maintenance', 'Inspection'], Compliance: ['Compliance', 'Audit'], Safety: ['Inspection', 'Compliance'],
  Environment: ['Compliance', 'IoT'], Operations: ['Operations', 'WIP'], Inventory: ['Inventory', 'Operations'],
  Quality: ['Inspection', 'Operations'], Calibration: ['Maintenance', 'IoT'], Facility: ['Maintenance', 'Operations'],
  Security: ['Inspection', 'Audit'], Fleet: ['Maintenance', 'IoT'], Project: ['Project', 'Maintenance', 'Inventory']
};

function spread(total: number, modules: string[]): Record<string, number> {
  const out: Record<string, number> = {};
  let left = total;
  modules.forEach((m, i) => {
    const share = i === modules.length - 1 ? left : Math.round(total * (i === 0 ? 0.6 : 0.4 / (modules.length - 1)));
    out[m] = share;
    left -= share;
  });
  return out;
}

type Seed = [name: string, category: string, modules: string[], status: ReusableTemplate['status'], updated: string, version: string, usage: number];

// The six rows of the design
const DESIGN: Seed[] = [
  ['Equipment Maintenance Checklist', 'Maintenance', ['Maintenance', 'Inspection'], 'Active', `${sampleDay(31)}T10:24`, 'v3.0', 1248],
  ['Safety Inspection Checklist', 'Safety', ['Inspection', 'Compliance', 'Audit'], 'Active', `${sampleDay(30)}T16:10`, 'v2.4', 864],
  ['Inventory Receipt Checklist', 'Inventory', ['Inventory', 'Operations'], 'Active', `${sampleDay(30)}T14:32`, 'v1.8', 642],
  ['WIP Process Quality Checklist', 'Operations', ['Operations', 'WIP'], 'Active', `${sampleDay(29)}T11:08`, 'v2.0', 518],
  ['Regulatory Compliance Checklist', 'Compliance', ['Compliance', 'Audit', 'Inspection'], 'Active', `${sampleDay(28)}T15:27`, 'v1.6', 433],
  ['Asset Handover Checklist', 'Project', ['Project', 'Maintenance', 'Inventory'], 'Draft', `${sampleDay(28)}T09:40`, 'v1.0', 0]
];

// Remaining 30 rows reuse the Templates page catalogue (design shows "of 36")
const FROM_TEMPLATES: Seed[] = TEMPLATES.slice(6).map((t, i) => [
  t.name, t.category, CATEGORY_MODULES[t.category] ?? ['Maintenance'], t.status, t.updated, t.version, t.status === 'Active' ? 40 + ((i * 37) % 360) : 0
]);

export const REUSABLE: ReusableTemplate[] = [...DESIGN, ...FROM_TEMPLATES].map(([name, category, modules, status, updated, version, usage], i) => ({
  id: `CHK-${String(i + 1).padStart(5, '0')}`, code: `CHK-${String(i + 1).padStart(5, '0')}`, name, category, modules, status, updated, version, usage: spread(usage, modules)
}));

export const MONTHS = ['Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov'];
/** Share of a template's usage per month (oldest → newest) */
export const MONTH_SHARE = [0.12, 0.14, 0.15, 0.17, 0.19, 0.23];

export const CSV_HEADERS = ['Template Code', 'Template Name', 'Category', 'Reusable In (Modules)', 'Status', 'Last Updated', 'Version', 'Total Usage'];
