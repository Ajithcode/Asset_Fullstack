/**
 * Asset Health Score model, shared by the Health Score overview (menu page) and the per-asset Health Score tab.
 *
 * - Inputs are the ratings of the latest condition assessment (GET /api/asset-condition-assessments), the only
 *   health data the Asset API has: Physical Condition, Performance, Reliability (overall rating), Risk & Safety.
 *   Their weights are configurable here (must total 100).
 * - Missing or stale inputs are never treated as healthy: the asset is "Incomplete" (score is provisional) or
 *   "Not Assessed" (too little data).
 * - Health Status and Grade have separate purposes:
 *     Health Status = ACTION band (what to do now): Healthy / Monitor / Action Required / Critical (+ Incomplete / Not Assessed).
 *     Grade         = SCORE band A–E (compare and report across the fleet).
 * - Tracker battery health is NOT asset health: a tracker's battery only affects Tracking Status.
 */
import { signal } from '@angular/core';
import type { HealthData } from '../asset-details/asset-details';
import { DataSourceCode, dueBand } from '../asset-status-condition-overview/asset-state';

export type HealthInputKey = 'condition' | 'performance' | 'reliability' | 'safety';
export type InputState = 'OK' | 'Stale' | 'Missing' | 'N/A';
export type HealthActionStatus = 'Healthy' | 'Monitor' | 'Action Required' | 'Critical' | 'Incomplete' | 'Not Assessed';

export interface HealthInputDef {
  key: HealthInputKey;
  name: string;
  owner: string;
  source: DataSourceCode;
  /** Key of the health breakdown part that feeds it. */
  from: string;
}

export const HEALTH_INPUTS: HealthInputDef[] = [
  { key: 'condition', name: 'Physical Condition', owner: 'Inspection / Status & Condition (physical rating)', source: 'FE', from: 'condition' },
  { key: 'performance', name: 'Performance', owner: 'Condition assessment (performance rating)', source: 'FE', from: 'performance' },
  { key: 'reliability', name: 'Reliability', owner: 'Condition assessment (overall rating)', source: 'FE', from: 'reliability' },
  { key: 'safety', name: 'Risk & Safety', owner: 'Condition assessment (safety rating)', source: 'FE', from: 'safety' },
];

/** Same weights as the breakdown worked out by AssetHealthScoreService. */
export const DEFAULT_HEALTH_WEIGHTS: Record<HealthInputKey, number> = { condition: 30, performance: 30, reliability: 20, safety: 20 };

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

// ===== Health Score Configuration: weights kept in this browser (the Asset API has no configuration resource) =====

const STORAGE_KEY = 'a360.healthScoreWeights.v2';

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
  /** Score of the latest assessment (null = Not Assessed). */
  score: number | null;
  /** Score recalculated with the configured weights over the fresh inputs. */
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

export function gradeFor(score: number | null | undefined): string {
  if (score === null || score === undefined) return '-';
  return HEALTH_GRADES.find((g) => score >= g.min)?.grade ?? 'E';
}

export function actionBand(score: number) {
  return HEALTH_STATUS_BANDS.find((b) => score >= b.min) ?? HEALTH_STATUS_BANDS[HEALTH_STATUS_BANDS.length - 1];
}

export function statusToneOf(status: string): string {
  return HEALTH_STATUS_BANDS.find((b) => b.status === status)?.tone ?? '';
}

/**
 * Health of one asset from the health worked out of its condition assessments.
 * inService: false when the asset's lifecycle state is Retired / Disposed (no score then).
 */
export function healthOf(health: HealthData | null | undefined, inService = true): HealthResult {
  const weights = healthWeights();
  const bd = Object.fromEntries((health?.breakdown ?? []).map((c) => [c.key, c.score]));
  const overdue = !!health && dueBand(health.nextAssessment, inService) === 'Overdue';

  const inputs: HealthInputValue[] = HEALTH_INPUTS.map((def) => {
    const score: number | null = typeof bd[def.from] === 'number' ? bd[def.from] : null;
    let state: InputState = score === null ? 'Missing' : 'OK';
    let note = score === null ? 'No condition assessment on record' : `Assessed ${health?.assessmentDate ?? '-'}`;
    if (def.key === 'condition' && score !== null && overdue) {
      state = 'Stale';
      note = `Condition assessment overdue since ${health?.nextAssessment}`;
    }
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
    assessmentDate: health?.assessmentDate ?? '',
    nextAssessment: inService ? health?.nextAssessment ?? '' : '',
    coverage: inService ? coverage : 0,
    confidence,
    trend,
    method: `Weighted average of ${applicable.length} condition-assessment ratings (configuration v${healthConfigVersion()}); stale or missing inputs excluded`,
    inputs,
  };
}

/**
 * Health status of an asset list row that only has a score (GET /api/asset-status-condition/assets): action band of the
 * score, or Not Assessed when there is none. Input coverage is not known there.
 */
export function rowHealthStatus(score: number | null | undefined, inService = true): { status: HealthActionStatus; tone: string } {
  if (score === null || score === undefined || !inService) return { status: 'Not Assessed', tone: '' };
  const band = actionBand(score);
  return { status: band.status, tone: band.tone };
}
