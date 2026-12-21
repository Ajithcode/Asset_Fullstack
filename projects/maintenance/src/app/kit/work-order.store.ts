import { sampleStamp, sampleShort } from 'shared-ui';
import { Injectable, computed, signal } from '@angular/core';

/**
 * Work order WO-0004 (Chiller – Preventive Service), shared by the Work Order sub pages
 * (Tasks / Checklist, Labor / Cost, Closure / Approval) so a change on one page shows on the others.
 */

export type ChecklistStatus = 'Completed' | 'In Progress' | 'Pending';

export interface ChecklistItem {
  no: number;
  title: string;
  instruction: string;
  required: boolean;
  status: ChecklistStatus;
  notes: string;
  attachments: number;
  signedBy: string;
  signedAt: string;
}

export interface LaborEntry {
  id: string;
  name: string;
  empId: string;
  role: string;
  date: string;
  start: string;
  end: string;
  rate: number;
}

export interface OtherCost {
  id: string;
  item: string;
  category: string;
  description: string;
  qty: number;
  unitCost: number;
}

export interface WorkOrderHeader {
  no: string;
  title: string;
  asset: string;
  assetName: string;
  type: string;
  priority: string;
  plannedStart: string;
  dueDate: string;
  actualCompletion: string;
  assignedTo: string;
  technician: string;
  sla: string;
  location: string;
}

/** Hours between two "HH:MM" times on the same day */
export function laborHours(e: Pick<LaborEntry, 'start' | 'end'>): number {
  const mins = (t: string) => {
    const [h, m] = t.split(':').map(Number);
    return (h || 0) * 60 + (m || 0);
  };
  return Math.max(0, mins(e.end) - mins(e.start)) / 60;
}

export function laborCost(e: LaborEntry): number {
  return Math.round(laborHours(e) * e.rate * 100) / 100;
}

export function otherCostTotal(c: OtherCost): number {
  return Math.round(c.qty * c.unitCost * 100) / 100;
}

const sign = (at: string) => ({ signedBy: 'Rohan Desai', signedAt: at });

@Injectable({ providedIn: 'root' })
export class WorkOrderStore {
  readonly header: WorkOrderHeader = {
    no: 'WO-0004',
    title: 'Chiller – Preventive Service',
    asset: 'AST-0004',
    assetName: 'HVAC Chiller 120 TR',
    type: 'Preventive Maintenance',
    priority: 'High',
    plannedStart: sampleStamp(0, '09:00'),
    dueDate: sampleStamp(1, '18:00'),
    actualCompletion: sampleStamp(0, '16:30'),
    assignedTo: 'HVAC Maintenance',
    technician: 'Rohan Desai',
    sla: '24 Hours',
    location: 'Riverside Plant › Production Block 1 › Zone A'
  };

  /** 'In Progress' until the closure is approved and archived */
  readonly status = signal<'In Progress' | 'Completed' | 'Closed'>('In Progress');

  readonly checklist = signal<ChecklistItem[]>([
    { no: 1, title: 'Site Safety & LOTO', instruction: 'Verify isolation (electrical & chilled water) and apply LOTO.', required: true, status: 'Completed', notes: 'LOTO applied, area made safe.', attachments: 1, ...sign(sampleShort(-1, '09:35')) },
    { no: 2, title: 'Visual Inspection', instruction: 'Check for abnormal noise, vibration, leakages.', required: true, status: 'Completed', notes: 'No abnormality found.', attachments: 2, ...sign(sampleShort(-1, '09:50')) },
    { no: 3, title: 'Clean Condenser Coils', instruction: 'Clean condenser coils and remove debris.', required: true, status: 'Completed', notes: 'Coils cleaned and fin combed.', attachments: 1, ...sign(sampleShort(-1, '10:20')) },
    { no: 4, title: 'Check Refrigerant Pressure', instruction: 'Measure and record suction & discharge pressure.', required: true, status: 'Completed', notes: 'Suction: 4.8 bar, Discharge: 15.2 bar.', attachments: 0, ...sign(sampleShort(-1, '10:35')) },
    { no: 5, title: 'Inspect Electrical Connections', instruction: 'Check terminals, contactors and tighten if required.', required: false, status: 'Completed', notes: 'Connections OK, no signs of heating.', attachments: 1, ...sign(sampleShort(-1, '11:00')) },
    { no: 6, title: 'Check & Clean Filters', instruction: 'Inspect and clean air/water filters, replace if required.', required: true, status: 'Completed', notes: 'Filters cleaned, no replacement needed.', attachments: 1, ...sign(sampleShort(-1, '11:20')) },
    { no: 7, title: 'Verify Operating Parameters', instruction: 'Record running current, voltage, temperature.', required: true, status: 'Completed', notes: 'Current: 86 A, Voltage: 400 V, Temp: 7.0 °C.', attachments: 0, ...sign(sampleShort(-1, '11:30')) },
    { no: 8, title: 'Lubricate Moving Parts', instruction: 'Lubricate bearings, pumps and moving components.', required: false, status: 'In Progress', notes: 'Lubricating pump bearings.', attachments: 0, signedBy: '', signedAt: '' },
    { no: 9, title: 'Operational Test', instruction: 'Run chiller and verify performance and alarms.', required: true, status: 'Pending', notes: '', attachments: 0, signedBy: '', signedAt: '' },
    { no: 10, title: 'Final Inspection & Sign-Off', instruction: 'Overall check, update readings and close checklist.', required: true, status: 'Pending', notes: '', attachments: 0, signedBy: '', signedAt: '' }
  ]);

  readonly labor = signal<LaborEntry[]>([
    { id: 'L1', name: 'Rohan Desai', empId: 'EMP-0145', role: 'HVAC Technician', date: sampleStamp(0), start: '09:00', end: '13:00', rate: 150 },
    { id: 'L2', name: 'Kabir Shah', empId: 'EMP-0188', role: 'Mechanical Technician', date: sampleStamp(0), start: '09:00', end: '13:00', rate: 120 },
    { id: 'L3', name: 'Aarav Mehta', empId: 'EMP-0210', role: 'Assistant Technician', date: sampleStamp(0), start: '09:00', end: '13:00', rate: 80 }
  ]);

  readonly otherCosts = signal<OtherCost[]>([
    { id: 'O1', item: 'Transportation', category: 'Service Cost', description: 'Site visit and mobilization', qty: 1, unitCost: 200 },
    { id: 'O2', item: 'Crane / Lifting', category: 'Equipment Rental', description: 'Lifting support for chiller panel', qty: 1, unitCost: 750 },
    { id: 'O3', item: 'Consumables', category: 'Consumables', description: 'Cleaning chemicals, gasket, sealant, etc.', qty: 1, unitCost: 150 }
  ]);

  /** Spare parts / materials issued to this work order (INR) */
  readonly materialsCost = signal(2_350);
  /** Planned cost at the time the work order was scheduled (INR) */
  readonly estimatedCost = signal(4_850);

  readonly laborTotal = computed(() => this.labor().reduce((t, e) => t + laborCost(e), 0));
  readonly laborHoursTotal = computed(() => this.labor().reduce((t, e) => t + laborHours(e), 0));
  readonly otherTotal = computed(() => this.otherCosts().reduce((t, c) => t + otherCostTotal(c), 0));
  readonly actualCost = computed(() => this.laborTotal() + this.materialsCost() + this.otherTotal());

  readonly taskCounts = computed(() => {
    const items = this.checklist();
    return {
      total: items.length,
      completed: items.filter((i) => i.status === 'Completed').length,
      inProgress: items.filter((i) => i.status === 'In Progress').length,
      pending: items.filter((i) => i.status === 'Pending').length,
      requiredOpen: items.filter((i) => i.required && i.status !== 'Completed').length
    };
  });
}
