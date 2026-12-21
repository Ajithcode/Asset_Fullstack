import { SAMPLE_ASSETS, SAMPLE_WORK_ORDERS, mockOnly, sampleAsset, sampleNoise, samplePeriodLabels, sampleWorkOrdersOf } from 'shared-ui';
export interface AssetPerformance {
  id: string;
  name: string;
  category: string;
  location: string;
  availability: number;
  reliability: number;
  mtbf: number;
  mttr: number;
  pmCompliance: number;
  workOrders: number;
}

export type AssetHealth = 'Healthy' | 'Monitor' | 'Attention';

export interface ReliabilitySettings {
  /** Reliability at or above this is Healthy */
  healthyAt: number;
  /** Reliability at or above this (and below healthyAt) is Monitor; lower is Attention */
  monitorAt: number;
  complianceTarget: number;
}

export const PR_PERIODS = samplePeriodLabels();

const DONE = SAMPLE_WORK_ORDERS.filter((w) => w.status === 'Completed');
const LATE = DONE.filter((w) => w.completed && w.completed > w.due).length;
/** Work orders of the dataset by outcome */
export const PR_WORK_ORDERS = mockOnly(
  () => [
    { name: 'Closed on Time', value: DONE.length - LATE, color: '#16a34a' },
    { name: 'Closed with Delay', value: LATE, color: '#facc15' },
    { name: 'Overdue', value: SAMPLE_WORK_ORDERS.filter((w) => w.overdue).length, color: '#ef4444' },
  ],
  [] as { name: string; value: number; color: string }[],
);

const PR_TAGS = ['AST-0004', 'AST-0006', 'AST-0001', 'AST-0025', 'AST-0011', 'AST-0005', 'AST-0046', 'AST-0002', 'AST-0058', 'AST-0012', 'AST-0053'];
const r1 = (v: number) => Math.round(v * 10) / 10;

/** Per-asset reliability of a mix of critical assets: work-order counts from the dataset, ratios spread deterministically. */
export const PR_ASSETS: AssetPerformance[] = mockOnly(
  () => PR_TAGS.map((tag, i) => {
    const a = sampleAsset(tag) ?? SAMPLE_ASSETS[i];
    const avail = r1(99.8 - i * 0.22 - sampleNoise(i + 1, 61) * 0.5);
    return {
      id: a.tag, name: a.name, category: a.category, location: a.siteName,
      availability: avail, reliability: r1(avail - sampleNoise(i + 1, 62) * 1.8),
      mtbf: r1(900 - i * 70 - sampleNoise(i + 1, 63) * 60), mttr: r1(2 + i * 0.45 + sampleNoise(i + 1, 64)),
      pmCompliance: r1(99.2 - i * 0.35 - sampleNoise(i + 1, 65) * 0.4),
      workOrders: sampleWorkOrdersOf(a.tag).length,
    };
  }),
  [] as AssetPerformance[],
);

const avg = (xs: number[]) => (xs.length ? xs.reduce((t, v) => t + v, 0) / xs.length : 0);
const rnd = (v: number, d = 1) => Math.round(v * 10 ** d) / 10 ** d;
const EMPTY_HEAD = { value: 0, delta: '' };

/** Headline KPIs: averages of the per-asset figures above; first-time fix = completed work orders closed without delay. */
export const PR_HEADLINE = mockOnly(
  () => ({
    availability: { value: rnd(avg(PR_ASSETS.map((a) => a.availability))), delta: '+1.6 pp' },
    reliability: { value: rnd(avg(PR_ASSETS.map((a) => a.reliability))), delta: '+2.1 pp' },
    mtbf: { value: rnd(avg(PR_ASSETS.map((a) => a.mtbf))), delta: '+12.5%' },
    mttr: { value: rnd(avg(PR_ASSETS.map((a) => a.mttr))), delta: '-18.6%' },
    pmCompliance: { value: rnd(avg(PR_ASSETS.map((a) => a.pmCompliance))), delta: '+2.5 pp' },
    firstTimeFix: { value: DONE.length ? rnd(((DONE.length - LATE) / DONE.length) * 100) : 0, delta: '+3.8 pp' },
  }),
  { availability: EMPTY_HEAD, reliability: EMPTY_HEAD, mtbf: EMPTY_HEAD, mttr: EMPTY_HEAD, pmCompliance: EMPTY_HEAD, firstTimeFix: EMPTY_HEAD },
);

/** Eleven months climbing to the current headline values. */
export const PR_TREND = mockOnly(
  () => {
    const climb = (end: number, seed: number) => Array.from({ length: 11 }, (_, i) => rnd(end - (10 - i) * 0.3 - sampleNoise(i + 1, seed) * 0.15));
    return { labels: ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov'], availability: climb(PR_HEADLINE.availability.value, 71), reliability: climb(PR_HEADLINE.reliability.value, 72) };
  },
  { labels: [] as string[], availability: [] as number[], reliability: [] as number[] },
);

/** Share of completed work orders of each kind that closed on time. */
export const PR_COMPLIANCE = mockOnly(
  () => [
    ['Preventive Maintenance', 'Preventive'], ['Predictive Maintenance', 'Predictive'], ['Corrective / Breakdown', 'Corrective'],
  ].map(([name, kind]) => {
    const list = DONE.filter((w) => w.kind === kind);
    return { name, value: list.length ? rnd((list.filter((w) => !w.completed || w.completed <= w.due).length / list.length) * 100) : 0 };
  }),
  [] as { name: string; value: number }[],
);

export const PR_DEFAULT_SETTINGS: ReliabilitySettings = { healthyAt: 99, monitorAt: 96.5, complianceTarget: 85 };
