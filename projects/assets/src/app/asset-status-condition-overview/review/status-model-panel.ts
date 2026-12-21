import { Component, Input } from '@angular/core';
import { CommonModule } from '@angular/common';
import { STATE_DIMENSIONS, STATUS_TRANSITION_RULES, StatusTransitionRule } from '../status-condition.service';
import { AssetStateDimensions, DataSourceCode, stateDimensionsOf } from '../asset-state';
import { AssessmentCountsStrip } from './review-bits';
import { SAMPLE_ASSETS } from 'shared-ui';

/**
 * Asset Status & Condition: the 8 separate state dimensions with their value sets, the Status Transition Rules (P0),
 * rule notes, the data-source legend and the shared assessment counts. With [tag], the asset's current value of every
 * dimension is highlighted.
 */
@Component({
  selector: 'app-status-model-panel',
  standalone: true,
  imports: [CommonModule, AssessmentCountsStrip],
  templateUrl: './status-model-panel.html',
  styleUrls: [
    '../../asset-status-condition/asset-status-condition.css',
    '../../asset-status-condition/asset-status-condition-panels.css',
    './review.css',
  ],
})
export class StatusModelPanel {
  /** Asset whose current values are highlighted (the first sample generator when none is selected). */
  @Input() tag: string | null = null;
  /** Opens on the given tab. */
  @Input() tab: 'dimensions' | 'rules' = 'dimensions';

  readonly dimensions = STATE_DIMENSIONS;
  readonly rules = STATUS_TRANSITION_RULES;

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

  get current(): AssetStateDimensions | null {
    return stateDimensionsOf(this.sampleTag);
  }

  /** Current value of a dimension for the highlighted asset. */
  valueOf(name: string): string {
    const d = this.current;
    if (!d) return '';
    switch (name) {
      case 'Lifecycle Stage': return d.lifecycleStage;
      case 'Operational Status': return d.operationalStatus;
      case 'Physical Condition': return d.physicalCondition;
      case 'Health Score': return d.healthScore !== null ? `${d.healthScore}` : 'Not Assessed';
      case 'Criticality': return d.criticality;
      case 'Custody Status': return d.custodyStatus;
      case 'Tracking Status': return d.trackingStatus;
      case 'Verification Status': return d.verificationStatus;
      default: return '';
    }
  }

  isCurrent(name: string, value: string): boolean {
    const v = this.valueOf(name);
    return v === value || (value === '0–100' && /^\d+$/.test(v));
  }

  src(code: string): DataSourceCode {
    return code as DataSourceCode;
  }

  ruleClass(r: StatusTransitionRule): string {
    return r.allowed ? (r.requiresApproval ? 'pill--warn' : 'pill--good') : 'pill--critical';
  }
}
