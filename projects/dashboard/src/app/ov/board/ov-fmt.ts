import { CircleAlert, CircleCheck, Info, TriangleAlert } from 'lucide-angular';
import { AlertItem, OvKpi } from './board.model';

/**
 * Formatting for the overview boards fed by the Dashboard service (/api/dashboards/...). A figure the API sends as null has no
 * data behind it and is shown as a dash, never as 0.
 */

export const DASH = '–';

const r1 = (v: number): number => Math.round(v * 10) / 10;

/** 12580 → "12,580"; null → "–" */
export const num = (v: number | null | undefined): string => (v == null ? DASH : Math.round(v).toLocaleString('en-US'));

/** 92.16 → "92.2%"; null → "–" */
export const pct = (v: number | null | undefined): string => (v == null ? DASH : `${r1(v)}%`);

/** Legend / suffix share: 25.36 → "(25.4%)" */
export const share = (v: number | null | undefined): string => (v == null ? '' : `(${r1(v)}%)`);

/** 4.25 → "4.3 hrs" */
export const hrs = (v: number | null | undefined): string => (v == null ? DASH : `${r1(v).toLocaleString('en-US')} hrs`);

/** Amount in the response's currency, compact: "INR 12.4M", "INR 620K", "INR 8,400"; without a currency just the number. */
export function money(v: number | null | undefined, currency?: string | null): string {
  if (v == null) return DASH;
  const a = Math.abs(v);
  const text = a >= 1e6 ? `${r1(v / 1e6)}M` : a >= 1e4 ? `${Math.round(v / 1e3)}K` : Math.round(v).toLocaleString('en-US');
  return currency ? `${currency} ${text}` : text;
}

/** A value in the unit the API names: "%", "hours", "currency", anything else is a count. */
export function unitValue(v: number | null | undefined, unit: string | null | undefined, currency?: string | null): string {
  switch ((unit ?? '').toLowerCase()) {
    case '%':
      return pct(v);
    case 'hours':
      return hrs(v);
    case 'currency':
      return money(v, currency);
    default:
      return num(v);
  }
}

/** Change against the previous period: "+4.8%" or "-1.2 pts"; undefined when there is none. */
export function change(v: number | null | undefined, unit: string | null | undefined = '%'): string | undefined {
  if (v == null) return undefined;
  const sign = v > 0 ? '+' : v < 0 ? '-' : '';
  const abs = r1(Math.abs(v));
  return unit === 'pts' ? `${sign}${abs} pts` : `${sign}${abs}%`;
}

/** Whether a change is good news, for its colour. */
export const goodChange = (v: number | null | undefined, higherIsBetter = true): boolean => v == null || v === 0 || (v > 0) === higherIsBetter;

/** The change part of a KPI card. */
export function kpiDelta(c: { change?: number | null; changeUnit?: string | null; higherIsBetter?: boolean } | null | undefined): Pick<OvKpi, 'delta' | 'good'> {
  const delta = change(c?.change, c?.changeUnit ?? '%');
  return delta ? { delta, good: goodChange(c?.change, c?.higherIsBetter ?? true) } : {};
}

/** ISO date → "15 Dec 2026"; null → "–" */
export function day(iso: string | null | undefined): string {
  if (!iso) return DASH;
  const d = new Date(iso);
  return isNaN(d.getTime()) ? DASH : d.toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
}

/** Minutes / hours as "2d 4h", "3h 12m", "45m" */
export function age(minutes: number | null | undefined): string {
  if (minutes == null) return DASH;
  const m = Math.max(0, Math.round(minutes));
  if (m >= 1440) return `${Math.floor(m / 1440)}d ${Math.floor((m % 1440) / 60)}h`;
  if (m >= 60) return `${Math.floor(m / 60)}h ${m % 60}m`;
  return `${m}m`;
}

/** Bar length 0..100 of `v` against the largest value */
export const bar = (v: number, max: number): number => (max > 0 ? Math.round((Math.max(0, v) / max) * 100) : 0);

/** "Asset name (TAG)" / tag / name / "–" */
export function assetText(name?: string | null, tag?: string | null): string {
  if (name && tag && name !== tag) return `${name} (${tag})`;
  return name || tag || DASH;
}

/**
 * An alert / insight row from the API (severity Critical, Warning, Info or Success, and a message that starts with its count):
 * the count in bold, the rest as text.
 */
export function alertItem(a: { severity: string; count?: number | null; message: string }, onClick?: () => void): AlertItem {
  const s = a.severity.toLowerCase();
  const look =
    s === 'critical' ? { icon: TriangleAlert, tone: 'red' as const }
    : s === 'warning' ? { icon: CircleAlert, tone: 'amber' as const }
    : s === 'success' ? { icon: CircleCheck, tone: 'green' as const }
    : { icon: Info, tone: 'blue' as const };
  const lead = a.count != null ? String(a.count) : '';
  const split = !!lead && a.message.startsWith(`${lead} `);
  return { ...look, strong: split ? num(a.count) : undefined, text: split ? a.message.slice(lead.length).trimStart() : a.message, onClick };
}

/** Severity / priority word → pill colour */
export function sevTone(s: string | null | undefined): 'red' | 'orange' | 'amber' | 'green' | 'blue' | 'grey' {
  switch ((s ?? '').toLowerCase()) {
    case 'critical':
      return 'red';
    case 'high':
    case 'major':
      return 'orange';
    case 'medium':
    case 'warning':
    case 'minor':
      return 'amber';
    case 'low':
    case 'success':
      return 'green';
    case 'info':
      return 'blue';
    default:
      return 'grey';
  }
}
