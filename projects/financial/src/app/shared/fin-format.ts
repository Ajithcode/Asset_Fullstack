import { CellValue, ColumnType, Tone } from './fin.models';

const int = new Intl.NumberFormat('en-US', { maximumFractionDigits: 0 });
const dec = new Intl.NumberFormat('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
const dec1 = new Intl.NumberFormat('en-US', { minimumFractionDigits: 1, maximumFractionDigits: 1 });
const rate = new Intl.NumberFormat('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 3 });

/** Formats a cell for display. Text passes through; numbers follow the column type. */
export function formatCell(value: CellValue, type: ColumnType = 'text'): string {
  if (value === null || value === undefined || value === '') return type === 'money' ? '-' : '';
  if (typeof value === 'string') return value;
  switch (type) {
    case 'money':
    case 'int':
      return int.format(value);
    case 'decimal':
      return dec.format(value);
    case 'dec1':
      return dec1.format(value);
    case 'rate':
      return rate.format(value);
    case 'percent':
      return `${value.toFixed(1)}%`;
    case 'gainloss':
      return value < 0 ? `(${int.format(-value)})` : int.format(value);
    case 'change':
      return `${value > 0 ? '+' : ''}${value.toFixed(1)}%`;
    default:
      return String(value);
  }
}

/** Green for gains / savings, red for losses / increases where that is bad */
export function signTone(value: CellValue, type: ColumnType = 'text'): 'good' | 'bad' | null {
  if (typeof value !== 'number') return null;
  if (type === 'gainloss') return value < 0 ? 'bad' : 'good';
  if (type === 'change') return value <= 0 ? 'good' : 'bad';
  return null;
}

const STATUS_TONES: Record<string, Tone> = {
  'In Use': 'green', Capitalized: 'green', Completed: 'green', Active: 'green', Approved: 'green', Closed: 'green', 'In Stock': 'green', Yes: 'green',
  'In Review': 'amber', 'In Progress': 'amber', 'In Planning': 'amber', 'Under Maint.': 'amber', 'Low Stock': 'amber', Pending: 'amber', Scheduled: 'amber',
  Delayed: 'red', 'Out of Stock': 'red', Inactive: 'red', Rejected: 'red', Disposed: 'red',
  Draft: 'blue'
};

export function statusTone(value: CellValue): Tone {
  return STATUS_TONES[String(value ?? '')] ?? 'grey';
}

export function toNumber(value: CellValue): number {
  if (typeof value === 'number') return value;
  if (value === null || value === undefined) return 0;
  const s = String(value).trim();
  const negative = /^\(.*\)$/.test(s) || s.startsWith('-');
  const n = Number(s.replace(/[^0-9.]/g, ''));
  return Number.isFinite(n) ? (negative ? -n : n) : 0;
}

export function isNumericType(type: ColumnType | undefined): boolean {
  return !!type && type !== 'text' && type !== 'date' && type !== 'datetime';
}

/** "INR 480,000" */
export function inr(value: CellValue, type: ColumnType = 'money'): string {
  return value === null || value === undefined || value === '' ? '-' : `INR ${formatCell(value, type)}`;
}

/** Hours between two "10 Nov 2026 08:30" times (0 when either is missing) */
export function hoursBetween(start: CellValue, end: CellValue): number {
  const a = Date.parse(String(start ?? ''));
  const b = Date.parse(String(end ?? ''));
  return Number.isFinite(a) && Number.isFinite(b) && b > a ? Math.round(((b - a) / 3_600_000) * 10) / 10 : 0;
}

/** Whole days from start to end, counting both */
export function daysInclusive(start: CellValue, end: CellValue): number {
  const a = Date.parse(String(start ?? ''));
  const b = Date.parse(String(end ?? ''));
  return Number.isFinite(a) && Number.isFinite(b) && b >= a ? Math.round((b - a) / 86_400_000) + 1 : 0;
}

export function sumBy<T>(list: T[], pick: (item: T) => number): number {
  return list.reduce((a, item) => a + pick(item), 0);
}

/** "30 Nov 2026" for today */
export function todayLabel(): string {
  return new Date().toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
}

// ===== CSV =====

function csvCell(value: CellValue): string {
  const s = value === null || value === undefined ? '' : String(value);
  return /[",\n]/.test(s) ? `"${s.replace(/"/g, '""')}"` : s;
}

export function toCsv(header: string[], rows: CellValue[][]): string {
  return [header, ...rows].map((r) => r.map(csvCell).join(',')).join('\n');
}

export function downloadCsv(fileName: string, header: string[], rows: CellValue[][]): void {
  const blob = new Blob([toCsv(header, rows)], { type: 'text/csv;charset=utf-8' });
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = fileName.endsWith('.csv') ? fileName : `${fileName}.csv`;
  a.click();
  URL.revokeObjectURL(url);
}

/** Parses CSV text (quoted fields allowed) into rows of strings */
export function parseCsv(text: string): string[][] {
  const rows: string[][] = [];
  let row: string[] = [];
  let cell = '';
  let quoted = false;
  for (let i = 0; i < text.length; i++) {
    const ch = text[i];
    if (quoted) {
      if (ch === '"' && text[i + 1] === '"') { cell += '"'; i++; }
      else if (ch === '"') quoted = false;
      else cell += ch;
    } else if (ch === '"') quoted = true;
    else if (ch === ',') { row.push(cell); cell = ''; }
    else if (ch === '\n' || ch === '\r') {
      if (ch === '\r' && text[i + 1] === '\n') i++;
      row.push(cell); cell = '';
      if (row.some((c) => c.trim() !== '')) rows.push(row);
      row = [];
    } else cell += ch;
  }
  row.push(cell);
  if (row.some((c) => c.trim() !== '')) rows.push(row);
  return rows;
}

export function slugify(text: string): string {
  return text.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '');
}
