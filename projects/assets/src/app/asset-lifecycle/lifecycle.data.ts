import { signal } from '@angular/core';
import { ASSET_RECORDS, AssetRecord, LifecycleStage, SAMPLE_ASSETS, SAMPLE_DISPOSALS, SAMPLE_PEOPLE, TODAY, assetCondition, lifecycleStage as configStage, mockOnly, sampleDay, toIsoDate } from 'shared-ui';
import { DISPOSALS, DisposalRequest, DisposalStatus, PRE_CHECKS, PreCheck } from '../asset-disposal/asset-disposal/asset-disposal';
import { RELATIONSHIPS, isEffective } from '../asset-relationships/relationships.data';

/**
 * Asset Lifecycle: each asset's long-term journey through 8 stages (review 4.16): Planned / Requested → Procured / Received →
 * Installed → Commissioning → In Service → Retired → Pending Disposal → Disposed. Approval workflows, required documents and
 * automatic actions come from Master Data → Asset Lifecycle Configuration; the stage list and order are fixed here.
 *
 * - Maintenance, Repair and Standby are operational states (Asset Status & Condition), never lifecycle stages.
 * - Lifecycle stage is separate from operational status / condition (Asset Status & Condition): an In Service generator
 *   can be Active, Idle or Under Maintenance. Maintenance never creates a stage; a major overhaul is a milestone.
 * - Every stage change is a recorded event (old stage, new stage, reason, effective date, user, approval reference).
 * - Disposal is executed by the Disposal module; lifecycle follows it: Approved → Disposal Pending, Completed →
 *   Disposed (system events), Rejected / Cancelled keep or restore the previous stage. Approval alone never makes an
 *   asset Disposed.
 */

export const CURRENT_USER = 'Demo Admin';
/** Life Used at or above this share of the planned service life counts as "nearing end of life". */
export const NEARING_EOL = 0.8;
const DAY = 86_400_000;

// ===== The 8 lifecycle stages (review 4.16) =====

interface StageModel {
  code: string;
  name: string;
  color: string;
  description: string;
  next: string[];
  /** Overrides of the Master Data rule (when set). */
  mandatoryFields?: string[];
  approvalRequired?: boolean;
  approvalWorkflow?: string;
  requiredDocuments?: string[];
  automaticActions?: string[];
  terminal?: boolean;
}

const STAGE_MODEL: StageModel[] = [
  { code: 'PLANNING', name: 'Planned / Requested', color: '#64748b', next: ['ACQUISITION'], description: 'Requirement identified and budget requested; the asset is not yet ordered.' },
  { code: 'ACQUISITION', name: 'Procured / Received', color: '#0ea5e9', next: ['INSTALLED'], description: 'Purchase ordered, delivered (goods received) and registered.' },
  {
    code: 'INSTALLED', name: 'Installed', color: '#0891b2', next: ['COMMISSIONING'], description: 'Physically installed at its assigned location; not yet tested or accepted.',
    mandatoryFields: ['Effective Date', 'Installation Location'], approvalRequired: false, approvalWorkflow: '', requiredDocuments: ['Installation Report'], automaticActions: ['Notify asset owner'],
  },
  {
    code: 'COMMISSIONING', name: 'Commissioning', color: '#f59e0b', next: ['IN_SERVICE', 'RETIRED'], description: 'Testing and acceptance before operational use.',
    mandatoryFields: ['Effective Date'], requiredDocuments: ['Test Plan'],
  },
  {
    code: 'IN_SERVICE', name: 'In Service', color: '#16a34a', next: ['RETIRED'],
    description: 'Released for operational use. Operational status (Active, Idle, Under Maintenance, In Repair, Standby) changes within this stage; it never creates a new stage.',
    approvalRequired: true, approvalWorkflow: 'Commissioning Acceptance', requiredDocuments: ['Commissioning Report'],
  },
  {
    code: 'RETIRED', name: 'Retired', color: '#7c3aed', next: ['DISPOSAL_PENDING', 'IN_SERVICE'], description: 'Formally withdrawn from operational service after an end-of-life / retirement assessment.',
    mandatoryFields: ['Effective Date', 'Reason', 'Retirement Reason', 'Retirement Justification', 'Condition Assessment', 'Approval Reference'],
  },
  { code: 'DISPOSAL_PENDING', name: 'Pending Disposal', color: '#ea580c', next: ['DISPOSED', 'RETIRED'], description: 'An approved disposal request is awaiting execution (set by Asset Disposal on approval).' },
  { code: 'DISPOSED', name: 'Disposed', color: '#dc2626', next: [], terminal: true, description: 'Disposal executed, evidence verified and closed; the asset stays in history and is never deleted.' },
];

/** Operational states that are NOT lifecycle stages (owned by Asset Status & Condition). */
export const OPERATIONAL_STATES = ['Active', 'Idle', 'Under Maintenance', 'In Repair', 'Standby', 'Out of Service'];

/** The 8 stages in order, with the approval / document / action rules from Master Data. */
export function lifecycleStages(): LifecycleStage[] {
  return STAGE_MODEL.map((m, i) => {
    const base = configStage(m.code);
    return {
      code: m.code, name: m.name, description: m.description, sequence: i + 1, color: m.color, status: 'Active', categories: base?.categories ?? [], next: m.next,
      mandatoryFields: m.mandatoryFields ?? base?.mandatoryFields ?? ['Effective Date', 'Reason'],
      approvalRequired: m.approvalRequired ?? base?.approvalRequired ?? false,
      approvalWorkflow: m.approvalWorkflow ?? base?.approvalWorkflow ?? '',
      requiredDocuments: m.requiredDocuments ?? base?.requiredDocuments ?? [],
      automaticActions: m.automaticActions ?? base?.automaticActions ?? [],
      terminal: m.terminal,
    };
  });
}

export function lifecycleStage(code: string): LifecycleStage | undefined {
  return lifecycleStages().find((s) => s.code === code);
}

/** Stages the asset may move to from `from` (for its category). */
export function allowedNextStages(from: string, category?: string): LifecycleStage[] {
  const cur = lifecycleStage(from);
  if (!cur || cur.terminal) return [];
  return cur.next.map((c) => lifecycleStage(c)).filter((s): s is LifecycleStage => !!s && (!category || !s.categories.length || s.categories.includes(category)));
}

/** Why a target stage may be entered (shown in the Lifecycle Transition Rules). */
const ENTRY_CONDITION: Record<string, string> = {
  PLANNING: 'Requirement raised with budget estimate',
  ACQUISITION: 'Purchase order approved and goods received (GRN)',
  INSTALLED: 'Installed at an assigned location',
  COMMISSIONING: 'Installation completed; test plan ready',
  IN_SERVICE: 'Acceptance tests passed and commissioning report signed',
  RETIRED: 'Retirement reason, justification and condition assessment recorded',
  DISPOSAL_PENDING: 'Disposal request approved in Asset Disposal (system event)',
  DISPOSED: 'Disposal executed, evidence verified and closed in Asset Disposal (system event)',
};

const APPROVER_ROLE: Record<string, string> = {
  IN_SERVICE: 'Maintenance Manager',
  RETIRED: 'Asset Manager → Finance Controller',
  DISPOSAL_PENDING: 'Disposal approval chain (Asset Disposal)',
  DISPOSED: 'Evidence verification (Asset Disposal)',
};

export interface TransitionRule {
  from: string;
  to: string;
  condition: string;
  approvalRequired: boolean;
  approvalWorkflow: string;
  approverRole: string;
  mandatoryFields: string[];
  requiredDocuments: string[];
  automaticActions: string[];
  /** Recorded by Asset Disposal, not by the user. */
  system: boolean;
}

/** Lifecycle Transition Rules (P0): every allowed move, its condition and approval. */
export function transitionRules(): TransitionRule[] {
  return lifecycleStages().flatMap((s) =>
    s.next.map((code) => {
      const t = lifecycleStage(code)!;
      return {
        from: s.code, to: code, condition: code === 'IN_SERVICE' && s.code === 'RETIRED' ? 'Reinstatement: asset returned to service after review' : ENTRY_CONDITION[code] ?? '',
        approvalRequired: t.approvalRequired, approvalWorkflow: t.approvalWorkflow, approverRole: t.approvalRequired ? APPROVER_ROLE[code] ?? 'Asset Manager' : '—',
        mandatoryFields: t.mandatoryFields, requiredDocuments: t.requiredDocuments, automaticActions: t.automaticActions,
        system: code === 'DISPOSAL_PENDING' || code === 'DISPOSED' || (s.code === 'DISPOSAL_PENDING' && code === 'RETIRED'),
      };
    }),
  );
}

/** Retirement reasons offered when an asset moves to Retired. */
export const RETIREMENT_REASONS = [
  'End of Useful Life',
  'Beyond Economical Repair',
  'Obsolete Technology',
  'Damaged / Accident',
  'Regulatory Non-Compliance',
  'Replaced by Upgrade',
  'Surplus / No Longer Required',
];

export interface LifecycleDocument {
  name: string;
  kind: 'Purchase' | 'Commissioning' | 'Warranty' | 'Retirement' | 'Disposal' | 'Maintenance';
  date: string;
  by: string;
}

export interface MaintenanceEntry {
  date: string;
  type: 'Preventive' | 'Corrective' | 'Breakdown' | 'Major Overhaul';
  title: string;
  /** Downtime in hours. */
  downtime: number;
  cost: number;
}

export interface Refurbishment {
  date: string;
  /** Work order / project reference (from Maintenance). */
  ref: string;
  scope: string;
  vendor: string;
  cost: number;
  /** Useful-life extension it supports (years; 0 = none). */
  lifeAddedYears: number;
}

export interface LifeExtension {
  ref: string;
  date: string;
  years: number;
  reason: string;
  approvedBy: string;
  status: 'Approved' | 'Pending' | 'Rejected';
}

export interface ReplacementPlan {
  /** Replacement budget allocated (INR; 0 = not budgeted). */
  budget: number;
  budgetYear: number;
  budgetStatus: 'Approved' | 'Requested' | 'Not Budgeted';
  /** Actual replacement date, once replaced. */
  actualDate: string | null;
  replacedBy: string | null;
}

export interface LifecycleRecord {
  tag: string;
  acquisitionDate: string;
  /** Null until the asset is installed. */
  installationDate: string | null;
  /** Null while the asset is not yet commissioned. */
  commissioningDate: string | null;
  /** Original useful life (years); approved extensions are added on top. */
  usefulLifeYears: number;
  refurbishments: Refurbishment[];
  lifeExtensions: LifeExtension[];
  replacementPlan: ReplacementPlan;
  /** Acquisition cost and residual value (INR). */
  cost: number;
  salvage: number;
  supplier: string;
  poNumber: string;
  warrantyEnd: string;
  contract: { name: string; vendor: string; end: string } | null;
  replacementEstimate: number;
  replacementJustification: string;
  /** IoT devices / tags linked to the asset (to be unlinked through Tracking & IoT before closure). */
  linkedTags: string[];
  documents: LifecycleDocument[];
  maintenance: MaintenanceEntry[];
}

export interface LifecycleEvent {
  id: number;
  tag: string;
  /** Stage change, or a milestone that leaves the stage unchanged (e.g. Major Overhaul, Planned Replacement). */
  kind: 'transition' | 'milestone';
  from: string | null;
  to: string | null;
  title: string;
  /** Effective date (yyyy-mm-dd). */
  date: string;
  reason: string;
  by: string;
  approvalRef: string;
  /** Recorded by the system (e.g. from the Disposal module). */
  system?: boolean;
  /** When it was recorded (ISO). */
  recordedAt: string;
}

export type DisposalProgress = 'Not Started' | 'Draft' | 'Pending' | 'Approved' | 'Completed' | 'Rejected' | 'Cancelled';

// ===== Seed: one lifecycle record per registered asset =====

type Seed = [tag: string, acq: string, comm: string | null, life: number, cost: number, supplier: string, warrantyYears: number, stage: string, stageDate?: string];

/** Planned service life (years) per sample asset type. */
const LIFE_YEARS: Record<string, number> = { gen: 15, chl: 15, ahu: 12, ac: 10, ups: 10, trf: 25, sol: 25, flt: 8, pjk: 8, trl: 8, fpm: 15, fap: 15, cdm: 7, cbl: 7, lap: 4 };

/**
 * One seed per sample asset: Disposed assets are DISPOSED, assets with an Approved disposal request DISPOSAL_PENDING
 * (dated from the request), everything else IN_SERVICE.
 */
function buildSeed(): Seed[] {
  return mockOnly<Seed[]>(
    () =>
      SAMPLE_ASSETS.map((a): Seed => {
        const req = SAMPLE_DISPOSALS.find((d) => d.assetTag === a.tag && (d.status === 'Completed' || d.status === 'Approved'));
        const stage = a.status === 'Disposed' ? 'DISPOSED' : req?.status === 'Approved' ? 'DISPOSAL_PENDING' : 'IN_SERVICE';
        const comm = sampleDay(-Math.round((Date.now() - new Date(a.purchaseDate).getTime()) / 86_400_000) + 14);
        return [a.tag, a.purchaseDate, comm, LIFE_YEARS[a.typeKey] ?? 10, a.cost, a.vendor, 3, stage, req ? sampleDay(-req.daysAgo) : undefined];
      }),
    [] as Seed[],
  );
}

const SEED: Seed[] = buildSeed();

/** Tag of the n-th sample asset of a type (gen, chl, ahu, ups, trf, flt, fpm, cdm, sol …); '' in api mode. */
const tagAt = (typeKey: string, n = 0): string => SAMPLE_ASSETS.filter((a) => a.typeKey === typeKey)[n]?.tag ?? '';

const addYears = (iso: string, years: number) => {
  const d = new Date(`${iso}T00:00:00`);
  d.setFullYear(d.getFullYear() + years);
  return toIsoDate(d);
};

const addDays = (iso: string, days: number) => toIsoDate(new Date(new Date(`${iso}T00:00:00`).getTime() + days * DAY));

/** Refurbishments, useful-life extensions and replacement outcomes recorded for some assets. */
const HISTORY: Record<string, { refurb?: Refurbishment[]; ext?: LifeExtension[]; actual?: [string, string] }> = {
  [tagAt('gen', 0)]: {
    refurb: [{ date: '2024-09-18', ref: 'WO-2024-0871', scope: 'Top-end overhaul, injector and turbocharger replacement', vendor: 'Meridian Power Service', cost: 14800, lifeAddedYears: 0 }],
  },
  [tagAt('chl', 0)]: {
    refurb: [{ date: '2026-07-22', ref: 'PRJ-2026-016', scope: 'Compressor replacement and coil refurbishment', vendor: 'Vertex Climate Service', cost: 38000, lifeAddedYears: 3 }],
    ext: [{ ref: 'LEX-2026-004', date: '2026-08-10', years: 3, reason: 'Refurbishment PRJ-2026-016 completed; condition assessed Good', approvedBy: SAMPLE_PEOPLE[1].name, status: 'Approved' }],
  },
  [tagAt('ups', 0)]: {
    refurb: [{ date: '2025-05-14', ref: 'WO-2025-0412', scope: 'Battery string replacement (40 × 12 V)', vendor: 'Altair Controls', cost: 18500, lifeAddedYears: 2 }],
    ext: [{ ref: 'LEX-2026-007', date: '2026-11-30', years: 2, reason: 'New battery string; inverter tested within specification', approvedBy: '', status: 'Pending' }],
  },
  [tagAt('trf', 0)]: {
    refurb: [{ date: '2022-03-09', ref: 'PRJ-2022-004', scope: 'Oil regeneration and HV bushing replacement', vendor: 'Meridian Power', cost: 26000, lifeAddedYears: 0 }],
  },
  [tagAt('fpm', 0)]: {
    ext: [{ ref: 'LEX-2025-002', date: '2025-06-02', years: 2, reason: 'Pump set rebuilt; vibration within limits', approvedBy: SAMPLE_PEOPLE[1].name, status: 'Rejected' }],
  },
  [tagAt('ups', 1)]: { actual: ['2026-11-05', 'New UPS (PO-2026-0388)'] },
  [tagAt('flt', 1)]: { actual: ['2026-11-20', 'New forklift (PO-2026-0412)'] },
  [tagAt('sol', 1)]: { actual: ['2026-11-02', 'New solar array (PO-2026-0355)'] },
};

function seedRecord([tag, acq, comm, life, cost, supplier, wy, , stageDate]: Seed): LifecycleRecord {
  const a = ASSET_RECORDS.find((r) => r.tag === tag)!;
  const start = comm ?? acq;
  const majorOverhaul = life >= 10 && addYears(start, Math.floor(life * 0.4)) < toIsoDate(TODAY);
  const h = HISTORY[tag] ?? {};
  const installed = comm ? (addDays(comm, -14) > acq ? addDays(comm, -14) : acq) : stageDate ? addDays(stageDate, -10) : null;
  const estimate = Math.round(cost * 1.18);
  const extYears = (h.ext ?? []).filter((e) => e.status === 'Approved').reduce((n, e) => n + e.years, 0);
  const due = addYears(start, life + extYears);
  const yearsToDue = Number(due.slice(0, 4)) - TODAY.getFullYear();
  const budgetStatus: ReplacementPlan['budgetStatus'] = h.actual || yearsToDue <= 1 ? 'Approved' : yearsToDue <= 3 ? 'Requested' : 'Not Budgeted';
  return {
    tag,
    acquisitionDate: acq,
    installationDate: installed,
    commissioningDate: comm,
    usefulLifeYears: life,
    refurbishments: h.refurb ?? [],
    lifeExtensions: h.ext ?? [],
    replacementPlan: {
      budget: budgetStatus === 'Not Budgeted' ? 0 : Math.round(estimate / 1000) * 1000,
      budgetYear: Number(due.slice(0, 4)),
      budgetStatus,
      actualDate: h.actual?.[0] ?? null,
      replacedBy: h.actual?.[1] ?? null,
    },
    cost,
    salvage: Math.round(cost * 0.05),
    supplier,
    poNumber: `PO-${acq.slice(0, 4)}-${String(1000 + a.id * 37).slice(-4)}`,
    warrantyEnd: addYears(start, wy),
    contract: life >= 8 ? { name: `${a.type} AMC`, vendor: supplier, end: addYears(toIsoDate(TODAY), 1).slice(0, 8) + '30' } : null,
    replacementEstimate: estimate,
    replacementJustification: `${a.name} reaches its planned ${life}-year service life; replacement keeps ${a.department.toLowerCase()} operations within availability targets.`,
    linkedTags: SAMPLE_ASSETS.find((x) => x.tag === tag)?.device ? [SAMPLE_ASSETS.find((x) => x.tag === tag)!.device!.tagId] : [],
    documents: [
      { name: `Purchase Order ${'PO-' + acq.slice(0, 4)}.pdf`, kind: 'Purchase', date: acq, by: 'Procurement' },
      { name: 'Delivery Note.pdf', kind: 'Purchase', date: acq, by: 'Stores' },
      ...(comm ? [{ name: 'Commissioning Report.pdf', kind: 'Commissioning' as const, date: comm, by: a.custodian }] : []),
      { name: 'Warranty Certificate.pdf', kind: 'Warranty', date: start, by: supplier },
    ],
    maintenance: comm
      ? [
          { date: addYears(comm, 1), type: 'Preventive', title: 'Annual preventive maintenance', downtime: 4, cost: Math.round(cost * 0.01) },
          ...(majorOverhaul ? [{ date: addYears(start, Math.floor(life * 0.4)), type: 'Major Overhaul' as const, title: `${a.type} major overhaul`, downtime: 36, cost: Math.round(cost * 0.08) }] : []),
          { date: toIsoDate(new Date(TODAY.getTime() - 40 * DAY)), type: 'Corrective', title: 'Corrective repair after fault', downtime: 6, cost: Math.round(cost * 0.015) },
        ]
      : [],
  };
}

export const LIFECYCLE_RECORDS: LifecycleRecord[] = SEED.map(seedRecord);

let nextEventId = 1;
const ev = (tag: string, kind: LifecycleEvent['kind'], from: string | null, to: string | null, title: string, date: string, reason: string, by: string, approvalRef = '', system = false): LifecycleEvent => ({
  id: nextEventId++, tag, kind, from, to, title, date, reason, by, approvalRef, system, recordedAt: `${date}T09:00`,
});

/** Seeded history: acquisition, commissioning, service, milestones and later stages, consistent with each asset's stage. */
function seedEvents(): LifecycleEvent[] {
  const list: LifecycleEvent[] = [];
  for (const s of SEED) {
    const [tag, acq, comm, life, , supplier, , stage, stageDate] = s;
    const a = ASSET_RECORDS.find((r) => r.tag === tag)!;
    const rec = LIFECYCLE_RECORDS.find((r) => r.tag === tag)!;
    list.push(ev(tag, 'transition', null, 'PLANNING', 'Planned / Requested', addDays(acq, -45), 'Requirement raised with budget estimate', a.department));
    list.push(ev(tag, 'transition', 'PLANNING', 'ACQUISITION', 'Procured / Received', acq, `Purchase order and goods receipt completed (${supplier})`, 'Procurement'));
    list.push(ev(tag, 'transition', 'ACQUISITION', 'INSTALLED', 'Installed', rec.installationDate ?? acq, `Installed at ${a.site} - ${a.area}`, a.custodian));
    if (stage === 'COMMISSIONING') {
      list.push(ev(tag, 'transition', 'INSTALLED', 'COMMISSIONING', 'Commissioning started', stageDate ?? acq, 'Acceptance testing in progress', a.custodian));
      continue;
    }
    list.push(ev(tag, 'transition', 'INSTALLED', 'COMMISSIONING', 'Commissioning', rec.installationDate ?? comm!, 'Acceptance testing started', a.custodian));
    list.push(ev(tag, 'transition', 'COMMISSIONING', 'IN_SERVICE', 'In Service', comm!, 'Acceptance passed; released for operational use', a.custodian, `ACC-${comm!.slice(0, 4)}-${String(a.id).padStart(3, '0')}`));
    const overhaul = rec.maintenance.find((m) => m.type === 'Major Overhaul');
    if (overhaul) list.push(ev(tag, 'milestone', null, null, 'Major Overhaul', overhaul.date, 'Maintenance milestone recorded; lifecycle stage unchanged', 'Maintenance'));
    for (const r of rec.refurbishments) list.push(ev(tag, 'milestone', null, null, 'Refurbishment', r.date, `${r.scope} (${r.ref}); lifecycle stage unchanged`, r.vendor));
    for (const x of rec.lifeExtensions.filter((e) => e.status === 'Approved')) {
      list.push(ev(tag, 'milestone', null, null, `Useful life extended +${x.years} yrs`, x.date, x.reason, x.approvedBy, x.ref));
    }
    if (stage === 'RETIRED' || stage === 'DISPOSAL_PENDING' || stage === 'DISPOSED') {
      const retiredOn = stage === 'RETIRED' ? stageDate! : toIsoDate(new Date(new Date(`${stageDate}T00:00:00`).getTime() - 30 * DAY));
      list.push(ev(tag, 'transition', 'IN_SERVICE', 'RETIRED', 'Retired', retiredOn, `Retirement reason: End of Useful Life (${life} years); retirement assessment approved`, SAMPLE_PEOPLE[1].name, `RET-${retiredOn.slice(0, 4)}-${String(a.id).padStart(3, '0')}`));
    }
    if (stage === 'DISPOSAL_PENDING' || stage === 'DISPOSED') {
      const ref = disposalRequestsOf(tag).find((r) => r.status === 'Approved' || r.status === 'Completed')?.reference ?? '';
      list.push(ev(tag, 'transition', 'RETIRED', 'DISPOSAL_PENDING', 'Disposal approved', stage === 'DISPOSED' ? toIsoDate(new Date(new Date(`${stageDate}T00:00:00`).getTime() - 10 * DAY)) : stageDate!, 'Disposal request approved; awaiting execution', 'Disposal module', ref, true));
    }
    if (stage === 'DISPOSED') {
      const ref = disposalRequestsOf(tag).find((r) => r.status === 'Completed')?.reference ?? '';
      list.push(ev(tag, 'transition', 'DISPOSAL_PENDING', 'DISPOSED', 'Disposed', stageDate!, 'Disposal completed; evidence verified and financial closure done', 'Disposal module', ref, true));
    }
  }
  return list;
}

/** All lifecycle events, oldest first (append-only). */
export const LIFECYCLE_EVENTS: LifecycleEvent[] = [];

/** Bumped on every change, so pages re-read the data. */
export const lifecycleVersion = signal(0);

let seeded = false;
function ensureSeeded(): void {
  if (seeded) return;
  seeded = true;
  LIFECYCLE_EVENTS.push(...seedEvents());
}

// ===== Reads =====

export function lifecycleOf(tag: string): LifecycleRecord | undefined {
  return LIFECYCLE_RECORDS.find((r) => r.tag === tag);
}

export function eventsOf(tag: string): LifecycleEvent[] {
  syncWithDisposal();
  return LIFECYCLE_EVENTS.filter((e) => e.tag === tag).sort((a, b) => a.date.localeCompare(b.date) || a.id - b.id);
}

/** Every lifecycle event across assets, newest first. */
export function allEvents(): LifecycleEvent[] {
  syncWithDisposal();
  return [...LIFECYCLE_EVENTS].sort((a, b) => b.date.localeCompare(a.date) || b.id - a.id);
}

/** Current stage code: the latest transition's new stage. */
export function stageOf(tag: string): string {
  syncWithDisposal();
  const last = LIFECYCLE_EVENTS.filter((e) => e.tag === tag && e.kind === 'transition').sort((a, b) => a.date.localeCompare(b.date) || a.id - b.id).pop();
  return last?.to ?? 'PLANNING';
}

export function stageName(code: string | null): string {
  return code ? lifecycleStage(code)?.name ?? code : '—';
}

export function stageColor(code: string | null): string {
  return code ? lifecycleStage(code)?.color ?? '#64748b' : '#64748b';
}

/** Date the asset's service life is measured from (commissioning, else acquisition). */
export function lifeStart(rec: LifecycleRecord): string {
  return rec.commissioningDate ?? rec.acquisitionDate;
}

/** Approved useful-life extensions (years). */
export function extensionYears(rec: LifecycleRecord): number {
  return rec.lifeExtensions.filter((e) => e.status === 'Approved').reduce((n, e) => n + e.years, 0);
}

/** Useful life including approved extensions (years). */
export function effectiveLife(rec: LifecycleRecord): number {
  return rec.usefulLifeYears + extensionYears(rec);
}

export function plannedReplacement(rec: LifecycleRecord): string {
  return addYears(lifeStart(rec), effectiveLife(rec));
}

/** Days between planned and actual replacement (positive = replaced late); null until replaced. */
export function replacementVariance(rec: LifecycleRecord): number | null {
  const actual = rec.replacementPlan.actualDate;
  if (!actual) return null;
  return Math.round((new Date(`${actual}T00:00:00`).getTime() - new Date(`${plannedReplacement(rec)}T00:00:00`).getTime()) / DAY);
}

/** Years since the reference date (one decimal). */
export function ageYears(rec: LifecycleRecord): number {
  return Math.max(0, Math.round(((TODAY.getTime() - new Date(`${lifeStart(rec)}T00:00:00`).getTime()) / (365.25 * DAY)) * 10) / 10);
}

/** Elapsed service life ÷ planned service life (0–1, uncapped). 0 before commissioning. */
export function lifeShare(rec: LifecycleRecord): number {
  if (!rec.commissioningDate) return 0;
  return ageYears(rec) / effectiveLife(rec);
}

/** Life Used % for display, capped at 100. */
export function lifeUsed(rec: LifecycleRecord): number {
  return Math.min(100, Math.round(lifeShare(rec) * 100));
}

/** Replacement / end-of-life state for In Service assets. */
export function eolState(rec: LifecycleRecord, stage = stageOf(rec.tag)): 'ok' | 'nearing' | 'exceeded' | 'na' {
  if (stage !== 'IN_SERVICE') return 'na';
  const s = lifeShare(rec);
  return s >= 1 ? 'exceeded' : s >= NEARING_EOL ? 'nearing' : 'ok';
}

/** Straight-line net book value (Financial); 0 once disposed. */
export function netBookValue(rec: LifecycleRecord, stage = stageOf(rec.tag)): number {
  if (stage === 'DISPOSED') return 0;
  const share = Math.min(1, lifeShare(rec));
  return Math.round(rec.cost - (rec.cost - rec.salvage) * share);
}

export function accumulatedDepreciation(rec: LifecycleRecord, stage = stageOf(rec.tag)): number {
  return stage === 'DISPOSED' ? rec.cost : rec.cost - netBookValue(rec, stage);
}

// ===== Disposal link (the Disposal module owns the request; lifecycle follows it) =====

function requestHasAsset(r: DisposalRequest, tag: string): boolean {
  return r.tag === tag || r.tag.startsWith(`${tag} `) || !!r.items?.some((i) => i.tag === tag);
}

/** Disposal requests that include the asset, newest first. */
export function disposalRequestsOf(tag: string): DisposalRequest[] {
  return DISPOSALS.filter((r) => requestHasAsset(r, tag)).sort((a, b) => b.requested.localeCompare(a.requested));
}

const ACTIVE: DisposalStatus[] = ['Draft', 'Pending', 'Approved'];

/** The asset's open disposal request (draft, submitted or approved), if any. */
export function activeDisposal(tag: string): DisposalRequest | undefined {
  return disposalRequestsOf(tag).find((r) => ACTIVE.includes(r.status));
}

export function disposalProgress(tag: string): DisposalProgress {
  const list = disposalRequestsOf(tag);
  const open = list.find((r) => ACTIVE.includes(r.status));
  if (open) return open.status as DisposalProgress;
  if (list.some((r) => r.status === 'Completed')) return 'Completed';
  return list[0] ? (list[0].status as DisposalProgress) : 'Not Started';
}

/** Which requests the lifecycle has already reacted to (reference → status). */
const handled = new Map<string, DisposalStatus>();

/**
 * Follows the Disposal module: Approved → Disposal Pending, Completed → Disposed, Rejected / Cancelled of an approved
 * request → back to Retired. Each step is an audited system event. Submitted / under-approval requests leave the stage.
 */
export function syncWithDisposal(): void {
  ensureSeeded();
  let changed = false;
  for (const r of DISPOSALS) {
    if (handled.get(r.reference) === r.status) continue;
    handled.set(r.reference, r.status);
    const tags = r.items?.length ? r.items.map((i) => i.tag) : [r.tag.split(' ')[0]];
    for (const tag of tags) {
      if (!lifecycleOf(tag)) continue;
      const stage = currentStageRaw(tag);
      const today = toIsoDate(TODAY);
      if (r.status === 'Approved' && (stage === 'RETIRED' || stage === 'IN_SERVICE')) {
        LIFECYCLE_EVENTS.push(ev(tag, 'transition', stage, 'DISPOSAL_PENDING', 'Disposal approved', today, `Disposal request ${r.reference} approved; awaiting execution`, 'Disposal module', r.reference, true));
        changed = true;
      } else if (r.status === 'Completed' && stage !== 'DISPOSED') {
        LIFECYCLE_EVENTS.push(ev(tag, 'transition', stage, 'DISPOSED', 'Disposed', today, `Disposal ${r.reference} completed; evidence verified and financial closure done`, 'Disposal module', r.reference, true));
        changed = true;
      } else if ((r.status === 'Rejected' || r.status === 'Cancelled') && stage === 'DISPOSAL_PENDING') {
        LIFECYCLE_EVENTS.push(ev(tag, 'transition', 'DISPOSAL_PENDING', 'RETIRED', `Disposal ${r.status.toLowerCase()}`, today, `Disposal request ${r.reference} ${r.status.toLowerCase()}; previous stage restored`, 'Disposal module', r.reference, true));
        changed = true;
      } else if (r.status === 'Rejected' || r.status === 'Cancelled') {
        LIFECYCLE_EVENTS.push(ev(tag, 'milestone', null, null, `Disposal ${r.status.toLowerCase()}`, today, `Disposal request ${r.reference} ${r.status.toLowerCase()}; lifecycle stage unchanged`, 'Disposal module', r.reference, true));
        changed = true;
      }
    }
  }
  if (changed) lifecycleVersion.update((v) => v + 1);
}

function currentStageRaw(tag: string): string {
  const last = LIFECYCLE_EVENTS.filter((e) => e.tag === tag && e.kind === 'transition').sort((a, b) => a.date.localeCompare(b.date) || a.id - b.id).pop();
  return last?.to ?? 'PLANNING';
}

// Seeded requests are already reflected in the seeded history: mark them handled.
function markSeededRequestsHandled(): void {
  ensureSeeded();
  for (const r of DISPOSALS) handled.set(r.reference, r.status);
}
markSeededRequestsHandled();

// ===== Stage transitions =====

export interface TransitionInput {
  to: string;
  date: string;
  reason: string;
  approvalRef: string;
  /** Values for the target stage's mandatory fields (field name → value). */
  fields: Record<string, string>;
}

/** Problems that stop the transition (empty = it can be recorded). With `forApproval`, the approval reference is not needed yet. */
export function transitionErrors(asset: AssetRecord, input: TransitionInput, forApproval = false): string[] {
  const from = stageOf(asset.tag);
  const target = lifecycleStage(input.to);
  const errors: string[] = [];
  if (!target) return ['Choose the new lifecycle stage.'];
  if (!allowedNextStages(from, asset.category).some((s) => s.code === input.to)) errors.push(`${stageName(from)} cannot move to ${target.name} (see Lifecycle Transition Rules).`);
  if (input.to === 'DISPOSAL_PENDING' || input.to === 'DISPOSED') errors.push(`${target.name} is set by the Disposal module when the disposal request is approved / completed. Use Request Disposal.`);
  const waiting = pendingApprovalOf(asset.tag);
  if (waiting) errors.push(`Transition ${waiting.id} (${stageName(waiting.from)} → ${stageName(waiting.to)}) is already awaiting approval.`);
  if (!input.date) errors.push('Effective date is required.');
  else if (input.date > toIsoDate(TODAY)) errors.push('Effective date cannot be in the future.');
  if (!input.reason.trim()) errors.push('Reason is required.');
  if (forApproval && !target.approvalRequired) errors.push(`${target.name} does not need approval; record the transition directly.`);
  if (!forApproval && target.approvalRequired && !input.approvalRef.trim()) {
    errors.push(`${target.name} requires approval (${target.approvalWorkflow || 'approval workflow'}): enter the approval reference or use Submit for Approval.`);
  }
  for (const f of target.mandatoryFields) {
    if (['Effective Date', 'Reason', 'Approval Reference', 'Disposal Reference'].includes(f)) continue;
    if (!input.fields[f]?.trim()) errors.push(`${f} is required to enter ${target.name}.`);
  }
  return errors;
}

/** Records the stage change as a lifecycle event. */
export function recordTransition(asset: AssetRecord, input: TransitionInput): LifecycleEvent {
  const from = stageOf(asset.tag);
  const target = lifecycleStage(input.to)!;
  const extra = Object.entries(input.fields).filter(([, v]) => v.trim()).map(([k, v]) => `${k}: ${v}`).join('; ');
  const e = ev(asset.tag, 'transition', from, input.to, target.name, input.date, input.reason.trim() + (extra ? ` (${extra})` : ''), CURRENT_USER, input.approvalRef.trim());
  e.recordedAt = new Date().toISOString().slice(0, 16);
  LIFECYCLE_EVENTS.push(e);
  const rec = lifecycleOf(asset.tag);
  if (rec && input.to === 'INSTALLED' && !rec.installationDate) rec.installationDate = input.date;
  if (rec && input.to === 'IN_SERVICE' && !rec.commissioningDate) rec.commissioningDate = input.date;
  lifecycleVersion.update((v) => v + 1);
  return e;
}

// ===== Transition approvals =====

export interface TransitionApproval {
  /** LTA-YYYY-NNN */
  id: string;
  tag: string;
  from: string;
  to: string;
  date: string;
  reason: string;
  fields: Record<string, string>;
  workflow: string;
  approverRole: string;
  requestedBy: string;
  requestedOn: string;
  status: 'Pending' | 'Approved' | 'Rejected';
  decidedBy: string;
  decidedOn: string;
  decisionNote: string;
}

const appr = (id: string, tag: string, from: string, to: string, date: string, reason: string, fields: Record<string, string>, requestedBy: string,
  status: TransitionApproval['status'] = 'Pending', decidedBy = '', decidedOn = '', decisionNote = ''): TransitionApproval => ({
  id, tag, from, to, date, reason, fields, workflow: lifecycleStage(to)?.approvalWorkflow ?? '', approverRole: APPROVER_ROLE[to] ?? 'Asset Manager',
  requestedBy, requestedOn: date, status, decidedBy, decidedOn, decisionNote,
});

/** Stage changes that need approval (Lifecycle Transition Rules); approved ones are recorded with the approval id as reference. */
export const TRANSITION_APPROVALS: TransitionApproval[] = [
  appr('LTA-2026-014', tagAt('ahu', 0), 'IN_SERVICE', 'RETIRED', '2026-12-02', 'Compressor failure; repair estimate exceeds 60% of replacement cost',
    { 'Retirement Reason': 'Beyond Economical Repair', 'Retirement Justification': 'Repair quote INR 84,000 vs replacement INR 159,000', 'Condition Assessment': 'Poor (CA-2026-118)' }, SAMPLE_PEOPLE[1].name),
  appr('LTA-2026-013', tagAt('gen', 1), 'COMMISSIONING', 'IN_SERVICE', '2026-12-08', '4-hour load-bank test passed at 100% rated load', { 'Commissioning Report': 'CR-2026-052 (load-bank test)' }, SAMPLE_PEOPLE[2].name),
  appr('LTA-2026-012', tagAt('flt', 0), 'IN_SERVICE', 'RETIRED', '2026-11-26', 'Mast and hydraulic wear; planned replacement date passed',
    { 'Retirement Reason': 'End of Useful Life', 'Retirement Justification': '8-year life exceeded; replacement forklift on order', 'Condition Assessment': 'Fair (CA-2026-102)' }, SAMPLE_PEOPLE[7].name),
  appr('LTA-2026-009', tagAt('cdm', 0), 'IN_SERVICE', 'RETIRED', '2026-10-14', 'Analogue camera no longer supported by the VMS',
    { 'Retirement Reason': 'Obsolete Technology', 'Retirement Justification': 'VMS upgrade drops analogue encoders', 'Condition Assessment': 'Good' }, SAMPLE_PEOPLE[7].name,
    'Rejected', 'Finance Controller', '2026-10-20', 'Keep in service until the FY2027 CCTV refresh is budgeted.'),
  appr('LTA-2026-007', tagAt('ups', 1), 'IN_SERVICE', 'RETIRED', '2026-10-21', 'Battery and inverter end of life',
    { 'Retirement Reason': 'End of Useful Life', 'Retirement Justification': '10-year life exceeded', 'Condition Assessment': 'Poor (CA-2026-081)' }, SAMPLE_PEOPLE[1].name,
    'Approved', 'Finance Controller', '2026-10-28', 'Approved; replacement UPS budgeted.'),
];

export function pendingApprovalOf(tag: string): TransitionApproval | undefined {
  return TRANSITION_APPROVALS.find((a) => a.tag === tag && a.status === 'Pending');
}

/** Sends a transition that needs approval to its approval workflow. */
export function submitTransitionApproval(asset: AssetRecord, input: TransitionInput): TransitionApproval {
  const year = TODAY.getFullYear();
  const max = TRANSITION_APPROVALS.reduce((n, a) => Math.max(n, Number(a.id.split('-')[2]) || 0), 0);
  const a = appr(`LTA-${year}-${String(max + 1).padStart(3, '0')}`, asset.tag, stageOf(asset.tag), input.to, input.date, input.reason.trim(), { ...input.fields }, CURRENT_USER);
  a.requestedOn = toIsoDate(TODAY);
  TRANSITION_APPROVALS.unshift(a);
  lifecycleVersion.update((v) => v + 1);
  return a;
}

/** Approves (records the transition with the approval id as reference) or rejects (stage unchanged). Returns errors, if any. */
export function decideTransition(a: TransitionApproval, approve: boolean, note = ''): string[] {
  if (a.status !== 'Pending') return [`${a.id} is already ${a.status.toLowerCase()}.`];
  const asset = ASSET_RECORDS.find((r) => r.tag === a.tag);
  if (!asset) return [`Asset ${a.tag} was not found.`];
  if (approve) {
    a.status = 'Approved';
    const input: TransitionInput = { to: a.to, date: a.date, reason: a.reason, approvalRef: a.id, fields: { ...a.fields } };
    const errors = transitionErrors(asset, input);
    if (errors.length) {
      a.status = 'Pending';
      return errors;
    }
    recordTransition(asset, input);
  } else {
    a.status = 'Rejected';
  }
  a.decidedBy = CURRENT_USER;
  a.decidedOn = toIsoDate(TODAY);
  a.decisionNote = note.trim();
  lifecycleVersion.update((v) => v + 1);
  return [];
}

// ===== Disposal request checks (before handing over to the Disposal module) =====

export interface DisposalCheck {
  /** Stop the request. */
  blockers: string[];
  /** Must be resolved before the disposal can be completed. */
  warnings: string[];
}

export function disposalChecks(asset: AssetRecord): DisposalCheck {
  const stage = stageOf(asset.tag);
  const blockers: string[] = [];
  const warnings: string[] = [];
  const open = activeDisposal(asset.tag);
  if (open) blockers.push(`Disposal request ${open.reference} is already ${open.status === 'Pending' ? 'pending approval' : open.status.toLowerCase()} for this asset.`);
  if (stage === 'DISPOSED') blockers.push('The asset is already disposed.');
  const retired = lifecycleStage('RETIRED');
  if (stage === 'IN_SERVICE' && retired?.approvalRequired) blockers.push('Retirement approval is required first: update the stage to Retired (with its approval reference), then request disposal.');
  if (stage === 'PLANNING' || stage === 'ACQUISITION' || stage === 'INSTALLED' || stage === 'COMMISSIONING') blockers.push(`Assets in ${stageName(stage)} cannot be disposed; cancel the acquisition instead.`);
  if (asset.status === 'Under Maintenance' || asset.status === 'In Repair') warnings.push(`Open maintenance work order (status: ${asset.status}).`);
  if (asset.status === 'Checked Out') warnings.push(`Active assignment: checked out to ${asset.custodian}.`);
  const deps = RELATIONSHIPS.filter((r) => isEffective(r) && (r.source === asset.tag || r.target === asset.tag));
  if (deps.length) warnings.push(`${deps.length} active asset relationship${deps.length > 1 ? 's' : ''} (dependencies) to review.`);
  const rec = lifecycleOf(asset.tag);
  if (rec?.contract && rec.contract.end >= toIsoDate(TODAY)) warnings.push(`Active contract: ${rec.contract.name} until ${rec.contract.end}.`);
  if (rec?.linkedTags.length) warnings.push(`Linked IoT tag ${rec.linkedTags.join(', ')} must be unlinked in Tracking & IoT before closure.`);
  return { blockers, warnings };
}

/** Installed components (from Asset Components) that must be detached or disposed with the parent. */
const INSTALLED_COMPONENTS: Record<string, string[]> = {
  [tagAt('gen', 0)]: [`Alternator ${tagAt('gen', 0)}-C1`, `Engine Control Panel ${tagAt('gen', 0)}-C2`, `Fuel Day Tank ${tagAt('gen', 0)}-C3`],
  [tagAt('chl', 0)]: [`Compressor A ${tagAt('chl', 0)}-C1`],
  [tagAt('ups', 0)]: [`Battery Cabinet ${tagAt('ups', 0)}-C1`],
  [tagAt('trf', 0)]: [`On-Load Tap Changer ${tagAt('trf', 0)}-C1`],
};

/** The 7 pre-disposal checks (review 4.17) for a registered asset, each with its owner module and pass / blocked state. */
export function preDisposalChecklist(asset: AssetRecord): PreCheck[] {
  const rec = lifecycleOf(asset.tag);
  const stage = stageOf(asset.tag);
  const deps = RELATIONSHIPS.filter((r) => isEffective(r) && (r.source === asset.tag || r.target === asset.tag));
  const critical = deps.filter((r) => r.criticality === 'Critical' || r.dependency === 'Hard Dependency');
  const comps = INSTALLED_COMPONENTS[asset.tag] ?? [];
  const nbv = rec ? netBookValue(rec, stage) : 0;
  const state = (blocked: boolean, bad: string, ok: string) => ({ state: blocked ? ('blocked' as const) : ('pass' as const), detail: blocked ? bad : ok });
  const r: Record<string, { state: PreCheck['state']; detail: string }> = {
    wo: state(asset.status === 'Under Maintenance' || asset.status === 'In Repair', `Open work order (status ${asset.status}); close it in Maintenance`, 'No open work orders'),
    custody: state(asset.status === 'Checked Out' || stage === 'IN_SERVICE', stage === 'IN_SERVICE' ? `In service with custodian ${asset.custodian}; retire and return to store` : `Checked out to ${asset.custodian}`, 'No active assignment or temporary custody'),
    deps: state(!!critical.length, `${critical.length} critical / hard dependenc${critical.length === 1 ? 'y' : 'ies'} (${critical.map((d) => (d.source === asset.tag ? d.target : d.source)).join(', ')})`, deps.length ? `${deps.length} soft relationship(s) only` : 'No active dependencies'),
    components: state(!!comps.length, `${comps.length} installed: ${comps.join(', ')}`, 'No installed components'),
    compliance: state(!!rec?.contract && rec.contract.end >= toIsoDate(TODAY), `Active contract ${rec?.contract?.name ?? ''} to terminate`, 'No regulatory or contract holds'),
    financial: { state: 'pass', detail: `Book value INR ${nbv.toLocaleString('en-IN')} confirmed in ERP` },
    tags: state(!!rec?.linkedTags.length, `Tracker ${rec?.linkedTags.join(', ') ?? ''} still allocated; release in Tracking & IoT`, 'No tracker or tag allocated'),
  };
  return PRE_CHECKS.map((c) => ({ ...c, ...r[c.key] }));
}

/**
 * Query parameters for New Disposal (/assets/disposal/new-disposal?asset=TAG&from=lifecycle). The Disposal page reads
 * the rest itself from shared data (asset master, lifecycle record, status, location, net book value, open work,
 * contracts, relationships, linked tags), so the user does not re-enter anything.
 */
export function disposalHandoff(asset: AssetRecord): Record<string, string> {
  return { asset: asset.tag, from: 'lifecycle' };
}

export function conditionOf(asset: AssetRecord): string {
  return assetCondition(asset);
}
