import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Injectable, Signal, effect, inject, signal, untracked } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { environment, isMockMode } from 'shared-ui';
import { Toast, dateLabel } from '../kit';

/** True when the screens work against the Inventory service (config.json dataMode "api"); false = the sales demo. */
export const LIVE = !isMockMode();

const ROOT = `${environment.inventoryApiUrl}api/inventory/`;
const MAX_PAGE = 200;

type Query = Record<string, string | number | boolean | undefined>;
interface Paged<T> { items: T[]; total: number; }

/** The Settings drawers, as the service stores them. */
export interface InventorySettings {
  itemMaster: { rowsPerPage: number; lowStockRule: string };
  spareParts: { rowsPerPage: number; prQtyMode: string };
  itemCategory: { rowsPerPage: number; codePrefix: string; requireDescription: boolean };
  supplier: { expiryWindowDays: number; defaultPaymentTerms: string; defaultCurrency: string };
  stockTransfer: { requireApproval: boolean; showAvailableTo: boolean; defaultType: string };
  stockAdjustment: { requireApproval: boolean; requireLineRemarks: boolean };
  reservation: { requireApproval: boolean; defaultDays: number };
  batchSerial: { nearExpiryMonths: number };
  warehouse: { healthyPercent: number; nearFullPercent: number };
  unitCost: { defaultValuationMethod: string };
  woWip: { autoUpdates: boolean };
}

/** Readable message for a failed call: first validation error, the server's `message`, or the status. */
export function apiErrorMessage(err: unknown): string {
  if (!(err instanceof HttpErrorResponse)) return err instanceof Error && err.message ? err.message : 'Something went wrong.';
  if (err.status === 0) return 'Inventory service is unreachable.';
  if (err.status === 401) return 'Your session has expired. Please sign in again.';
  const body = err.error;
  if (body?.errors && typeof body.errors === 'object') {
    const first = Object.values(body.errors as Record<string, string[]>).flat()[0];
    if (first) return first;
  }
  if (typeof body?.message === 'string') return body.message;
  if (err.status === 403) return 'You do not have permission to do this.';
  if (typeof body?.title === 'string') return body.title;
  if (err.status === 404) return 'Record not found.';
  return `Request failed (${err.status}).`;
}

/** Inventory service calls, shared by every screen. Paths are relative to /api/inventory/. */
@Injectable({ providedIn: 'root' })
export class InventoryApi {
  private readonly http = inject(HttpClient);
  private readonly toast = inject(Toast);
  private busy = false;
  settings: InventorySettings | null = null;

  get<T>(path: string, query: Query = {}): Promise<T> {
    return firstValueFrom(this.http.get<T>(ROOT + path, { params: params(query) }));
  }

  post<T>(path: string, body: unknown = {}): Promise<T> {
    return firstValueFrom(this.http.post<T>(ROOT + path, body));
  }

  put<T>(path: string, body: unknown): Promise<T> {
    return firstValueFrom(this.http.put<T>(ROOT + path, body));
  }

  delete(path: string): Promise<unknown> {
    return firstValueFrom(this.http.delete(ROOT + path));
  }

  /** Every row of a paged list. */
  async all<T>(path: string, query: Query = {}): Promise<T[]> {
    const page = (n: number) => this.get<Paged<T>>(path, { ...query, page: n, pageSize: MAX_PAGE });
    const first = await page(1);
    const rest = Array.from({ length: Math.max(0, Math.ceil(first.total / MAX_PAGE) - 1) }, (_, i) => page(i + 2));
    return [first, ...(await Promise.all(rest))].flatMap((p) => p.items);
  }

  async loadSettings(): Promise<InventorySettings> {
    return (this.settings = await this.get<InventorySettings>('settings'));
  }

  async saveSettings(changes: { [K in keyof InventorySettings]?: Partial<InventorySettings[K]> }): Promise<void> {
    this.settings = await this.put<InventorySettings>('settings', changes);
  }

  /** Stores a file in the Media service and returns its address. */
  async upload(file: File): Promise<string> {
    const form = new FormData();
    form.append('file', file);
    form.append('category', 'inventory-documents');
    const saved = await firstValueFrom(this.http.post<{ url: string }>(`${environment.mediaApiUrl}api/media/upload`, form));
    return saved.url;
  }

  /**
   * Runs one user action (save, post, delete …) and shows the message it returns, or why it failed. A second click
   * while the first is still running is ignored. Resolves true when the action went through.
   */
  async run(work: () => Promise<string | void>): Promise<boolean> {
    if (this.busy) return false;
    this.busy = true;
    try {
      const message = await work();
      if (message) this.toast.show(message);
      return true;
    } catch (err) {
      this.toast.show(apiErrorMessage(err));
      return false;
    } finally {
      this.busy = false;
    }
  }

  /** Loads something in the background (a detail panel); a failure is shown, not thrown. */
  async read(work: () => Promise<void>): Promise<void> {
    try {
      await work();
    } catch (err) {
      this.toast.show(apiErrorMessage(err));
    }
  }

  /** Saves rows one by one (Import) and counts what the service refused. */
  async each<T>(rows: T[], save: (row: T) => Promise<unknown>): Promise<{ saved: number; failed: number; why: string }> {
    let saved = 0;
    let why = '';
    for (const row of rows) {
      try {
        await save(row);
        saved++;
      } catch (err) {
        why ||= apiErrorMessage(err);
      }
    }
    return { saved, failed: rows.length - saved, why };
  }
}

/** ", 2 refused: <first reason>" after an import, or nothing. */
export function refusedNote(r: { failed: number; why: string }): string {
  return r.failed ? `, ${r.failed} refused: ${r.why}` : '';
}

/** Replaces an array's content in place, so everything that imported it sees the new rows. */
export function fill<T>(target: T[], rows: readonly T[]): void {
  target.length = 0;
  for (const row of rows) target.push(row);
}

/** "2026-11-27" of a server date (stored at midnight UTC); '' when there is none. */
export function dayOf(value: string | null | undefined): string {
  return value ? value.slice(0, 10) : '';
}

/** "27 Nov 2026" of a server date; '' when there is none. */
export function dayLabelOf(value: string | null | undefined): string {
  return value ? dateLabel(new Date(`${dayOf(value)}T00:00:00`)) : '';
}

/** "27 Nov 2026" of a server date or time, in the user's own time zone. */
export function whenLabelOf(value: string | null | undefined): string {
  if (!value) return '';
  return /T00:00:00(\.0+)?Z?$/.test(value) ? dayLabelOf(value) : dateLabel(new Date(value));
}

/** "2026-11-27" of a server date or time, in the user's own time zone. */
export function localDayOf(value: string | null | undefined): string {
  if (!value || /T00:00:00(\.0+)?Z?$/.test(value)) return dayOf(value);
  const d = new Date(value);
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

/** Numbers for server ids, the same one every time, for pages whose rows are keyed by number. */
export function idNumbers(): (id: string) => number {
  const known = new Map<string, number>();
  return (id) => {
    if (!known.has(id)) known.set(id, known.size + 1);
    return known.get(id)!;
  };
}

/** The file picked in a file input, which is cleared so the same file can be picked again. */
export function pickedFile(event: Event): File | null {
  const input = event.target as HTMLInputElement;
  const file = input.files?.[0] ?? null;
  input.value = '';
  return file;
}

/**
 * Details of the selected record (its tabs), read again whenever the selection or the record changes. Stays `empty`
 * in the demo. Call it in a field initializer.
 */
export function detailOf<T>(api: InventoryApi, record: () => { id?: string } | null | undefined, load: (id: string) => Promise<T>, empty: T): Signal<T> {
  const value = signal(empty);
  if (!LIVE) return value;
  let shown: string | undefined;
  let turn = 0;
  effect(() => {
    const id = record()?.id;
    untracked(() => {
      const mine = ++turn;
      if (id !== shown) value.set(empty);
      shown = id;
      if (!id) return;
      void api.read(async () => {
        const next = await load(id);
        if (mine === turn) value.set(next);
      });
    });
  });
  return value;
}

/** A picked day ("2026-11-27") as the service stores it. */
export function utcDay(iso: string | null | undefined): string | null {
  return iso ? `${iso.slice(0, 10)}T00:00:00Z` : null;
}

function params(query: Query): HttpParams {
  let p = new HttpParams();
  for (const [key, value] of Object.entries(query)) if (value !== undefined && value !== '') p = p.set(key, String(value));
  return p;
}
