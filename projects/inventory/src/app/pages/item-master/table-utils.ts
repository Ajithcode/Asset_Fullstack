/** Small table helpers shared by the item master, spare parts and item category screens. */

/** Parses CSV text into rows of cells (handles quoted cells with commas, quotes and newlines). */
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
      if (row.some((c) => c.trim())) rows.push(row);
      row = [];
    } else cell += ch;
  }
  row.push(cell);
  if (row.some((c) => c.trim())) rows.push(row);
  return rows;
}

/** Reads CSV rows as objects keyed by the lower-cased header text */
export function csvRecords(text: string): Record<string, string>[] {
  const [head, ...body] = parseCsv(text);
  if (!head) return [];
  const keys = head.map((h) => h.trim().toLowerCase());
  return body.map((r) => Object.fromEntries(keys.map((k, i) => [k, (r[i] ?? '').trim()])));
}

/** Page buttons with an ellipsis: (1, 139) → [1, 2, 3, 4, 5, '…', 139] */
export function pageNumbers(current: number, total: number): (number | '…')[] {
  if (total <= 7) return Array.from({ length: total }, (_, i) => i + 1);
  const start = Math.max(1, Math.min(current - 2, total - 5));
  const window = Array.from({ length: 5 }, (_, i) => start + i);
  const out: (number | '…')[] = [];
  if (window[0] > 1) out.push(1, ...(window[0] > 2 ? ['…' as const] : []));
  out.push(...window);
  if (window[4] < total) out.push(...(window[4] < total - 1 ? ['…' as const] : []), total);
  return out;
}

/** Deterministic pseudo-random generator so generated rows are the same on every load */
export function seeded(seed: number): () => number {
  let s = seed >>> 0;
  return () => {
    s = (s * 1664525 + 1013904223) >>> 0;
    return s / 4294967296;
  };
}

/** Reads a picked file as text and clears the input so the same file can be picked again */
export function readFileInput(event: Event, done: (text: string, name: string) => void): void {
  const input = event.target as HTMLInputElement;
  const file = input.files?.[0];
  if (!file) return;
  file.text().then((text) => done(text, file.name));
  input.value = '';
}
