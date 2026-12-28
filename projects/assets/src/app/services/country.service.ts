import { Injectable } from '@angular/core';
import { Observable, of } from 'rxjs';
import { COUNTRIES } from './country-list';

/** A country for pickers and filters. No API: the list is the static ISO 3166-1 constant in country-list.ts (India first). */
export interface AppCountry {
  /** ISO 3166-1 alpha-2 code (also used as the id). */
  id: string;
  countryName: string;
  countryCode: string;
  // Project API fields that Master Data does not have; kept empty so existing consumers keep compiling.
  projectId: string;
  description: string;
  timeZone: string;
  latitude: string;
  longitude: string;
  status: boolean;
}

const APP_COUNTRIES: readonly AppCountry[] = COUNTRIES.map((c) => ({
  id: c.code,
  countryName: c.name,
  countryCode: c.code,
  projectId: '',
  description: '',
  timeZone: '',
  latitude: '',
  longitude: '',
  status: true,
}));

@Injectable({ providedIn: 'root' })
export class CountryService {
  /** The ISO country list, India first. */
  getAll(): Observable<AppCountry[]> {
    return of([...APP_COUNTRIES]);
  }
}
