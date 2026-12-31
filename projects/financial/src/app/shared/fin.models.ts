import { LucideIconData } from 'lucide-angular';
import { ChartSeries, ChartSlice } from './charts';

/** Colour family for icons, pills and badges */
export type Tone = 'purple' | 'green' | 'blue' | 'amber' | 'red' | 'sky' | 'pink' | 'teal' | 'grey';

export type CellValue = string | number | null;
/** One register record; keys match the register's column keys */
export type Row = Record<string, CellValue>;

export interface Kpi {
  label: string;
  value: string;
  icon: LucideIconData;
  tone: Tone;
  /** Colours the value (e.g. green for a good change) */
  valueTone?: 'good' | 'bad';
  /** Small line under the value */
  sub?: string;
  /** Text after the value in a lighter weight, e.g. "(95.0%)" */
  suffix?: string;
}

export type ColumnType = 'text' | 'int' | 'money' | 'decimal' | 'dec1' | 'rate' | 'percent' | 'date' | 'datetime' | 'gainloss' | 'change';

export interface Column {
  key: string;
  label: string;
  type?: ColumnType;
  /** Shown as a link; clicking it selects the row */
  link?: boolean;
  /** Shown as a coloured pill; maps values to tones (unknown values are grey) */
  pill?: Record<string, Tone>;
  /** Shown as a status badge with a dot */
  status?: boolean;
  /** Purple background, like the key figure of the row */
  highlight?: boolean;
  bold?: boolean;
  /** Choices offered in the add / edit form */
  options?: string[];
  /** Calculated by the register's `compute`; not asked in the form */
  computed?: boolean;
  /** Left out of the add / edit form */
  noForm?: boolean;
  /** Not shown in the table; still used by filters, details and the form */
  hidden?: boolean;
  required?: boolean;
}

export interface Filter {
  key: string;
  label: string;
}

export interface Register {
  title?: string;
  columns: Column[];
  rows: Row[];
  /** Unique key of a row, e.g. assetId */
  idKey: string;
  /** Column with the date the activity happened; the header date range filters the rows on it */
  dateKey?: string;
  searchKeys: string[];
  searchPlaceholder: string;
  filters: Filter[];
  /** Show the pencil (edit) action next to the row menu */
  editable?: boolean;
  /** No add / edit / delete here (the records are entered on another screen) */
  readOnly?: boolean;
  /** Hide the list / grid toggle */
  noGrid?: boolean;
  /** Fills calculated columns after an add, edit or import */
  compute?: (row: Row) => Row;
  /** Starting values for a new row */
  defaults?: () => Row;
  /** Card view: which columns make the card title, subtitle and figure */
  card?: { title: string; subtitle: string; figure: string; figureLabel: string };
}

export interface KvField {
  label: string;
  value: CellValue;
  type?: ColumnType;
  /** Show as a link */
  link?: boolean;
  /** Purple highlight box */
  highlight?: boolean;
  /** Status badge */
  status?: boolean;
  tone?: 'good' | 'bad';
}

export interface TableCol {
  label: string;
  type?: ColumnType;
  /** Draw a bar sized against the column's largest value */
  bar?: boolean;
  link?: boolean;
  pill?: Record<string, Tone>;
  status?: boolean;
  /** Sub-header group (e.g. "FY 2027 (Plan)") */
  group?: string;
  bold?: boolean;
}

export type Widget =
  | { id?: string; type: 'register' }
  | {
      id?: string; type: 'combo'; title: string; icon?: LucideIconData; labels: string[]; series: ChartSeries[];
      yTitle?: string; rightPercent?: boolean; rightMax?: number; rightMin?: number; showValues?: boolean; height?: number; stacked?: boolean;
    }
  | { id?: string; type: 'donut'; title: string; icon?: LucideIconData; slices: ChartSlice[]; center: string; centerLabel?: string; percentFirst?: boolean }
  | { id?: string; type: 'table'; title: string; icon?: LucideIconData; columns: TableCol[]; rows: CellValue[][]; total?: CellValue[]; numbered?: boolean; action?: { label: string; tab: number } }
  | { id?: string; type: 'hbars'; title: string; icon?: LucideIconData; rows: { label: string; pct: number; color?: string }[] }
  | {
      id?: string; type: 'kv'; title: string; icon?: LucideIconData; badge?: string; image?: LucideIconData; cols?: 1 | 2;
      fields: KvField[]; footer?: { label: string; value: string }; button?: { label: string; to: string };
    }
  | { id?: string; type: 'formula'; title: string; icon?: LucideIconData; heading: string; lines: string[]; result: string }
  | { id?: string; type: 'list'; title: string; icon?: LucideIconData; style: 'check' | 'docs'; items: { title: string; desc?: string; /** Api builds: where a document is downloaded from */ url?: string }[] }
  | { id?: string; type: 'reports'; title: string; icon?: LucideIconData; items: { title: string; desc: string; icon: LucideIconData; slug?: string }[] }
  | { id?: string; type: 'history'; title: string; icon?: LucideIconData }
  | { id?: string; type: 'schedules'; title: string; icon?: LucideIconData }
  | { id?: string; type: 'builder'; title: string; icon?: LucideIconData }
  /** Widgets side by side inside one cell */
  | { id?: string; type: 'pair'; cols: string; items: Widget[] };

/** A widget, or a widget built from the selected register row and the live register rows */
export type WidgetDef = Widget | ((selected: Row | null, rows: Row[]) => Widget | null);

/** One row of the page grid: CSS grid columns and a stack of widgets per cell */
export interface LayoutRow {
  cols: string;
  cells: WidgetDef[][];
}

export type TabView =
  /** The page's main layout */
  | { kind: 'main' }
  /** Register rows grouped by one column, with counts and totals */
  | { kind: 'group'; by: string }
  /** Exports of the register and its groupings */
  | { kind: 'reports' }
  /** Widgets from the main layout, picked by id */
  | { kind: 'widgets'; ids: string[] }
  /** Its own layout */
  | { kind: 'layout'; rows: LayoutRow[] };

export interface Tab {
  label: string;
  icon: LucideIconData;
  view: TabView;
}

export interface FinPageConfig {
  slug: string;
  title: string;
  subtitle: string;
  icon: LucideIconData;
  /** Period picker in the header */
  period?: { options: string[]; prefix?: string };
  /** Primary header button, opens the add form (or `primaryTab` on pages without a register) */
  addLabel?: string;
  primaryTab?: number;
  /** Header buttons after the primary one */
  actions?: ('import' | 'export' | 'schedule' | 'report')[];
  kpis: Kpi[];
  tabs: Tab[];
  register?: Register;
  layout: LayoutRow[];
}
