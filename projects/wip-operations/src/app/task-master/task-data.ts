import { TaskRecord } from './task.model';
import { rd } from '../shared/wip-dates';
import { mockOnly } from 'shared-ui';

/** Static demo data until the task API is wired up. */
const task = (t: Partial<TaskRecord> & Pick<TaskRecord, 'code' | 'name' | 'category' | 'taskType' | 'assetType' | 'estHours' | 'skill' | 'criticality' | 'status'>): TaskRecord => ({
  description: '', tags: [], frequency: 'As per Schedule', teamSize: 1, requiresDowntime: false, captureOutput: false, requirePhoto: false, requireApproval: false,
  checklistTemplate: '', referenceDoc: '', workAid: '', slaHours: 0, escalation1: '+15 mins to Team Lead', escalation2: '+30 mins to Operations Manager',
  instructions: [], ppe: [], permitRequired: false, updatedOn: rd('2026-11-20'), updatedBy: 'Demo Admin', ...t,
});

export const TASKS: TaskRecord[] = mockOnly(() => [
  task({ code: 'TSK-001', name: 'Clean & Inspect', category: 'Maintenance', taskType: 'Regular', assetType: 'Production Machine', estHours: 0.5, skill: 'Technician', criticality: 'Medium', status: 'Active',
    description: 'Clean the machine and visually inspect for wear or damage.', tags: ['Cleaning'], slaHours: 1, instructions: ['Isolate power', 'Clean surfaces', 'Inspect for wear'], ppe: ['Gloves'] }),
  task({ code: 'TSK-002', name: 'Lubrication Service', category: 'Maintenance', taskType: 'Preventive', assetType: 'Conveyor / Motor', estHours: 0.75, skill: 'Technician', criticality: 'Low', status: 'Active',
    description: 'Lubricate bearings and moving parts as per schedule.', tags: ['Lubrication', 'PM'], slaHours: 1, instructions: ['Locate grease points', 'Apply lubricant', 'Wipe excess'], ppe: ['Gloves', 'Safety glasses'] }),
  task({ code: 'TSK-003', name: 'Calibration Check', category: 'Inspection', taskType: 'Compliance', assetType: 'Measuring Equipment', estHours: 1, skill: 'Instrument Technician', criticality: 'High', status: 'Active',
    description: 'Perform calibration check, verify accuracy within acceptable range and record results with calibration certificate.', tags: ['Calibration', 'Compliance', 'QA'],
    requiresDowntime: true, captureOutput: true, requirePhoto: true, checklistTemplate: 'Calibration Checklist (CHK-017)', referenceDoc: 'Calibration_SOP_v2.1.pdf', workAid: 'Calibration_Guide.pdf',
    slaHours: 1.5, instructions: ['Warm up equipment', 'Apply reference standard', 'Record readings', 'Attach certificate'], ppe: ['Gloves'] }),
  task({ code: 'TSK-004', name: 'Replace Wear Parts', category: 'Repair', taskType: 'Breakdown', assetType: 'Packaging Machine', estHours: 2, skill: 'Maintenance Tech', criticality: 'High', status: 'Active',
    description: 'Replace worn parts after a breakdown.', tags: ['Repair'], requiresDowntime: true, requireApproval: true, permitRequired: true, slaHours: 3, ppe: ['Gloves', 'Safety shoes'] }),
  task({ code: 'TSK-005', name: 'Functional Test', category: 'QA / QC', taskType: 'Verification', assetType: 'Any Asset', estHours: 0.5, skill: 'QC Inspector', criticality: 'Medium', status: 'Draft',
    description: 'Verify the asset works as intended after service.', tags: ['QA'], captureOutput: true, slaHours: 1 }),
], []);
