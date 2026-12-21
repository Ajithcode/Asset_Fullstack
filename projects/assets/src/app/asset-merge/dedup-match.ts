/** Duplicate detection for Asset Merge / Dedup: a weighted similarity score between two asset records. */

/**
 * Matching criteria (review 4.19). Strong identifiers first: Manufacturer + Serial Number, ERP Asset Reference and
 * RFID / Unique Tag ID; then Manufacturer + Model, Asset Name similarity and Location similarity.
 */
export type MatchField = 'mfrSerial' | 'erpRef' | 'rfid' | 'mfrModel' | 'name' | 'location';

export interface DedupRules {
  fields: MatchField[];
  /** Weight of each criterion (points out of the total of the enabled criteria). */
  weights: Record<MatchField, number>;
  /** Lowest score (0-100) for each confidence band. */
  high: number;
  medium: number;
  low: number;
  /** Also compare disposed assets. */
  includeInactive: boolean;
  /** Auto-merge High confidence groups. Never applies to production assets (always manual + approval). */
  autoMerge: boolean;
  /** P2 preview: AI-assisted fuzzy detection on names / locations. */
  aiAssist: boolean;
}

/** The parts of a record that are compared. */
export interface Comparable {
  name: string;
  serialNumber: string;
  model: string;
  manufacturer: string;
  category: string;
  location: string;
  erpRef: string;
  rfid: string;
  status: string;
}

export const MATCH_FIELDS: { key: MatchField; label: string; weight: number; identifier: boolean; hint: string }[] = [
  { key: 'mfrSerial', label: 'Manufacturer + Serial Number', weight: 30, identifier: true, hint: 'Exact match; serials of different manufacturers never match.' },
  { key: 'erpRef', label: 'ERP Asset Reference', weight: 25, identifier: true, hint: 'Exact match on the ERP / finance fixed-asset number.' },
  { key: 'rfid', label: 'RFID / Unique Tag ID', weight: 20, identifier: true, hint: 'Exact match on the tag EPC / unique ID (Tag Management).' },
  { key: 'mfrModel', label: 'Manufacturer + Model', weight: 10, identifier: false, hint: 'Same manufacturer and similar model (Model Master).' },
  { key: 'name', label: 'Asset Name Similarity', weight: 10, identifier: false, hint: 'Fuzzy text similarity of the asset names.' },
  { key: 'location', label: 'Location Similarity', weight: 5, identifier: false, hint: 'Fuzzy similarity of site / building / room.' },
];

export const DEFAULT_WEIGHTS: Record<MatchField, number> = Object.fromEntries(MATCH_FIELDS.map((f) => [f.key, f.weight])) as Record<MatchField, number>;

export const DEFAULT_RULES: DedupRules = {
  fields: MATCH_FIELDS.map((f) => f.key),
  weights: { ...DEFAULT_WEIGHTS },
  high: 90,
  medium: 70,
  low: 50,
  includeInactive: true,
  autoMerge: false,
  aiAssist: false,
};

/** Lower case letters and digits only, so "250KVA" and "250 kVA" compare equal. */
function squash(s: string): string {
  return (s ?? '').toLowerCase().replace(/[^a-z0-9]/g, '');
}

/** Sørensen–Dice coefficient on letter pairs (0-1). */
export function similarity(a: string, b: string): number {
  const x = squash(a);
  const y = squash(b);
  if (!x || !y) return 0;
  if (x === y) return 1;
  if (x.length < 2 || y.length < 2) return 0;
  const pairs = new Map<string, number>();
  for (let i = 0; i < x.length - 1; i++) {
    const p = x.slice(i, i + 2);
    pairs.set(p, (pairs.get(p) ?? 0) + 1);
  }
  let hits = 0;
  for (let i = 0; i < y.length - 1; i++) {
    const p = y.slice(i, i + 2);
    const n = pairs.get(p) ?? 0;
    if (n) {
      hits++;
      pairs.set(p, n - 1);
    }
  }
  return (2 * hits) / (x.length - 1 + y.length - 1);
}

/** Manufacturers compare loosely ("Schneider" = "Schneider Electric"). */
function sameMaker(a: string, b: string): boolean {
  const x = squash(a);
  const y = squash(b);
  return !x || !y || x.startsWith(y) || y.startsWith(x);
}

/** Similarity of one criterion (0-1), or null when either record has no value for it (unknown, left out). */
export function criterionSimilarity(key: MatchField, a: Comparable, b: Comparable): number | null {
  switch (key) {
    case 'mfrSerial':
      if (!squash(a.serialNumber) || !squash(b.serialNumber)) return null;
      return squash(a.serialNumber) === squash(b.serialNumber) && sameMaker(a.manufacturer, b.manufacturer) ? 1 : 0;
    case 'erpRef':
      if (!squash(a.erpRef) || !squash(b.erpRef)) return null;
      return squash(a.erpRef) === squash(b.erpRef) ? 1 : 0;
    case 'rfid':
      if (!squash(a.rfid) || !squash(b.rfid)) return null;
      return squash(a.rfid) === squash(b.rfid) ? 1 : 0;
    case 'mfrModel':
      if (!squash(a.model) || !squash(b.model)) return null;
      return sameMaker(a.manufacturer, b.manufacturer) ? similarity(a.model, b.model) : 0;
    case 'name':
      return squash(a.name) && squash(b.name) ? similarity(a.name, b.name) : null;
    case 'location':
      return squash(a.location) && squash(b.location) ? similarity(a.location, b.location) : null;
  }
}

/** Per-criterion result of a comparison (enabled criteria only). */
export interface CriterionResult {
  key: MatchField;
  label: string;
  weight: number;
  identifier: boolean;
  /** 0-1, or null when not comparable. */
  sim: number | null;
}

export function matchBreakdown(a: Comparable, b: Comparable, rules: DedupRules): CriterionResult[] {
  return MATCH_FIELDS.filter((f) => rules.fields.includes(f.key)).map((f) => ({
    key: f.key,
    label: f.label,
    weight: rules.weights?.[f.key] ?? f.weight,
    identifier: f.identifier,
    sim: criterionSimilarity(f.key, a, b),
  }));
}

/**
 * Match score 0-100 over the criteria both records have values for (missing values are unknown, not a mismatch).
 * Without at least one matching stable identifier (serial, ERP reference, RFID) a pair can never reach High confidence.
 */
export function matchScore(a: Comparable, b: Comparable, rules: DedupRules): number {
  let total = 0;
  let got = 0;
  let idMatch = false;
  for (const r of matchBreakdown(a, b, rules)) {
    if (r.sim === null || r.weight <= 0) continue;
    total += r.weight;
    got += r.weight * r.sim;
    if (r.identifier && r.sim === 1) idMatch = true;
  }
  if (!total) return 0;
  const score = Math.round((got / total) * 100);
  return idMatch ? score : Math.min(score, rules.high - 1);
}

export function confidence(score: number, rules: DedupRules): 'High' | 'Medium' | 'Low' | null {
  return score >= rules.high ? 'High' : score >= rules.medium ? 'Medium' : score >= rules.low ? 'Low' : null;
}
