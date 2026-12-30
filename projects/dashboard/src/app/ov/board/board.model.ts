import { LucideIconData } from 'lucide-angular';
import { ChartSeries } from '../kit/charts/chart-utils';

/**
 * Data model for the overview dashboards (Executive, Maintenance, Inspection, ...). Every page is plain data:
 * a header, a KPI strip and a 12-column grid of panels, each holding one or more widgets. `OvBoard` draws it.
 */

/** Colour names shared by KPIs, pills, alert icons and chart slices */
export type Tone = 'green' | 'blue' | 'amber' | 'red' | 'grey' | 'purple' | 'violet' | 'orange' | 'sky' | 'teal' | 'pink';

/** Chart colours per tone, matching the design images */
export const TONE_COLOR: Record<Tone, string> = {
  green: '#16a34a',
  blue: '#2f80ed',
  amber: '#facc15',
  red: '#ef4444',
  grey: '#cbd5e1',
  purple: '#6d28d9',
  violet: '#a78bfa',
  orange: '#f97316',
  sky: '#22d3ee',
  teal: '#14b8a6',
  pink: '#ec4899',
};

export interface OvKpi {
  label: string;
  value: string;
  icon: LucideIconData;
  tone: Tone;
  /** Text after the value, e.g. "(92.2%)", in the tone colour (or `suffixTone`) */
  suffix?: string;
  suffixTone?: Tone;
  /** Change, e.g. "+4.8%"; the arrow follows the sign and `good` picks green / red */
  delta?: string;
  good?: boolean;
  /** Second value on the right, e.g. "INR 1.24M" next to a count */
  extra?: string;
  /** Colour of the main value (e.g. red for overdue counts) */
  valueTone?: Tone;
}

export interface DonutSlice {
  name: string;
  value: number;
  tone: Tone;
  /** Legend text in place of the value, e.g. "98.5%" or "INR 12.4M" */
  text?: string;
  /** Legend share in place of the computed one, e.g. "(21.5%)"; '' hides it */
  pct?: string;
}

export interface DonutWidget {
  kind: 'donut';
  slices: DonutSlice[];
  center: string;
  centerLabel?: string;
  /** Hide the legend value column (only names + shares) */
  noValues?: boolean;
}

export interface ChartWidget {
  kind: 'chart';
  /** Default mark for series without their own type */
  mark: 'line' | 'bar';
  labels: string[];
  series: (Omit<ChartSeries, 'color'> & { tone?: Tone; color?: string })[];
  min?: number;
  max?: number;
  rightMin?: number;
  rightMax?: number;
  /** Axis number style */
  format?: 'num' | 'pct' | 'inrM' | 'k';
  rightFormat?: 'num' | 'pct' | 'inrM' | 'k';
  yTitle?: string;
  showValues?: boolean;
  stacked?: boolean;
  legend?: boolean;
  height?: number;
  /** Badge at the end of the line, e.g. "78.6%" */
  badge?: string;
  /** Per-bar colours (single bar series) */
  barTones?: Tone[];
}

export interface HBarRow {
  label: string;
  /** Text on the right, e.g. "6,240 (25.4%)" */
  value: string;
  /** Bar length 0..100 */
  pct: number;
  icon?: LucideIconData;
  tone?: Tone;
}

export interface HBarsWidget {
  kind: 'hbars';
  rows: HBarRow[];
  /** Fade the bar colour down the list (the purple ramp in the designs) */
  ramp?: boolean;
  /** Thicker bars with the value inside the row (Budget vs Actual) */
  big?: boolean;
}

export interface StackRow {
  label: string;
  total: string;
  parts: number[];
}

export interface StackBarsWidget {
  kind: 'stack-bars';
  names: string[];
  tones: Tone[];
  rows: StackRow[];
}

export interface StatRow {
  label: string;
  value: string;
  icon?: LucideIconData;
  tone?: Tone;
  valueTone?: Tone;
}

export interface GaugeWidget {
  kind: 'gauge';
  value: number;
  text: string;
  label: string;
  /** green arc fading to amber at the end (health / compliance gauges) */
  style?: 'green' | 'health';
  stats?: StatRow[];
}

/** Table cell: plain text, or a styled value */
export type Cell =
  | string
  | {
      text: string; pill?: Tone; status?: Tone; tone?: Tone; bold?: boolean; icon?: LucideIconData; iconTone?: Tone; rank?: number; progress?: number; progressTone?: Tone;
      avatar?: string; check?: boolean; actions?: boolean; checkbox?: boolean; health?: number; healthTone?: Tone; thumb?: LucideIconData;
      /** Approve / Reject buttons of an `actions` cell (none: the buttons are disabled) */
      onApprove?: () => void; onReject?: () => void;
    };

export interface TableWidget {
  kind: 'table';
  columns: { label: string; align?: 'left' | 'right' | 'center' }[];
  rows: Cell[][];
  /** Filter tabs above the table, e.g. "All (24)", "Maintenance (8)"; `tabColumn` is the column they filter on */
  tabs?: { label: string; match?: string }[];
  tabColumn?: number;
  /** Button under the table */
  button?: { label: string; icon?: LucideIconData };
}

export interface AlertItem {
  icon: LucideIconData;
  tone: Tone;
  /** Bold leading part, e.g. "52" */
  strong?: string;
  text: string;
  /** Number badge in place of the icon (Focus Areas) */
  num?: number;
  chevron?: boolean;
  /** Soft background in the tone (AI insights) */
  soft?: boolean;
  /** Opens the records behind the item (e.g. the overdue work orders) */
  onClick?: () => void;
}

export interface AlertsWidget {
  kind: 'alerts';
  items: AlertItem[];
  /** Each item in its own bordered row (default) or a plain list */
  plain?: boolean;
}

export interface Tile {
  icon: LucideIconData;
  label: string;
  value: string;
  delta?: string;
  good?: boolean;
  /** Muted line under the delta, e.g. "vs. previous period" */
  note?: string;
  /** Share or sub value, e.g. "(60.5%)" */
  sub?: string;
  tone?: Tone;
  valueTone?: Tone;
}

export interface TilesWidget {
  kind: 'tiles';
  items: Tile[];
  /** Tiles per row */
  cols?: number;
  /** Icon on the left of the text instead of above it */
  inline?: boolean;
}

/** Big figure on the left of a panel (e.g. "680 Open Work Orders ↑ +12.1%") */
export interface LeadWidget {
  kind: 'lead';
  value: string;
  label?: string;
  icon?: LucideIconData;
  tone?: Tone;
  delta?: string;
  good?: boolean;
  note?: string;
}

/** Badge box, e.g. "92.8% Utilization" */
export interface BadgeWidget {
  kind: 'badge';
  value: string;
  label: string;
  icon?: LucideIconData;
  tone: Tone;
}

export interface StatsWidget {
  kind: 'stats';
  rows: StatRow[];
}

export interface MapWidget {
  kind: 'map';
  /** Pin positions as % of the map box */
  pins: { x: number; y: number }[];
}

export interface ChecklistWidget {
  kind: 'checklist';
  items: { text: string; done?: boolean }[];
}

export interface ActionsWidget {
  kind: 'actions';
  items: { icon: LucideIconData; label: string }[];
}

export type Widget =
  | DonutWidget | ChartWidget | HBarsWidget | StackBarsWidget | GaugeWidget | TableWidget | AlertsWidget | TilesWidget
  | LeadWidget | BadgeWidget | StatsWidget | MapWidget | ChecklistWidget | ActionsWidget;

export interface Panel {
  title: string;
  icon: LucideIconData;
  /** Columns of the 12-column grid */
  span: number;
  /** "View All →" link in the header */
  viewAll?: boolean;
  /** What "View All" opens (the full list behind the panel) */
  onViewAll?: () => void;
  /** Change shown top-right, e.g. "+6.3%" with "vs. previous 30 days" */
  delta?: string;
  good?: boolean;
  deltaNote?: string;
  /** Legend row under the title (for charts whose legend sits on top) */
  widgets: Widget[];
  /** How several widgets sit: side by side (default) or stacked */
  stack?: boolean;
  /** Relative widths of side-by-side widgets, e.g. [2, 3] */
  ratio?: number[];
}

export interface Filters {
  organization?: boolean;
  site?: boolean;
  /** Site select pre-set to this value (Site Manager) */
  siteValue?: string;
  /** Period select value, e.g. "Last 30 Days" */
  period?: string;
  /** Label before the period select */
  periodLabel?: string;
  refresh?: boolean;
  /** Icon-style site select (role boards): pin or person icon, with its own options and optional label */
  siteIcon?: 'pin' | 'user';
  siteOptions?: string[];
  siteLabel?: string;
}

export interface OvPage {
  /** Breadcrumb label */
  crumb: string;
  title: string;
  subtitle: string;
  icon: LucideIconData;
  filters: Filters;
  kpis: OvKpi[];
  panels: Panel[];
}

/** One role of the Role-based Dashboard */
export interface RoleBoard {
  key: string;
  label: string;
  icon: LucideIconData;
  /** Page title suffix, e.g. "Operations Manager"; empty keeps "Role-based Dashboard" */
  heading: string;
  subtitle: string;
  boardTitle: string;
  boardSubtitle: string;
  /** Building photo (Executive, Site Manager) instead of the icon */
  boardImage?: boolean;
  filters: Filters;
  kpis: OvKpi[];
  panels: Panel[];
}
