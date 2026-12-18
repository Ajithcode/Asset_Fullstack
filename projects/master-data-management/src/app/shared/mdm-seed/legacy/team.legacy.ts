import { TeamRecord, TeamStatus } from '../../../people/team/team.model';
import { initialEmployees } from './employee.legacy';
import { initialTechnicians } from './technician.legacy';

/*
 * DEMO MODE: 8 teams over the sample staff. Members are employee (EMP001..) and technician (TECH001..) IDs.
 */

// [code, name, department, leader, members, status, preset members, shift]
type Seed = [string, string, string, string, number, TeamStatus, string[], string];
const SEEDS: Seed[] = [
  ['TM-MEC', 'Mechanical Team', 'Maintenance', 'TECH001', 4, 'Active', ['TECH002'], 'SH-MOR'],
  ['TM-ELC', 'Electrical Team', 'Maintenance', 'TECH003', 3, 'Active', [], 'SH-ROT'],
  ['TM-HVC', 'HVAC Team', 'Facilities', 'TECH004', 3, 'Active', [], 'SH-MOR'],
  ['TM-INS', 'Inspection Team', 'Quality', 'EMP005', 2, 'Active', [], 'SH-MOR'],
  ['TM-IT', 'IT Support', 'IT Department', 'EMP007', 2, 'Active', [], 'SH-MOR'],
  ['TM-HSE', 'HSE Team', 'Safety', 'EMP009', 3, 'Active', [], 'SH-OC'],
  ['TM-WH', 'Warehouse Team', 'Stores', 'EMP006', 3, 'Active', [], 'SH-EVE'],
  ['TM-OPS', 'Operations Team', 'Operations', 'EMP002', 3, 'Active', [], 'SH-MOR']
];

const id = (prefix: string, n: number) => `${prefix}${String(n).padStart(3, '0')}`;

export function initialTeams(): TeamRecord[] {
  const techCount = initialTechnicians().length;
  const empCount = initialEmployees().length;
  // Technicians and employees not named above are handed out in order, each to one team
  let nextTech = 6;
  let nextEmp = 11;
  return SEEDS.map(([code, name, department, leader, size, status, preset, shiftCode], i) => {
    const members = [...new Set([leader, ...preset].filter(Boolean))];
    // Technical teams take technicians first; the rest take employees
    const technical = !['IT Department', 'Safety', 'HSE', 'Stores', 'Quality'].includes(department);
    while (members.length < size && (nextTech <= techCount || nextEmp <= empCount)) {
      members.push(technical && nextTech <= techCount ? id('TECH', nextTech++) : nextEmp <= empCount ? id('EMP', nextEmp++) : id('TECH', nextTech++));
    }
    return {
      code,
      name,
      department,
      leaderId: leader || members[0],
      description: `${name} handles ${department.toLowerCase()} work orders and inspections.`,
      status,
      members,
      shiftCode,
      responsibilities: ['Preventive maintenance', 'Breakdown response', 'Inspections'].slice(0, 2 + (i % 2)),
      notifyLeader: true,
      autoAssign: i % 3 !== 2,
      createdOn: new Date(Date.now() - (120 - i * 3) * 86400000).toISOString().slice(0, 16),
      updatedOn: new Date(Date.now() - (30 - i * 2) * 86400000).toISOString().slice(0, 16)
    };
  });
}

export function blankTeam(): TeamRecord {
  return {
    code: '',
    name: '',
    department: '',
    leaderId: '',
    description: '',
    status: 'Active',
    members: [],
    shiftCode: '',
    responsibilities: [],
    notifyLeader: true,
    autoAssign: false,
    createdOn: '',
    updatedOn: ''
  };
}
