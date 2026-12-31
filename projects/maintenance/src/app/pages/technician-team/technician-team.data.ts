import { SAMPLE_MNT_TECHS, SAMPLE_MNT_TEAM_LEADS, SAMPLE_WORK_ORDERS, mockOnly, sampleDay, type SampleTeamKey } from 'shared-ui';

/** Seed data for the Technician & Team Management screen (figures from the design). */

export type Availability = 'On Assignment' | 'Available' | 'On Leave';

export interface Technician {
  id: string;
  name: string;
  /** Short team name, e.g. "HVAC" (team "HVAC Team") */
  team: string;
  /** Skill codes shown in the list, e.g. "HVAC, CH" */
  skillCodes: string;
  skills: string[];
  certifications: string[];
  availability: Availability;
  nextAvailable: string;
  /** Site the technician is based at (one of the three sample sites). */
  siteName?: string;
  /** Maintenance service id (api mode). */
  apiId?: string;
  /** Work order codes assigned to the technician (api mode, `assignedTasks`). */
  assignedTasks?: string[];
}

export interface Team {
  name: string;
  /** Matches Technician.team */
  key: string;
  specialization: string;
  lead: string;
}

export interface Assignment {
  techId: string;
  /** ISO date yyyy-mm-dd */
  date: string;
  wo: string;
  task: string;
}

/** Today and the schedule week (two days back, five ahead); all relative to the current date */
export const TODAY_ISO = sampleDay(0);
export const WEEK_START_ISO = sampleDay(-2);
/** Technicians on "My Schedule" (the signed-in supervisor's crew) */
export const MY_CREW = ['TECH-001', 'TECH-002', 'TECH-003'];
export const AVAILABILITIES: Availability[] = ['On Assignment', 'Available', 'On Leave'];

const OPEN_WOS = SAMPLE_WORK_ORDERS.filter((w) => w.status !== 'Completed');
const DONE_WOS = SAMPLE_WORK_ORDERS.filter((w) => w.status === 'Completed');
const ON_TIME = DONE_WOS.length ? Math.round((DONE_WOS.filter((w) => w.completed && w.completed <= w.due).length / DONE_WOS.length) * 100) : 0;
export const INSIGHTS = mockOnly(
  () => [
    `Avg. Workload: ${(OPEN_WOS.length / SAMPLE_MNT_TECHS.length / 5).toFixed(1)} WOs / Technician / Day`,
    `On-time Completion: ${ON_TIME}%`,
    `Resource Utilization: ${Math.round((new Set(OPEN_WOS.map((w) => w.assignee)).size / SAMPLE_MNT_TECHS.length) * 100)}%`,
  ],
  [] as string[],
);

const TEAM_PROFILE: Record<string, { skills: string[]; certifications: string[] }> = {
  HVAC: { skills: ['HVAC', 'Chiller', 'AHU', 'BMS'], certifications: ['HVAC License', 'Work at Height', 'HSE'] },
  Electrical: { skills: ['LV/MV', 'PLC', 'Generators', 'UPS'], certifications: ['Electrical Contractor License', 'LOTO', 'HSE'] },
  Mechanical: { skills: ['Pumps', 'Motors', 'Alignment', 'Valves'], certifications: ['Vibration Analysis L1', 'Confined Space', 'HSE'] },
  Building: { skills: ['MEP', 'Civil', 'Plumbing', 'FM'], certifications: ['Work at Height', 'Scaffolding', 'HSE'] },
  Emergency: { skills: ['HVAC', 'Electrical', 'Fire Alarm', 'First Response'], certifications: ['First Aid', 'Fire Warden', 'HSE'] },
  Utilities: { skills: ['Water Treatment', 'Gas Systems', 'Pumps', 'Valves'], certifications: ['Gas Safety', 'Confined Space', 'HSE'] }
};

export function teamProfile(team: string): { skills: string[]; certifications: string[] } {
  return TEAM_PROFILE[team] ?? { skills: [], certifications: [] };
}

function leaveBack(): string {
  return new Date(sampleDay(5) + 'T00:00:00').toLocaleDateString('en-GB', { weekday: 'short', day: '2-digit', month: 'short', year: 'numeric' });
}

const NEXT_AVAILABLE: Record<Availability, string> = { 'On Assignment': 'Today, 16:00', Available: 'Now', 'On Leave': leaveBack() };

export function defaultNextAvailable(a: Availability): string {
  return NEXT_AVAILABLE[a];
}

const ASSIGNEES = new Set(OPEN_WOS.filter((w) => w.status === 'In Progress').map((w) => w.assignee));

function availabilityOf(name: string, i: number): Availability {
  if (ASSIGNEES.has(name)) return 'On Assignment';
  return i % 7 === 6 ? 'On Leave' : i % 3 === 0 ? 'On Assignment' : 'Available';
}

export const TECHNICIANS: Technician[] = mockOnly<Technician[]>(
  () => SAMPLE_MNT_TECHS.map((t, i) => {
    const availability = availabilityOf(t.name, i);
    return {
      id: `TECH-${String(i + 1).padStart(3, '0')}`,
      name: t.name,
      team: t.team,
      skillCodes: t.skillCodes,
      ...teamProfile(t.team),
      availability,
      nextAvailable: defaultNextAvailable(availability),
      siteName: t.siteName,
    };
  }),
  [] as Technician[],
);

const TEAM_INFO: { key: SampleTeamKey; specialization: string }[] = [
  { key: 'HVAC', specialization: 'Chillers, AHU, HVAC' },
  { key: 'Electrical', specialization: 'Power, Control, LV/MV' },
  { key: 'Mechanical', specialization: 'Pumps, Motors, Utilities' },
  { key: 'Building', specialization: 'Civil, Plumbing, FM' },
  { key: 'Emergency', specialization: 'Critical, 24×7 Response' },
  { key: 'Utilities', specialization: 'Water, Gas, Pumps' },
];

export const TEAMS: Team[] = mockOnly(
  () => TEAM_INFO.map((t) => ({ name: `${t.key} Team`, key: t.key, specialization: t.specialization, lead: SAMPLE_MNT_TEAM_LEADS[t.key] })),
  [] as Team[],
);

/** Open work orders on the schedule week: each lands on its due day, or on a day this week when the due date is outside it. */
export const ASSIGNMENTS: Assignment[] = mockOnly(
  () => {
    const days = Array.from({ length: 7 }, (_, i) => sampleDay(i - 2));
    const out: Assignment[] = [];
    const taken = new Set<string>();
    for (const w of OPEN_WOS) {
      const idx = SAMPLE_MNT_TECHS.findIndex((t) => t.name === w.assignee);
      if (idx < 0) continue;
      const techId = `TECH-${String(idx + 1).padStart(3, '0')}`;
      let day = days.includes(w.due) ? w.due : days[(Number(w.code.slice(3)) + 1) % 7];
      for (let k = 0; k < 7 && taken.has(`${techId}|${day}`); k++) day = days[(days.indexOf(day) + 1) % 7];
      if (taken.has(`${techId}|${day}`)) continue;
      taken.add(`${techId}|${day}`);
      out.push({ techId, date: day, wo: w.code, task: w.title.split(' - ')[0] });
    }
    return out;
  },
  [] as Assignment[],
);
