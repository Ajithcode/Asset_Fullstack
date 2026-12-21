import { SAMPLE_STAFF, mockOnly, sampleDay } from 'shared-ui';
import { PersonStatus, demoPhone, slugEmail } from './people.legacy';
import { SkillLevel, TechnicianRecord } from '../../../people/technician/technician.model';

/* DEMO MODE: the technicians among the sample staff. Teams hold their members. */

export const SKILL_LEVELS: SkillLevel[] = ['Beginner', 'Intermediate', 'Advanced', 'Expert'];

// [id, name, primary skill, status]
type Seed = [string, string, string, PersonStatus];
const TECH_SKILL: Record<string, string> = { Maintenance: 'Mechanical', Facilities: 'Plumbing', Operations: 'Mechanical', 'IT Support': 'IT/Network', Safety: 'Safety', Quality: 'Instrumentation' };
const SEEDS: Seed[] = mockOnly(
  () => SAMPLE_STAFF.filter((p) => /Technician|Engineer|Inspector|Planner/.test(p.designation) || p.department === 'Maintenance').map((p, i): Seed => [`TECH${String(i + 1).padStart(3, '0')}`, p.name, p.skills[0] === 'Communication' ? (TECH_SKILL[p.department] ?? 'Mechanical') : p.skills[0], i === 6 ? 'On Leave' : i === 3 ? 'On Duty' : 'Active']),
  [] as Seed[],
);

const SKILLS = ['Electrical', 'Mechanical', 'HVAC', 'Plumbing', 'Instrumentation', 'IT/Network', 'Civil', 'Refrigeration', 'Generator Maintenance', 'Fire Protection', 'Hydraulics'];

function build(i: number, [id, name, primarySkill, status]: Seed): TechnicianRecord {
  const contractor = i % 7 === 5;
  return {
    id,
    name,
    photo: null,
    primarySkill,
    email: slugEmail(name),
    phone: demoPhone(i + 301),
    status,
    skillLevel: SKILL_LEVELS[(i * 3 + 2) % SKILL_LEVELS.length],
    secondarySkills: [SKILLS[(i + 3) % SKILLS.length]].filter((s) => s !== primarySkill),
    certifications: primarySkill === 'Electrical' || primarySkill === 'Safety' ? [{ name: `${primarySkill} Licence`, expiry: sampleDay(250 + i) }] : [],
    employeeId: '',
    source: contractor ? 'Contractor' : 'In-house',
    employmentType: contractor ? 'Contract' : 'Permanent',
    joiningDate: new Date(Date.UTC(2017, 2, 1) + ((i * 131) % 3000) * 86400000).toISOString().slice(0, 10),
    hourlyRate: contractor ? 450 + (i % 5) * 50 : null,
    emergencyName: `${name.split(' ')[0]}'s family`,
    emergencyPhone: demoPhone(i + 801),
    address: `Staff accommodation ${1 + (i % 6)}, Pune`,
    availableForDispatch: status === 'Active' || status === 'On Duty',
    mobileAppAccess: true,
    maxOpenWorkOrders: 5 + (i % 4),
    createdOn: new Date(Date.UTC(2023, 5, 1) + i * 86400000).toISOString().slice(0, 16),
    updatedOn: new Date(Date.UTC(2026, 0, 10) + (i % 120) * 86400000).toISOString().slice(0, 16)
  };
}

export function initialTechnicians(): TechnicianRecord[] {
  return SEEDS.map((seed, i) => build(i, seed));
}

export function blankTechnician(id: string): TechnicianRecord {
  return {
    ...build(0, [id, '', '', 'Active']),
    email: '',
    phone: '',
    secondarySkills: [],
    certifications: [],
    emergencyName: '',
    emergencyPhone: '',
    address: '',
    joiningDate: new Date().toISOString().slice(0, 10),
    createdOn: '',
    updatedOn: ''
  };
}
