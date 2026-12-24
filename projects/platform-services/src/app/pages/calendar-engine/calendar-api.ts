import { CalAssignment, CalBreak, CalException, CalSettings, DAYS, DAY_SHORT, DaySchedule, Holiday, HolidayStatus, HolidayType, Shift, TimeSpan, WorkCalendar } from './calendar-common.data';

/** Calendar Engine responses (/api/calendar-engine/…) and their conversion to and from what the pages show. */

export interface ApiTarget { type: string; refId?: string | null; name?: string | null; }
export interface ApiAudit { at: string; action: string; by: string; remarks?: string | null; }
export interface ApiCalendar {
  id: string; code: string; name: string; description?: string | null; status: string; scope: string; timeZone: string; isDefault: boolean;
  week: { day: string; shifts: TimeSpan[] }[];
  breaks: { name: string; start: string; end: string; days: string[]; paid: boolean }[];
  exceptions: { date: string; name: string; shifts: TimeSpan[] }[];
  appliesTo: ApiTarget[]; holidayCalendarCodes: string[]; excludedHolidays: string[]; history: ApiAudit[];
}
export interface ApiHolidayRow {
  holidayCalendarId: string; holidayCalendarCode: string; region?: string | null; key: string; date: string; name: string; type: string;
  applicableTo: ApiTarget[]; status: string; description?: string | null;
}
export interface ApiHolidayDetail { holiday: ApiHolidayRow; auditHistory: ApiAudit[]; }
export interface ApiDay { date: string; workingMinutes: number; source: 'Week' | 'Holiday' | 'Exception'; reason?: string | null; shifts: TimeSpan[]; }
export interface ApiShiftRow { id: string; code: string; name: string; calendarCode: string; start: string; end: string; days: string[]; headcount: number; }
export interface ApiAssignment { id: string; calendarCode: string; assignedTo: string; type: string; from: string; status: string; }
export interface ApiSettings {
  weekStart?: string | null; timeZone?: string | null; defaultCalendar?: string | null; timeFormat?: string | null; fiscalStart?: string | null; autoHolidays?: boolean | null;
}

/** The API ends a day at "24:00", a time input at "00:00". */
const endFromApi = (t: string) => (t === '24:00' ? '00:00' : t);
const endToApi = (t: string) => (t === '00:00' ? '24:00' : t);
const spanFromApi = (s: TimeSpan): TimeSpan => ({ start: s.start, end: endFromApi(s.end) });

/** The spans of a day or exception: all its shifts, or the one start – end the page edited. */
export function spansOf(d: { working: boolean; start: string; end: string; shifts?: TimeSpan[] }): TimeSpan[] {
  if (!d.working) return [];
  const s = d.shifts;
  return s?.length && s[0]!.start === d.start && s[s.length - 1]!.end === d.end ? s : [{ start: d.start, end: d.end }];
}
const spansToApi = (d: { working: boolean; start: string; end: string; shifts?: TimeSpan[] }) => spansOf(d).map((s) => ({ start: s.start, end: endToApi(s.end) }));

function fromSpans(api: TimeSpan[]): Pick<DaySchedule, 'working' | 'start' | 'end' | 'shifts'> {
  const shifts = api.map(spanFromApi);
  return { working: shifts.length > 0, start: shifts[0]?.start ?? '09:00', end: shifts[shifts.length - 1]?.end ?? '17:00', shifts };
}

const BREAK_LABELS: Record<string, readonly string[]> = {
  Daily: [], 'Mon – Fri': DAYS.slice(0, 5), 'Mon – Thu': DAYS.slice(0, 4), 'Mon – Sat': DAYS.slice(0, 6), Fri: ['Friday'], 'Sat – Sun': DAYS.slice(5)
};

/** ["Monday", … "Friday"] → "Mon – Fri"; other sets are listed: "Mon, Wed" */
export function daysLabel(days: string[]): string {
  if (!days.length || days.length === 7) return 'Daily';
  const known = Object.entries(BREAK_LABELS).find(([, d]) => d.length === days.length && d.every((x) => days.includes(x)));
  return known?.[0] ?? DAYS.map((d, i) => (days.includes(d) ? DAY_SHORT[i]! : '')).filter(Boolean).join(', ');
}

export function daysFromLabel(label: string): string[] {
  const known = BREAK_LABELS[label];
  if (known) return [...known];
  return label.split(',').map((s) => DAYS[DAY_SHORT.indexOf(s.trim())]).filter((d): d is (typeof DAYS)[number] => !!d);
}

/** ISO instant → local "YYYY-MM-DD HH:mm" */
export function localStamp(iso: string): string {
  const d = new Date(iso);
  const p = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())} ${p(d.getHours())}:${p(d.getMinutes())}`;
}

const auditFromApi = (a: ApiAudit) => ({ at: localStamp(a.at), by: a.by, text: a.remarks || a.action });

export const targetLabel = (t: ApiTarget): string => t.name || t.refId || t.type;

export function calendarFromApi(c: ApiCalendar): WorkCalendar {
  return {
    id: c.id, code: c.code, name: c.name, description: c.description ?? '', isDefault: c.isDefault, status: c.status === 'Inactive' ? 'Inactive' : 'Active',
    scope: c.scope, timezone: c.timeZone,
    schedule: DAYS.map((day) => ({ day, ...fromSpans(c.week.find((d) => d.day === day)?.shifts ?? []) })),
    breaks: c.breaks.map((b): CalBreak => ({ name: b.name, start: b.start, end: endFromApi(b.end), days: daysLabel(b.days), paid: b.paid })),
    exceptions: c.exceptions.map((e): CalException => ({ date: e.date, name: e.name, ...fromSpans(e.shifts) })),
    applicability: c.appliesTo.map(targetLabel), targets: c.appliesTo, holidayCodes: c.holidayCalendarCodes, excludedHolidays: c.excludedHolidays,
    audit: [...c.history].reverse().map(auditFromApi)
  };
}

/** Body of POST / PUT working-calendars. `known` turns applicability labels into sites and departments. */
export function calendarToApi(c: WorkCalendar, known: ApiTarget[]) {
  const targets = [...(c.targets ?? []), ...known];
  return {
    name: c.name, description: c.description ?? '', status: c.status, scope: c.scope, timeZone: c.timezone,
    week: c.schedule.map((d) => ({ day: d.day, shifts: spansToApi(d) })),
    breaks: c.breaks.map((b) => ({ name: b.name, start: b.start, end: endToApi(b.end), days: daysFromLabel(b.days), paid: b.paid })),
    exceptions: c.exceptions.map((e) => ({ date: e.date, name: e.name, shifts: spansToApi(e) })),
    appliesTo: c.applicability.map((label) => targets.find((t) => targetLabel(t) === label)).filter((t): t is ApiTarget => !!t)
  };
}

const allLabel = (region: string) => (region ? `All (${region})` : 'All');
const applicableLabel = (t: ApiTarget, region: string) => (t.type === 'All' ? allLabel(region) : t.name || t.refId ? `${t.type}: ${t.name || t.refId}` : t.type);

/** A holiday as it falls in `year` (a yearly holiday has one row per year). */
export function holidayFromApi(h: ApiHolidayRow, year: number): Holiday {
  const country = h.region ?? '';
  return {
    id: `${h.holidayCalendarId}:${h.key}@${year}`, listId: h.holidayCalendarId, listCode: h.holidayCalendarCode, key: h.key, targets: h.applicableTo,
    name: h.name, date: h.date, type: h.type as HolidayType, applicableTo: h.applicableTo.length ? h.applicableTo.map((t) => applicableLabel(t, country)) : [allLabel(country)],
    country, status: h.status as HolidayStatus, description: h.description ?? '', calendars: [], audit: []
  };
}

export function applicableToApi(labels: string[], known: ApiTarget[], country: string): ApiTarget[] {
  return labels.map((l) => known.find((t) => applicableLabel(t, country) === l) ?? (l === allLabel(country) ? { type: 'All' } : { type: l }));
}

export const holidayAudit = (d: ApiHolidayDetail) => d.auditHistory.map(auditFromApi);

export const shiftFromApi = (s: ApiShiftRow): Shift => ({
  id: s.id, code: s.code, name: s.name, calendar: s.calendarCode, start: s.start, end: endFromApi(s.end), days: s.days.length ? daysLabel(s.days) : 'All days', headcount: s.headcount
});

export const shiftToApi = (s: Omit<Shift, 'code'>) => ({
  name: s.name.trim(), calendarCode: s.calendar, start: s.start, end: endToApi(s.end), days: daysFromLabel(s.days), headcount: s.headcount
});

export const assignmentFromApi = (a: ApiAssignment): CalAssignment => ({
  id: a.id, calendar: a.calendarCode, assignedTo: a.assignedTo, type: a.type, from: a.from, status: a.status === 'Pending' ? 'Pending' : 'Assigned'
});

export const browserZone = (): string => Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC';

export const settingsFromApi = (s: ApiSettings): CalSettings => ({
  weekStart: s.weekStart ?? 'Monday', timezone: s.timeZone ?? browserZone(), defaultCalendar: s.defaultCalendar ?? '', timeFormat: s.timeFormat ?? '24-hour',
  fiscalStart: s.fiscalStart ?? 'January', autoHolidays: s.autoHolidays ?? false
});

export const settingsToApi = (s: CalSettings): ApiSettings => ({
  weekStart: s.weekStart, timeZone: s.timezone, defaultCalendar: s.defaultCalendar || null, timeFormat: s.timeFormat, fiscalStart: s.fiscalStart, autoHolidays: s.autoHolidays
});
