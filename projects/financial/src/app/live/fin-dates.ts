import { CellValue } from '../shared/fin.models';

const MON = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const pad = (n: number) => String(n).padStart(2, '0');

/** yyyy-MM-dd of a local day */
export const isoDay = (d: Date): string => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
/** "10 Nov 2026" */
export const dayText = (d: Date): string => `${pad(d.getDate())} ${MON[d.getMonth()]} ${d.getFullYear()}`;
/** "10 Nov 2026 08:30", local time */
export const timeText = (d: Date): string => `${dayText(d)} ${pad(d.getHours())}:${pad(d.getMinutes())}`;

/** A day of the service ("2026-11-10") as the screens show it; the day itself never moves with the time zone. */
export function showDay(value: unknown): CellValue {
  const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(String(value ?? ''));
  return m ? `${m[3]} ${MON[+m[2] - 1]} ${m[1]}` : null;
}

/** A moment of the service (UTC) in the user's time */
export function showTime(value: unknown): CellValue {
  const d = new Date(String(value ?? ''));
  return isNaN(d.getTime()) ? null : timeText(d);
}

/** Chart labels for "2026-01", "2026-02" …: "Jan" within one year, else with the year below it */
export function monthLabels(months: string[]): string[] {
  const oneYear = new Set(months.map((m) => m.slice(0, 4))).size <= 1;
  return months.map((m) => (oneYear ? MON[+m.slice(5, 7) - 1] : `${MON[+m.slice(5, 7) - 1]}\n${m.slice(0, 4)}`));
}

export const monthText = (month: string): string => `${MON[+month.slice(5, 7) - 1]} ${month.slice(0, 4)}`;

export interface PeriodChoice {
  /** Shown in the page's period picker */
  option: string;
  /** For labels: "This Year" */
  short: string;
  query: { from?: string; to?: string; asOf?: string; year?: number; period?: string };
}

export type PeriodKind = 'range' | 'asOf' | 'budget' | 'replacement';

const RANGE = ['maintenance-cost', 'spare-parts-costs', 'labor-cost', 'energy-cost', 'downtime-cost', 'disposal-value', 'total-cost-of-ownership', 'financial-reports', 'disposal-gain-loss', 'revaluation', 'impairment'];

const ALL_FIRST = ['disposal-value', 'disposal-gain-loss', 'revaluation', 'impairment'];

export function periodKind(slug: string): PeriodKind | null {
  if (RANGE.includes(slug)) return 'range';
  if (slug === 'accumulated-depreciation' || slug === 'net-book-value') return 'asOf';
  return slug === 'budget-capex-planning' ? 'budget' : slug === 'replacement-planning' ? 'replacement' : null;
}

/** The choices of the page's period picker, the first one preselected. */
export function periodChoices(slug: string, today = new Date()): PeriodChoice[] {
  const year = today.getFullYear();
  const month = today.getMonth();
  switch (periodKind(slug)) {
    case 'range': {
      const q = Math.floor(month / 3);
      const first = new Date(year, q * 3 - 3, 1);
      const last = new Date(year, q * 3, 0);
      const choices: PeriodChoice[] = [
        { option: `This Year (Jan – ${MON[month]} ${year})`, short: 'This Year', query: { from: `${year}-01-01`, to: isoDay(today) } },
        { option: `Last Quarter (${MON[first.getMonth()]} – ${MON[last.getMonth()]} ${last.getFullYear()})`, short: 'Last Quarter', query: { from: isoDay(first), to: isoDay(last) } },
        { option: `Last Year (Jan – Dec ${year - 1})`, short: 'Last Year', query: { from: `${year - 1}-01-01`, to: `${year - 1}-12-31` } },
        { option: 'All Dates', short: 'All Dates', query: { period: 'all' } }
      ];
      // Disposals and valuations are few and seldom this year's: all of them come first
      return ALL_FIRST.includes(slug) ? [choices[3], ...choices.slice(0, 3)] : choices;
    }
    case 'asOf': {
      const days = [today, new Date(year, month, 0), new Date(year, month - 1, 0), new Date(year - 1, 11, 31)];
      return days
        .map((d, i) => ({ option: dayText(d), short: dayText(d), query: i ? { asOf: isoDay(d) } : {} }))
        .filter((c, i, all) => all.findIndex((x) => x.option === c.option) === i);
    }
    case 'budget':
      return [1, 2, 3].map((n) => ({ option: `FY ${year + n} (Jan – Dec)`, short: `FY ${year + n}`, query: { year: year + n } }));
    case 'replacement':
      return [
        { option: `FY ${year + 1} – FY ${year + 3}`, short: `FY ${year + 1} – FY ${year + 3}`, query: {} },
        ...[1, 2, 3].map((n) => ({ option: `FY ${year + n}`, short: `FY ${year + n}`, query: { year: year + n } }))
      ];
    default:
      return [];
  }
}
