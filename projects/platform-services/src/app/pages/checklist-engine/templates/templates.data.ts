import { mockOnly, sampleDay } from 'shared-ui';
import { BookOpen, GitBranch, LayoutGrid, Layers, Upload } from 'lucide-angular';
import { EngineTab } from '../checklist-common';

export const PAGE_TITLE = 'Checklist Templates';
export const PAGE_SUBTITLE = 'Create, manage and version reusable checklist templates for inspections, maintenance, compliance and operations.';

export const TEMPLATE_TABS: EngineTab[] = [
  { key: 'templates', label: 'Templates', icon: Layers },
  { key: 'library', label: 'Template Library', icon: BookOpen },
  { key: 'categories', label: 'Categories', icon: LayoutGrid },
  { key: 'versions', label: 'Versions', icon: GitBranch },
  { key: 'io', label: 'Import / Export', icon: Upload }
];

export const DETAIL_TABS = ['Details', 'Checklist Items', 'Usage', 'Versions', 'History'] as const;
export type DetailTab = (typeof DETAIL_TABS)[number];

export const STATUSES = ['Active', 'Draft', 'Inactive'] as const;

/** Where templates are assigned (Usage tab) */
export const USAGE_TARGETS = [
  { name: 'Air Compressor AC-01', site: 'Riverside Plant' },
  { name: 'Air Compressor AC-02', site: 'Riverside Plant' },
  { name: 'Tech Park Office – Level 3', site: 'Tech Park Office' },
  { name: 'Central Warehouse – Zone B', site: 'Central Warehouse' },
  { name: 'Central Warehouse – Workshop', site: 'Central Warehouse' },
  { name: 'Chiller CH-04', site: 'Tech Park Office' },
  { name: 'Fire Pump FP-02', site: 'Central Warehouse' },
  { name: 'Riverside – Utility Block', site: 'Riverside Plant' }
];

export interface IoJob { file: string; direction: 'Import' | 'Export'; rows: number; at: string; by: string; status: 'Completed' | 'Failed'; }

export const IO_JOBS: IoJob[] = mockOnly<IoJob[]>(() => [
  { file: 'checklist_templates_nov.csv', direction: 'Export', rows: 36, at: `${sampleDay(31)}T09:12`, by: 'Demo Admin', status: 'Completed' },
  { file: 'hse_templates_v2.csv', direction: 'Import', rows: 4, at: `${sampleDay(24)}T15:40`, by: 'Priya M.', status: 'Completed' },
  { file: 'legacy_cmms_templates.csv', direction: 'Import', rows: 0, at: `${sampleDay(16)}T11:05`, by: 'Vikram J.', status: 'Failed' }
], []);

export const CSV_HEADERS = ['Template ID', 'Template Name', 'Category', 'Applicable To', 'Items', 'Version', 'Status', 'Last Updated'];
