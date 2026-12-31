import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map, throwError } from 'rxjs';
import { ApiCodeStore } from '../shared/code-store';
import { MDM_API, apiErrorMessage } from '../shared/mdm-api';
import { stampOf } from '../maintenance/master-api-store';

export type LookupKind = 'movement-types' | 'custody-types' | 'reason-codes';
export type LookupStatus = 'Active' | 'Inactive';

/** One entry of a Movement & Custody pick list (movement types, custody types, reason codes). */
export interface LookupRecord {
  code: string;
  name: string;
  description: string;
  sortOrder: number;
  // Reason codes: the uses the reason is offered for; empty = all
  appliesTo: string[];
  // Reason codes: remarks must be typed when this reason is picked
  requiresRemarks: boolean;
  // Movement types: assets leave the site, so a gate pass applies
  offSite: boolean;
  // Pre-selected in forms; the server keeps at most one per list
  isDefault: boolean;
  status: LookupStatus;
  createdOn: string;
  updatedOn: string;
}

/** MovementCustodyLookupResponse. */
interface LookupDto {
  id: string;
  name: string;
  code: string;
  description: string | null;
  sortOrder: number;
  appliesTo: string[] | null;
  requiresRemarks: boolean;
  offSite: boolean;
  isDefault: boolean;
  status: string | null;
  clientId: string | null;
  createdAt: string | null;
  updatedAt: string | null;
}

export function blankLookup(): LookupRecord {
  return {
    code: '',
    name: '',
    description: '',
    sortOrder: 0,
    appliesTo: [],
    requiresRemarks: false,
    offSite: false,
    isDefault: false,
    // Left empty so the drawer shows "Select …" until the user picks
    status: '' as LookupStatus,
    createdOn: '',
    updatedOn: ''
  };
}

/**
 * `/api/master-data/{movement-types|custody-types|reason-codes}`: same routes and shape for each list. Codes are unique
 * per client. There is no status PATCH, so a status change is a full PUT.
 */
export abstract class LookupStore extends ApiCodeStore<LookupRecord, LookupDto> {
  private requested = false;

  protected constructor() {
    super();
  }

  refresh(onError?: (message: string) => void): void {
    this.requested = true;
    this.load().subscribe({
      error: (err) => {
        this.requested = false;
        onError?.(apiErrorMessage(err));
      }
    });
  }

  ensureLoaded(): void {
    if (!this.requested) this.refresh();
  }

  setStatus(code: string, status: LookupStatus): Observable<LookupRecord> {
    const record = this.find(code);
    if (!record) return throwError(() => new Error('Record not found.'));
    return this.persist({ ...record, status }, code);
  }

  /** The server clears the default flag on the others when one is saved as default; mirror that locally. */
  override persist(record: LookupRecord, originalCode: string | null): Observable<LookupRecord> {
    return super.persist(record, originalCode).pipe(
      map((saved) => {
        if (saved.isDefault) this.records = this.records.map((r) => (r.isDefault && r.code !== saved.code ? { ...r, isDefault: false } : r));
        return saved;
      })
    );
  }

  protected toRecord(dto: LookupDto): LookupRecord {
    return {
      code: dto.code ?? '',
      name: dto.name ?? '',
      description: dto.description ?? '',
      sortOrder: dto.sortOrder ?? 0,
      appliesTo: dto.appliesTo ?? [],
      requiresRemarks: dto.requiresRemarks,
      offSite: dto.offSite,
      isDefault: dto.isDefault,
      status: (dto.status ?? 'Active').toLowerCase() === 'inactive' ? 'Inactive' : 'Active',
      createdOn: stampOf(dto.createdAt),
      updatedOn: stampOf(dto.updatedAt ?? dto.createdAt)
    };
  }

  protected toRequest(r: LookupRecord): object {
    return {
      name: r.name,
      code: r.code,
      description: r.description || null,
      sortOrder: r.sortOrder,
      appliesTo: r.appliesTo,
      requiresRemarks: r.requiresRemarks,
      offSite: r.offSite,
      isDefault: r.isDefault,
      status: r.status
    };
  }
}

@Injectable({ providedIn: 'root' })
export class MovementTypeService extends LookupStore {
  protected readonly resource = 'movement-types';

  constructor() {
    super();
  }
}

@Injectable({ providedIn: 'root' })
export class CustodyTypeService extends LookupStore {
  protected readonly resource = 'custody-types';

  constructor() {
    super();
  }
}

@Injectable({ providedIn: 'root' })
export class ReasonCodeService extends LookupStore {
  protected readonly resource = 'reason-codes';
  private readonly http = inject(HttpClient);

  constructor() {
    super();
  }

  /** GET /reason-codes/uses: what a reason code can be offered for (Movement, Check-Out, …). */
  uses(): Observable<string[]> {
    return this.http.get<string[]>(`${MDM_API}reason-codes/uses`);
  }
}

/** Page wording and fields for each list. */
export interface LookupKindConfig {
  kind: LookupKind;
  title: string;
  plural: string;
  description: string;
}

export const LOOKUP_KINDS: Record<LookupKind, LookupKindConfig> = {
  'movement-types': {
    kind: 'movement-types',
    title: 'Movement Type',
    plural: 'movement types',
    description: 'Kinds of asset movement offered in Movement & Custody, e.g. transfer or off-site repair.'
  },
  'custody-types': {
    kind: 'custody-types',
    title: 'Custody Type',
    plural: 'custody types',
    description: 'Kinds of custody an asset can be held under.'
  },
  'reason-codes': {
    kind: 'reason-codes',
    title: 'Reason Code',
    plural: 'reason codes',
    description: 'Reasons users pick for movements, check-outs, reservations and other custody actions.'
  }
};
