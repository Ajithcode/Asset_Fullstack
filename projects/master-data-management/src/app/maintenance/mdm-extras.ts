import { HttpClient } from '@angular/common/http';
import { Injectable, Signal, WritableSignal, inject, signal } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from 'shared-ui';
import { MDM_API } from '../shared/mdm-api';

/**
 * The two read-only helpers most master data resources expose next to their CRUD routes:
 *  - GET /api/master-data/{resource}/next-code -> { code } (items: { itemCode }), the next free code in the client's series
 *  - GET /api/master-data/{resource}/options   -> the drop-down choices the server accepts, plus values already in use
 */
@Injectable({ providedIn: 'root' })
export class MdmExtras {
  private readonly http = inject(HttpClient);
  private readonly cache = new Map<string, WritableSignal<unknown>>();

  /** Next free code for a new record. */
  nextCode(resource: string, query: Record<string, string> = {}): Observable<string> {
    return this.http
      .get<{ code?: string; itemCode?: string }>(`${MDM_API}${resource}/next-code`, { params: { clientId: environment.clientId, ...query } })
      .pipe(map((r) => r.code ?? r.itemCode ?? ''));
  }

  /** The resource's options, fetched once per session; null until they arrive (a failed call is retried next time). */
  options<T>(resource: string): Signal<T | null> {
    let cached = this.cache.get(resource) as WritableSignal<T | null> | undefined;
    if (!cached) {
      const created = signal<T | null>(null);
      cached = created;
      this.cache.set(resource, created as WritableSignal<unknown>);
      this.http.get<T>(`${MDM_API}${resource}/options`, { params: { clientId: environment.clientId } }).subscribe({
        next: (value) => created.set(value),
        error: () => this.cache.delete(resource)
      });
    }
    return cached;
  }
}

/** Server choices plus any extra values (in-use values, the value already on the record), without duplicates or blanks. */
export function choices<T extends string = string>(...lists: (readonly (string | null | undefined)[] | null | undefined)[]): T[] {
  const out: string[] = [];
  for (const list of lists) for (const v of list ?? []) if (v && !out.some((o) => o.toLowerCase() === v.toLowerCase())) out.push(v);
  return out as T[];
}
