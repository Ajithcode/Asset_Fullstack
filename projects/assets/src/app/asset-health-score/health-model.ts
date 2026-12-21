/**
 * Asset Health Score model (review 4.15), shared by the Health Score overview and the per-asset Health Score tab.
 *
 * - Inputs & configurable weights: Physical Condition 25, Maintenance Compliance 20, Reliability & Failure History 20,
 *   Sensor Condition 20, Age & Useful Life 15 (must total 100).
 * - Missing or stale inputs are never treated as healthy: the asset is "Incomplete" (score is provisional) or
 *   "Not Assessed" (too little data). An input that does not apply (no sensors fitted) is re-weighted, not missing.
 * - Health Status and Grade have separate purposes:
 *     Health Status = ACTION band (what to do now): Healthy / Monitor / Action Required / Critical (+ Incomplete / Not Assessed).
 *     Grade         = SCORE band A–E (compare and report across the fleet); it says nothing about urgency or data quality.
 * - Tracker battery health is NOT asset health: a tracker's battery only affects Tracking Status.
 */
import { signal } from '@angular/core';
import { ASSET_RECORDS } from 'shared-ui';
import type { HealthData, StatusData } from '../asset-details/asset-details';
import { STATUS_CONDITION_ASSETS } from '../asset-status-condition-overview/status-condition.data';
import { DataSourceCode, assessmentOf, dueBand, hasConditionSensors, stateDimensionsOf } from '../asset-status-condition-overview/asset-state';

export type HealthInputKey = 'physical' | 'maintenance' | 'reliability' | 'sensor' | 'age';
export type InputState = 'OK' | 'Stale' | 'Missing' | 'N/A';
export type HealthActionStatus = 'Healthy' | 'Monitor' | 'Action Required' | 'Critical' | 'Incomplete' | 'Not Assessed';

export interface HealthInputDef {
  key: HealthInputKey;
  name: string;
  owner: string;
  source: DataSourceCode;
  /** Which part of the existing breakdown feeds it. */
  from: string;
}

export const HEALTH_INPUTS: HealthInputDef[] = [
  { key: 'physical', name: 'Physical Condition', owner: 'Inspection / Status & Condition', source: 'FE', from: 'condition' },
  { key: 'maintenance', name: 'Maintenance Compliance', owner: 'Maintenance (PM on time, backlog)', source: 'LM', from: 'compliance' },
  { key: 'reliability', name: 'Reliability & Failure History', owner: 'Maintenance (failures, MTBF)', source: 'BE', from: 'reliability' },
  { key: 'sensor', name: 'Sensor Condition', owner: 'Tracking & IoT (equipment sensors)', source: 'FD', from: 'performance' },
  { key: 'age', name: 'Age & Useful Life', owner: 'Asset Lifecycle', source: 'BE', from: 'safety' },
];

export const DEFAULT_HEALTH_WEIGHTS: Record<HealthInputKey, number> = { physical: 25, maintenance: 20, reliability: 20, sensor: 20, age: 15 };

/** Action bands (Health Status): minimum score per band. */
export const HEALTH_STATUS_BANDS: { status: HealthActionStatus; min: number; action: string; tone: string }[] = [
  { status: 'Healthy', min: 80, action: 'No action; routine PM only', tone: 'good' },
  { status: 'Monitor', min: 60, action: 'Watch the trend; plan work at the next PM', tone: 'warn' },
  { status: 'Action Required', min: 40, action: 'Raise a corrective work order', tone: 'serious' },
  { status: 'Critical', min: 0, action: 'Immediate action; consider taking out of service', tone: 'critical' },
];

/** Grade (score band A–E) for fleet comparison and reporting. */
export const HEALTH_GRADES: { grade: string; min: number; label: string }[] = [
  { grade: 'A', min: 90, label: '90–100 · Excellent' },
  { grade: 'B', min: 75, label: '75–89 · Good' },
  { grade: 'C', min: 60, label: '60–74 · Fair' },
  { grade: 'D', min: 40, label: '40–59 · Poor' },
  { grade: 'E', min: 0, label: '0–39 · Very poor' },
];

/** Coverage below this is "Not Assessed" (too little fresh data to score). */
export const MIN_COVERAGE = 60;

// ===== Health Score Configuration (P1): weights kept in memory and this browser =====

const STORAGE_KEY = 'a360.healthScoreWeights';

function readWeights(): Record<HealthInputKey, number> {
  try {
    const v = JSON.parse(localStorage.getItem(STORAGE_KEY) ?? 'null') as Partial<Record<HealthInputKey, number>> | null;
    if (v && HEALTH_INPUTS.every((i) => typeof v[i.key] === 'number')) return { ...DEFAULT_HEALTH_WEIGHTS, ...v };
  } catch {
    /* storage unavailable */
  }
  return { ...DEFAULT_HEALTH_WEIGHTS };
}

export const healthWeights = signal<Record<HealthInputKey, number>>(readWeights());
export const healthConfigVersion = signal(1);

export function saveHealthWeights(w: Record<HealthInputKey, number>): void {
  healthWeights.set({ ...w });
  healthConfigVersion.update((v) => v + 1);
  try {
    localStorage.setItem(STORAGE_KEY, JSON.stringify(w));
  } catch {
    /* storage unavailable */
  }
}

// ===== Calculation =====

export interface HealthInputValue extends HealthInputDef {
  weight: number;
  score: number | null;
  state: InputState;
  note: string;
}

export interface HealthResult {
  /** Official score from the Health Calculation Engine (null = Not Assessed). */
  score: number | null;
  /** Score recalculated with the current configured weights over the usable inputs. */
  recalculated: number | null;
  status: HealthActionStatus;
  statusAction: string;
  statusTone: string;
  grade: string;
  calculationDate: string;
  assessmentDate: string;
  nextAssessment: string;
  coverage: number;
  confidence: 'High' | 'Medium' | 'Low' | '-';
  trend: 'Improving' | 'Stable' | 'Declining' | '-';
  method: string;
  inputs: HealthInputValue[];
}

export function gradeFor(score: number | null): string {
  if (score === null) return '-';
  return HEALTH_GRADES.find((g) => score >= g.min)?.grade ?? 'E';
}

export function actionBand(score: number) {
  return HEALTH_STATUS_BANDS.find((b) => score >= b.min) ?? HEALTH_STATUS_BANDS[HEALTH_STATUS_BANDS.length - 1];
}

export function statusToneOf(status: string): string {
  return HEALTH_STATUS_BANDS.find((b) => b.status === status)?.tone ?? '';
}

function ageScore(lifecycle: StatusData['lifecycle'] | undefined, today: Date): number | null {
  if (!lifecycle?.commissionedOn || !lifecycle.expectedLifeYears) return null;
  const years = (today.getTime() - new Date(lifecycle.commissionedOn).getTime()) / (365.25 * 86_400_000);
  return Math.max(0, Math.min(100, Math.round(100 * (1 - Math.pow(years / lifecycle.expectedLifeYears, 2)))));
}

/** Health of one asset from its detail data (health + status sections) and the shared state model. */
export function healthOf(tag: string, health: HealthData | null | undefined, status?: StatusData | null): HealthResult {
  const record = ASSET_RECORDS.find((a) => a.tag === tag);
  const sc = STATUS_CONDITION_ASSETS.find((a) => a.assetTag === tag);
  const dims = stateDimensionsOf(tag);
  const cond = assessmentOf(tag, 'Health');
  const weights = healthWeights();
  const inService = (sc?.lifecycleState ?? 'In Service') === 'In Service';
  const bd = Object.fromEntries((health?.breakdown ?? []).map((c) => [c.key, c.score]));
  const today = new Date();

  const inputs: HealthInputValue[] = HEALTH_INPUTS.map((def) => {
    let score: number | null = typeof bd[def.from] === 'number' ? bd[def.from] : null;
    let state: InputState = score === null ? 'Missing' : 'OK';
    let note = '';
    if (def.key === 'physical') {
      if (!cond?.lastDate) {
        state = 'Missing';
        note = 'No condition assessment on record';
      } else if (dueBand(cond.nextDue) === 'Overdue') {
        state = 'Stale';
        note = `Condition assessment overdue since ${cond.nextDue}`;
      } else {
        note = `Assessed ${cond.lastDate} (${sc?.lastAssessmentSource ?? '-'})`;
      }
    } else if (def.key === 'sensor') {
      if (!hasConditionSensors(record?.type)) {
        state = 'N/A';
        score = null;
        note = 'No condition sensors fitted; weight re-distributed';
      } else if (dims?.trackingStatus === 'Offline') {
        state = 'Missing';
        note = 'Sensor gateway offline: no readings';
      } else if (dims?.trackingStatus === 'Stale') {
        state = 'Stale';
        note = 'Last sensor reading older than 24 h';
      } else {
        note = status?.readingsUpdatedAt ? `Readings at ${status.readingsUpdatedAt.replace('T', ' ')}` : 'Live readings';
      }
    } else if (def.key === 'age') {
      const a = ageScore(status?.lifecycle, today);
      if (a !== null) {
        score = Math.round((a + (score ?? a)) / 2);
        note = `Commissioned ${status?.lifecycle.commissionedOn}, ${status?.lifecycle.expectedLifeYears}-year life`;
      } else note = 'From Asset Lifecycle';
    } else if (def.key === 'maintenance') note = 'PM completed on time vs. planned (Maintenance)';
    else note = 'Failures and MTBF over 12 months (Maintenance)';
    return { ...def, weight: weights[def.key], score, state, note };
  });

  const applicable = inputs.filter((i) => i.state !== 'N/A');
  const applicableWeight = applicable.reduce((s, i) => s + i.weight, 0);
  const usable = applicable.filter((i) => i.state === 'OK' && i.score !== null);
  const usableWeight = usable.reduce((s, i) => s + i.weight, 0);
  const coverage = applicableWeight ? Math.round((usableWeight / applicableWeight) * 100) : 0;
  const recalculated = usableWeight ? Math.round(usable.reduce((s, i) => s + (i.score ?? 0) * i.weight, 0) / usableWeight) : null;

  const score = inService && health ? health.score : null;
  let actionStatus: HealthActionStatus;
  let statusAction: string;
  let statusTone: string;
  if (score === null || coverage < MIN_COVERAGE) {
    actionStatus = 'Not Assessed';
    statusAction = !inService ? 'Asset is not in service (lifecycle stage)' : 'Too few fresh inputs to score; complete the missing assessments';
    statusTone = '';
  } else if (coverage < 100) {
    actionStatus = 'Incomplete';
    statusAction = 'Score is provisional (missing / stale inputs are not treated as healthy); refresh the inputs';
    statusTone = 'warn';
  } else {
    const band = actionBand(score);
    actionStatus = band.status;
    statusAction = band.action;
    statusTone = band.tone;
  }

  const hist = health?.history ?? [];
  const delta = hist.length >= 3 ? hist[0].score - hist[2].score : null;
  const trend = delta === null ? '-' : delta >= 2 ? 'Improving' : delta <= -2 ? 'Declining' : 'Stable';
  const confidence = score === null ? '-' : coverage === 100 ? 'High' : coverage >= 75 ? 'Medium' : 'Low';

  return {
    score,
    recalculated,
    status: actionStatus,
    statusAction,
    statusTone,
    grade: gradeFor(score),
    calculationDate: health?.assessmentDate ?? '',
    assessmentDate: cond?.lastDate ?? '',
    nextAssessment: inService ? cond?.nextDue ?? '' : '',
    coverage: inService ? coverage : 0,
    confidence,
    trend,
    method: `Weighted average of ${applicable.length} inputs (configuration v${healthConfigVersion()}); N/A inputs re-weighted, stale or missing inputs excluded`,
    inputs,
  };
}
