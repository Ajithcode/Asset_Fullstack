/**
 * The WIP demo data was written around ANCHOR (the day it was authored). rd() / rdm() move a date from that data to the same
 * position relative to today, so overdue / due-soon / "last week" states stay meaningful whenever the demo is opened.
 */
const ANCHOR = new Date(2026, 10, 20);
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const pad = (n: number) => String(n).padStart(2, '0');

function deltaDays(): number {
  const today = new Date();
  today.setHours(0, 0, 0, 0);
  return Math.round((today.getTime() - ANCHOR.getTime()) / 86_400_000);
}

/** 'YYYY-MM-DD' or 'YYYY-MM-DDTHH:MM[:SS]' shifted to today's timeline. */
export function rd(value: string): string {
  const m = /^(\d{4})-(\d{2})-(\d{2})(.*)$/.exec(value);
  if (!m) return value;
  const d = new Date(Number(m[1]), Number(m[2]) - 1, Number(m[3]) + deltaDays());
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}${m[4]}`;
}

/** 'DD-Mon-YYYY[ HH:MM]' shifted to today's timeline. */
export function rdm(value: string): string {
  const m = /^(\d{2})-([A-Za-z]{3})-(\d{4})(.*)$/.exec(value);
  if (!m) return value;
  const d = new Date(Number(m[3]), MONTHS.indexOf(m[2]), Number(m[1]) + deltaDays());
  return `${pad(d.getDate())}-${MONTHS[d.getMonth()]}-${d.getFullYear()}${m[4]}`;
}
