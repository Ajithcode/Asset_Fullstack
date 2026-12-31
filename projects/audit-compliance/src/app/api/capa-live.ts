import { WritableSignal } from '@angular/core';
import { AcApi, ImportResult, importNote, localDay, seg } from './ac-api';
import { isoLabel } from '../pages/capa-management/cp-common';

interface StoredFile { id: string; name: string; }
export interface LogEntry { date: string; text: string; by: string; }
interface Detail { action: object; evidence: StoredFile[]; history: LogEntry[]; }
interface CapaRow { id: string; evidence: string[]; history: { at: string; text: string; by: string }[]; }

/** The service's history lines as the screens list them. */
export function historyLines(log: LogEntry[]): { at: string; text: string; by: string }[] {
  return log.map((h) => ({ at: isoLabel(localDay(h.date)), text: h.text, by: h.by }));
}

/**
 * Live data of a CAPA screen: the rows of one register (corrective-actions or preventive-actions) kept in step with the
 * service. The list comes without evidence and history; those are read when an action is opened.
 */
export class CapaLive<R extends CapaRow> {
  private readonly files = new Map<string, StoredFile[]>();

  constructor(private readonly api: AcApi, readonly path: string, private readonly rows: WritableSignal<R[]>, private readonly rowOf: (sent: object) => R) {}

  private at(id: string, rest = ''): string {
    return `${this.path}/${seg(id)}${rest}`;
  }

  async load(): Promise<void> {
    const old = new Map(this.rows().map((r) => [r.id, r]));
    const rows = (await this.api.all<object>(this.path)).map(this.rowOf);
    this.rows.set(rows.map((r) => ({ ...r, evidence: old.get(r.id)?.evidence ?? [], history: old.get(r.id)?.history ?? [] })));
  }

  async open(id: string): Promise<void> {
    this.put(await this.api.get<Detail>(this.at(id)));
  }

  /** Puts the answer of a change in the list (a new action on top) and returns its row. */
  private put(d: Detail): R {
    const row = { ...this.rowOf(d.action), evidence: d.evidence.map((f) => f.name), history: historyLines(d.history) };
    this.files.set(row.id, d.evidence);
    this.rows.update((list) => (list.some((r) => r.id === row.id) ? list.map((r) => (r.id === row.id ? row : r)) : [row, ...list]));
    return row;
  }

  async create(form: object): Promise<R> {
    return this.put(await this.api.post<Detail>(this.path, form));
  }

  async change(id: string, what: '' | 'status' | 'complete-step' | 'effectiveness' | `actions/${number}`, body: object): Promise<R> {
    return this.put(await this.api.put<Detail>(this.at(id, what && `/${what}`), body));
  }

  async addAction(id: string, label: string): Promise<void> {
    this.put(await this.api.post<Detail>(this.at(id, '/actions'), { label }));
  }

  async remove(id: string): Promise<void> {
    await this.api.delete(this.at(id));
    this.rows.update((list) => list.filter((r) => r.id !== id));
  }

  async attach(id: string, files: File[]): Promise<void> {
    const documents = await Promise.all(files.map(async (f) => ({ name: f.name, url: await this.api.upload(f), size: f.size })));
    await this.api.post(this.at(id, '/documents'), { documents });
    await this.open(id);
  }

  async detach(id: string, name: string): Promise<void> {
    const file = this.files.get(id)?.find((f) => f.name === name);
    if (file) await this.api.delete(this.at(id, `/documents/${seg(file.id)}`));
    await this.open(id);
  }

  async import(file: File): Promise<string> {
    const result = await this.api.sendFile<ImportResult>(`${this.path}/import`, file);
    await this.load();
    return importNote(file.name, result);
  }

  async settingsNote(name: string): Promise<string> {
    const s = await this.api.get<{ numbering: string; reminderDays: number }>(`${this.path}/settings`);
    return `${name}: numbering ${s.numbering.replace('{year}', String(new Date().getFullYear()))}, reminders ${s.reminderDays} day${s.reminderDays === 1 ? '' : 's'} before due date`;
  }

  /** The teams and people an action can be given to. */
  async owners(): Promise<string[]> {
    const o = await this.api.get<{ teams: string[]; owners: { name: string }[] }>(`${this.path}/options`);
    return [...new Set([...o.teams, ...o.owners.map((u) => u.name)])];
  }
}
