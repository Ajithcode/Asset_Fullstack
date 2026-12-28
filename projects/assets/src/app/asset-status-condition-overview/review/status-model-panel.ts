import { Component, Input } from '@angular/core';
import { CommonModule } from '@angular/common';
import { STATE_DIMENSIONS, STATUS_TRANSITION_RULES, StatusConditionAsset, StatusTransitionRule } from '../status-condition.service';
import { AssessmentCount, AssetStateDimensions, stateDimensionsOf } from '../asset-state';
import { AssessmentCountsStrip } from './review-bits';

/**
 * Asset Status & Condition: the 8 separate state dimensions with their value sets, the Status Transition Rules,
 * rule notes and the assessment counts. With [asset] (an API row), the asset's current value of every dimension
 * is highlighted.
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
  /** Asset whose current values are highlighted (none: value sets only). */
  @Input() asset: StatusConditionAsset | null = null;
  /** Assessment counts from the host page's API data. */
  @Input() counts: AssessmentCount[] = [];
  /** Opens on the given tab. */
  @Input() tab: 'dimensions' | 'rules' = 'dimensions';

  readonly dimensions = STATE_DIMENSIONS;
  readonly rules = STATUS_TRANSITION_RULES;

  get current(): AssetStateDimensions | null {
    return stateDimensionsOf(this.asset);
  }

  /** "AST-0001 (Diesel Generator)" of the highlighted asset. */
  get assetLabel(): string {
    const a = this.asset;
    if (!a) return '';
    const tag = a.assetTag || a.assetRegistrationId;
    return a.assetName ? `${tag} (${a.assetName})` : tag;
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
    return v === value || (value === '0–100' && /^\d+(\.\d+)?$/.test(v));
  }

  ruleClass(r: StatusTransitionRule): string {
    return r.allowed ? (r.requiresApproval ? 'pill--warn' : 'pill--good') : 'pill--critical';
  }
}
