/** Sample data of the Reconciliation page: audit results of 1,250 assets compared with the asset register */
import { ASSET_TEMPLATES, AssetKind, HQ_LOCATIONS, PEOPLE, assetId, seededRandom, shuffled } from '../aa1-common';
import { rdIso, mockOnly } from 'shared-ui';

export type ReconStatus = 'Matched' | 'Variance' | 'Not Found' | 'Found (Not in System)';
export const RECON_STATUSES: ReconStatus[] = ['Matched', 'Variance', 'Not Found', 'Found (Not in System)'];
export type ReconAction = 'Update System' | 'Create New Asset' | 'Mark as Missing' | 'Keep as Is';

export interface SystemRecord {
  qty: number;
  location: string;
  condition: string;
  status: string;
  owner: string;
}

export interface AuditRecord {
  qty: number;
  location: string;
  condition: string;
  verifiedBy: string;
  verifiedOn: string;
}

export interface ReconItem {
  /** Row key; assets found but not in the register have no asset ID yet */
  key: string;
  assetId: string;
  name: string;
  kind: AssetKind;
  category: string;
  system: SystemRecord | null;
  audit: AuditRecord;
  status: ReconStatus;
  variance: string;
  /** Set once the item has been reconciled */
  resolution: ReconAction | null;
  remarks: string;
}

/** Short location for the table: "Admin - Floor 16" → "Admin - F16", "Meeting Room 1" → "Meeting Rm 1" */
export function shortLoc(loc: string): string {
  return loc.replace(/Floor (\d+)/, 'F$1').replace('Meeting Room', 'Meeting Rm');
}

const sys = (location: string, owner: string, condition = 'Good', status = 'In Use'): SystemRecord => ({ qty: 1, location, condition, status, owner });
const aud = (location: string, qty = 1, condition = 'Good', verifiedOn = rdIso('2026-11-27T10:24'), verifiedBy = 'Rohan Desai'): AuditRecord =>
  ({ qty, location, condition, verifiedBy, verifiedOn });

const FIRST: ReconItem[] = [
  { key: 'R-0001', assetId: assetId(567), name: 'Laptop Dell Latitude 7440', kind: 'laptop', category: 'IT Equipment', system: sys('Tech Park Office - Floor 1', 'Rohan Desai'),
    audit: aud('Tech Park Office - Floor 1'), status: 'Matched', variance: '–', resolution: null, remarks: '' },
  { key: 'R-0002', assetId: assetId(569), name: 'Printer HP MFP 4301', kind: 'printer', category: 'IT Equipment', system: sys('Tech Park Office - Floor 2', 'Admin Team'),
    audit: aud('Tech Park Office - Floor 2'), status: 'Matched', variance: '–', resolution: null, remarks: '' },
  { key: 'R-0003', assetId: assetId(570), name: 'Office Chair – Ergonomic', kind: 'chair', category: 'Furniture', system: sys('Tech Park Office - Floor 2', 'Facility Team'),
    audit: aud('Tech Park Office - Reception'), status: 'Variance', variance: 'Location Mismatch', resolution: null, remarks: 'Asset found at Meeting Room 1 during physical audit. Updating location.' },
  { key: 'R-0004', assetId: assetId(572), name: 'Projector Epson X12', kind: 'projector', category: 'Audio Visual', system: sys('Tech Park Office - Reception', 'Facility Team'),
    audit: { qty: 0, location: '–', condition: '–', verifiedBy: 'Rohan Desai', verifiedOn: rdIso('2026-11-27T11:08') }, status: 'Not Found', variance: 'Missing', resolution: null, remarks: '' },
  { key: 'R-0005', assetId: '', name: 'Wi-Fi Access Point', kind: 'wifi', category: 'Network', system: null,
    audit: aud('Tech Park Office - Floor 1', 1, 'Good', rdIso('2026-11-27T11:20')), status: 'Found (Not in System)', variance: 'New Asset', resolution: null, remarks: '' },
  { key: 'R-0006', assetId: assetId(573), name: 'Network Switch 48-Port', kind: 'switch', category: 'Network', system: sys('Tech Park Office - Floor 1', 'IT Team'),
    audit: aud('Tech Park Office - Floor 1', 1, 'Good', rdIso('2026-11-27T11:24')), status: 'Matched', variance: '–', resolution: null, remarks: '' }
];

/** Totals: 60 audited (every sample asset) · 47 matched · 6 variance · 3 not found · 4 found (not in system) */
const COUNTS: Record<ReconStatus, number> = { Matched: 47, Variance: 6, 'Not Found': 3, 'Found (Not in System)': 4 };
const VARIANCES = ['Location Mismatch', 'Location Mismatch', 'Condition Mismatch', 'Owner Mismatch', 'Serial Mismatch'];
const CONDITIONS = ['Good', 'Good', 'Fair'];

function generate(): ReconItem[] {
  const rand = seededRandom(55001);
  const left = { ...COUNTS };
  FIRST.forEach((r) => left[r.status]--);
  const statuses = shuffled(RECON_STATUSES.flatMap((s) => Array.from({ length: left[s] }, () => s)), rand);
  const pick = <T,>(list: T[]) => list[Math.floor(rand() * list.length)]!;
  return statuses.map((status, i) => {
    const t = pick(ASSET_TEMPLATES);
    const loc = pick(HQ_LOCATIONS);
    const owner = pick(PEOPLE);
    const day = 25 + Math.floor(rand() * 4);
    const on = rdIso(`2026-11-${day}T${String(8 + Math.floor(rand() * 9)).padStart(2, '0')}:${String(Math.floor(rand() * 60)).padStart(2, '0')}`);
    const by = pick(['Rohan Desai', 'Demo Admin', 'Isha Verma']);
    const base = { key: `R-${String(7 + i).padStart(4, '0')}`, assetId: assetId(575 + i), name: t.name, kind: t.kind, category: t.category, resolution: null, remarks: '' };
    const condition = pick(CONDITIONS);
    switch (status) {
      case 'Matched':
        return { ...base, system: sys(loc, owner, condition), audit: { qty: 1, location: loc, condition, verifiedBy: by, verifiedOn: on }, status, variance: '–' };
      case 'Variance': {
        const v = pick(VARIANCES);
        const auditLoc = v === 'Location Mismatch' ? pick(HQ_LOCATIONS.filter((l) => l !== loc)) : loc;
        const auditCond = v === 'Condition Mismatch' ? 'Damaged' : condition;
        return { ...base, system: sys(loc, owner, condition), audit: { qty: 1, location: auditLoc, condition: auditCond, verifiedBy: by, verifiedOn: on }, status, variance: v };
      }
      case 'Not Found':
        return { ...base, system: sys(loc, owner, condition), audit: { qty: 0, location: '–', condition: '–', verifiedBy: by, verifiedOn: on }, status, variance: 'Missing' };
      default:
        return { ...base, assetId: '', system: null, audit: { qty: 1, location: loc, condition, verifiedBy: by, verifiedOn: on }, status, variance: 'New Asset' };
    }
  });
}

export const SEED_ITEMS: ReconItem[] = mockOnly(() => [...FIRST, ...generate()], []);
