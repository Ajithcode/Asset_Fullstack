import { SAMPLE_ASSETS, SAMPLE_PEOPLE, mockOnly, sampleDay } from 'shared-ui';

/**
 * Static demo data for the Asset Criticality landing page (Assets › Asset Criticality).
 * Same assets and levels as the asset register (built from the shared sample dataset) and the criticality section of
 * the asset detail templates, so the landing page and the per-asset Criticality tab agree.
 */

/** Approved (current) assessment of one asset and its earlier approved assessments, newest first. */
export interface CriticalitySeed {
  tag: string;
  score: number;
  assessmentDate: string;
  /** yyyy-MM-dd, or '' when no review is planned (disposed asset). */
  nextReview: string;
  approvedBy: string;
  department: string;
  /** [date, score, level, assessed by] */
  history: [string, number, string, string][];
}

/**
 * An assessment that is not approved yet (or was rejected), newer than the asset's current one. Ratings follow the
 * Standard Weighted Assessment template order: safety, operational, financial, environmental, compliance,
 * redundancy, customer. Score and level are calculated from them with the configured scoring rules.
 */
export interface OpenAssessmentSeed {
  tag: string;
  status: 'Draft' | 'Submitted' | 'PendingApproval' | 'Rejected';
  trigger: string;
  date: string;
  ratings: number[];
  assessedBy: string;
  justification: string;
  failureConsequences: string;
  alternativeAvailable: 'Yes' | 'No';
  downtimeHours: number;
  financialLoss: number;
  /** Decisions already taken on the approval steps, in order: [decision, by, date, comments]. */
  decisions: ['Approved' | 'Rejected', string, string, string][];
}

export const CRITICALITY_ORGANIZATION = 'Demo Manufacturing Co.';

export const CRITICALITY_LEVELS = [
  { name: 'Critical', code: 'CRIT', color: '#C62828', rank: 4 },
  { name: 'High', code: 'HIGH', color: '#EF6C00', rank: 3 },
  { name: 'Medium', code: 'MED', color: '#F9A825', rank: 2 },
  { name: 'Low', code: 'LOW', color: '#2E7D32', rank: 1 },
];

const APPROVER: Record<string, string> = {
  Facilities: 'Facilities Manager', IT: 'IT Manager', Safety: 'Safety Manager', Logistics: 'Logistics Manager', Maintenance: 'Maintenance Manager',
  Production: 'Plant Manager', Quality: 'Quality Manager',
};
const BASE_SCORE: Record<string, number> = { Critical: 84, High: 70, Medium: 48, Low: 30 };

/** One approved assessment per register asset (history: two earlier assessments, six months apart). */
export const CRITICALITY_SEED: CriticalitySeed[] = mockOnly(
  () =>
    SAMPLE_ASSETS.map((a) => {
      const score = BASE_SCORE[a.criticality] + ((a.id * 7) % 9) - 4;
      const off = -(20 + ((a.id * 11) % 150));
      const by = SAMPLE_PEOPLE[2].name;
      return {
        tag: a.tag, score, assessmentDate: sampleDay(off), nextReview: a.status === 'Disposed' ? '' : sampleDay(off + 183),
        approvedBy: APPROVER[a.department] ?? 'Operations Manager', department: a.department,
        history: [[sampleDay(off - 183), score - 1.5, a.criticality, by], [sampleDay(off - 366), score - 3, a.criticality, by]] as [string, number, string, string][],
      };
    }),
  [] as CriticalitySeed[],
);

const tagOf = (typeKey: string, k = 0) => SAMPLE_ASSETS.filter((a) => a.typeKey === typeKey && a.status === 'Active')[k]?.tag ?? '';
const personAt = (i: number) => SAMPLE_PEOPLE[i]?.name ?? '';

/** Assessments waiting for approval, saved as draft or rejected. */
export const OPEN_ASSESSMENTS: OpenAssessmentSeed[] = mockOnly(
  () =>
    [
      {
        tag: tagOf('chl'), status: 'PendingApproval', trigger: 'Major process or service change', date: sampleDay(-9), ratings: [5, 5, 4, 2, 4, 5, 4],
        assessedBy: personAt(2), alternativeAvailable: 'No', downtimeHours: 48, financialLoss: 420000,
        justification: 'Chiller now also serves the new process area; there is no standby chiller on that loop.',
        failureConsequences: 'Loss of cooling to the process area and offices; equipment shutdown within 40 minutes.',
        decisions: [['Approved', personAt(1), sampleDay(-7), 'Ratings agree with the new load study.']],
      },
      {
        tag: tagOf('gen'), status: 'PendingApproval', trigger: 'Periodic review due', date: sampleDay(-4), ratings: [5, 5, 4, 2, 4, 5, 4],
        assessedBy: personAt(3), alternativeAvailable: 'No', downtimeHours: 12, financialLoss: 216000,
        justification: '', failureConsequences: 'Loss of standby power during a mains outage; critical loads drop once UPS batteries are exhausted.',
        decisions: [],
      },
      {
        tag: tagOf('flt'), status: 'Submitted', trigger: 'Loss of redundancy / standby', date: sampleDay(-2), ratings: [3, 4, 3, 1, 2, 3, 3],
        assessedBy: personAt(5), alternativeAvailable: 'Yes', downtimeHours: 4, financialLoss: 6000,
        justification: 'A second electric forklift is now available in the same hall as an alternative.',
        failureConsequences: 'Slower loading of outbound orders until the second forklift is moved over.',
        decisions: [],
      },
      {
        tag: tagOf('cdm'), status: 'Draft', trigger: 'Periodic review due', date: sampleDay(-8), ratings: [2, 3, 2, 1, 3, 3, 2],
        assessedBy: personAt(7), alternativeAvailable: 'No', downtimeHours: 8, financialLoss: 2000,
        justification: '', failureConsequences: 'Blind spot in the camera coverage.',
        decisions: [],
      },
      {
        tag: tagOf('pjk'), status: 'Rejected', trigger: 'Major process or service change', date: sampleDay(-26), ratings: [3, 3, 3, 1, 2, 3, 3],
        assessedBy: personAt(5), alternativeAvailable: 'Yes', downtimeHours: 2, financialLoss: 3000,
        justification: 'Pallet jack now used for the second shift.',
        failureConsequences: 'Pallets moved manually until a spare is available.',
        decisions: [['Rejected', personAt(1), sampleDay(-23), 'Ratings are not supported by evidence; the forklift can cover the second shift.']],
      },
    ].filter((x) => x.tag) as OpenAssessmentSeed[],
  [] as OpenAssessmentSeed[],
);
