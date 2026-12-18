import { mockOnly, sampleDay } from 'shared-ui';
/** Seed data for the Labor / Cost page of a dataset work order (labor and other costs live in WorkOrderStore). */

export type WoStatus = 'In Progress' | 'Completed' | 'Closed';

export const WO_STATUSES: WoStatus[] = ['In Progress', 'Completed', 'Closed'];

export const COST_CATEGORIES = ['Service Cost', 'Equipment Rental', 'Consumables', 'Subcontractor', 'Permit / Fees', 'Other'];

export const LABOR_ROLES = ['HVAC Technician', 'Mechanical Technician', 'Electrical Technician', 'Assistant Technician', 'Supervisor'];

/** Technicians that can be picked in the Add Labor drawer (name → employee id, default role and rate) */
export const TECHNICIAN_DIRECTORY: { name: string; empId: string; role: string; rate: number }[] = mockOnly(() => [
  { name: 'Rohan Desai', empId: 'EMP-0145', role: 'HVAC Technician', rate: 3500 },
  { name: 'Kabir Shah', empId: 'EMP-0188', role: 'Mechanical Technician', rate: 2800 },
  { name: 'Aditya Nair', empId: 'EMP-0210', role: 'Assistant Technician', rate: 1800 },
  { name: 'Kavya Menon', empId: 'EMP-0231', role: 'Electrical Technician', rate: 3000 },
  { name: 'Isha Verma', empId: 'EMP-0257', role: 'Supervisor', rate: 4000 }
], [] as { name: string; empId: string; role: string; rate: number }[]);

export const LABOR_DATE = new Date(sampleDay(0) + 'T00:00:00').toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
const at = (offset: number, time?: string) => `${new Date(sampleDay(offset) + 'T00:00:00').toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' })}${time ? ', ' + time : ''}`;

export interface WoEvent {
  label: string;
  by: string;
  time: string;
}

export const COST_HISTORY: WoEvent[] = mockOnly(() => [
  { label: 'Work order created from PM schedule (estimate INR 1,05,000.00)', by: 'System', time: at(-7, '08:00') },
  { label: 'Assigned to HVAC Maintenance', by: 'Isha Verma', time: at(-7, '08:15') },
  { label: 'Spare parts issued (INR 51,000.00)', by: 'Stores', time: at(-1, '08:40') },
  { label: 'Labor entries recorded for 3 technicians', by: 'Rohan Desai', time: at(0, '13:10') },
  { label: 'Other costs added: transportation, crane, consumables', by: 'Isha Verma', time: at(0, '14:00') }
], [] as WoEvent[]);

export interface WoAttachment {
  name: string;
  type: string;
  size: string;
  by: string;
  date: string;
}

export const COST_ATTACHMENTS: WoAttachment[] = mockOnly(() => [
  { name: 'Crane-rental-invoice-INV-7781.pdf', type: 'Invoice', size: '312 KB', by: 'Isha Verma', date: at(0) },
  { name: 'Timesheet-HVAC.xlsx', type: 'Timesheet', size: '48 KB', by: 'Rohan Desai', date: at(0) },
  { name: 'Consumables-receipt.jpg', type: 'Receipt', size: '1.2 MB', by: 'Aditya Nair', date: at(0) }
], [] as WoAttachment[]);
