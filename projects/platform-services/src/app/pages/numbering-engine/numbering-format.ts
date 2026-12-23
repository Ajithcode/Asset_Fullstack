/** Number format tokens: parse "WO-{SITE}-{####}" into tokens and render a sample number from them. */

export type TokenKind = 'TEXT' | 'YYYY' | 'YY' | 'MM' | 'DD' | 'YYYYMM' | 'YYYYMMDD' | 'SITE' | 'WH' | 'ORG' | 'DEPT' | 'TYPE' | 'SEQ';

export interface FmtToken {
  id: number;
  kind: TokenKind;
  /** Literal text of a TEXT token */
  text?: string;
}

/** Values the tokens are rendered with */
export interface SampleValues {
  site: string;
  date: Date;
  seq: number;
  padding: number;
  /** false renders the sequence without leading zeros */
  zeros?: boolean;
  wh?: string;
  org?: string;
  dept?: string;
  type?: string;
}

export type ResetPolicy = 'Yearly' | 'Monthly' | 'Daily' | 'Continuous';
export type SequenceScope = 'By Site' | 'By Warehouse' | 'By Organisation' | 'By Department' | 'By Type' | 'By Context' | 'Global';

export const RESET_POLICIES: ResetPolicy[] = ['Yearly', 'Monthly', 'Daily', 'Continuous'];
export const SEQUENCE_SCOPES: SequenceScope[] = ['By Site', 'By Organisation', 'By Department', 'Global'];
export const PADDINGS = [3, 4, 5, 6, 7, 8, 9, 10];
export const SITE_CODES = ['S03', 'S03', 'S02', 'RAK', 'MA1'];

/** Date the design previews are rendered with (27 Nov 2026) */
export const SAMPLE_DATE = new Date(2026, 10, 27);

const TOKEN_RE = /\{([A-Z]+|#+)\}/g;
const KINDS: TokenKind[] = ['YYYY', 'YY', 'MM', 'DD', 'YYYYMM', 'YYYYMMDD', 'SITE', 'WH', 'ORG', 'DEPT', 'TYPE'];

let tokenSeq = 0;
export function newToken(kind: TokenKind, text?: string): FmtToken {
  return kind === 'TEXT' ? { id: ++tokenSeq, kind, text: text ?? '' } : { id: ++tokenSeq, kind };
}

const pad2 = (n: number) => String(n).padStart(2, '0');

function tokenValue(kind: TokenKind, v: SampleValues): string {
  const yyyy = String(v.date.getFullYear());
  const mm = pad2(v.date.getMonth() + 1);
  const dd = pad2(v.date.getDate());
  switch (kind) {
    case 'YYYY': return yyyy;
    case 'YY': return yyyy.slice(2);
    case 'MM': return mm;
    case 'DD': return dd;
    case 'YYYYMM': return yyyy + mm;
    case 'YYYYMMDD': return yyyy + mm + dd;
    case 'SITE': return v.site || 'SITE';
    case 'WH': return v.wh ?? 'MA1';
    case 'ORG': return v.org ?? 'PIQ';
    case 'DEPT': return v.dept ?? 'IT';
    case 'TYPE': return v.type ?? 'PM';
    case 'SEQ': {
      const seq = Math.max(0, Math.floor(Number(v.seq) || 0));
      return v.zeros === false ? String(seq) : String(seq).padStart(Math.max(1, Number(v.padding) || 1), '0');
    }
    case 'TEXT': return '';
  }
}

/** "WO-{SITE}-{####}" → [TEXT "WO-", SITE, TEXT "-", SEQ] */
export function parseFormat(format: string): FmtToken[] {
  const tokens: FmtToken[] = [];
  let last = 0;
  for (const m of format.matchAll(TOKEN_RE)) {
    const at = m.index ?? 0;
    if (at > last) tokens.push(newToken('TEXT', format.slice(last, at)));
    const key = m[1]!;
    if (key.startsWith('#')) tokens.push(newToken('SEQ'));
    else if ((KINDS as string[]).includes(key)) tokens.push(newToken(key as TokenKind));
    else tokens.push(newToken('TEXT', m[0]));
    last = at + m[0].length;
  }
  if (last < format.length) tokens.push(newToken('TEXT', format.slice(last)));
  return tokens;
}

/** Token label as shown in a builder chip ("{SITE}", "{####}", or the literal text) */
export function tokenCode(t: FmtToken, padding = 4): string {
  if (t.kind === 'TEXT') return t.text ?? '';
  if (t.kind === 'SEQ') return `{${'#'.repeat(Math.max(1, padding))}}`;
  return `{${t.kind}}`;
}

export function tokensToFormat(tokens: FmtToken[], padding = 4): string {
  return tokens.map((t) => tokenCode(t, padding)).join('');
}

export function renderTokens(tokens: FmtToken[], v: SampleValues): string {
  return tokens.map((t) => (t.kind === 'TEXT' ? t.text ?? '' : tokenValue(t.kind, v))).join('');
}

/** Renders a format string; unknown {TOKENS} stay as written */
export function renderFormat(format: string, v: SampleValues): string {
  return format.replace(TOKEN_RE, (whole, key: string) => {
    if (key.startsWith('#')) return tokenValue('SEQ', v);
    return (KINDS as string[]).includes(key) ? tokenValue(key as TokenKind, v) : whole;
  });
}

/** Largest number the sequence can hold with this padding (6 → 999999) */
export function maxSequence(padding: number): number {
  return Math.pow(10, Math.max(1, padding)) - 1;
}

/** Appends a token code to a format string, keeping the sequence token last when there is one */
export function insertToken(format: string, code: string): string {
  const seq = format.match(/\{#+\}$/);
  if (!seq) return format ? `${format}-${code}` : code;
  const head = format.slice(0, seq.index ?? 0);
  const sep = head && !head.endsWith('-') ? '-' : '';
  return `${head}${sep}${code}-${seq[0]}`;
}

/** yyyy-mm-dd for <input type="date"> */
export function isoDate(d: Date): string {
  return `${d.getFullYear()}-${pad2(d.getMonth() + 1)}-${pad2(d.getDate())}`;
}

export function fromIsoDate(s: string): Date {
  const [y, m, d] = s.split('-').map(Number);
  return y && m && d ? new Date(y, m - 1, d) : SAMPLE_DATE;
}
