/** Sample data of the Physical Verification page: the 1,250 in-scope assets of campaign AUD-2026-001 (Riverside Plant) */
import { ASSET_TEMPLATES, AssetKind, HQ_LOCATIONS, PEOPLE, assetId, seededRandom, shuffled } from '../aa1-common';
import { rdIso, mockOnly } from 'shared-ui';

export type VerifyStatus = 'Verified' | 'Variance' | 'Not Found' | 'Not Checked' | 'Not Applicable';
export const VERIFY_STATUSES: VerifyStatus[] = ['Verified', 'Variance', 'Not Found', 'Not Checked', 'Not Applicable'];

export interface Evidence {
  name: string;
  kind: 'tag' | 'asset' | 'photo';
  /** Where the photo is stored (live data) */
  url?: string;
}

export interface VerifyAsset {
  id: string;
  name: string;
  kind: AssetKind;
  category: string;
  location: string;
  serial: string;
  assignedTo: string;
  status: VerifyStatus;
  verifiedOn: string;
  verifiedBy: string;
  remarks: string;
  evidence: Evidence[];
}

export const AUDIT_CAMPAIGNS = [
  'AUD-2026-001 – Annual Asset Verification',
  'AUD-2026-002 – Warehouse Stock Audit – Q4',
  'AUD-2026-003 – Critical Equipment Audit'
];

export const SITE = 'Riverside Plant';

const a = (
  n: number, name: string, kind: AssetKind, category: string, location: string, serial: string, assignedTo: string, status: VerifyStatus,
  verifiedOn = '', verifiedBy = '', remarks = '', evidence: Evidence[] = []
): VerifyAsset => ({ id: assetId(n), name, kind, category, location, serial, assignedTo, status, verifiedOn, verifiedBy, remarks, evidence });

const FIRST: VerifyAsset[] = [
  a(567, 'Laptop Dell Latitude 7440', 'laptop', 'IT Equipment', 'Tech Park Office - Floor 1', 'CN-8F3KX4', 'Rohan Desai', 'Verified', rdIso('2026-11-27T10:24'), 'Demo Admin', '',
    [{ name: 'asset-tag.jpg', kind: 'tag' }, { name: 'laptop-front.jpg', kind: 'asset' }]),
  a(568, 'Monitor 27"', 'monitor', 'IT Equipment', 'Tech Park Office - Floor 1', 'MN-27Q7781', 'Rohan Desai', 'Verified', rdIso('2026-11-27T10:31'), 'Demo Admin'),
  a(569, 'Printer HP MFP 4301', 'printer', 'IT Equipment', 'Tech Park Office - Floor 2', 'PHB-4301-22', 'Admin Team', 'Variance', rdIso('2026-11-27T10:46'), 'Demo Admin',
    'Toner drawer damaged; serial label partly unreadable.'),
  a(570, 'Office Chair – Ergonomic', 'chair', 'Furniture', 'Tech Park Office - Floor 2', 'FC-ERG-0570', 'Isha Verma', 'Verified', rdIso('2026-11-27T10:52'), 'Demo Admin'),
  a(571, 'Workstation Desk 1200', 'desk', 'Furniture', 'Tech Park Office - Floor 2', 'FD-1200-0571', 'Isha Verma', 'Verified', rdIso('2026-11-27T10:55'), 'Demo Admin'),
  a(572, 'Projector Epson X12', 'projector', 'Audio Visual', 'Tech Park Office - Reception', 'EPX12-55821', 'Facility Team', 'Not Found', rdIso('2026-11-27T11:08'), 'Demo Admin',
    'Not in Meeting Room 1; facility team to check storage.'),
  a(573, 'Wi-Fi Access Point', 'wifi', 'Network', 'Tech Park Office - Floor 1', 'AP-515-9921', 'IT Team', 'Verified', rdIso('2026-11-27T11:20'), 'Demo Admin'),
  a(574, 'Network Switch 48-Port', 'switch', 'Network', 'Tech Park Office - Floor 1', 'SW-48P-7710', 'IT Team', 'Verified', rdIso('2026-11-27T11:24'), 'Demo Admin')
];

/** Totals: 60 in scope (every sample asset) · 47 verified · 6 variance · 3 not found · 4 not checked */
const TOTAL = 60;
const COUNTS: Record<'Verified' | 'Variance' | 'Not Found' | 'Not Checked', number> = { Verified: 47, Variance: 6, 'Not Found': 3, 'Not Checked': 4 };

function generate(): VerifyAsset[] {
  const rand = seededRandom(20261127);
  const left = { ...COUNTS };
  FIRST.forEach((r) => { if (r.status in left) left[r.status as keyof typeof left]--; });
  const statuses = shuffled(
    (Object.keys(left) as (keyof typeof left)[]).flatMap((s) => Array.from({ length: left[s] }, () => s as VerifyStatus)),
    rand
  );
  const auditors = ['Demo Admin', 'Rohan Desai', 'Isha Verma'];
  return statuses.map((status, i) => {
    const t = ASSET_TEMPLATES[Math.floor(rand() * ASSET_TEMPLATES.length)]!;
    const n = 575 + i;
    const day = 25 + Math.floor(rand() * 4);
    const h = 8 + Math.floor(rand() * 9);
    const m = Math.floor(rand() * 60);
    const checked = status !== 'Not Checked';
    return {
      id: assetId(n), name: t.name, kind: t.kind, category: t.category,
      location: HQ_LOCATIONS[Math.floor(rand() * HQ_LOCATIONS.length)]!,
      serial: `${t.kind.slice(0, 2).toUpperCase()}-${(100000 + Math.floor(rand() * 899999)).toString(36).toUpperCase()}`,
      assignedTo: PEOPLE[Math.floor(rand() * PEOPLE.length)]!,
      status,
      verifiedOn: checked ? rdIso(`2026-11-${day}T${String(h).padStart(2, '0')}:${String(m).padStart(2, '0')}`) : '',
      verifiedBy: checked ? auditors[Math.floor(rand() * auditors.length)]! : '',
      remarks: status === 'Variance' ? 'Details do not match the register.' : status === 'Not Found' ? 'Asset not at registered location.' : '',
      evidence: []
    };
  });
}

export const SEED_ASSETS: VerifyAsset[] = mockOnly(() => [...FIRST, ...generate()].slice(0, TOTAL), []);
