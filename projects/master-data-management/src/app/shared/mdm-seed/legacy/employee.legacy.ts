import { SAMPLE_STAFF, mockOnly, sampleDay } from 'shared-ui';
import { demoPhone, slugEmail } from './people.legacy';
import { EmployeeRecord, EmployeeStatus } from '../../../people/employee/employee.model';

/* DEMO MODE: the sample staff (SAMPLE_STAFF = SAMPLE_PEOPLE + fictional Indian technicians / operators); empty in api mode. */

export const NATIONALITIES = ['India', 'United Kingdom', 'United States', 'Sri Lanka', 'Nepal'];
const SITES = ['Riverside Plant', 'Central Warehouse', 'Tech Park Office'];

// [id, name, department, designation, status, skills]
type Seed = [string, string, string, string, EmployeeStatus, string[]];
const SEEDS: Seed[] = mockOnly(
  () => SAMPLE_STAFF.map((p, i): Seed => [`EMP${String(i + 1).padStart(3, '0')}`, p.name, p.department, p.designation, i === 7 ? 'On Leave' : i === 23 ? 'Inactive' : 'Active', p.skills]),
  [] as Seed[],
);


function stamp(day: number): string {
  return `${sampleDay(-Math.max(1, 900 - day))}T${String(8 + (day % 9)).padStart(2, '0')}:30`;
}

function build(i: number, [id, name, department, designation, status, skills]: Seed): EmployeeRecord {
  return {
    id,
    name,
    photo: null,
    department,
    designation,
    email: slugEmail(name),
    phone: demoPhone(i + 11),
    status,
    employmentType: i % 9 === 4 ? 'Contract' : 'Permanent',
    joiningDate: new Date(Date.UTC(2016, 0, 15) + ((i * 97) % 3600) * 86400000).toISOString().slice(0, 10),
    site: SAMPLE_STAFF[i]?.site ?? SITES[0],
    reportingManager: designation.includes('Technician') ? 'EMP002' : designation === 'Engineer' ? 'EMP003' : '',
    costCenter: `CC-${department.slice(0, 3).toUpperCase()}-001`,
    alternatePhone: '',
    emergencyName: `${name.split(' ')[0]}'s family`,
    emergencyPhone: demoPhone(i + 501),
    address: `${10 + (i % 80)}, MIDC Residential Colony, ${SAMPLE_STAFF[i]?.site === 'Tech Park Office' ? 'Bengaluru' : SAMPLE_STAFF[i]?.site === 'Central Warehouse' ? 'Bhiwandi' : 'Pune'}`,
    nationality: 'India',
    skills,
    certifications: skills.includes('Safety') || skills.includes('Electrical') ? [{ name: `${skills[0]} Certificate`, expiry: sampleDay(300 + i) }] : [],
    accessRole: designation === 'Supervisor' ? 'Supervisor' : designation === 'Technician' ? 'Technician' : 'Requester',
    canApprove: designation === 'Supervisor' || designation === 'Manager',
    notifyEmail: true,
    notifySms: designation === 'Technician',
    createdOn: stamp(i),
    updatedOn: stamp(600 + (i % 200))
  };
}

export function initialEmployees(): EmployeeRecord[] {
  return SEEDS.map((seed, i) => build(i, seed));
}

export function blankEmployee(id: string): EmployeeRecord {
  return {
    ...build(0, [id, '', '', '', 'Active', []]),
    email: '',
    phone: '',
    site: '',
    reportingManager: '',
    costCenter: '',
    emergencyName: '',
    emergencyPhone: '',
    address: '',
    nationality: '',
    joiningDate: new Date().toISOString().slice(0, 10),
    accessRole: 'Viewer',
    canApprove: false,
    notifySms: false,
    certifications: [],
    createdOn: '',
    updatedOn: ''
  };
}

export const EMPLOYEE_SITES = SITES;
