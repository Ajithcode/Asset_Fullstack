import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from 'shared-ui';
import { Toast } from '../../kit/toast';
import { ApiCalendar, calendarFromApi, calendarToApi, daysFromLabel, daysLabel } from './calendar-api';
import { CalendarStore, DAYS, hoursMinutes } from './calendar-common';

const span = (start: string, end: string) => ({ start, end });

function apiCalendar(over: Partial<ApiCalendar> = {}): ApiCalendar {
  return {
    id: 'c1', code: 'CAL-001', name: 'Office', status: 'Active', scope: 'Organization', timeZone: 'Asia/Kolkata', isDefault: true,
    week: DAYS.map((day, i) => ({ day, shifts: i === 0 ? [span('08:00', '12:00'), span('13:00', '17:00')] : i === 1 ? [span('00:00', '24:00')] : [] })),
    breaks: [], exceptions: [], appliesTo: [{ type: 'Site', refId: 's1', name: 'Chennai' }], holidayCalendarCodes: ['HOL-001'], excludedHolidays: ['l1:b'], history: [],
    ...over
  };
}

const row = (key: string) => ({
  holidayCalendarId: 'l1', holidayCalendarCode: 'HOL-001', region: 'India', key, date: '2026-01-26', name: key, type: 'Public', applicableTo: [{ type: 'All' }], status: 'Active'
});

describe('Calendar Engine conversion', () => {
  it('keeps split shifts and full days through a round trip', () => {
    const cal = calendarFromApi(apiCalendar());
    expect(hoursMinutes(cal.schedule[0]!)).toBe(480);
    expect(hoursMinutes(cal.schedule[1]!)).toBe(1440);
    const body = calendarToApi(cal, []);
    expect(body.week.slice(0, 3).map((d) => d.shifts)).toEqual([[span('08:00', '12:00'), span('13:00', '17:00')], [span('00:00', '24:00')], []]);
    expect(body.appliesTo).toEqual([{ type: 'Site', refId: 's1', name: 'Chennai' }]);
  });

  it('sends edited hours instead of the old shifts', () => {
    const cal = calendarFromApi(apiCalendar());
    cal.schedule[0] = { ...cal.schedule[0]!, end: '15:00' };
    expect(calendarToApi(cal, []).week[0]!.shifts).toEqual([span('08:00', '15:00')]);
  });

  it('names sets of days', () => {
    expect(daysLabel(DAYS.slice(0, 5))).toBe('Mon – Fri');
    expect(daysLabel([])).toBe('Daily');
    expect(daysFromLabel(daysLabel(['Monday', 'Wednesday']))).toEqual(['Monday', 'Wednesday']);
  });
});

describe('CalendarStore in api mode', () => {
  const env = environment as { dataMode: 'mock' | 'api' };
  const before = env.dataMode;
  let store: CalendarStore;
  let http: HttpTestingController;
  const url = (path: string) => (r: { url: string }) => r.url.endsWith(`api/calendar-engine/${path}`);

  beforeEach(() => {
    env.dataMode = 'api';
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    store = TestBed.inject(CalendarStore);
    http = TestBed.inject(HttpTestingController);
    store.calendars.set([]);
    store.holidays.set([]);
    store.loadCalendars();
    http.expectOne(url('working-calendars')).flush([apiCalendar()]);
  });

  afterEach(() => { env.dataMode = before; http.verify(); });

  it('shows which calendars take each holiday', () => {
    store.loadYear(2026);
    http.expectOne(url('holidays')).flush({ items: [row('a'), row('b')] });
    expect(store.holidays().map((h) => h.calendars)).toEqual([['CAL-001'], []]);
  });

  it('shows a change only once the server has saved it', () => {
    const done = jasmine.createSpy('done');
    store.saveCalendar({ ...store.calendars()[0]!, name: 'Head office' }, done);
    expect(store.calendars()[0]!.name).toBe('Office');
    http.expectOne(url('working-calendars/c1')).flush(apiCalendar({ name: 'Head office' }));
    expect(store.calendars()[0]!.name).toBe('Head office');
    expect(done).toHaveBeenCalled();
  });

  it('keeps the old data and says why when a change is refused', () => {
    const done = jasmine.createSpy('done');
    store.deleteCalendar(store.calendars()[0]!, done);
    http.expectOne(url('working-calendars/c1')).flush({ message: 'CAL-001 is the default calendar' }, { status: 409, statusText: 'Conflict' });
    expect(store.calendars().length).toBe(1);
    expect(done).not.toHaveBeenCalled();
    expect(TestBed.inject(Toast).message()).toBe('CAL-001 is the default calendar');
    expect(store.saving()).toBeFalse();
  });
});
