import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { SiteScopeService } from 'shared-ui';
import {
  Award, CalendarDays, ChartColumn, ChevronLeft, ChevronRight, CircleCheck, Clock, Coffee, Download, Funnel, Lightbulb, LucideAngularModule, Plus,
  Search, Trash2, Upload, User, UserRound, Users, Wrench, X
} from 'lucide-angular';
import { ChartSlice, DonutChart, Kpi, MkInsights, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, downloadCsv, initials, nextId, num } from '../../kit';
import {
  ASSIGNMENTS, AVAILABILITIES, Assignment, Availability, INSIGHTS, MY_CREW, TEAMS, TECHNICIANS, TODAY_ISO, Team, Technician, WEEK_START_ISO,
  defaultNextAvailable, teamProfile
} from './technician-team.data';

type ScheduleTab = 'my' | 'team' | 'list';

interface Day { iso: string; weekday: string; label: string; }
interface TechForm { id: string; name: string; team: string; skills: string; certifications: string; availability: Availability; }
interface TeamForm { name: string; specialization: string; lead: string; }
interface AssignForm { wo: string; task: string; }

const TECH_PAGE = 5;

function parseIso(iso: string): Date {
  const [y, m, d] = iso.split('-').map(Number);
  return new Date(y, (m || 1) - 1, d || 1);
}

function addDays(iso: string, days: number): string {
  const d = parseIso(iso);
  d.setDate(d.getDate() + days);
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

function longDate(iso: string): string {
  return parseIso(iso).toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
}

/** Minimal CSV parser (handles quoted fields) for the import */
function parseCsv(text: string): string[][] {
  return text.split(/\r?\n/).filter((l) => l.trim()).map((line) => {
    const out: string[] = [];
    let cur = '';
    let quoted = false;
    for (let i = 0; i < line.length; i++) {
      const ch = line[i];
      if (quoted && ch === '"' && line[i + 1] === '"') { cur += '"'; i++; }
      else if (ch === '"') quoted = !quoted;
      else if (ch === ',' && !quoted) { out.push(cur.trim()); cur = ''; }
      else cur += ch;
    }
    out.push(cur.trim());
    return out;
  });
}

const splitList = (s: string) => s.split(/[,;|]/).map((x) => x.trim()).filter(Boolean);

/** Stands in while the technician list is empty (api mode), so the template never reads a property of undefined. */
const NO_TECH: Technician = { id: '', name: '–', team: '', skillCodes: '', skills: [], certifications: [], availability: 'Available', nextAvailable: '–' };

@Component({
  selector: 'mnt-technician-team',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkInsights, MkToast, DonutChart],
  templateUrl: './technician-team.html',
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './technician-team.css']
})
export class TechnicianTeamPage {
  private readonly toast = inject(Toast);
  private readonly siteScope = inject(SiteScopeService);

  protected readonly icons = {
    Plus, Upload, Download, User, UserRound, Users, Search, Funnel, Wrench, Award, CalendarDays, ChevronLeft, ChevronRight, ChartColumn, Lightbulb,
    CircleCheck, X, Trash2
  };
  protected readonly pageIcon = Users;
  protected readonly crumbs = [
    { label: 'Maintenance', link: '/maintenance' },
    { label: 'Technician & Team', link: '/maintenance/technician-team' },
    { label: 'Technician & Team Management' }
  ];
  protected readonly availabilities = AVAILABILITIES;
  protected readonly insights = INSIGHTS;
  protected readonly initials = initials;
  protected readonly todayIso = TODAY_ISO;

  readonly technicians = signal<Technician[]>(TECHNICIANS.map((t) => ({ ...t })));
  readonly teams = signal<Team[]>(TEAMS.map((t) => ({ ...t })));
  readonly assignments = signal<Assignment[]>(ASSIGNMENTS.map((a) => ({ ...a })));
  readonly selectedId = signal('TECH-001');

  /** Technicians in the header's site scope */
  private readonly scoped = computed(() => this.technicians().filter((t) => this.siteScope.matches(t.siteName)));

  // ===== KPIs and workload =====
  private count(a: Availability): number {
    return this.scoped().filter((t) => t.availability === a).length;
  }

  readonly kpis = computed<Kpi[]>(() => {
    const total = this.scoped().length;
    const leave = this.count('On Leave');
    return [
      { label: 'Total Technicians', value: num(total), icon: Users, tone: 'purple' },
      { label: 'Active', value: num(total - leave), icon: CircleCheck, tone: 'green' },
      { label: 'On Assignment', value: num(this.count('On Assignment')), icon: Clock, tone: 'amber' },
      { label: 'Available', value: num(this.count('Available')), icon: Coffee, tone: 'blue' },
      { label: 'On Leave', value: num(leave), icon: Wrench, tone: 'red' }
    ];
  });

  readonly workload = computed<ChartSlice[]>(() => [
    { name: `On Assignment (${this.count('On Assignment')})`, value: this.count('On Assignment'), color: RA_COLORS.violet },
    { name: `Available (${this.count('Available')})`, value: this.count('Available'), color: RA_COLORS.green },
    { name: `On Leave (${this.count('On Leave')})`, value: this.count('On Leave'), color: '#fbbf24' }
  ]);

  // ===== Technician list =====
  readonly search = signal('');
  readonly showFilters = signal(false);
  readonly teamFilter = signal('');
  readonly availabilityFilter = signal('');
  readonly page = signal(1);

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.technicians().filter((t) =>
      (!q || `${t.id} ${t.name} ${t.team} ${t.skillCodes} ${t.skills.join(' ')}`.toLowerCase().includes(q)) &&
      (!this.teamFilter() || t.team === this.teamFilter()) &&
      (!this.availabilityFilter() || t.availability === this.availabilityFilter()) &&
      this.siteScope.matches(t.siteName));
  });
  readonly pages = computed(() => Math.max(1, Math.ceil(this.filtered().length / TECH_PAGE)));
  readonly paged = computed(() => {
    const p = Math.min(this.page(), this.pages());
    return this.filtered().slice((p - 1) * TECH_PAGE, p * TECH_PAGE);
  });
  readonly pageNumbers = computed(() => Array.from({ length: this.pages() }, (_, i) => i + 1));

  readonly selected = computed(() => this.technicians().find((t) => t.id === this.selectedId()) ?? this.technicians()[0] ?? NO_TECH);

  readonly memberCount = computed(() => {
    const counts: Record<string, number> = {};
    for (const t of this.technicians()) counts[t.team] = (counts[t.team] ?? 0) + 1;
    return counts;
  });

  statusOf(t: Technician): string {
    return t.availability === 'On Leave' ? 'On Leave' : 'Active';
  }

  members(team: Team): number {
    return this.memberCount()[team.key] ?? 0;
  }

  setPage(p: number): void {
    this.page.set(Math.min(Math.max(1, p), this.pages()));
  }

  select(id: string): void {
    this.selectedId.set(id);
  }

  /** Clicking a team filters the list and shows that team's schedule */
  pickTeam(team: Team): void {
    this.teamFilter.set(team.key);
    this.showFilters.set(true);
    this.page.set(1);
    this.scheduleTeam.set(team.key);
    this.tab.set('team');
  }

  // ===== Assignment & schedule =====
  readonly tab = signal<ScheduleTab>('my');
  readonly weekStart = signal(WEEK_START_ISO);
  readonly scheduleTeam = signal('HVAC');

  readonly days = computed<Day[]>(() => Array.from({ length: 7 }, (_, i) => {
    const iso = addDays(this.weekStart(), i);
    const d = parseIso(iso);
    return { iso, weekday: d.toLocaleDateString('en-GB', { weekday: 'short' }), label: d.toLocaleDateString('en-GB', { day: '2-digit', month: 'short' }) };
  }));
  readonly weekLabel = computed(() => `${longDate(this.weekStart())} – ${longDate(addDays(this.weekStart(), 6))}`);

  readonly scheduleRows = computed(() => {
    const techs = this.technicians();
    if (this.tab() === 'my') return MY_CREW.map((id) => techs.find((t) => t.id === id)).filter((t): t is Technician => !!t);
    return techs.filter((t) => t.team === this.scheduleTeam());
  });

  /** Assignment lookup by "techId|date" */
  readonly cellMap = computed(() => {
    const map = new Map<string, Assignment>();
    for (const a of this.assignments()) map.set(`${a.techId}|${a.date}`, a);
    return map;
  });

  readonly weekAssignments = computed(() => {
    const isos = new Set(this.days().map((d) => d.iso));
    const name = new Map(this.technicians().map((t) => [t.id, t]));
    return this.assignments()
      .filter((a) => isos.has(a.date))
      .sort((a, b) => a.date.localeCompare(b.date) || a.wo.localeCompare(b.wo))
      .map((a) => ({ ...a, tech: name.get(a.techId), dateLabel: longDate(a.date) }));
  });

  cell(techId: string, iso: string): Assignment | undefined {
    return this.cellMap().get(`${techId}|${iso}`);
  }

  shiftWeek(weeks: number): void {
    this.weekStart.update((iso) => addDays(iso, weeks * 7));
    this.pending.set(null);
  }

  // Inline "assign a work order" form for an Available cell
  readonly pending = signal<{ tech: Technician; day: Day } | null>(null);
  readonly assignSubmitted = signal(false);
  assignForm: AssignForm = { wo: '', task: '' };

  openAssign(tech: Technician, day: Day): void {
    this.assignForm = { wo: nextId(this.assignments().map((a) => a.wo), 'WO-', 4), task: '' };
    this.assignSubmitted.set(false);
    this.pending.set({ tech, day });
  }

  saveAssign(): void {
    const p = this.pending();
    this.assignSubmitted.set(true);
    if (!p || !this.assignForm.wo.trim() || !this.assignForm.task.trim()) return;
    if (this.assignments().some((a) => a.wo === this.assignForm.wo.trim())) {
      this.toast.show(`${this.assignForm.wo} is already assigned`);
      return;
    }
    this.assignments.update((list) => [...list, { techId: p.tech.id, date: p.day.iso, wo: this.assignForm.wo.trim(), task: this.assignForm.task.trim() }]);
    // A job for today puts an available technician on assignment
    if (p.day.iso === TODAY_ISO && p.tech.availability === 'Available') this.setAvailability(p.tech.id, 'On Assignment');
    this.toast.show(`${this.assignForm.wo} assigned to ${p.tech.name} on ${p.day.weekday} ${p.day.label}`);
    this.pending.set(null);
  }

  removeAssignment(a: Assignment): void {
    this.assignments.update((list) => list.filter((x) => x.wo !== a.wo));
    this.toast.show(`${a.wo} unassigned`);
  }

  private setAvailability(id: string, availability: Availability): void {
    this.technicians.update((list) => list.map((t) => (t.id === id ? { ...t, availability, nextAvailable: defaultNextAvailable(availability) } : t)));
  }

  // ===== Drawers =====
  readonly drawer = signal<'tech' | 'team' | null>(null);
  readonly submitted = signal(false);
  techForm: TechForm = this.blankTech();
  teamForm: TeamForm = this.blankTeam();

  private blankTech(): TechForm {
    return { id: nextId(this.technicians().map((t) => t.id), 'TECH-', 3), name: '', team: '', skills: '', certifications: '', availability: 'Available' };
  }

  private blankTeam(): TeamForm {
    return { name: '', specialization: '', lead: '' };
  }

  open(kind: 'tech' | 'team'): void {
    this.submitted.set(false);
    if (kind === 'tech') this.techForm = this.blankTech();
    else this.teamForm = this.blankTeam();
    this.drawer.set(kind);
  }

  close(): void {
    this.drawer.set(null);
  }

  /** Cancel resets the form to its initial values and closes the drawer */
  cancel(): void {
    this.techForm = this.blankTech();
    this.teamForm = this.blankTeam();
    this.submitted.set(false);
    this.close();
  }

  /** Team selection pre-fills skills and certifications from the team profile */
  onTeamChange(team: string): void {
    this.techForm.team = team;
    const profile = teamProfile(team);
    if (!this.techForm.skills.trim()) this.techForm.skills = profile.skills.join(', ');
    if (!this.techForm.certifications.trim()) this.techForm.certifications = profile.certifications.join(', ');
  }

  saveTech(): void {
    this.submitted.set(true);
    const f = this.techForm;
    const skills = splitList(f.skills);
    if (!f.name.trim() || !f.team || !skills.length) return;
    if (this.technicians().some((t) => t.id === f.id.trim())) {
      this.toast.show(`${f.id} already exists`);
      return;
    }
    const tech: Technician = {
      id: f.id.trim(), name: f.name.trim(), team: f.team, skillCodes: skills.slice(0, 2).join(', '), skills,
      certifications: splitList(f.certifications), availability: f.availability, nextAvailable: defaultNextAvailable(f.availability)
    };
    this.technicians.update((list) => [...list, tech]);
    this.selectedId.set(tech.id);
    this.close();
    this.toast.show(`Technician ${tech.name} added to ${tech.team} Team`);
  }

  saveTeam(): void {
    this.submitted.set(true);
    const f = this.teamForm;
    if (!f.name.trim() || !f.specialization.trim()) return;
    const key = f.name.trim().replace(/\s+team$/i, '');
    if (this.teams().some((t) => t.key.toLowerCase() === key.toLowerCase())) {
      this.toast.show(`${key} Team already exists`);
      return;
    }
    this.teams.update((list) => [...list, { name: `${key} Team`, key, specialization: f.specialization.trim(), lead: f.lead }]);
    // The chosen lead moves into the new team
    if (f.lead) this.technicians.update((list) => list.map((t) => (t.name === f.lead ? { ...t, team: key } : t)));
    this.close();
    this.toast.show(`${key} Team created`);
  }

  // ===== Import / export (technician list) =====
  importCsv(input: HTMLInputElement): void {
    const file = input.files?.[0];
    if (!file) return;
    file.text().then((text) => {
      const rows = parseCsv(text);
      const header = (rows.shift() ?? []).map((h) => h.toLowerCase());
      const col = (row: string[], name: string) => row[header.findIndex((h) => h.includes(name))] ?? '';
      const ids = this.technicians().map((t) => t.id);
      const added: Technician[] = rows.filter((r) => col(r, 'name')).map((r) => {
        const id = nextId(ids, 'TECH-', 3);
        ids.push(id);
        const team = col(r, 'team').replace(/\s+team$/i, '') || 'HVAC';
        const raw = col(r, 'status') || col(r, 'availability');
        const availability: Availability = /leave/i.test(raw) ? 'On Leave' : /assign/i.test(raw) ? 'On Assignment' : 'Available';
        const skills = splitList(col(r, 'skill'));
        return {
          id, name: col(r, 'name'), team, skillCodes: skills.slice(0, 2).join(', ') || '—', skills: skills.length ? skills : teamProfile(team).skills,
          certifications: teamProfile(team).certifications, availability, nextAvailable: defaultNextAvailable(availability)
        };
      });
      this.technicians.update((list) => [...list, ...added]);
      this.toast.show(added.length ? `${added.length} technician${added.length > 1 ? 's' : ''} imported` : 'No technician rows found (needs a "Technician Name" column)');
      input.value = '';
    });
  }

  exportCsv(): void {
    downloadCsv('technicians', ['ID', 'Technician Name', 'Team', 'Skills', 'Certifications', 'Status', 'Availability'],
      this.filtered().map((t) => [t.id, t.name, t.team, t.skills.join('; '), t.certifications.join('; '), this.statusOf(t), t.availability]));
  }
}
