import { Injectable, WritableSignal, computed, signal } from '@angular/core';

/**
 * Asset Lifecycle Configuration (Master Data Management → Asset Lifecycle Configuration) shared by every module:
 * the configurable lifecycle stages and the rules for moving an asset between them. Assets → Asset Lifecycle reads it
 * to offer allowed transitions and to require reasons, approvals and documents; Master Data edits it.
 *
 * A stage transition is always recorded as a lifecycle event (old stage, new stage, reason, effective date, user,
 * approval reference), never just an overwritten value.
 */

export type LifecycleStageCode = string;

export interface LifecycleStage {
  /** Unique stage identifier, e.g. "IN_SERVICE". */
  code: LifecycleStageCode;
  name: string;
  description: string;
  /** Display order (1 = first stage of the journey). */
  sequence: number;
  /** Asset categories using this stage; empty = every category. */
  categories: string[];
  /** Stages an asset may move to from this one. */
  next: LifecycleStageCode[];
  /** Fields that must be filled before an asset can enter this stage. */
  mandatoryFields: string[];
  approvalRequired: boolean;
  /** Linked approval workflow template (Platform Services → Workflow Engine). */
  approvalWorkflow: string;
  requiredDocuments: string[];
  /** What happens automatically when an asset enters this stage. */
  automaticActions: string[];
  /** Badge colour in lists and charts. */
  color: string;
  status: 'Active' | 'Inactive';
  /** Terminal stages close the lifecycle (no further transitions). */
  terminal?: boolean;
}

/** Fields a transition can require (shown in Master Data as choices). */
export const LIFECYCLE_FIELD_OPTIONS = [
  'Effective Date',
  'Reason',
  'Approval Reference',
  'Purchase Order No.',
  'Supplier',
  'Acquisition Cost',
  'Commissioning Report',
  'Installation Location',
  'Retirement Justification',
  'Condition Assessment',
  'Disposal Reference',
] as const;

export const LIFECYCLE_ACTION_OPTIONS = [
  'Notify asset owner',
  'Notify finance',
  'Update operational status',
  'Start depreciation',
  'Stop depreciation',
  'Close open work orders',
  'Unlink IoT tags',
  'Create replacement request',
  'Lock asset record',
] as const;

export const DEFAULT_LIFECYCLE_STAGES: LifecycleStage[] = [
  {
    code: 'PLANNING', name: 'Planning', sequence: 1, color: '#64748b', status: 'Active', categories: [],
    description: 'Requirement identified and budget requested; the asset is not yet ordered.',
    next: ['ACQUISITION'], mandatoryFields: ['Reason'], approvalRequired: false, approvalWorkflow: '', requiredDocuments: [], automaticActions: [],
  },
  {
    code: 'ACQUISITION', name: 'Acquisition', sequence: 2, color: '#0ea5e9', status: 'Active', categories: [],
    description: 'Purchase ordered, delivered and registered.',
    next: ['COMMISSIONING', 'IN_SERVICE'], mandatoryFields: ['Effective Date', 'Purchase Order No.', 'Supplier', 'Acquisition Cost'],
    approvalRequired: false, approvalWorkflow: '', requiredDocuments: ['Purchase Order', 'Delivery Note'], automaticActions: ['Notify finance'],
  },
  {
    code: 'COMMISSIONING', name: 'Commissioning', sequence: 3, color: '#f59e0b', status: 'Active', categories: [],
    description: 'Installation, testing and acceptance before operational use.',
    next: ['IN_SERVICE', 'RETIRED'], mandatoryFields: ['Effective Date', 'Installation Location'],
    approvalRequired: false, approvalWorkflow: '', requiredDocuments: ['Commissioning Report'], automaticActions: ['Notify asset owner'],
  },
  {
    code: 'IN_SERVICE', name: 'In Service', sequence: 4, color: '#16a34a', status: 'Active', categories: [],
    description: 'Released for operational use. Operational status (Active, Idle, Under Maintenance) changes within this stage; maintenance does not create a new stage.',
    next: ['RETIRED'], mandatoryFields: ['Effective Date', 'Commissioning Report'],
    approvalRequired: false, approvalWorkflow: '', requiredDocuments: [], automaticActions: ['Start depreciation', 'Update operational status'],
  },
  {
    code: 'RETIRED', name: 'Retired', sequence: 5, color: '#7c3aed', status: 'Active', categories: [],
    description: 'Formally withdrawn from operational service after an end-of-life / retirement assessment.',
    next: ['DISPOSAL_PENDING', 'IN_SERVICE'], mandatoryFields: ['Effective Date', 'Reason', 'Retirement Justification', 'Condition Assessment', 'Approval Reference'],
    approvalRequired: true, approvalWorkflow: 'Asset Retirement Approval', requiredDocuments: ['Retirement Assessment'],
    automaticActions: ['Stop depreciation', 'Update operational status', 'Notify asset owner'],
  },
  {
    code: 'DISPOSAL_PENDING', name: 'Disposal Pending', sequence: 6, color: '#ea580c', status: 'Active', categories: [],
    description: 'An approved disposal request is awaiting physical execution (set by the Disposal module on approval).',
    next: ['DISPOSED', 'RETIRED'], mandatoryFields: ['Disposal Reference'],
    approvalRequired: true, approvalWorkflow: 'Asset Disposal Approval', requiredDocuments: ['Disposal Approval'], automaticActions: ['Notify finance'],
  },
  {
    code: 'DISPOSED', name: 'Disposed', sequence: 7, color: '#dc2626', status: 'Active', categories: [], terminal: true,
    description: 'Disposal completed and verified; the lifecycle is closed and the asset history is retained.',
    next: [], mandatoryFields: ['Disposal Reference', 'Effective Date'],
    approvalRequired: true, approvalWorkflow: 'Asset Disposal Approval', requiredDocuments: ['Disposal Certificate'],
    automaticActions: ['Unlink IoT tags', 'Lock asset record', 'Notify finance'],
  },
];

const GLOBAL_KEY = '__a360LifecycleConfig';
const STORAGE_KEY = 'a360.lifecycleConfig';

function readStored(): LifecycleStage[] {
  try {
    const v = JSON.parse(localStorage.getItem(STORAGE_KEY) ?? 'null') as LifecycleStage[] | null;
    return Array.isArray(v) && v.length ? v : DEFAULT_LIFECYCLE_STAGES.map((s) => ({ ...s }));
  } catch {
    return DEFAULT_LIFECYCLE_STAGES.map((s) => ({ ...s }));
  }
}

/** One configuration for the shell and every remote module. */
function sharedStages(): WritableSignal<LifecycleStage[]> {
  const g = globalThis as unknown as Record<string, WritableSignal<LifecycleStage[]> | undefined>;
  return (g[GLOBAL_KEY] ??= signal(readStored()));
}

/** Current stages, ordered by sequence (plain read for data files). */
export function lifecycleStages(): LifecycleStage[] {
  return [...sharedStages()()].sort((a, b) => a.sequence - b.sequence);
}

export function lifecycleStage(code: LifecycleStageCode): LifecycleStage | undefined {
  return sharedStages()().find((s) => s.code === code);
}

/** Active stages the asset may move to from `from` (for its category). */
export function allowedNextStages(from: LifecycleStageCode, category?: string): LifecycleStage[] {
  const cur = lifecycleStage(from);
  if (!cur || cur.terminal) return [];
  return cur.next
    .map((c) => lifecycleStage(c))
    .filter((s): s is LifecycleStage => !!s && s.status === 'Active' && (!category || !s.categories.length || s.categories.includes(category)));
}

@Injectable({ providedIn: 'root' })
export class LifecycleConfigService {
  private readonly store = sharedStages();

  /** Stages ordered by sequence. */
  readonly stages = computed(() => [...this.store()].sort((a, b) => a.sequence - b.sequence));

  save(stage: LifecycleStage, originalCode?: LifecycleStageCode): void {
    const key = originalCode ?? stage.code;
    const list = this.store();
    const exists = list.some((s) => s.code === key);
    let next = exists ? list.map((s) => (s.code === key ? { ...stage } : s)) : [...list, { ...stage }];
    // a renamed code keeps the transitions that pointed at it
    if (originalCode && originalCode !== stage.code) next = next.map((s) => ({ ...s, next: s.next.map((c) => (c === originalCode ? stage.code : c)) }));
    this.commit(next);
  }

  remove(code: LifecycleStageCode): void {
    this.commit(this.store().filter((s) => s.code !== code).map((s) => ({ ...s, next: s.next.filter((c) => c !== code) })));
  }

  resetToDefaults(): void {
    this.commit(DEFAULT_LIFECYCLE_STAGES.map((s) => ({ ...s })));
  }

  private commit(list: LifecycleStage[]): void {
    this.store.set(list);
    try {
      localStorage.setItem(STORAGE_KEY, JSON.stringify(list));
    } catch {}
  }
}
