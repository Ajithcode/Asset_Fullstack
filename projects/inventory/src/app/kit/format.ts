/** Formatting and small helpers shared by the maintenance screens. */

export type Tone = 'green' | 'amber' | 'red' | 'blue' | 'purple' | 'grey';

/** 1248750 → "INR 1,248,750"; inr(480, 2) → "INR 480.00" */
export function inr(value: number, decimals = 0): string {
  return `INR ${num(value, decimals)}`;
}

/** 12580 → "12,580"; num(4, 2) → "4.00" */
export function num(value: number, decimals = 0): string {
  return (Number.isFinite(value) ? value : 0).toLocaleString('en-US', { minimumFractionDigits: decimals, maximumFractionDigits: decimals });
}

export function pct(value: number, decimals = 1): string {
  return `${num(value, decimals)}%`;
}

/** Hours as "5 h 42 min" */
export function hm(hours: number): string {
  const total = Math.max(0, Math.round(hours * 60));
  const h = Math.floor(total / 60);
  const m = total % 60;
  return h ? `${h} h ${m} min` : `${m} min`;
}

export function initials(name: string): string {
  return name.split(/\s+/).filter(Boolean).slice(0, 2).map((p) => p[0]!.toUpperCase()).join('');
}

export function sumBy<T>(rows: T[], pick: (row: T) => number): number {
  return rows.reduce((total, row) => total + (pick(row) || 0), 0);
}

const STATUS_TONES: Record<string, Tone> = {
  active: 'green', completed: 'green', closed: 'green', compliant: 'green', healthy: 'green', pass: 'green', approved: 'green',
  reserved: 'green', returned: 'green', available: 'green', met: 'green', 'on track': 'green', done: 'green', 'in stock': 'green', yes: 'red',
  'in progress': 'blue', scheduled: 'blue', open: 'purple', planned: 'purple', routine: 'green', 'due soon': 'amber', pending: 'amber',
  expiring: 'amber', monitor: 'amber', 'on hold': 'amber', 'on leave': 'amber', picking: 'amber', 'low stock': 'amber', medium: 'amber',
  overdue: 'red', expired: 'red', attention: 'red', fail: 'red', high: 'red', critical: 'red', breached: 'red', down: 'red', rejected: 'red',
  low: 'green', draft: 'grey', 'n/a': 'grey', no: 'grey', upcoming: 'grey'
};

/** Pill colour for a status / priority word ("Active" → green, "Overdue" → red). Unknown words are grey. */
export function toneOf(status: string): Tone {
  return STATUS_TONES[String(status).trim().toLowerCase()] ?? 'grey';
}

/** Downloads rows as a CSV file named `<name>.csv` */
export function downloadCsv(name: string, headers: string[], rows: (string | number)[][]): void {
  const esc = (v: string | number) => {
    const s = String(v ?? '');
    return /[",\n]/.test(s) ? `"${s.replace(/"/g, '""')}"` : s;
  };
  const csv = [headers, ...rows].map((r) => r.map(esc).join(',')).join('\n');
  const url = URL.createObjectURL(new Blob([csv], { type: 'text/csv;charset=utf-8' }));
  const a = document.createElement('a');
  a.href = url;
  a.download = `${name}.csv`;
  a.click();
  URL.revokeObjectURL(url);
}

/** Next id in a sequence: nextId(['TSK-01031'], 'TSK-', 5) → "TSK-01032" */
export function nextId(existing: string[], prefix: string, width: number): string {
  const max = existing.reduce((m, id) => Math.max(m, Number(id.replace(/\D/g, '').slice(-width)) || 0), 0);
  return `${prefix}${String(max + 1).padStart(width, '0')}`;
}

/** "27 Nov 2026" for today, or a given date */
export function dateLabel(d = new Date()): string {
  return d.toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
}

/** "27 Nov 2026, 16:30" */
export function dateTimeLabel(d = new Date()): string {
  return `${dateLabel(d)}, ${d.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })}`;
}
