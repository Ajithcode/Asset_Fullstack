import { SAMPLE_ASSETS, SampleAsset, mockOnly, sampleDay } from 'shared-ui';

/**
 * Duplicate-detection sample data, built from the shared sample dataset: extra fields for every register asset, plus
 * legacy / imported records that describe the same equipment with a different tag, name spelling or location text.
 */
export interface DedupExtras {
  serialNumber: string;
  purchaseDate: string;
  supplier: string;
  value: number;
  lastModified: string;
  modifiedBy: string;
  /** Fixed-asset number in the ERP (review: ERP Asset Reference). */
  erpRef: string;
  /** RFID / unique tag ID; '' when no tag is allocated. */
  rfid: string;
}

export interface DedupCandidate {
  tag: string;
  name: string;
  type: string;
  manufacturer: string;
  model: string;
  serialNumber: string;
  erpRef: string;
  rfid: string;
  category: string;
  location: string;
  status: string;
  purchaseDate: string;
  supplier: string;
  value: number;
  lastModified: string;
  modifiedBy: string;
  source: string;
}

const MODIFIERS = ['Isha Verma', 'Rohan Desai', 'Demo Admin'];
const SOURCES = ['Legacy CMMS import', 'Finance fixed-asset register', 'Spreadsheet upload'];

function extrasOf(a: SampleAsset): DedupExtras {
  return { serialNumber: a.serial, purchaseDate: a.purchaseDate, supplier: a.vendor, value: a.cost, lastModified: sampleDay(-(5 + (a.id % 25))), modifiedBy: MODIFIERS[a.id % MODIFIERS.length], erpRef: erpRefOf(a), rfid: rfidOf(a) };
}

const erpRefOf = (a: SampleAsset) => `FA-${String(1_000_000 + a.id)}`;
const rfidOf = (a: SampleAsset) => (a.id % 3 === 0 ? '' : `E280-1160-${4000 + a.id}-${a.typeKey.toUpperCase()}`);

const dmy = (iso: string) => `${iso.slice(8, 10)}/${iso.slice(5, 7)}/${iso.slice(0, 4)}`;

/** Three look-alike records for each of the first six register assets of different types (18 records). */
function candidatesFor(a: SampleAsset, n: number): DedupCandidate[] {
  const base = { type: a.type, manufacturer: a.manufacturer, model: a.model, category: a.category, status: 'Active' };
  const loc = `${a.siteName} - ${a.area}`;
  const seq = 100 + n * 10;
  return [
    { ...base, tag: `LEG-${seq + 1}`, name: a.name.toUpperCase(), erpRef: '', rfid: rfidOf(a), serialNumber: a.serial, location: loc, purchaseDate: dmy(a.purchaseDate), supplier: a.vendor, value: a.cost, lastModified: sampleDay(-12), modifiedBy: MODIFIERS[0], source: SOURCES[0] },
    { ...base, tag: `LEG-${seq + 2}`, name: `${a.manufacturer} ${a.type}`, erpRef: erpRefOf(a), rfid: '', serialNumber: a.serial, location: `${a.siteName} - ${a.zone}`, purchaseDate: '', supplier: `${a.vendor} Ltd`, value: a.cost, lastModified: sampleDay(-20), modifiedBy: MODIFIERS[1], source: SOURCES[1] },
    { ...base, tag: `LEG-${seq + 3}`, name: a.name.replace(/\d+/g, '').trim() || a.name, erpRef: '', rfid: '', serialNumber: '', location: a.siteName, purchaseDate: a.purchaseDate, supplier: a.vendor, value: Math.round(a.cost * 0.99), lastModified: sampleDay(-35), modifiedBy: MODIFIERS[0], source: SOURCES[2] },
  ];
}

function build(): { extras: Record<string, DedupExtras>; candidates: DedupCandidate[] } {
  const extras = Object.fromEntries(SAMPLE_ASSETS.map((a) => [a.tag, extrasOf(a)]));
  const seen = new Set<string>();
  const picks: SampleAsset[] = [];
  for (const a of SAMPLE_ASSETS) {
    if (a.status === 'Disposed' || seen.has(a.typeKey)) continue;
    seen.add(a.typeKey);
    picks.push(a);
    if (picks.length === 6) break;
  }
  return { extras, candidates: picks.flatMap((a, i) => candidatesFor(a, i)) };
}

export const DEDUP_DATA = mockOnly(build, { extras: {} as Record<string, DedupExtras>, candidates: [] as DedupCandidate[] });
