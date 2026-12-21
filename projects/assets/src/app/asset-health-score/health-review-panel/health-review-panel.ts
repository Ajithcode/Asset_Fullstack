import { Component, Input, OnChanges, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { AssetDetail, loadAssetDetail } from '../../asset-details/asset-details';
import { AssessmentCountsStrip } from '../../asset-status-condition-overview/review/review-bits';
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
import { SAMPLE_ASSETS } from 'shared-ui';

type Tab = 'inputs' | 'meaning' | 'limits';

interface LimitRow {
  label: string;
  value: number | null;
  unit: string;
  min: number | null;
  max: number | null;
  state: 'Within limits' | 'Out of limits' | 'No limit';
}

/**
 * Asset Health Score (review 4.15): inputs & configurable weights (Health Score Configuration, P1), the separate
 * purposes of Health Status and Grade, missing / stale input rules, equipment-specific sensor limits, the
 * "tracker battery is not asset health" note, assessment counts and the data-source legend.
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
export class HealthReviewPanel implements OnInit, OnChanges {
  /** Asset shown (sensor limits and input values); the first sample generator when none. */
  @Input() tag: string | null = null;
  @Input() tab: Tab = 'inputs';

  readonly inputDefs = HEALTH_INPUTS;
  readonly bands = HEALTH_STATUS_BANDS;
  readonly grades = HEALTH_GRADES;
  readonly minCoverage = MIN_COVERAGE;

  draft: Record<HealthInputKey, number> = { ...healthWeights() };
  saved = '';
  detail: AssetDetail | null = null;
  result: HealthResult | null = null;
  limits: LimitRow[] = [];
  private loadedTag = '';

  /** First sample generator: the reference asset when none is selected. */
  readonly defaultTag = SAMPLE_ASSETS.find((a) => a.typeKey === 'gen')?.tag ?? '';

  /** "Name (Manufacturer Model)" of the reference asset. */
  get defaultLabel(): string {
    const a = SAMPLE_ASSETS.find((x) => x.tag === this.defaultTag);
    return a ? `${a.name} (${a.manufacturer} ${a.model})` : '';
  }

  get sampleTag(): string {
    return this.tag || this.defaultTag;
  }

  ngOnInit(): void {
    this.ngOnChanges();
  }

  ngOnChanges(): void {
    const tag = this.sampleTag;
    if (tag === this.loadedTag) return;
    this.loadedTag = tag;
    this.detail = null;
    this.result = null;
    this.limits = [];
    loadAssetDetail(tag).then((d) => {
      if (this.loadedTag !== tag) return;
      this.detail = d;
      this.refresh();
      this.limits = (d?.status.readings ?? []).map((r) => {
        const min = r.min ?? null;
        const max = r.max ?? null;
        const value = typeof r.value === 'number' ? r.value : null;
        const state: LimitRow['state'] =
          min === null && max === null ? 'No limit' : value !== null && ((min !== null && value < min) || (max !== null && value > max)) ? 'Out of limits' : 'Within limits';
        return { label: r.label, value, unit: r.unit, min, max, state };
      });
    });
  }

  private refresh(): void {
    this.result = healthOf(this.sampleTag, this.detail?.health ?? null, this.detail?.status ?? null);
  }

  // ===== Health Score Configuration (P1) =====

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

  /** Score of the shown asset with the draft weights (usable inputs only). */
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
    this.saved = `Saved as configuration v${healthConfigVersion()}. Scores are recalculated at the next engine run.`;
  }

  resetDefaults(): void {
    this.draft = { ...DEFAULT_HEALTH_WEIGHTS };
    this.saved = '';
  }

  stateClass(state: string): string {
    return state === 'OK' || state === 'Within limits' ? 'pill--good' : state === 'Stale' ? 'pill--warn' : state === 'Missing' || state === 'Out of limits' ? 'pill--critical' : '';
  }
}
