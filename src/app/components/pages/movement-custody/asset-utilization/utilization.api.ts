import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { MC_API, mcParams } from '../mc-api';

/** CheckOutBoardSummaryResponse (Contracts/CheckOutContracts.cs). */
export interface CheckOutBoardSummary { totalTransactions: number; checkedOutActive: number; checkedIn: number; dueToday: number; overdue: number; onTimeReturnRatePercent: number; }
/** CurrentLocationSummaryResponse (Contracts/CurrentLocationContracts.cs). */
export interface CurrentLocationSummary {
  totalAssets: number; located: number; locatedPercent: number; stale: number; notLocated: number; notTracked: number; inMovement: number;
  underCustody: number; trackedAssets: number; locatedOfTrackedPercent: number; locationMismatches: number; freshnessHours: number;
}

/** Read-only summaries of other Movement & Custody boards used by Asset Utilization. */
@Injectable({ providedIn: 'root' })
export class UtilizationApi {
  private readonly http = inject(HttpClient);
  /** Not filterable by category (the endpoint takes only clientId and utcOffsetMinutes). */
  checkOutSummary(): Observable<CheckOutBoardSummary> {
    return this.http.get<CheckOutBoardSummary>(`${MC_API}check-outs/board/summary`, { params: mcParams({ utcOffsetMinutes: -new Date().getTimezoneOffset() }) });
  }
  locationSummary(q: { category?: string } = {}): Observable<CurrentLocationSummary> {
    return this.http.get<CurrentLocationSummary>(`${MC_API}current-locations/summary`, { params: mcParams(q) });
  }
}
