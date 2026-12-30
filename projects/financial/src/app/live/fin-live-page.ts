import { NgTemplateOutlet } from '@angular/common';
import { Component, OnDestroy, OnInit, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { LucideAngularModule } from 'lucide-angular';
import { Observable, Subscription, catchError, from, map, mergeMap, of, toArray } from 'rxjs';
import { environment, toTime } from 'shared-ui';
import { CartesianChart, DonutChart } from '../shared/charts';
import { CellValue, Column, ColumnType, FinPageConfig, Row } from '../shared/fin.models';
import { isNumericType, parseCsv, toNumber } from '../shared/fin-format';
import { FinPage } from '../shared/fin-page/fin-page';
import { FinStore, ReportRun } from '../shared/fin-store';
import { FieldDto, FinApi, Query, RunDto, ScheduleDto, ScreenDto, failureText } from './fin-api.service';
import { PeriodChoice, dayText, isoDay, periodChoices, periodKind, showDay, showTime } from './fin-dates';
import { FinLiveStore } from './fin-live-store';
import { idFieldOf, liveColumns, liveConfig, toRow } from './live-config';
import { LIVE_SPECS } from './live-specs';
import { VALUATION_PAGES } from './valuation-pages';

const TYPES: Record<FieldDto['type'], ColumnType> = { Text: 'text', Money: 'money', Number: 'decimal', Int: 'int', Percent: 'percent', Date: 'date', DateTime: 'datetime' };
/** The header's date range narrows these as well, though they have no period picker */
const DATED = ['installation-cost', 'capitalization'];
const REPORTS = 'financial-reports';

/**
 * A Financial screen on live data: the same page as FinPage, with its rows, key figures and charts from the Financial service,
 * and every change, import and report sent to it.
 */
@Component({
  selector: 'fin-live-page',
  imports: [FormsModule, RouterLink, NgTemplateOutlet, LucideAngularModule, CartesianChart, DonutChart],
  templateUrl: '../shared/fin-page/fin-page.html',
  styleUrls: ['../shared/fin-base.css', '../shared/fin-page/fin-page.css'],
  providers: [{ provide: FinStore, useClass: FinLiveStore }]
})
export class FinLivePage extends FinPage implements OnInit, OnDestroy {
  private readonly api = inject(FinApi);
  private readonly activated = inject(ActivatedRoute);

  private screen: ScreenDto | null = null;
  private choices: PeriodChoice[] = [];
  private scope = '';
  private request?: Subscription;
  private readonly calls = new Subscription();
  private busy = false;
  private readonly documents = new Map<string, { name: string; url: string }[]>();
  /** Depreciation schedules by method: a text says why there is none */
  private readonly depreciation = new Map<string, ScheduleDto | string | undefined>();
  private readonly previews = new Map<string, { cols: Column[]; rows: Row[] }>();
  private formMode: 'add' | 'edit' = 'add';
  /** The form as it was opened, to send only what was changed */
  private opened: Record<string, string> = {};

  override ngOnInit(): void {
    this.slug = this.activated.snapshot.data['slug'];
    this.scope = this.scopeKey();
    this.setChoices();
    this.builderSlug = this.builderPages[0].slug;
    this.resetBuilderCols();
    this.load();
    if (this.slug === REPORTS) {
      this.loadRuns();
      this.loadSchedules();
    }
  }

  ngOnDestroy(): void {
    this.request?.unsubscribe();
    this.calls.unsubscribe();
    if (this.toastTimer) clearTimeout(this.toastTimer);
  }

  // ===== Loading =====

  private scopeKey(): string {
    return `${this.siteScope.selected()}|${JSON.stringify(this.dateScope.value())}`;
  }

  private get ranged(): boolean {
    return periodKind(this.slug) === 'range';
  }

  /** The period picker; a date range chosen in the header comes first in it and is preselected */
  private setChoices(): void {
    this.choices = periodChoices(this.slug);
    const header = this.headerRange();
    if (header && this.ranged) this.choices.unshift(header);
    this.period = this.choices[0]?.option ?? '';
  }

  private headerRange(): PeriodChoice | null {
    const range = this.dateScope.range();
    if (!range) return null;
    const [start, end] = range;
    const query = { from: start > -8e15 ? isoDay(new Date(start)) : undefined, to: end < 8e15 ? isoDay(new Date(end - 1)) : undefined };
    return { option: this.dateScope.label(), short: this.dateScope.label(), query };
  }

  private get choice(): PeriodChoice | undefined {
    return this.choices.find((c) => c.option === this.period);
  }

  private get query(): Query {
    const site = this.siteScope.isAll() ? undefined : this.siteScope.label();
    return { site, ...(DATED.includes(this.slug) ? this.headerRange()?.query : this.choice?.query) };
  }

  protected override scopeChanged(): void {
    const scope = this.scopeKey();
    if (scope === this.scope) return;
    const [siteBefore] = this.scope.split('|');
    this.scope = scope;
    // Another site keeps the period that was picked; another date range replaces it
    if (siteBefore === this.siteScope.selected()) {
      const picked = this.period;
      this.setChoices();
      if (!this.ranged) this.period = picked;
    }
    this.load();
  }

  override onPeriod(period: string): void {
    super.onPeriod(period);
    this.load();
  }

  /** Empties the page, so no figure of another period or site stays under the new one, and asks the service. */
  protected override load(): void {
    this.screen = null;
    this.rows = [];
    this.checked = new Set();
    this.confirmBulk = false;
    this.selectedId = null;
    this.drawer = null;
    this.depreciation.clear();
    this.emptyText = 'Loading…';
    this.show();
    this.fetch((err) => {
      this.emptyText = failureText(err, 'The figures could not be loaded.');
      this.notify(this.emptyText);
    });
  }

  private fetch(failed: (err: unknown) => void, done?: () => void): void {
    this.request?.unsubscribe();
    this.request = this.api.screen(this.slug, this.query).subscribe({
      next: (screen) => {
        this.screen = screen;
        const columns = liveColumns(this.slug);
        this.documents.clear();
        this.rows = screen.rows.map((dto) => {
          if (Array.isArray(dto['documents'])) this.documents.set(dto.key, dto['documents']);
          return toRow(dto, columns);
        });
        this.emptyText = 'No records match the search or filters.';
        this.depreciation.clear();
        this.show();
        done?.();
      },
      error: failed
    });
  }

  private show(): void {
    this.config = liveConfig({
      slug: this.slug, choices: this.choices, screen: this.screen, rows: this.rows,
      context: {
        currency: this.screen?.currency ?? 'INR',
        period: this.choice?.short ?? (periodKind(this.slug) ? 'This Year' : dayText(new Date())),
        documents: (row) => this.documents.get(String(row['key'])) ?? [],
        schedule: (method) => this.depreciation.get(method)
      }
    });
    this.reg = this.config.register ?? null;
    const ids = new Set(this.rows.map((r) => this.idOf(r)));
    this.checked = new Set([...this.checked].filter((id) => ids.has(id)));
    if (!this.selectedId || !ids.has(this.selectedId)) this.selectedId = this.rows.length ? this.idOf(this.rows[0]) : null;
    // A filter whose value is gone would hide every row without showing why
    if (this.screen) {
      for (const f of this.reg?.filters ?? []) {
        if (this.filterValues[f.key] && !this.rows.some((r) => String(r[f.key] ?? '') === this.filterValues[f.key])) delete this.filterValues[f.key];
      }
    }
    this.refresh();
  }

  override refresh(): void {
    super.refresh();
    this.loadDepreciation();
  }

  override select(row: Row): void {
    super.select(row);
    this.loadDepreciation();
  }

  private loadDepreciation(): void {
    const method = String(this.selected?.['name'] ?? '');
    if (this.slug !== 'depreciation-method' || !method || this.depreciation.has(method)) return;
    this.depreciation.set(method, undefined);
    const screen = this.screen;
    const keep = (value: ScheduleDto | string) => {
      if (screen !== this.screen) return;
      this.depreciation.set(method, value);
      this.layout = this.resolve(this.layoutForTab());
    };
    this.call(this.api.depreciation(method, this.query['site'] as string | undefined), keep, (err) => keep(failureText(err, 'The schedule could not be loaded.')));
  }

  private call<T>(request: Observable<T>, next: (value: T) => void, error: (err: unknown) => void): void {
    this.calls.add(request.subscribe({ next, error }));
  }

  /** After a change: everything is asked again, because one amount moves many figures. */
  private reload(message: string): void {
    this.notify(message);
    this.fetch((err) => this.notify(`${message}. ${failureText(err, 'The page could not be refreshed.')}`));
  }

  override notify(text: string): void {
    super.notify(text);
    if (text.length <= 60) return;
    // Longer messages stay long enough to be read
    if (this.toastTimer) clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), Math.min(15_000, text.length * 80));
  }

  override linkRow(value: CellValue): void {
    const shown = this.columns[0]?.key;
    const row = this.rows.find((r) => this.idOf(r) === String(value)) ?? this.rows.find((r) => shown && String(r[shown]) === String(value));
    if (row) this.select(row);
  }

  // ===== Grouped views: a total nobody knows is "-", and prices per hour are not added up =====

  override get sumColumns(): Column[] {
    return (this.reg?.columns ?? []).filter((c) => (c.type === 'money' || c.type === 'gainloss') && c.key !== 'costPerHour').slice(0, 4);
  }

  override groups(by: string) {
    const amounts = this.sumColumns;
    const unknown = (list: Row[], key: string) => list.every((r) => typeof r[key] !== 'number');
    return super.groups(by).map((g) => {
      const list = this.filtered.filter((r) => (String(r[by] ?? '-') || '-') === g.name);
      return { ...g, sums: g.sums.map((s, i) => (unknown(list, amounts[i].key) ? (null as unknown as number) : s)) };
    });
  }

  // ===== Add, edit and delete =====

  /** Says why something can't be done here; null when it can */
  private refusal(what: 'add' | 'edit' | 'remove'): string | null {
    if (!this.screen) return this.emptyText === 'Loading…' ? 'Still loading, try again in a moment.' : this.emptyText;
    return this.screen.refusals[what];
  }

  private refused(what: 'add' | 'edit' | 'remove'): boolean {
    const why = this.refusal(what);
    if (why) this.notify(why);
    return !!why;
  }

  /** What the service asks for, in the order and wording of the page's columns */
  override get formColumns(): Column[] {
    const known = this.reg?.columns ?? [];
    const place = (f: FieldDto) => {
      const i = known.findIndex((c) => c.key === f.key);
      return i < 0 ? known.length : i;
    };
    const choices = LIVE_SPECS[this.slug].options?.() ?? {};
    return (this.screen?.fields ?? [])
      .filter((f) => !f.readOnly && !(this.formMode === 'edit' && f.key === idFieldOf(this.slug)))
      .sort((a, b) => place(a) - place(b))
      .map((f): Column => {
        const c = known.find((x) => x.key === f.key);
        const options = f.key in choices ? choices[f.key] : (f.options ?? c?.options ?? (c?.pill ? Object.keys(c.pill) : null));
        return { key: f.key, label: c?.label ?? f.label, type: TYPES[f.type], required: f.required, options: options?.length ? options : undefined };
      });
  }

  override optionsFor(col: Column): string[] | null {
    if (!col.options) return null;
    const current = this.opened[col.key] ?? '';
    const field = this.screen?.fields.find((f) => f.key === col.key);
    const list = current && !col.options.includes(current) ? [current, ...col.options] : col.options;
    // Nothing is chosen for the user, unless the service has a default
    return field?.default && this.formMode === 'add' ? list : ['', ...list];
  }

  override openAdd(): void {
    if (this.refused('add')) return;
    this.formMode = 'add';
    this.opened = {};
    const values: Record<string, string> = {};
    for (const c of this.formColumns) values[c.key] = this.toInput(c, this.screen!.fields.find((f) => f.key === c.key)?.default ?? null);
    this.drawer = { kind: 'row', mode: 'add', original: null, values, error: '' };
  }

  override openEdit(row: Row, ev?: Event): void {
    ev?.stopPropagation();
    this.menuId = null;
    if (this.refused('edit')) return;
    this.formMode = 'edit';
    this.opened = {};
    const dates = this.formColumns.filter((c) => c.type === 'date' || c.type === 'datetime');
    // A date the page has no column for is still written the way the service sends it
    const shown = { ...row };
    for (const c of dates) if (/^\d{4}-/.test(String(row[c.key] ?? ''))) shown[c.key] = c.type === 'date' ? showDay(row[c.key]) : showTime(row[c.key]);
    for (const c of this.formColumns) this.opened[c.key] = this.toInput(c, shown[c.key]);
    this.drawer = { kind: 'row', mode: 'edit', original: row, values: { ...this.opened }, error: '' };
  }

  /** A form value as the service takes it: days as yyyy-MM-dd, moments in UTC, nothing as null */
  private toApi(col: Column, value: string): CellValue {
    const v = String(value ?? '').trim();
    if (!v) return null;
    if (col.type === 'date') return v;
    if (col.type === 'datetime') return new Date(v).toISOString();
    return isNumericType(col.type) ? Number(v) : v;
  }

  override saveRow(): void {
    const d = this.drawer;
    if (!d || d.kind !== 'row' || this.busy) return;
    const columns = this.formColumns;
    const missing = columns.filter((c) => c.required && !String(d.values[c.key] ?? '').trim());
    if (missing.length) {
      d.error = `Fill in ${missing.map((c) => c.label).join(', ')}.`;
      return;
    }
    const body: Record<string, CellValue> = {};
    for (const c of columns) {
      const value = d.values[c.key] ?? '';
      if (d.mode === 'edit' ? String(value) === this.opened[c.key] : !String(value).trim()) continue;
      body[c.key] = this.toApi(c, String(value));
    }
    if (d.mode === 'edit' && !Object.keys(body).length) {
      this.drawer = null;
      this.notify('Nothing was changed');
      return;
    }
    this.busy = true;
    d.error = '';
    const id = d.original ? this.idOf(d.original) : '';
    this.call(
      d.original ? this.api.edit(this.slug, id, body) : this.api.add(this.slug, body),
      (row) => {
        this.busy = false;
        const key = id || String(row?.key ?? 'Record');
        this.selectedId = key;
        if (this.drawer === d) this.drawer = null;
        this.reload(`${key} ${id ? 'updated' : 'added'}`);
      },
      (err) => {
        this.busy = false;
        d.error = failureText(err, 'The record could not be saved.');
      }
    );
  }

  override askDelete(row: Row, ev: Event): void {
    ev.stopPropagation();
    this.menuId = null;
    if (!this.refused('remove')) super.askDelete(row, ev);
  }

  override deleteRow(row: Row): void {
    this.confirmId = null;
    this.removeRows([this.idOf(row)]);
  }

  override deleteChecked(): void {
    this.confirmBulk = false;
    if (!this.refused('remove')) this.removeRows([...this.checked]);
  }

  private removeRows(ids: string[]): void {
    if (this.busy) return;
    this.busy = true;
    const each = from(ids).pipe(
      mergeMap((id) => this.api.remove(this.slug, id).pipe(map(() => ''), catchError((err) => of(`${id}: ${failureText(err, 'could not be deleted.')}`))), 4),
      toArray()
    );
    this.call(each, (results) => {
      this.busy = false;
      const failed = results.filter(Boolean);
      const done = ids.length - failed.length;
      const deleted = ids.length === 1 ? `${ids[0]} deleted` : `${done} record${done === 1 ? '' : 's'} deleted`;
      if (!failed.length) this.reload(deleted);
      else if (done) this.reload(`${deleted}. ${failed.length} not deleted – ${failed[0]}`);
      else this.notify(failed[0]);
    }, () => (this.busy = false));
  }

  // ===== Import =====

  override headerAction(a: 'import' | 'export' | 'schedule' | 'report'): void {
    // An import can change rows where new ones can't be added, and the other way round
    if (a === 'import' && this.refusal('add') && this.refusal('edit')) this.refused('add');
    else super.headerAction(a);
  }

  override importFile(ev: Event): void {
    const input = ev.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file || !this.reg || !this.screen || this.busy) return;
    this.busy = true;
    file.text().then((text) => {
      this.busy = false;
      const rows = this.importRows(parseCsv(text.replace(/^\uFEFF/, '')));
      if (typeof rows === 'string') {
        this.notify(rows);
        return;
      }
      this.busy = true;
      this.notify(`Importing ${rows.length} row${rows.length === 1 ? '' : 's'}…`);
      this.call(this.api.import(this.slug, rows), (r) => {
        this.busy = false;
        const first = r.errors[0];
        const problems = first ? `. ${r.errors.length} row${r.errors.length === 1 ? '' : 's'} not imported – row ${first.row}${first.key ? ` (${first.key})` : ''}: ${first.messages.join(', ')}` : '';
        const message = `Imported: ${r.added} added, ${r.updated} updated${r.unchanged ? `, ${r.unchanged} unchanged` : ''}${problems}`;
        if (r.added || r.updated) this.reload(message);
        else this.notify(message);
      }, (err) => {
        this.busy = false;
        this.notify(failureText(err, 'The file could not be imported.'));
      });
    }, () => {
      this.busy = false;
      this.notify('The file could not be read');
    });
  }

  /** The rows of a CSV file under the service's field names, or what is wrong with the file */
  private importRows([header, ...data]: string[][]): Record<string, CellValue>[] | string {
    if (!header) return 'The file is empty';
    const norm = (s: string) => s.toLowerCase().replace(/[^a-z0-9]/g, '');
    const fields = this.screen!.fields.map((f): Column => ({ key: f.key, label: f.label, type: TYPES[f.type] }));
    const all = [...fields, ...this.reg!.columns];
    const columns = header.map((h) => all.find((c) => norm(c.label) === norm(h) || norm(c.key) === norm(h)));
    if (!columns.some(Boolean)) return 'None of the columns of the file belong to this register. Export it to see the names.';
    if (!data.length) return 'The file has no rows';
    return data.map((cells) => {
      const row: Record<string, CellValue> = {};
      columns.forEach((c, i) => {
        const v = (cells[i] ?? '').trim();
        if (!c || !v || v === '-') return;
        const time = c.type === 'date' || c.type === 'datetime' ? toTime(v) : null;
        // What can't be read is sent as it is, so the service names it
        if (time !== null) row[c.key] = c.type === 'date' ? isoDay(new Date(time)) : new Date(time).toISOString();
        else row[c.key] = isNumericType(c.type) && /^\(?-?[\d.,\s]+\)?%?$/.test(v) ? toNumber(v) : v;
      });
      return row;
    });
  }

  // ===== Reports =====

  private toRun(r: RunDto): ReportRun {
    return { id: r.id, name: r.status === 'Failed' ? `${r.name} (failed)` : r.name, period: r.period, generatedOn: String(showTime(r.generatedOn) ?? ''), generatedBy: r.generatedBy ?? '-', format: r.format, slug: r.slug, fileName: r.fileName ?? undefined };
  }

  private fill<T>(list: T[], items: T[]): void {
    list.splice(0, list.length, ...items);
  }

  private loadRuns(): void {
    this.call(this.api.runs(), (runs) => this.fill(this.store.reportHistory, runs.map((r) => this.toRun(r))), (err) => this.notify(failureText(err, 'The report history could not be loaded.')));
  }

  private loadSchedules(): void {
    this.call(this.api.schedules(), (list) => this.fill(this.store.schedules, list.map((s) => ({
      id: s.id, name: s.name, frequency: s.frequency, recipients: s.recipients.join(', '), format: s.format, nextRun: String(showTime(s.nextRun) ?? '')
    }))), (err) => this.notify(failureText(err, 'The scheduled reports could not be loaded.')));
  }

  /** Generates a report in the service, which keeps it, and downloads it. */
  private generate(name: string, slug: string | undefined, over: Record<string, unknown> = {}): void {
    if (this.busy) return;
    this.busy = true;
    this.notify(`Generating ${name}…`);
    this.call(this.api.run({ name, slug, format: 'CSV', ...this.query, ...over }), (r) => {
      this.busy = false;
      const run = this.toRun(r);
      this.store.reportHistory.unshift(run);
      this.notify(`${name} generated`);
      this.downloadRun(run);
    }, (err) => {
      this.busy = false;
      this.notify(failureText(err, 'The report could not be generated.'));
    });
  }

  override get registerReports(): { title: string; desc: string; run: () => void }[] {
    const reports = super.registerReports;
    const by = [undefined, ...(this.reg?.filters.map((f) => f.key) ?? [])];
    const rows = () => ({ keys: this.filtered.map((r) => this.idOf(r)) });
    return reports.map((r, i) => ({
      ...r,
      run: () => {
        if (!this.screen) this.refused('add');
        else this.generate(r.title, this.slug, by[i] ? { ...rows(), groupBy: by[i] } : { ...rows(), columns: this.reg!.columns.map((c) => c.key) });
      }
    }));
  }

  override runRegisterReport(r: { title: string; run: () => void }): void {
    r.run();
  }

  override runReport(item: { title: string; slug?: string }): void {
    this.generate(item.title, item.slug);
  }

  override downloadRun(run: ReportRun): void {
    if (!run.id) return;
    this.call(this.api.file(run.id), (blob) => {
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url;
      a.download = run.fileName ?? `${run.name}.${run.format.toLowerCase()}`;
      a.click();
      setTimeout(() => URL.revokeObjectURL(url), 1000);
    }, () => this.notify('The report has no file to download.'));
  }

  /** Asked by the open drawer again and again: loaded once, then the same object */
  override previewRows(run: ReportRun): { cols: Column[]; rows: Row[] } {
    const id = run.id ?? '';
    const ready = this.previews.get(id);
    if (ready) return ready;
    const note = (label: string) => ({ cols: [{ key: 'c0', label }], rows: [] });
    const waiting = note('Loading…');
    this.previews.set(id, waiting);
    setTimeout(() =>
      this.call(this.api.preview(id), (p) => this.previews.set(id, {
        cols: p.columns.map((label, i) => ({ key: `c${i}`, label })), rows: p.rows.map((r) => Object.fromEntries(r.map((v, i) => [`c${i}`, v])))
      }), (err) => this.previews.set(id, note(failureText(err, 'The preview could not be loaded.')))));
    return waiting;
  }

  override saveSchedule(): void {
    const d = this.drawer;
    if (!d || d.kind !== 'schedule' || this.busy) return;
    const v = d.values;
    const recipients = v['recipients'].split(/[,;\s]+/).filter(Boolean);
    if (!recipients.length || !v['start']) {
      d.error = 'Fill in Recipients and First Run.';
      return;
    }
    const item = this.allWidgets().flatMap((w) => (w.type === 'reports' ? w.items : [])).find((i) => i.title === v['name']);
    this.busy = true;
    d.error = '';
    this.call(this.api.addSchedule({ name: v['name'], slug: item?.slug, format: v['format'], frequency: v['frequency'], recipients, start: v['start'], site: this.query['site'] }), () => {
      this.busy = false;
      if (this.drawer === d) this.drawer = null;
      this.notify('Report scheduled');
      this.loadSchedules();
    }, (err) => {
      this.busy = false;
      d.error = failureText(err, 'The report could not be scheduled.');
    });
  }

  override removeSchedule(i: number): void {
    const schedule = this.store.schedules[i];
    if (!schedule?.id || this.busy) return;
    this.busy = true;
    this.call(this.api.removeSchedule(schedule.id), () => {
      this.busy = false;
      this.fill(this.store.schedules, this.store.schedules.filter((s) => s !== schedule));
      this.notify('Schedule removed');
    }, (err) => {
      this.busy = false;
      this.notify(failureText(err, 'The schedule could not be removed.'));
    });
  }

  override get builderPages(): { slug: string; title: string }[] {
    return [...super.builderPages, ...Object.values(VALUATION_PAGES).map((p) => p()).map((p) => ({ slug: p.slug, title: p.title }))];
  }

  protected override pageOf(slug: string): FinPageConfig | undefined {
    const page = super.pageOf(slug);
    return page && { ...page, register: page.register && { ...page.register, columns: this.columnsOf(slug) } };
  }

  override get builderColumns(): Column[] {
    return this.columnsOf(this.builderSlug);
  }

  private readonly columnCache = new Map<string, Column[]>();

  /** The columns of a screen; labels without the currency, which is only known once a report has run */
  private columnsOf(slug: string): Column[] {
    let columns = this.columnCache.get(slug);
    if (!columns) this.columnCache.set(slug, (columns = liveColumns(slug).map((c) => ({ ...c, label: c.label.replace(/ \(INR\)$/, '') }))));
    return columns;
  }

  override runBuilder(): void {
    const page = this.builderPages.find((p) => p.slug === this.builderSlug);
    if (page && this.builderCols.size) this.generate(`Custom: ${page.title}`, page.slug, { columns: [...this.builderCols] });
  }

  // ===== Documents =====

  override openDocument(doc: { title: string; url?: string }): void {
    const url = doc.url?.startsWith('/') ? environment.mediaApiUrl.replace(/\/$/, '') + doc.url : (doc.url ?? '');
    if (/^https?:\/\//i.test(url)) window.open(url, '_blank', 'noopener');
    else this.notify(`${doc.title} can't be opened`);
  }
}
