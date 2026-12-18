import { Priority } from '../iee-data';

/** Design headline figures minus what the seeded lifecycle records contribute */
export const INVESTIGATION_KPI_BASE = { under: 123, inProgress: 83, awaiting: 13, rootCause: 88, closed: 71 };
export const AVG_INVESTIGATION = '4.6 hrs';

export type InvDetailTab = 'overview' | 'investigation' | 'rca' | 'actions' | 'closure';
export const INV_DETAIL_TABS: { key: InvDetailTab; label: string }[] = [
  { key: 'overview', label: 'Overview' },
  { key: 'investigation', label: 'Investigation' },
  { key: 'rca', label: 'RCA' },
  { key: 'actions', label: 'Actions' },
  { key: 'closure', label: 'Closure' }
];

export interface InvForm {
  owner: string;
  startTime: string;
  type: string;
  severity: Priority;
  currentPhase: string;
  notes: string;
}

export interface StartForm {
  ref: string;
  owner: string;
  type: string;
  severity: Priority | '';
  notes: string;
}

export const EMPTY_START: StartForm = { ref: '', owner: '', type: 'Technical', severity: '', notes: '' };

/** Evidence sources offered when adding evidence */
export const EVIDENCE_SOURCES = ['IoT Platform', 'Sensor Data', 'Mobile App', 'Asset System', 'Upload'];
