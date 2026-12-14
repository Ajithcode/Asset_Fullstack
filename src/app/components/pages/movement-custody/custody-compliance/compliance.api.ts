import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { MC_API, mcParams } from '../mc-api';

/** MovementCustodyExceptionResponse. status: Open, Acknowledged or Resolved; severity: Low, Medium, High or Critical. */
export interface McException {
  id: string;
  exceptionNumber: string;
  exceptionType: string;
  severity: string;
  status: string;
  assetId: string;
  assetCode: string | null;
  assetName: string | null;
  title: string;
  details: string | null;
  sourceModule: string;
  sourceReference: string | null;
  location: string | null;
  detectedAt: string;
  lastDetectedAt: string;
  occurrences: number;
  relatedMovementId: string | null;
  acknowledgedBy: string | null;
  acknowledgedAt: string | null;
  resolvedBy: string | null;
  resolvedAt: string | null;
  resolution: string | null;
}

/** MovementCustodyExceptionSummary. */
export interface McExceptionSummary { open: number; acknowledged: number; resolved: number; openByType: Record<string, number>; }
export interface McExceptionOptions { types: string[]; statuses: string[]; }

const BASE = `${MC_API}movement-custody-exceptions`;

/** Movement & Custody exceptions, read only here (acknowledge / resolve live on the Exceptions screen). */
@Injectable({ providedIn: 'root' })
export class McExceptionApi {
  private readonly http = inject(HttpClient);

  list(filter: { status?: string; type?: string; assetId?: string } = {}): Observable<McException[]> { return this.http.get<McException[]>(BASE, { params: mcParams(filter) }); }
  summary(): Observable<McExceptionSummary> { return this.http.get<McExceptionSummary>(`${BASE}/summary`, { params: mcParams() }); }
  options(): Observable<McExceptionOptions> { return this.http.get<McExceptionOptions>(`${BASE}/options`, { params: mcParams() }); }
}
