import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  CircleAlert, CircleCheck, ClipboardList, Clock, Download, EllipsisVertical, LayoutGrid, Layers, List, LucideAngularModule, Paperclip, Pencil, Plus,
  RefreshCw, Search, Settings, TriangleAlert, Upload, X, ChartColumnIncreasing
} from 'lucide-angular';
import { DateScopeService, SiteScopeService } from 'shared-ui';
import { Kpi, MkCard, MkKpis, MkPageHead, MkTimeline, MkToast, TimelineStep, Toast, dateTimeLabel, downloadCsv, nextId, num } from '../../../kit';
import { batchText } from '../../../shared/platform-api';
import { CartesianChart, DonutChart, RA_COLORS } from '../../../kit/charts';
import { IeeRecord, REC_TYPES, RecType, TREND_CLOSED, TREND_LABELS, TREND_REPORTED } from '../iee-data';
import { IEE_CRUMBS, IeePager, IeeStatus, IeeStore, IeeType, KIND_ICONS, avatarOf, downloadText, ieeTone, pageRows, slaLabel } from '../iee-common';
import { average, figure, lately, months, resolutionHours } from '../iee-api';
import {
  AVG_RESOLUTION, DETAIL_TABS, DetailTab, EMPTY_FORM, ESCALATION_LEVELS, INCIDENT_KPI_BASE, IncidentForm, IncidentTab, SLA_HOURS, WORKFLOW_STEPS
} from './incidents.data';

@Component({
  selector: 'sps-issue-exception-incidents',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkCard, MkTimeline, MkToast, CartesianChart, DonutChart, IeeType, IeeStatus, IeePager],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../iee-common.css', './incidents.css'],
  templateUrl: './incidents.html'
})
export class IncidentsPage {
  protected readonly store = inject(IeeStore);
  private readonly toast = inject(Toast);
  /** Site chosen in the header */
  private readonly siteScope = inject(SiteScopeService);
  /** Date range chosen in the header (by created date) */
  private readonly dateScope = inject(DateScopeService);

  protected readonly crumbs = [...IEE_CRUMBS, { label: 'Incident / Defect / Issue' }];
  protected readonly icons = {
    TriangleAlert, Plus, Search, List, LayoutGrid, Pencil, EllipsisVertical, X, Clock, Download, Upload, Paperclip, CircleCheck, Settings, Layers, ChartColumnIncreasing
  };
  protected readonly tabIcons = { Incident: TriangleAlert, Defect: Settings, Issue: Layers, All: LayoutGrid, sla: Clock, reports: ChartColumnIncreasing };
  protected readonly kindIcons = KIND_ICONS;
  protected readonly types = REC_TYPES;
  protected readonly priorities = this.store.priorities;
  protected readonly statuses = this.store.statuses;
  protected readonly categories = this.store.categories;
  protected readonly people = this.store.people;
  protected readonly locations = this.store.locations;
  protected readonly detailTabs = DETAIL_TABS;
  protected readonly escalation = computed(() => (this.store.api ? this.store.options()?.escalation ?? [] : ESCALATION_LEVELS));
  protected readonly slaLabel = slaLabel;
  protected readonly avatarOf = avatarOf;
  protected readonly tone = ieeTone;

  protected readonly tabs: { key: IncidentTab; label: string }[] = [
    { key: 'Incident', label: 'Incident' },
    { key: 'Defect', label: 'Defect' },
    { key: 'Issue', label: 'Issue' },
    { key: 'All', label: 'All Records' },
    { key: 'sla', label: 'SLA & Escalation' },
    { key: 'reports', label: 'Reports & Analytics' }
  ];
  // Opens on All Records so the list matches the design's mixed list
  protected readonly tab = signal<IncidentTab>('All');

  /* ----- filters ----- */
  protected readonly search = signal('');
  protected readonly category = signal('All');
  protected readonly priority = signal('All');
  protected readonly status = signal('All');
  protected readonly layout = signal<'list' | 'grid'>('list');
  protected readonly page = signal(1);
  protected readonly size = signal(10);

  protected readonly records = this.store.records;
  /** Records at the header site (records without a location stay visible), created in the header date range */
  protected readonly siteRecords = computed(() => this.records().filter((r) => (!r.location || r.location === '–' || this.siteScope.matches(r.location)) && this.dateScope.matches(r.createdOn)));
  protected readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const t = this.tab();
    return this.siteRecords().filter((r) =>
      (t === 'All' || t === 'sla' || t === 'reports' || r.type === t) &&
      (this.category() === 'All' || r.category === this.category()) &&
      (this.priority() === 'All' || r.priority === this.priority()) &&
      (this.status() === 'All' || r.status === this.status()) &&
      (!q || `${r.ref} ${r.title} ${r.asset} ${r.location} ${r.assignee} ${r.reportedBy} ${r.category}`.toLowerCase().includes(q))
    );
  });
  protected readonly paged = computed(() => pageRows(this.filtered(), this.page(), this.size()));

  /* ----- KPIs ----- */
  protected readonly kpis = computed<Kpi[]>(() => {
    const rows = this.siteRecords();
    const count = (fn: (r: IeeRecord) => boolean) => rows.filter(fn).length;
    if (this.store.api) {
      const done = rows.filter((r) => r.status === 'Resolved' || r.status === 'Closed');
      return [
        { label: 'Total Records', value: num(rows.length), icon: ClipboardList, tone: 'white' },
        { label: 'Open', value: num(count((r) => r.status === 'Open')), icon: CircleCheck, tone: 'white' },
        { label: 'In Progress', value: num(count((r) => r.status === 'In Progress')), icon: RefreshCw, tone: 'white' },
        { label: 'Overdue', value: num(count((r) => r.slaMins !== null && r.slaMins <= 0)), icon: CircleAlert, tone: 'red' },
        { label: 'Resolved (7 Days)', value: num(done.filter((r) => lately(r.resolvedAt ?? r.closedAt)).length), icon: CircleCheck, tone: 'white' },
        { label: 'Avg. Resolution Time', value: figure(average(done.map(resolutionHours)), ' hrs'), icon: Clock, tone: 'white' }
      ];
    }
    // The base figures are for all sites and dates; one site or date range counts only its records
    const b = this.siteScope.isAll() && this.dateScope.isAll() ? INCIDENT_KPI_BASE : { total: 0, open: 0, inProgress: 0, overdue: 0, resolved: 0 };
    return [
      { label: 'Total Records', value: num(b.total + rows.length), icon: ClipboardList, tone: 'white' },
      { label: 'Open', value: num(b.open + count((r) => r.status === 'Open')), icon: CircleCheck, tone: 'white' },
      { label: 'In Progress', value: num(b.inProgress + count((r) => r.status === 'In Progress')), icon: RefreshCw, tone: 'white' },
      { label: 'Overdue', value: num(b.overdue + count((r) => r.slaMins !== null && r.slaMins <= 0)), icon: CircleAlert, tone: 'red' },
      { label: 'Resolved (7 Days)', value: num(b.resolved + count((r) => r.status === 'Resolved' || r.status === 'Closed')), icon: CircleCheck, tone: 'white' },
      { label: 'Avg. Resolution Time', value: AVG_RESOLUTION, icon: Clock, tone: 'white' }
    ];
  });

  /* ----- selection / detail ----- */
  protected readonly selectedRef = signal(this.store.api ? this.store.selectedRef() : 'INC-100478');
  protected readonly selected = computed<IeeRecord | null>(() => this.siteRecords().find((r) => r.ref === this.selectedRef()) ?? this.filtered()[0] ?? null);
  protected readonly detailTab = signal<DetailTab>('summary');
  protected readonly checked = signal<Set<string>>(new Set());
  protected readonly allChecked = computed(() => this.paged().length > 0 && this.paged().every((r) => this.checked().has(r.ref)));
  protected readonly menuRef = signal<string | null>(null);
  protected readonly confirmDelete = signal<string | null>(null);
  /** Reopening needs a reason (api mode) */
  protected readonly reopening = signal<string | null>(null);
  protected readonly reason = signal('');

  protected readonly workflow = computed<TimelineStep[]>(() => {
    const r = this.selected();
    const at = r ? WORKFLOW_STEPS.indexOf(r.status) : 0;
    return WORKFLOW_STEPS.map((s, i) => ({ label: s, state: i < at || (i === at && s === 'Closed') ? 'done' : i === at ? 'current' : 'todo' }));
  });

  protected readonly escalationLevel = computed(() => {
    const m = this.selected()?.slaMins;
    if (this.store.api) return m === null || m === undefined ? 'None' : this.selected()!.level ? `L${this.selected()!.level}` : 'None yet';
    if (m === null || m === undefined) return 'None (resolved)';
    return m <= 0 ? 'L3' : m < 120 ? 'L2' : 'L1';
  });

  protected readonly attachments = computed(() => {
    const r = this.selected();
    return r ? [
      ...(r.files ?? []).map((a) => ({ name: a.name, kind: a.kind, meta: a.size, url: a.url })), ...(r.evidence ?? []).map((e) => ({ name: e.name, kind: e.kind, meta: e.source, url: e.url })),
      ...(r.closure?.attachments ?? []).map((a) => ({ name: a.name, kind: a.kind, meta: a.size, url: a.url }))
    ] : [];
  });

  /* ----- SLA tab ----- */
  protected readonly slaRows = computed(() =>
    this.filtered().map((r) => (this.store.api ? {
      r,
      target: this.store.options()?.resolutionHours[r.priority] ?? null,
      state: r.sla === 'Within SLA' ? (r.slaMins === null ? 'Met' : 'On Track') : r.sla ?? '–',
      level: r.slaMins === null || !r.level ? '–' : `L${r.level}`
    } : {
      r,
      target: SLA_HOURS[r.priority],
      state: r.slaMins === null ? 'Met' : r.slaMins <= 0 ? 'Breached' : r.slaMins < 240 && r.priority === 'High' ? 'At Risk' : 'On Track',
      level: r.slaMins === null ? '–' : r.slaMins <= 0 ? 'L3' : r.slaMins < 120 ? 'L2' : 'L1'
    }))
  );

  /* ----- reports tab ----- */
  protected readonly typeSlices = computed(() => [
    { name: 'Incident', value: this.siteRecords().filter((r) => r.type === 'Incident').length, color: RA_COLORS.red },
    { name: 'Defect', value: this.siteRecords().filter((r) => r.type === 'Defect').length, color: RA_COLORS.blue },
    { name: 'Issue', value: this.siteRecords().filter((r) => r.type === 'Issue').length, color: RA_COLORS.violet }
  ]);
  protected readonly categoryLabels = computed(() => [...new Set(this.siteRecords().map((r) => r.category))]);
  protected readonly categorySeries = computed(() => [
    { name: 'Records', type: 'bar' as const, color: RA_COLORS.purple, values: this.categoryLabels().map((c) => this.siteRecords().filter((r) => r.category === c).length) }
  ]);
  private readonly trend = months();
  protected readonly trendLabels = this.store.api ? this.trend.labels : TREND_LABELS;
  protected readonly trendSeries = computed(() => [
    { name: 'Reported', values: this.store.api ? this.trend.count(this.siteRecords().map((r) => r.createdAt)) : TREND_REPORTED, color: RA_COLORS.purple, type: 'bar' as const },
    { name: 'Resolved', values: this.store.api ? this.trend.count(this.siteRecords().map((r) => r.resolvedAt ?? r.closedAt)) : TREND_CLOSED, color: RA_COLORS.green, type: 'line' as const }
  ]);

  /* ----- drawer ----- */
  protected readonly drawerOpen = signal(false);
  protected readonly editRef = signal<string | null>(null);
  protected form: IncidentForm = { ...EMPTY_FORM };
  protected readonly submitted = signal(false);
  /** The statuses a record can be given here (Closed is given on the Closure page, api mode), and the one it has */
  protected readonly statusChoices = computed(() => {
    const now = this.store.find(this.editRef() ?? '')?.status;
    return now && !this.store.editable().includes(now) ? [...this.store.editable(), now] : this.store.editable();
  });

  constructor() {
    this.store.open();
    // A new header site or date range: back to page 1, and untick records out of scope
    effect(() => {
      this.siteScope.selected();
      this.dateScope.value();
      untracked(() => {
        this.page.set(1);
        const inScope = new Set(this.siteRecords().map((r) => r.ref));
        this.checked.update((set) => new Set([...set].filter((ref) => inScope.has(ref))));
      });
    });
  }

  protected setTab(t: IncidentTab): void {
    this.tab.set(t);
    this.page.set(1);
  }

  protected setFilter(sig: { set: (v: string) => void }, value: string): void {
    sig.set(value);
    this.page.set(1);
  }

  protected select(r: IeeRecord): void {
    this.selectedRef.set(r.ref);
    this.store.selectedRef.set(r.ref);
  }

  protected toggleCheck(ref: string, on: boolean): void {
    const next = new Set(this.checked());
    if (on) next.add(ref); else next.delete(ref);
    this.checked.set(next);
  }

  protected toggleAll(on: boolean): void {
    const next = new Set(this.checked());
    this.paged().forEach((r) => (on ? next.add(r.ref) : next.delete(r.ref)));
    this.checked.set(next);
  }

  protected clearChecked(): void {
    this.checked.set(new Set());
  }

  protected resolveChecked(): void {
    const refs = [...this.checked()];
    if (this.store.api) {
      const rows = this.records().filter((r) => refs.includes(r.ref) && !['Resolved', 'Closed', 'Cancelled'].includes(r.status));
      if (!rows.length) { this.toast.show('The selected records are finished already'); return; }
      this.store.resolve(rows, (refused) => {
        this.clearChecked();
        this.toast.show(batchText(rows.length, refused, 'record(s) marked resolved'));
      });
      return;
    }
    refs.forEach((ref) => this.setStatus(ref, 'Resolved', false));
    this.checked.set(new Set());
    this.toast.show(`${refs.length} record(s) marked resolved`);
  }

  protected setStatus(ref: string, status: 'Resolved' | 'In Progress', notify = true): void {
    const id = this.store.find(ref)?.id;
    if (this.store.api) {
      if (id) this.store.change('records', id, id, { status }, () => { this.menuRef.set(null); this.toast.show(`${ref} marked ${status.toLowerCase()}`); });
      return;
    }
    this.store.update(ref, (r) => ({
      ...r, status, slaMins: status === 'Resolved' ? null : r.slaMins, updated: this.shortNow(),
      history: [...r.history, { at: dateTimeLabel(), text: `Status changed to ${status}`, by: 'Demo Admin' }]
    }));
    this.menuRef.set(null);
    if (notify) this.toast.show(`${ref} marked ${status.toLowerCase()}`);
  }

  protected askReopen(r: IeeRecord): void {
    if (!this.store.api) { this.setStatus(r.ref, 'In Progress'); return; }
    this.reason.set('');
    this.reopening.set(r.ref);
  }

  protected reopen(r: IeeRecord): void {
    this.store.reopen(r, this.reason().trim(), () => {
      this.menuRef.set(null);
      this.reopening.set(null);
      this.toast.show(`${r.ref} reopened`);
    });
  }

  protected remove(ref: string): void {
    const id = this.store.find(ref)?.id;
    if (this.store.api) {
      if (id) this.store.erase('records', id, id, () => {
        this.confirmDelete.set(null);
        this.menuRef.set(null);
        this.toggleCheck(ref, false);
        this.toast.show(`${ref} deleted`);
      });
      return;
    }
    this.store.remove(ref);
    this.confirmDelete.set(null);
    this.menuRef.set(null);
    this.toast.show(`${ref} deleted`);
  }

  protected openCreate(): void {
    this.form = { ...EMPTY_FORM };
    this.editRef.set(null);
    this.submitted.set(false);
    this.drawerOpen.set(true);
  }

  protected openEdit(r: IeeRecord): void {
    this.form = {
      type: r.type, title: r.title, category: r.category, priority: r.priority, status: r.status,
      asset: r.asset, location: r.location, assignee: r.assigneeKey ?? r.assignee, description: r.description
    };
    if (this.store.api) for (const k of ['asset', 'location'] as const) if (this.form[k] === '–') this.form[k] = '';
    this.editRef.set(r.ref);
    this.submitted.set(false);
    this.menuRef.set(null);
    this.drawerOpen.set(true);
  }

  protected invalid(field: keyof IncidentForm): boolean {
    return this.submitted() && !String(this.form[field]).trim();
  }

  protected save(): void {
    this.submitted.set(true);
    const f = this.form;
    if (!f.type || !f.title.trim() || !f.category || !f.priority || !f.assignee) return;
    const type = f.type as RecType;
    const priority = f.priority;
    const editing = this.editRef();
    if (this.store.api) { this.send(editing); return; }
    if (editing) {
      this.store.update(editing, (r) => ({
        ...r, type, priority, title: f.title.trim(), category: f.category, status: f.status, asset: f.asset, location: f.location,
        assignee: f.assignee, description: f.description, updated: this.shortNow(),
        history: [...r.history, { at: dateTimeLabel(), text: 'Record updated', by: 'Demo Admin' }]
      }));
      this.toast.show(`${editing} updated`);
    } else {
      const prefix = type === 'Incident' ? 'INC-' : type === 'Defect' ? 'DEF-' : 'ISS-';
      const ref = nextId(this.records().map((r) => r.ref).filter((x) => x.startsWith(prefix)), prefix, 6);
      const due = new Date(Date.now() + SLA_HOURS[priority] * 3600_000);
      this.store.add({
        ref, type, priority, title: f.title.trim(), category: f.category, status: 'Open', slaMins: SLA_HOURS[priority] * 60,
        assignee: f.assignee, updated: this.shortNow(), asset: f.asset || '–', location: f.location || '–', reportedBy: 'Demo Admin',
        createdOn: dateTimeLabel(), slaDue: dateTimeLabel(due), description: f.description,
        history: [{ at: dateTimeLabel(), text: `${type} created`, by: 'Demo Admin' }]
      });
      this.selectedRef.set(ref);
      this.tab.set('All');
      this.page.set(1);
      this.toast.show(`${ref} created`);
    }
    this.drawerOpen.set(false);
  }

  private send(editing: string | null): void {
    const f = this.form;
    const body = {
      type: f.type, title: f.title.trim(), category: f.category, priority: f.priority, assignedTo: f.assignee, asset: f.asset.trim(), location: f.location, description: f.description.trim()
    };
    const r = editing ? this.store.find(editing) : undefined;
    if (!editing) {
      this.store.report(body, (saved) => {
        this.selectedRef.set(saved.number);
        this.store.selectedRef.set(saved.number);
        this.setTab('All');
        this.drawerOpen.set(false);
        this.toast.show(`${saved.number} created`);
      });
    } else if (r) {
      // An assignee who has left since stays until another is chosen
      this.store.change('records', r.id!, r.id!, { ...body, assignedTo: f.assignee === r.assigneeKey ? null : f.assignee, status: f.status === r.status ? null : f.status }, () => {
        this.drawerOpen.set(false);
        this.toast.show(`${editing} updated`);
      });
    }
  }

  protected addAttachment(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    const r = this.selected();
    if (!file || !r) return;
    if (this.store.api) {
      input.value = '';
      this.store.attach(r, 'records', file, () => this.toast.show(`${file.name} attached to ${r.ref}`));
      return;
    }
    this.store.update(r.ref, (x) => ({ ...x, evidence: [...(x.evidence ?? []), { name: file.name, source: 'Upload', addedOn: this.shortNow(), kind: file.type.startsWith('image') ? 'photo' : 'doc' }] }));
    input.value = '';
    this.toast.show(`${file.name} attached to ${r.ref}`);
  }

  protected downloadFile(name: string, url?: string | null): void {
    if (this.store.api) { this.store.openFile({ name, url }); return; }
    downloadText(`${name}.txt`, `${name}\nRecord: ${this.selected()?.ref ?? ''}`);
    this.toast.show(`Downloading ${name}`);
  }

  protected exportCsv(): void {
    downloadCsv('incidents-defects-issues', ['Ref. No.', 'Title / Summary', 'Type', 'Category', 'Priority', 'Status', 'SLA', 'Assigned To', 'Updated'],
      this.filtered().map((r) => [r.ref, r.title, r.type, r.category, r.priority, r.status, slaLabel(r.slaMins), r.assignee, r.updated]));
    this.toast.show('Records exported');
  }

  private shortNow(): string {
    return dateTimeLabel().replace(/ \d{4},/, '');
  }
}
