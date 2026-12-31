import { rdIso, rdLabel, mockOnly } from 'shared-ui';
/** Sample data of the Approval / Closure page (campaign AUD-2026-003). */

export type VarianceType = 'Location Mismatch' | 'Not Found' | 'Condition Variance' | 'Found (Not in System)' | 'Quantity Variance' | 'Details Variance';
export type ApprovalStatus = 'Pending' | 'Approved' | 'Rework' | 'Rejected';
export type AssetKind = 'chair' | 'projector' | 'laptop' | 'tablet' | 'monitor' | 'printer' | 'server' | 'phone' | 'asset';

export interface VarianceRow {
  id: string;
  name: string;
  kind: AssetKind;
  variance: VarianceType;
  remark: string;
  action: string;
  status: ApprovalStatus;
  category: string;
  location: string;
}

export interface ClosedCampaign {
  id: string;
  name: string;
  period: string;
  assets: number;
  matched: number;
  variances: number;
  closedOn: string;
  closedBy: string;
}

export const VARIANCE_TYPES: VarianceType[] = ['Location Mismatch', 'Not Found', 'Condition Variance', 'Found (Not in System)', 'Quantity Variance', ...mockOnly<VarianceType[]>(() => [], ['Details Variance'])];
export const CATEGORIES = ['Furniture', 'IT Equipment', 'AV Equipment', 'Mobile Devices', 'Network'];
export const LOCATIONS = ['Tech Park Office – Floor 1', 'Tech Park Office – Floor 2', 'Tech Park Office – Floor 2', 'Central Warehouse', 'Tech Park Office – Floor 2'];

/** Proposed actions offered for each variance type */
export const ACTIONS: Record<VarianceType, string[]> = {
  'Location Mismatch': ['Update Location', 'Return to Location', 'No Action'],
  'Not Found': ['Mark as Missing', 'Re-verify', 'Write Off'],
  'Condition Variance': ['Update Condition', 'Send for Repair', 'No Action'],
  'Found (Not in System)': ['Add to Register', 'Investigate', 'No Action'],
  'Quantity Variance': ['Update Quantity', 'Re-count', 'No Action'],
  'Details Variance': ['Update Details', 'Re-verify', 'No Action']
};

/** Campaign totals shown in the KPI strip (the campaign covers far more assets than the variance list) */
export const CAMPAIGN = {
  id: 'AUD-2026-003',
  name: 'Critical Equipment Audit',
  type: 'Physical Audit',
  period: `${rdLabel('15 Nov 2026')} – ${rdLabel('20 Nov 2026')}`,
  preparedBy: 'Rohan Desai',
  approvers: 'Facilities Manager, IT Manager',
  totalAssets: 60,
  matched: 47,
  variance: 6,
  notFound: 3
};

const SEED: VarianceRow[] = [
  { id: 'AST-0031', name: 'Office Chair – Ergonomic', kind: 'chair', variance: 'Location Mismatch', remark: 'Found at Meeting Room 1', action: 'Update Location', status: 'Pending', category: 'Furniture', location: 'Tech Park Office – Floor 2' },
  { id: 'AST-0033', name: 'Projector Epson X12', kind: 'projector', variance: 'Not Found', remark: 'Not available during audit', action: 'Mark as Missing', status: 'Pending', category: 'AV Equipment', location: 'Tech Park Office – Floor 1' },
  { id: 'AST-0039', name: 'Laptop Dell Latitude 7440', kind: 'laptop', variance: 'Condition Variance', remark: 'Physical condition: Fair (Register: Good)', action: 'Update Condition', status: 'Pending', category: 'IT Equipment', location: 'Tech Park Office – Floor 2' },
  { id: 'AST-0043', name: 'Tablet – iPad', kind: 'tablet', variance: 'Found (Not in System)', remark: 'Asset not in register', action: 'Add to Register', status: 'Pending', category: 'Mobile Devices', location: 'Tech Park Office – Floor 1' },
  { id: 'AST-0050', name: 'Monitor 27"', kind: 'monitor', variance: 'Quantity Variance', remark: 'Qty. in register: 2\nQty. found: 1', action: 'Update Quantity', status: 'Pending', category: 'IT Equipment', location: 'Tech Park Office – Floor 2' }
];

const TEMPLATES: { name: string; kind: AssetKind; category: string }[] = [
  { name: 'Office Desk – Standing', kind: 'chair', category: 'Furniture' },
  { name: 'Laptop HP EliteBook 840', kind: 'laptop', category: 'IT Equipment' },
  { name: 'Monitor Dell 24"', kind: 'monitor', category: 'IT Equipment' },
  { name: 'Printer HP LaserJet M404', kind: 'printer', category: 'IT Equipment' },
  { name: 'Projector BenQ MW560', kind: 'projector', category: 'AV Equipment' },
  { name: 'Network Switch Cisco 2960', kind: 'server', category: 'Network' },
  { name: 'IP Phone Cisco 8841', kind: 'phone', category: 'Mobile Devices' },
  { name: 'Tablet – Galaxy Tab S9', kind: 'tablet', category: 'Mobile Devices' },
  { name: 'Visitor Chair', kind: 'chair', category: 'Furniture' }
];

const REMARKS: Partial<Record<VarianceType, string[]>> = {
  'Location Mismatch': ['Found at Store Room', 'Found at Reception', 'Found at Meeting Room 3', 'Moved to Floor 3 pantry'],
  'Not Found': ['Not available during audit', 'Not located in assigned area', 'User on leave – not presented'],
  'Condition Variance': ['Physical condition: Poor (Register: Good)', 'Physical condition: Fair (Register: New)', 'Screen damaged'],
  'Found (Not in System)': ['Asset not in register', 'Tag missing – not in register'],
  'Quantity Variance': ['Qty. in register: 4\nQty. found: 3', 'Qty. in register: 3\nQty. found: 2', 'Qty. in register: 6\nQty. found: 5']
};

/** 56 pending + 18 approved + 6 rework variance rows (first five as in the design) */
export function buildRows(): VarianceRow[] {
  const rows = [...SEED];
  const statusAt = (i: number): ApprovalStatus => (i < 51 ? 'Pending' : i < 69 ? 'Approved' : 'Rework');
  for (let i = 0; i < 75; i++) {
    const t = TEMPLATES[i % TEMPLATES.length];
    if (!t) break;
    const variance = VARIANCE_TYPES[(i * 3 + 1) % VARIANCE_TYPES.length];
    const remarks = REMARKS[variance]!;
    rows.push({
      id: `A-${String(600 + i * 7).padStart(6, '0')}`,
      name: t.name,
      kind: t.kind,
      variance,
      remark: remarks[i % remarks.length],
      action: ACTIONS[variance][0],
      status: statusAt(i),
      category: t.category,
      location: LOCATIONS[(i * 2 + 1) % LOCATIONS.length]
    });
  }
  return rows;
}

export const CLOSED_CAMPAIGNS: ClosedCampaign[] = mockOnly(() => [
  { id: 'AUD-2026-002', name: 'IT Assets Half-Year Audit', period: '01 Aug 2026 – 10 Aug 2026', assets: 860, matched: 812, variances: 48, closedOn: rdIso('2026-08-22'), closedBy: 'IT Manager' },
  { id: 'AUD-2026-001', name: 'Furniture & Fixtures Audit', period: '05 May 2026 – 12 May 2026', assets: 1420, matched: 1376, variances: 44, closedOn: rdIso('2026-05-28'), closedBy: 'Facilities Manager' },
  { id: 'AUD-2025-004', name: 'Year-End Full Asset Audit', period: '01 Dec 2025 – 18 Dec 2025', assets: 3180, matched: 3021, variances: 159, closedOn: rdIso('2026-01-09'), closedBy: 'Finance Controller' },
  { id: 'AUD-2025-003', name: 'Warehouse Spot Audit', period: '10 Sep 2025 – 12 Sep 2025', assets: 410, matched: 402, variances: 8, closedOn: rdIso('2025-09-20'), closedBy: 'Facilities Manager' }
], []);

export type ClosureAction = 'approve' | 'rework' | 'reject';
export type ApprovalTab = 'Pending' | 'Approved' | 'Rework' | 'closed';
