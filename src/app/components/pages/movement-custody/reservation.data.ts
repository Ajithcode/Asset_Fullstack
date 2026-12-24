import { ResPolicyInfo } from './reservation.api';

/**
 * Pure helpers shared by the Reservation Management screens. All data comes from the Movement & Custody service
 * (see reservation.api.ts); nothing here is sample data.
 */

/** Data-source tags: FE user entered, BE system generated / calculated, FD field device, LM linked module. */
export type DsTag = 'FE' | 'BE' | 'FD' | 'LM';

export function initials(n: string | null | undefined): string {
  return (n ?? '').replace(/[^A-Za-z ]/g, '').split(' ').filter(Boolean).slice(0, 2).map((p) => p[0]).join('').toUpperCase() || '–';
}

/** '72 hours' → '3 Days', '8 hours' → '8 Hours'. */
export function hoursText(h: number): string {
  if (!h) return '–';
  return h % 24 === 0 ? `${h / 24} Day${h / 24 === 1 ? '' : 's'}` : `${h} Hour${h === 1 ? '' : 's'}`;
}

/** '09' → '09:00 AM'. */
function hourLabel(h: number): string { return `${String(h % 12 || 12).padStart(2, '0')}:00 ${h < 12 ? 'AM' : 'PM'}`; }

/** The reservation policy (GET /api/reservations/options → policy) as label / value rows for the read-only info cards. */
export function policyRows(p: ResPolicyInfo | null): { label: string; value: string }[] {
  if (!p) return [];
  const days = p.workingDays.map((d) => d.slice(0, 3));
  const byCat = Object.entries(p.maxDurationHoursByCategory ?? {});
  return [
    { label: 'Max Booking Duration', value: `${hoursText(p.defaultMaxDurationHours)} per reservation` },
    ...byCat.map(([c, h]) => ({ label: `Max Duration – ${c}`, value: hoursText(h) })),
    { label: 'Advance Booking Period', value: `Up to ${p.maxAdvanceDays} Days ahead` },
    { label: 'Max Assets per Reservation', value: String(p.maxAssets) },
    { label: 'Max Recurring Occurrences', value: String(p.maxOccurrences) },
    { label: 'Booking Confirmation', value: p.requireConfirmation ? 'Required after approval' : 'Not required' },
    { label: 'Early Check-Out', value: `Up to ${p.earlyCheckOutMinutes} min before start` },
    { label: 'Working Hours', value: `${days.length ? days[0] + ' – ' + days[days.length - 1] : '–'}, ${hourLabel(p.workdayStartHour)} – ${hourLabel(p.workdayEndHour)}` },
    { label: 'Time Slot', value: `${p.slotMinutes} min` }
  ];
}
