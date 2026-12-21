/**
 * Static demo data for Asset Status & Condition (no backend). Shaped like the /api/asset-status-condition responses.
 * Assets come from the shared asset register (ASSET_RECORDS, built from the shared sample dataset), so tags such as AST-0001
 * match every other page.
 */
import { ASSET_RECORDS, AssetRecord, SAMPLE_ASSETS, SAMPLE_WORK_ORDERS, SAMPLE_PEOPLE, mockOnly, sampleDateTime, sampleDay } from 'shared-ui';
import type { StatusConditionAsset, StatusConditionChange, StatusConditionLookups } from './status-condition.service';

interface StatusSeed {
  status: string;
  condition: string;
  healthScore: number;
  lastAssessmentDate: string;
  lastAssessmentSource: string;
  nextAssessmentDue: string | null;
}

/** Latest assessment per asset, from the shared sample dataset; health scores are the Health Calculation Engine scores (status, condition and health follow the register). */
const SOURCES = ['Inspection', 'Maintenance', 'Audit', 'Manual', 'IoT'];
const STATUS_SEED: Record<string, StatusSeed> = mockOnly(
  () =>
    Object.fromEntries(
      SAMPLE_ASSETS.map((a): [string, StatusSeed] => {
        const status = a.status === 'Under Maintenance' ? 'Under Maintenance' : a.status === 'In Repair' ? 'In Repair' : a.status === 'Disposed' ? 'Out of Service' : a.status === 'In Storage' ? 'Standby' : 'Active';
        const age = 8 + ((a.id * 7) % 70);
        return [a.tag, {
          status, condition: a.condition === 'Good' && a.health >= 90 ? 'Excellent' : a.condition, healthScore: a.health,
          lastAssessmentDate: sampleDateTime(-age, `${String(8 + (a.id % 9)).padStart(2, '0')}:${String((a.id * 13) % 60).padStart(2, '0')}`) + ':00',
          lastAssessmentSource: SOURCES[a.id % SOURCES.length], nextAssessmentDue: a.status === 'Disposed' ? null : sampleDay(180 - age),
        }];
      }),
    ),
  {} as Record<string, StatusSeed>,
);

/** Business id of a register record, e.g. AR000001. */
export function registrationId(record: AssetRecord): string {
  return `AR${String(record.id).padStart(6, '0')}`;
}

function toAsset(record: AssetRecord): StatusConditionAsset {
  const seed = STATUS_SEED[record.tag];
  return {
    assetRegistrationId: registrationId(record),
    assetTag: record.tag,
    assetName: record.name,
    category: record.category,
    assetType: record.type,
    siteName: record.site,
    locationPath: `${record.site} > ${record.area.replace(/ - /g, ' > ')}`,
    criticality: record.criticality,
    imageUrl: record.image || null,
    manufacturer: record.manufacturer,
    model: record.model,
    status: seed?.status ?? (record.status === 'Active' ? 'Active' : 'Under Maintenance'),
    condition: seed?.condition ?? 'Good',
    healthScore: seed?.healthScore ?? null,
    lastAssessmentDate: seed?.lastAssessmentDate ?? null,
    lastAssessmentSource: seed?.lastAssessmentSource ?? null,
    nextAssessmentDue: seed?.nextAssessmentDue ?? null,
    pendingChangeId: null,
    pendingChangeNumber: null,
    lifecycleState: record.status === 'Disposed' ? 'Disposed' : 'In Service',
    lastUpdatedBy: seed?.lastAssessmentSource === 'IoT' ? 'System (IoT)' : record.custodian,
    openIssues: openIssuesOf(record, seed),
  };
}

/** Open problems and work orders: maintenance or out-of-service assets have open work, poor condition raises an issue. */
function openIssuesOf(record: AssetRecord, seed: StatusSeed | undefined): number {
  if (record.status === 'Disposed') return 0;
  let n = 0;
  if (seed?.status === 'Under Maintenance' || seed?.status === 'Out of Service') n += 1;
  if (seed?.condition === 'Poor' || seed?.condition === 'Critical') n += 1;
  if (seed?.condition === 'Fair') n += 1;
  return n + (record.id % 4 === 0 ? 1 : 0);
}

/** Every registered asset with its current status and condition (mutated in memory when changes are applied). */
export const STATUS_CONDITION_ASSETS: StatusConditionAsset[] = ASSET_RECORDS.map(toAsset);

const LEVELS = [
  { level: 1, role: 'Maintenance Manager' },
  { level: 2, role: 'Asset Manager' },
];

function asset(tag: string): StatusConditionAsset {
  return STATUS_CONDITION_ASSETS.find((a) => a.assetTag === tag)!;
}

const MAINT_MANAGER = SAMPLE_PEOPLE[2]?.name ?? '';
const ASSET_MANAGER = SAMPLE_PEOPLE[1]?.name ?? '';
const ts = (offset: number, time: string) => `${sampleDateTime(offset, time)}:00`;

type Plan = { n: number; tag: string; from: string; to: string; fromCond: string; toCond: string; reason: string; method: string; source: string; impact: string; remarks: string; wo: string | null; state: StatusConditionChange['state']; day: number; downtime: number | null; unit: string };

/** Change history: applied, pending, rejected and draft changes, one per interesting sample asset. */
function buildChanges(): StatusConditionChange[] {
  const first = (pred: (a: (typeof SAMPLE_ASSETS)[number]) => boolean, k = 0) => SAMPLE_ASSETS.filter(pred)[k]?.tag ?? '';
  const plans: Plan[] = [
    { n: 1, tag: first((a) => a.status === 'In Repair', 0), from: 'Active', to: 'In Repair', fromCond: 'Good', toCond: 'Poor', reason: 'Overheating', method: 'Sensor Reading', source: 'IoT', impact: 'Full Shutdown', remarks: 'Tripped on over-temperature; repair by the OEM.', wo: 'WO-0001', state: 'Approved', day: -30, downtime: 21, unit: 'Days' },
    { n: 2, tag: first((a) => a.status === 'Under Maintenance', 0), from: 'Active', to: 'Under Maintenance', fromCond: 'Good', toCond: 'Fair', reason: 'Leakage', method: 'Visual Inspection', source: 'Inspection', impact: 'Reduced Capacity', remarks: 'Mechanical seal leak; seal replacement in progress.', wo: 'WO-0002', state: 'Approved', day: -22, downtime: 3, unit: 'Days' },
    { n: 3, tag: first((a) => a.status === 'Under Maintenance', 1), from: 'Active', to: 'Under Maintenance', fromCond: 'Good', toCond: 'Fair', reason: 'Abnormal Vibration', method: 'Vibration Analysis', source: 'IoT', impact: 'Reduced Capacity', remarks: 'Bearing replacement after high vibration.', wo: 'WO-0003', state: 'Approved', day: -15, downtime: 8, unit: 'Hours' },
    { n: 4, tag: first((a) => a.typeKey === 'chl' && a.status === 'Active', 0), from: 'Active', to: 'Under Maintenance', fromCond: 'Good', toCond: 'Fair', reason: 'Performance Degradation', method: 'Performance Test', source: 'Maintenance', impact: 'Reduced Capacity', remarks: 'High condenser pressure; coil cleaning and refrigerant check planned.', wo: 'WO-0004', state: 'Pending Approval', day: -3, downtime: 6, unit: 'Hours' },
    { n: 5, tag: first((a) => a.typeKey === 'gen' && a.status === 'Active', 0), from: 'Active', to: 'Out of Service', fromCond: 'Good', toCond: 'Poor', reason: 'Mechanical Failure', method: 'Visual Inspection', source: 'Manual', impact: 'Full Shutdown', remarks: 'Suspected oil leak reported by the operator.', wo: null, state: 'Rejected', day: -9, downtime: 2, unit: 'Days' },
    { n: 6, tag: first((a) => a.status === 'In Repair', 1), from: 'In Repair', to: 'Active', fromCond: 'Poor', toCond: 'Good', reason: 'Repair Completed', method: 'Functional Test', source: 'Maintenance', impact: 'No Impact', remarks: 'Return to service after the functional test.', wo: null, state: 'Draft', day: -2, downtime: null, unit: 'Hours' },
  ];
  return plans.filter((p) => p.tag).map((p) => {
    const a = asset(p.tag);
    const rec = ASSET_RECORDS.find((r) => r.tag === p.tag)!;
    const by = rec.custodian || MAINT_MANAGER;
    const num = String(p.n).padStart(4, '0');
    const applied = p.state === 'Approved';
    const sent = p.state !== 'Draft';
    const l1 = applied ? 'Approved' : p.state === 'Rejected' ? 'Rejected' : 'Pending';
    const l2 = applied ? 'Approved' : 'Not Started';
    return {
      id: `scc-${num}`, changeNumber: `SCC-${sampleDay(0).slice(0, 4)}-${num}`, assetRegistrationId: a.assetRegistrationId,
      assetTag: p.tag, assetName: rec.name, siteName: rec.site,
      previousStatus: p.from, newStatus: p.to, statusEffectiveFrom: p.state === 'Draft' ? null : ts(p.day - 1, '08:00'),
      previousCondition: p.fromCond, newCondition: p.toCond, conditionAssessmentDate: p.state === 'Draft' ? null : ts(p.day, '09:00'),
      reasonCode: p.reason, assessmentMethod: p.method, assessmentSource: p.source, assessedBy: by,
      nextAssessmentDue: p.state === 'Draft' ? null : sampleDay(p.day + 180), remarks: p.remarks,
      operationalImpact: p.impact, relatedWorkOrder: p.wo, relatedInspection: null, downtimeEstimate: p.downtime, downtimeUnit: p.unit,
      evidence: p.n === 1 ? [{ name: 'Temperature trend.pdf', url: null, kind: 'File', sizeBytes: 245760, addedBy: by, addedAt: ts(p.day, '09:10') }] : [],
      state: p.state, submittedBy: sent ? by : null, submittedAt: sent ? ts(p.day, '09:30') : null,
      approvals: sent ? [
        { level: 1, role: 'Maintenance Manager', approver: MAINT_MANAGER, status: l1, actedBy: l1 === 'Pending' ? null : MAINT_MANAGER, actedAt: l1 === 'Pending' ? null : ts(p.day, '11:00'), comments: p.state === 'Rejected' ? 'Inspection found a loose fitting; fixed on site. Asset stays Active.' : null },
        { level: 2, role: 'Asset Manager', approver: ASSET_MANAGER, status: l2, actedBy: applied ? ASSET_MANAGER : null, actedAt: applied ? ts(p.day, '13:00') : null, comments: null },
      ] : [],
      appliedAt: applied ? ts(p.day, '13:00') : null, createdBy: by, createdAt: ts(p.day, '09:05'), updatedBy: applied ? ASSET_MANAGER : by, updatedAt: ts(p.day, applied ? '13:00' : '09:30'),
    } as StatusConditionChange;
  });
}

export const STATUS_CONDITION_CHANGES: StatusConditionChange[] = mockOnly(buildChanges, [] as StatusConditionChange[]);

// Last applied change: who updated the asset
for (const c of [...STATUS_CONDITION_CHANGES].reverse()) {
  if (c.state !== 'Approved' || !c.submittedBy) continue;
  const a = STATUS_CONDITION_ASSETS.find((x) => x.assetRegistrationId === c.assetRegistrationId);
  if (a) a.lastUpdatedBy = c.submittedBy;
}

// The pending change is shown on its asset row.
for (const c of STATUS_CONDITION_CHANGES) {
  if (c.state !== 'Pending Approval') continue;
  const a = STATUS_CONDITION_ASSETS.find((x) => x.assetRegistrationId === c.assetRegistrationId);
  if (a) {
    a.pendingChangeId = c.id;
    a.pendingChangeNumber = c.changeNumber;
  }
}

export const APPROVAL_LEVELS = LEVELS;

/** Failure reasons master data (Inspection module), offered with the Reason dropdown. */
const FAILURE_REASONS: StatusConditionLookups['failureReasons'] = [
  { code: 'FR-ELEC-01', name: 'Insulation Breakdown', category: 'Electrical', severity: 'High' },
  { code: 'FR-ELEC-02', name: 'Loose Connection', category: 'Electrical', severity: 'Medium' },
  { code: 'FR-MECH-01', name: 'Bearing Wear', category: 'Mechanical', severity: 'Medium' },
  { code: 'FR-MECH-02', name: 'Seal Failure', category: 'Mechanical', severity: 'High' },
  { code: 'FR-THERM-01', name: 'Cooling System Failure', category: 'Thermal', severity: 'High' },
  { code: 'FR-CTRL-01', name: 'Controller Fault', category: 'Control', severity: 'Medium' },
];

/** Work orders and inspections of one asset, for the Related Work Order / Inspection dropdowns. */
export function lookupsFor(a: StatusConditionAsset): StatusConditionLookups {
  const tag = a.assetTag ?? a.assetRegistrationId;
  const own = SAMPLE_WORK_ORDERS.filter((w) => w.assetTag === tag);
  const status = (st: string) => (st === 'Completed' ? 'Completed' : st === 'In Progress' ? 'In Progress' : 'Scheduled');
  return {
    workOrders: own.map((w) => ({
      workOrderId: w.code, title: w.title, workType: w.kind === 'Predictive' ? 'Inspection' : w.kind,
      priority: w.priority === 'Critical' ? 'High' : w.priority, status: status(w.status), scheduledDate: w.due,
    })),
    inspections: [
      { code: `INS-${tag}-Q4`, name: 'Quarterly condition inspection', kind: 'Inspection' },
      { code: 'IT-THERMO', name: 'Thermography', kind: 'Inspection Type' },
    ],
    failureReasons: FAILURE_REASONS,
  };
}
