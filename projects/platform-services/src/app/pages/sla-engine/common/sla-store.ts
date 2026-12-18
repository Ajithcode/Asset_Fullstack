import { Injectable, computed, signal } from '@angular/core';
import {
  EscalationLevel, Holiday, PriorityTarget, SEED_ESCALATION, SEED_HOLIDAYS, SEED_HOURS, SEED_POLICIES, SEED_TARGETS, SlaPolicy, WorkDay
} from './sla-common.data';

/** SLA configuration shared by the SLA pages, so edits on one tab show up on the others. */
@Injectable({ providedIn: 'root' })
export class SlaStore {
  readonly policies = signal<SlaPolicy[]>(SEED_POLICIES.map((p) => ({ ...p, applicableTo: [...p.applicableTo] })));
  readonly targets = signal<PriorityTarget[]>(SEED_TARGETS.map((t) => ({ ...t })));
  readonly escalation = signal<EscalationLevel[]>(SEED_ESCALATION.map((e) => ({ ...e })));
  readonly hours = signal<WorkDay[]>(SEED_HOURS.map((h) => ({ ...h })));
  readonly holidays = signal<Holiday[]>(SEED_HOLIDAYS.map((h) => ({ ...h })));
  readonly pauseOutsideHours = signal(true);

  readonly activePolicies = computed(() => this.policies().filter((p) => p.status === 'Active'));

  upsertPolicy(policy: SlaPolicy): void {
    this.policies.update((list) => {
      const i = list.findIndex((p) => p.id === policy.id);
      return i < 0 ? [policy, ...list] : list.map((p, j) => (j === i ? policy : p));
    });
  }

  removePolicies(ids: string[]): void {
    this.policies.update((list) => list.filter((p) => !ids.includes(p.id)));
  }
}
