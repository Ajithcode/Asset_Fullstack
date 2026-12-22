import { sampleDay } from 'shared-ui';
import { CapaType, Priority } from '../iee-data';

/** Design headline figures minus what the seeded CAPAs contribute */
export const CAPA_KPI_BASE = { total: 263, open: 90, inProgress: 62, completed: 111, overdue: 17 };
export const CAPA_EFFECTIVENESS = '93.4%';
/** "Today" for overdue checks (designs are dated late Nov 2026) */
export const TODAY_ISO = sampleDay(35);

export type CapaDetailTab = 'details' | 'tasks' | 'effectiveness' | 'history';
export const CAPA_DETAIL_TABS: { key: CapaDetailTab; label: string }[] = [
  { key: 'details', label: 'Details' },
  { key: 'tasks', label: 'Actions & Tasks' },
  { key: 'effectiveness', label: 'Effectiveness' },
  { key: 'history', label: 'History' }
];

export const CAPA_WORKFLOW = [
  { label: 'Create CAPA', sub: '(from RCA)' },
  { label: 'Assign & Plan', sub: '(actions, owner, due date)' },
  { label: 'Execute', sub: '(implement fix / control)' },
  { label: 'Verify', sub: '(test & validate)' },
  { label: 'Close', sub: '(with effectiveness)' }
];

export interface CapaForm {
  type: CapaType | '';
  priority: Priority | '';
  owner: string;
  due: string;
  description: string;
}

export interface NewCapaForm extends CapaForm {
  ref: string;
  title: string;
}

export const EMPTY_CAPA: NewCapaForm = { ref: '', title: '', type: '', priority: '', owner: '', due: '', description: '' };
