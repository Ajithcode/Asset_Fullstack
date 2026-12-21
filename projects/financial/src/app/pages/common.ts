import { FileText } from 'lucide-angular';
import { FIN_MONTHS, FIN_YEAR, SAMPLE_ASSETS, sampleDay } from 'shared-ui';
import { ChartSeries, RA_COLORS } from '../shared/charts';
import { Tab, Tone } from '../shared/fin.models';

export const C = RA_COLORS;
/** Lighter purple used for the second bar series */
export const LILAC = '#c4b5fd';
/** Month labels from January to the current month (relative to today) */
export const MONTHS_YTD = FIN_MONTHS;
export const MONTHS_FY = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

const MON = MONTHS_FY;
const endOfMonth = (monthsBack: number): Date => {
  const t = new Date(sampleDay(0) + 'T00:00:00');
  return new Date(t.getFullYear(), t.getMonth() - monthsBack + 1, 0);
};
const day = (d: Date) => `${String(d.getDate()).padStart(2, '0')} ${MON[d.getMonth()]} ${d.getFullYear()}`;
const quarter = (() => {
  const t = new Date(sampleDay(0) + 'T00:00:00');
  const q = Math.floor(t.getMonth() / 3);
  const first = new Date(t.getFullYear(), (q - 1) * 3, 1);
  const last = new Date(t.getFullYear(), q * 3, 0);
  return `Last Quarter (${MON[first.getMonth()]} – ${MON[last.getMonth()]} ${last.getFullYear()})`;
})();

export const PERIOD_YTD = { options: [`This Year (Jan – ${MON[FIN_MONTHS.length - 1]} ${FIN_YEAR})`, quarter, `Last Year (Jan – Dec ${FIN_YEAR - 1})`] };
export const AS_OF = { prefix: 'As of Date: ', options: [day(new Date(sampleDay(0) + 'T00:00:00')), day(endOfMonth(1)), day(endOfMonth(2)), `31 Dec ${FIN_YEAR - 1}`] };

/** Asset categories of the shared register. */
export const CATEGORIES = [...new Set(SAMPLE_ASSETS.map((a) => a.category))];
export const ASSET_STATUS = ['In Use', 'Under Maint.', 'Disposed'];

export const bars = (name: string, values: number[], color: string = C.purple): ChartSeries => ({ name, values, color, type: 'bar' });
export const line = (name: string, values: number[], color: string = C.blue, axis: 'left' | 'right' = 'right'): ChartSeries => ({ name, values, color, type: 'line', axis });

/** Multiplies thousands / millions shorthand into plain numbers */
export const k = (values: number[]) => values.map((v) => Math.round(v * 1_000));
export const m = (values: number[]) => values.map((v) => Math.round(v * 1_000_000));

export const reportsTab = (): Tab => ({ label: 'Reports', icon: FileText, view: { kind: 'reports' } });

export const DISPOSAL_TONES: Record<string, Tone> = { Sale: 'green', Scrap: 'pink', 'Trade-in': 'purple' };
