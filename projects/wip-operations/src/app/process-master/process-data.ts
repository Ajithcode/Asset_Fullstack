import { ProcessRecord, StageRecord, StageType } from './process.model';

/** Static demo data until the process API is wired up; shared by Process Master and Process Stage / Routing. */
const proc = (p: Partial<ProcessRecord> & Pick<ProcessRecord, 'code' | 'name' | 'category' | 'operationType' | 'estHours' | 'slaHours' | 'version' | 'status'>): ProcessRecord => ({
  assetType: 'Any Asset', description: '', priority: 'Medium', recurrence: 'Non-Recurring', stageBased: true, enforceTasks: true, autoCreateJob: true, requireMaterial: false,
  captureOutput: true, requireQc: false, applicability: { Manufacturing: true, Assembly: false, Testing: false, Packaging: false, Other: false }, tags: [], totalTasks: 0, approvalLevels: 1, ...p,
});

export const PROCESSES: ProcessRecord[] = [
  proc({ code: 'PRC-001', name: 'Asset Commissioning', category: 'Infrastructure', operationType: 'Setup', estHours: 8, slaHours: 10, version: 'v2.1', status: 'Active', totalTasks: 14, tags: ['Commissioning'], description: 'Commission a new asset from receipt to handover.' }),
  proc({ code: 'PRC-002', name: 'Preventive Maintenance (PM)', category: 'Maintenance', operationType: 'Maintenance', estHours: 4, slaHours: 6, version: 'v3.0', status: 'Active', totalTasks: 10, tags: ['PM', 'Maintenance'], recurrence: 'Monthly', description: 'Scheduled preventive maintenance routine.' }),
  proc({
    code: 'PRC-003', name: 'Production Work Order', category: 'Production', operationType: 'Operation', estHours: 6, slaHours: 8, version: 'v1.5', status: 'Active', totalTasks: 18,
    tags: ['Production', 'WIP', 'Work Order'], requireMaterial: false, requireQc: false, description: 'Standard process to execute production work orders from planning to completion with quality checks, material consumption and output recording.',
    applicability: { Manufacturing: true, Assembly: true, Testing: false, Packaging: false, Other: false },
  }),
  proc({ code: 'PRC-004', name: 'Inspection & Quality Check', category: 'Quality', operationType: 'Inspection', estHours: 3, slaHours: 4, version: 'v1.2', status: 'Active', totalTasks: 8, requireQc: true, tags: ['QC'], description: 'Inspect output against the quality checklist.' }),
  proc({ code: 'PRC-005', name: 'Asset Disposal', category: 'Lifecycle', operationType: 'Disposal', estHours: 2, slaHours: 4, version: 'v1.0', status: 'Draft', totalTasks: 5, tags: ['Disposal'], description: 'Retire and dispose of an asset.' }),
];

const stage = (processCode: string, n: number, name: string, type: StageType, duration: string, entry: string, exit: string, next: string, mode: StageRecord['routingMode'], extra: Partial<StageRecord> = {}): StageRecord => ({
  processCode, no: `STG-0${n}`, name, type, sequence: n, duration, entry, exit, nextStage: next, routingMode: mode, routingNote: '', status: 'Active', ownerRole: 'Operations Team',
  description: '', tags: [], entryCriteria: [entry], exitCriteria: [exit], slaTarget: duration.replace(':', ':') + ' hrs', escalation1: '+15 mins to Team Lead', escalation2: '+30 mins to Operations Manager', ...extra,
});

export const STAGES: StageRecord[] = [
  stage('PRC-003', 1, 'Plan & Prepare', 'Activity', '01:00', 'Job Approved', 'Plan Completed', 'STG-02', 'Automatic', { ownerRole: 'Planner' }),
  stage('PRC-003', 2, 'Execute Work', 'Operation', '04:00', 'Plan Completed', 'Work Completed', 'STG-03', 'Conditional', { ownerRole: 'Production Team' }),
  stage('PRC-003', 3, 'Quality Check', 'Inspection', '01:00', 'Work Completed', 'QC Passed', 'STG-04', 'Conditional', {
    ownerRole: 'QC Team', tags: ['QC', 'Inspection', 'Production'], routingNote: 'If Pass',
    description: 'Perform quality inspection and validation as per defined checklist. Ensure compliance with quality standards before proceeding.',
    entryCriteria: ['Work Execution Completed', 'All mandatory tasks marked as Done'], exitCriteria: ['QC Checklist Completed', 'Inspection Result = Pass', 'Mandatory attachments (if any) uploaded'],
    escalation1: '+15 mins to QC Lead',
  }),
  stage('PRC-003', 4, 'Record Output', 'Recording', '00:30', 'QC Passed', 'Output Recorded', 'STG-05', 'Automatic', { ownerRole: 'Production Team' }),
  stage('PRC-003', 5, 'Complete', 'Closure', '00:15', 'Output Recorded', 'Job Closed', '', 'Automatic', { ownerRole: 'Supervisor' }),
  ...['PRC-001', 'PRC-002', 'PRC-004', 'PRC-005'].flatMap((c) => [
    stage(c, 1, 'Plan & Prepare', 'Activity', '01:00', 'Request Approved', 'Plan Completed', 'STG-02', 'Automatic'),
    stage(c, 2, 'Execute', 'Operation', '02:00', 'Plan Completed', 'Work Completed', 'STG-03', 'Automatic'),
    stage(c, 3, 'Complete', 'Closure', '00:15', 'Work Completed', 'Closed', '', 'Automatic'),
  ]),
];
