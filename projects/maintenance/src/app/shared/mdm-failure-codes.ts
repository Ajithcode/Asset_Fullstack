import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { AuthService, environment } from 'shared-ui';
import { currentUserName } from './maintenance-api';

/** Failure code as the MDM service returns it (GET/POST /api/master-data/failure-codes). */
export interface MdmFailureCodeDto {
  id: string;
  failureCodeName: string;
  code: string;
  category: string;
  severity: string;
  description: string | null;
  status: string | null;
  assetCategories?: string[];
  causes?: string[];
  actions?: string[];
}

export interface MdmFailureCodeCreate {
  failureCodeName: string;
  code: string;
  category: string;
  severity: string;
  description: string;
  status: string;
}

/**
 * Read/create access to the Master Data failure-code list for the Maintenance remote.
 * The Maintenance service has no failure-code API; the MDM one is the single source.
 */
@Injectable({ providedIn: 'root' })
export class MdmFailureCodes {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly url = `${environment.masterDataApiUrl}api/master-data/failure-codes`;

  list(): Observable<MdmFailureCodeDto[]> {
    return this.http.get<MdmFailureCodeDto[]>(this.url, { params: new HttpParams().set('clientId', environment.clientId) });
  }

  create(body: MdmFailureCodeCreate): Observable<MdmFailureCodeDto> {
    return this.http.post<MdmFailureCodeDto>(this.url, {
      ...body, createdBy: currentUserName(this.auth), clientId: environment.clientId, tenantId: environment.tenantId
    });
  }
}
