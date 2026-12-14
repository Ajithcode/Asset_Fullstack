import { Injectable, WritableSignal, computed, signal } from '@angular/core';

/**
 * App-wide date range: the calendar selector in the header. When a range is chosen, every module shows only the
 * activity that happened in it (events, movements, history, logs, alerts, work orders, inspections, requests,
 * readings). "All Dates" shows everything. Registers and master data (assets, sites, users, devices, settings) and
 * upcoming schedules are not filtered by it.
 *
 * Use DateScopeService.matches(date) / filter(rows, r => r.date) to test records; dates may be Date objects, ISO
 * strings ("2026-11-28", "2026-11-28T10:25"), "2026-11-28 10:25", or texts like "28 Nov 2026" / "Nov 28, 2026".
 */

export type DatePreset = 'all' | 'today' | 'yesterday' | 'last7' | 'last30' | 'thisMonth' | 'last90' | 'thisYear' | 'custom';

export interface DateScopeValue {
  preset: DatePreset;
  /** Custom range only: "YYYY-MM-DD" (inclusive). */
  from?: string;
  to?: string;
}

export const DATE_PRESETS: { id: Exclude<DatePreset, 'custom'>; label: string }[] = [
  { id: 'all', label: 'All Dates' },
  { id: 'today', label: 'Today' },
  { id: 'yesterday', label: 'Yesterday' },
  { id: 'last7', label: 'Last 7 Days' },
  { id: 'last30', label: 'Last 30 Days' },
  { id: 'thisMonth', label: 'This Month' },
  { id: 'last90', label: 'Last 90 Days' },
  { id: 'thisYear', label: 'This Year' },
];

const DAY = 86_400_000;

function startOfDay(d: Date): number {
  return new Date(d.getFullYear(), d.getMonth(), d.getDate()).getTime();
}

function fromIsoDay(s: string | undefined): number | null {
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(s ?? '');
  return m ? new Date(+m[1], +m[2] - 1, +m[3]).getTime() : null;
}

/** The range as [start, end) in ms, or null for All Dates. */
export function dateScopeRange(v: DateScopeValue, now = new Date()): [number, number] | null {
  const today = startOfDay(now);
  switch (v.preset) {
    case 'today':
      return [today, today + DAY];
    case 'yesterday':
      return [today - DAY, today];
    case 'last7':
      return [today - 6 * DAY, today + DAY];
    case 'last30':
      return [today - 29 * DAY, today + DAY];
    case 'last90':
      return [today - 89 * DAY, today + DAY];
    case 'thisMonth':
      return [new Date(now.getFullYear(), now.getMonth(), 1).getTime(), today + DAY];
    case 'thisYear':
      return [new Date(now.getFullYear(), 0, 1).getTime(), today + DAY];
    case 'custom': {
      const from = fromIsoDay(v.from);
      const to = fromIsoDay(v.to);
      if (from === null && to === null) return null;
      return [from ?? -8.64e15, (to ?? 8.64e15 - DAY) + DAY];
    }
    default:
      return null;
  }
}

const MONTHS = ['jan', 'feb', 'mar', 'apr', 'may', 'jun', 'jul', 'aug', 'sep', 'oct', 'nov', 'dec'];

/** A record's date as ms, or null when it can't be read. */
export function toTime(value: Date | string | number | null | undefined): number | null {
  if (value === null || value === undefined || value === '') return null;
  if (value instanceof Date) return isNaN(value.getTime()) ? null : value.getTime();
  if (typeof value === 'number') return isFinite(value) ? value : null;
  const s = value.trim();
  // 2026-11-28, 2026-11-28 10:25, 2026-11-28T10:25:00Z (date-only and space forms are local time)
  let m = /^(\d{4})-(\d{2})-(\d{2})(?:[ T](\d{2}):(\d{2})(?::(\d{2}))?)?/.exec(s);
  if (m) {
    if (/[zZ]|[+-]\d{2}:?\d{2}$/.test(s)) {
      const t = Date.parse(s);
      return isNaN(t) ? null : t;
    }
    return new Date(+m[1], +m[2] - 1, +m[3], +(m[4] ?? 0), +(m[5] ?? 0), +(m[6] ?? 0)).getTime();
  }
  // 28 Nov 2026 (10:25), 28-Nov-2026
  m = /^(\d{1,2})[\s-]([A-Za-z]{3})[a-z]*[\s-,]+(\d{4})(?:[ ,]+(\d{1,2}):(\d{2}))?/.exec(s);
  if (m && MONTHS.includes(m[2].toLowerCase())) return new Date(+m[3], MONTHS.indexOf(m[2].toLowerCase()), +m[1], +(m[4] ?? 0), +(m[5] ?? 0)).getTime();
  // Nov 28, 2026
  m = /^([A-Za-z]{3})[a-z]*\s+(\d{1,2}),?\s+(\d{4})/.exec(s);
  if (m && MONTHS.includes(m[1].toLowerCase())) return new Date(+m[3], MONTHS.indexOf(m[1].toLowerCase()), +m[2]).getTime();
  // 28/11/2026 (day first, as shown across the app)
  m = /^(\d{1,2})\/(\d{1,2})\/(\d{4})/.exec(s);
  if (m) return new Date(+m[3], +m[2] - 1, +m[1]).getTime();
  const t = Date.parse(s);
  return isNaN(t) ? null : t;
}

function fmtDay(t: number): string {
  return new Date(t).toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
}

/** Label for the header button / tooltip: "Last 30 Days", "01 Nov 2026 – 15 Nov 2026" … */
export function dateScopeLabel(v: DateScopeValue): string {
  if (v.preset !== 'custom') return DATE_PRESETS.find((p) => p.id === v.preset)?.label ?? 'All Dates';
  const r = dateScopeRange(v);
  if (!r) return 'All Dates';
  const from = fromIsoDay(v.from);
  const to = fromIsoDay(v.to);
  if (from !== null && to !== null) return `${fmtDay(from)} – ${fmtDay(to)}`;
  return from !== null ? `From ${fmtDay(from)}` : `Until ${fmtDay(to!)}`;
}

const STORAGE_KEY = 'a360.dateScope';
const GLOBAL_KEY = '__a360DateScope';
const ALL: DateScopeValue = { preset: 'all' };

function readStored(): DateScopeValue {
  try {
    const v = JSON.parse(localStorage.getItem(STORAGE_KEY) ?? 'null') as DateScopeValue | null;
    return v && (v.preset === 'custom' || DATE_PRESETS.some((p) => p.id === v.preset)) ? v : ALL;
  } catch {
    return ALL;
  }
}

/** One selection for the shell and every remote module, even if a remote has its own copy of this library. */
function sharedSelection(): WritableSignal<DateScopeValue> {
  const g = globalThis as unknown as Record<string, WritableSignal<DateScopeValue> | undefined>;
  return (g[GLOBAL_KEY] ??= signal(readStored()));
}

@Injectable({ providedIn: 'root' })
export class DateScopeService {
  private readonly selection = sharedSelection();

  readonly presets = DATE_PRESETS;
  /** The chosen range ({ preset, from?, to? }). */
  readonly value = this.selection.asReadonly();
  readonly isAll = computed(() => dateScopeRange(this.selection()) === null);
  /** "All Dates", "Last 30 Days", "01 Nov 2026 – 15 Nov 2026" … */
  readonly label = computed(() => dateScopeLabel(this.selection()));
  /** [start, end) in ms, or null for All Dates. */
  readonly range = computed(() => dateScopeRange(this.selection()));

  select(value: DateScopeValue): void {
    const v: DateScopeValue = value.preset === 'custom' ? { preset: 'custom', from: value.from || undefined, to: value.to || undefined } : { preset: value.preset };
    this.selection.set(v);
    try {
      localStorage.setItem(STORAGE_KEY, JSON.stringify(v));
    } catch {}
  }

  /** True when a record with this date is in range (always true for All Dates; undated records stay visible). */
  matches(date: Date | string | number | null | undefined): boolean {
    const r = this.range();
    if (!r) return true;
    const t = toTime(date);
    return t === null || (t >= r[0] && t < r[1]);
  }

  /** The rows in range; `dateOf` gives a row's date (the day the activity happened). */
  filter<T>(rows: readonly T[], dateOf: (row: T) => Date | string | number | null | undefined): T[] {
    return this.range() ? rows.filter((r) => this.matches(dateOf(r))) : [...rows];
  }
}
