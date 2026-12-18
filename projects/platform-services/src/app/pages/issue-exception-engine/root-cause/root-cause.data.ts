import { FishboneKey, RcaStatus } from '../iee-data';

/** Design headline figures minus what the seeded RCAs contribute */
export const RCA_KPI_BASE = { total: 307, completed: 182, inProgress: 75, awaiting: 24 };
export const RECURRENCE_PREVENTED = '92.6%';
export const AVG_RCA_CLOSURE = '3.8 days';

export type RcaTab = 'analysis' | 'whys' | 'factors' | 'actions';
export const RCA_TABS: { key: RcaTab; label: string }[] = [
  { key: 'analysis', label: 'RCA Analysis' },
  { key: 'whys', label: '5 Whys' },
  { key: 'factors', label: 'Contributing Factors' },
  { key: 'actions', label: 'Corrective & Preventive Actions' }
];

/** Fishbone layout: three bones above the spine, three below */
export const FISHBONE_TOP: FishboneKey[] = ['Man (People)', 'Machine', 'Method'];
export const FISHBONE_BOTTOM: FishboneKey[] = ['Material', 'Measurement', 'Environment'];

export interface NewRcaForm {
  ref: string;
  owner: string;
  status: RcaStatus;
  rootCause: string;
}

export const EMPTY_RCA: NewRcaForm = { ref: '', owner: '', status: 'In Progress', rootCause: '' };
export const RCA_PAGE_SIZE = 5;
