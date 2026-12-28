import { Component, Input, OnChanges } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import type { HealthData } from '../../asset-details/asset-details';
import { AssessmentCountsStrip } from '../../asset-status-condition-overview/review/review-bits';
import type { AssessmentCount } from '../../asset-status-condition-overview/asset-state';
import {
  DEFAULT_HEALTH_WEIGHTS,
  HEALTH_GRADES,
  HEALTH_INPUTS,
  HEALTH_STATUS_BANDS,
  HealthInputKey,
  HealthResult,
  MIN_COVERAGE,
  healthConfigVersion,
  healthOf,
  healthWeights,
  saveHealthWeights,
} from '../health-model';

type Tab = 'inputs' | 'meaning' | 'limits';

/**
 * Asset Health Score model: inputs & configurable weights (Health Score Configuration), the separate purposes of
 * Health Status and Grade, missing / stale input rules, sensor limits, the "tracker battery is not asset health" note
 * and the assessment counts. With [health] (worked out from the asset's condition assessments), the asset's input
 * values are shown.
 */
@Component({
  selector: 'app-health-review-panel',
  standalone: true,
  imports: [CommonModule, FormsModule, AssessmentCountsStrip],
  templateUrl: './health-review-panel.html',
  styleUrls: [
    '../../asset-status-condition/asset-status-condition.css',
    '../../asset-status-condition/asset-status-condition-panels.css',
    '../../asset-status-condition-overview/review/review.css',
  ],
})
export class HealthReviewPanel implements OnChanges {
  /** Asset tag shown in the headings ('' on the menu page). */
  @Input() tag = '';
  /** Health of the shown asset (null: configuration only). */
  @Input() health: HealthData | null = null;
  /** False when the asset is retired / disposed. */
  @Input() inService = true;
  /** Assessment counts from the host page's API data. */
  @Input() counts: AssessmentCount[] = [];
  @Input() tab: Tab = 'inputs';

  readonly inputDefs = HEALTH_INPUTS;
  readonly bands = HEALTH_STATUS_BANDS;
  readonly grades = HEALTH_GRADES;
  readonly minCoverage = MIN_COVERAGE;
  readonly defaultWeightsLabel = HEALTH_INPUTS.map((i) => DEFAULT_HEALTH_WEIGHTS[i.key]).join('/');

  draft: Record<HealthInputKey, number> = { ...healthWeights() };
  saved = '';
  result: HealthResult | null = null;

  ngOnChanges(): void {
    this.refresh();
  }

  private refresh(): void {
    this.result = this.health ? healthOf(this.health, this.inService) : null;
  }

  // ===== Health Score Configuration =====

  get total(): number {
    return HEALTH_INPUTS.reduce((s, i) => s + (Number(this.draft[i.key]) || 0), 0);
  }

  get version(): number {
    return healthConfigVersion();
  }

  setWeight(key: HealthInputKey, value: number): void {
    this.draft = { ...this.draft, [key]: Number(value) || 0 };
    this.saved = '';
  }

  /** Score of the shown asset with the draft weights (fresh inputs only). */
  get preview(): number | null {
    const r = this.result;
    if (!r) return null;
    const usable = r.inputs.filter((i) => i.state === 'OK' && i.score !== null);
    const w = usable.reduce((s, i) => s + (Number(this.draft[i.key]) || 0), 0);
    return w ? Math.round(usable.reduce((s, i) => s + (i.score ?? 0) * (Number(this.draft[i.key]) || 0), 0) / w) : null;
  }

  save(): void {
    if (this.total !== 100) return;
    saveHealthWeights(this.draft);
    this.refresh();
    this.saved = `Saved as configuration v${healthConfigVersion()} in this browser.`;
  }

  resetDefaults(): void {
    this.draft = { ...DEFAULT_HEALTH_WEIGHTS };
    this.saved = '';
  }

  inputOf(key: HealthInputKey) {
    return this.result?.inputs.find((i) => i.key === key) ?? null;
  }

  stateClass(state: string): string {
    return state === 'OK' ? 'pill--good' : state === 'Stale' ? 'pill--warn' : state === 'Missing' ? 'pill--critical' : '';
  }
}
