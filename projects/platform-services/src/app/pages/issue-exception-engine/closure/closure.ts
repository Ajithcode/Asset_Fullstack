import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService } from 'shared-ui';
import {
  ArrowRight, Calendar, ChartColumnIncreasing, CircleCheck, ClipboardCheck, ClipboardList, Clock, Download, EllipsisVertical, LayoutGrid, List,
  LucideAngularModule, LucideIconData, Paperclip, Pencil, RefreshCw, Search, Settings, SquareCheckBig, Target, Upload, Users
} from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, MkToast, Toast, dateTimeLabel, num } from '../../../kit';
import { IeeRecord, REC_TYPES } from '../iee-data';
import {
  Filled, IEE_CRUMBS, IeeExtraView, IeePager, IeeStatus, IeeStore, IeeTabs, IeeType, IeeView, KIND_ICONS, avatarOf, downloadText, ieeTone, isoDateTimeLabel, nowLocal, pageRows, zeroBase
} from '../iee-common';
import { average, figure, fromLocal, share } from '../iee-api';
import {
  AVG_CLOSURE_TIME, CLOSURE_DETAIL_TABS, CLOSURE_FILTERS, CLOSURE_KPI_BASE, CLOSURE_WORKFLOW, ClosureDetailTab, REOPENED, REOPENED_SHARE, ResolutionForm,
  SLA_CLOSURE_RATE
} from './closure.data';

const WORKFLOW_ICONS: LucideIconData[] = [SquareCheckBig, ClipboardCheck, Users, CircleCheck];
const REQUIRED: (keyof ResolutionForm)[] = ['summary', 'method', 'verifiedBy', 'verifiedOn'];

/** "3 days 15 min" between two "27 Nov 2026 10:35"-style labels */
function durationLabel(from: string, to: Date): string {
  const start = Date.parse(from);
  if (Number.isNaN(start)) return '–';
  const mins = Math.max(0, Math.round((to.getTime() - start) / 60000));
  const d = Math.floor(mins / 1440);
  const h = Math.floor((mins % 1440) / 60);
  const m = mins % 60;
  return [d && `${d} day${d > 1 ? 's' : ''}`, h && `${h} h`, `${m} min`].filter(Boolean).join(' ');
}

@Component({
  selector: 'sps-issue-exception-closure',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, IeeTabs, IeeExtraView, IeeType, IeeStatus, IeePager],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../iee-common.css', './closure.css'],
  templateUrl: './closure.html'
})
export class ClosurePage {
  protected readonly store = inject(IeeStore);
  private readonly toast = inject(Toast);
  /** Date range chosen in the header (by the record's created date) */
  private readonly dateScope = inject(DateScopeService);

  protected readonly crumbs = [...IEE_CRUMBS, { label: 'Closure' }];
  protected readonly icons = {
    CircleCheck, Search, List, LayoutGrid, Pencil, EllipsisVertical, Download, Upload, Paperclip, Calendar, Clock, ArrowRight, Settings, ChartColumnIncreasing
  };
  protected readonly workflowIcons = WORKFLOW_ICONS;
  protected readonly workflow = CLOSURE_WORKFLOW;
  protected readonly kindIcons = KIND_ICONS;
  protected readonly detailTabs = CLOSURE_DETAIL_TABS;
  protected readonly statusFilters = CLOSURE_FILTERS;
  protected readonly types = REC_TYPES;
  protected readonly priorities = this.store.priorities;
  protected readonly methods = this.store.methods;
  protected readonly people = this.store.people;
  protected readonly avatarOf = avatarOf;
  protected readonly tone = ieeTone;
  protected readonly isoDateTimeLabel = isoDateTimeLabel;

  protected readonly view = signal<IeeView>('main');
  protected readonly detailTab = signal<ClosureDetailTab>('resolution');

  /* ----- list ----- */
  protected readonly search = signal('');
  protected readonly type = signal('All');
  protected readonly priority = signal('All');
  protected readonly status = signal('To Close');
  protected readonly layout = signal<'list' | 'grid'>('list');
  protected readonly page = signal(1);
  protected readonly size = signal(10);
  protected readonly menuRef = signal<string | null>(null);
  protected readonly checked = signal<Set<string>>(new Set());
  /** Reopening needs a reason (api mode) */
  protected readonly reopening = signal<string | null>(null);
  protected readonly reason = signal('');
  /** Api mode: rejecting the closure sends it back to verification and needs a comment */
  protected readonly rejectOpen = signal(false);
  protected readonly rejectComment = signal('');

  protected readonly withClosure = computed(() => this.store.lifecycle().filter((r) => !!r.closure && this.dateScope.matches(r.createdOn)));
  protected readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const s = this.status();
    return this.withClosure().filter((r) => {
      const cs = r.closure!.status;
      return (this.type() === 'All' || r.type === this.type()) &&
        (this.priority() === 'All' || r.priority === this.priority()) &&
        (s === 'All' || (s === 'To Close' ? cs !== 'Closed' : cs === s)) &&
        (!q || `${r.ref} ${r.title} ${r.asset}`.toLowerCase().includes(q));
    });
  });
  protected readonly paged = computed(() => pageRows(this.filtered(), this.page(), this.size()));
  protected readonly selected = this.store.selected;

  protected readonly kpis = computed<Kpi[]>(() => {
    const rows = this.withClosure();
    const closed = rows.filter((r) => r.closure!.status === 'Closed').length;
    if (this.store.api) {
      const done = rows.filter((r) => r.closure!.status === 'Closed');
      const timed = done.filter((r) => r.closure!.slaStatus !== '–');
      const reopened = rows.filter((r) => !!r.reopened).length;
      return [
        { label: 'Total to Close', value: num(rows.length), icon: ClipboardList, tone: 'white' },
        { label: 'Closed', value: num(closed), icon: CircleCheck, tone: 'white' },
        { label: 'Pending Closure', value: num(rows.length - closed), icon: RefreshCw, tone: 'white' },
        { label: 'Avg. Closure Time', value: figure(average(done.map((r) => r.closure!.days)), ' days'), icon: Clock, tone: 'white' },
        { label: 'SLA Closure Rate', value: share(timed.filter((r) => r.closure!.slaStatus !== 'Breached').length, timed.length), icon: Target, tone: 'white' },
        { label: 'Reopened', value: num(reopened), suffix: rows.length ? `(${share(reopened, rows.length)})` : undefined, icon: ChartColumnIncreasing, tone: 'white' }
      ];
    }
    // The base figures are for all dates; a header date range counts only its records
    const b = this.dateScope.isAll() ? CLOSURE_KPI_BASE : zeroBase(CLOSURE_KPI_BASE);
    return [
      { label: 'Total to Close', value: num(b.total + rows.length), icon: ClipboardList, tone: 'white' },
      { label: 'Closed', value: num(b.closed + closed), icon: CircleCheck, tone: 'white' },
      { label: 'Pending Closure', value: num(b.pending + rows.length - closed), icon: RefreshCw, tone: 'white' },
      { label: 'Avg. Closure Time', value: AVG_CLOSURE_TIME, icon: Clock, tone: 'white' },
      { label: 'SLA Closure Rate', value: SLA_CLOSURE_RATE, icon: Target, tone: 'white' },
      { label: 'Reopened', value: REOPENED, suffix: REOPENED_SHARE, icon: ChartColumnIncreasing, tone: 'white' }
    ];
  });

  /** Which closure workflow steps are done for the selected record */
  protected readonly workflowDone = computed(() => {
    const c = this.selected()?.closure;
    if (!c) return [false, false, false, false];
    const verified = !!c.verifiedBy && !!c.verifiedOn;
    return [c.resolution === 'Resolved', verified, (verified || !this.store.api) && c.approvals.every((a) => a.state === 'Approved'), c.status === 'Closed'];
  });

  /* ----- resolution form ----- */
  protected form: ResolutionForm = this.formOf(null);
  protected readonly submitted = signal(false);
  private readonly filled = new Filled<ResolutionForm>(this.store.api);

  constructor() {
    this.store.open();
    // New header date range: back to page 1
    effect(() => {
      this.dateScope.value();
      untracked(() => this.page.set(1));
    });
    effect(() => {
      this.selected();
      untracked(() => this.refill());
    });
  }

  protected setFilter(sig: { set: (v: string) => void }, value: string): void {
    sig.set(value);
    this.page.set(1);
  }

  protected select(r: IeeRecord, tab?: ClosureDetailTab): void {
    this.store.selectedRef.set(r.ref);
    this.refill();  // at once: the menu's Close record goes on with this record's form
    if (tab) this.detailTab.set(tab);
    this.menuRef.set(null);
  }

  private refill(): void {
    const r = this.selected();
    const form = this.filled.fill(r?.ref, this.form, this.formOf(r));
    if (form === this.form) return;
    this.form = form;
    this.submitted.set(false);
  }

  /** The form as the server takes it; a time not changed goes back exactly as it came (another one needs new approvals) */
  private resolution(r: IeeRecord): object {
    const f = this.trimmed();
    const c = r.closure!;
    return {
      resolutionSummary: f.summary, verificationMethod: f.method, verifiedBy: f.verifiedBy, verificationDate: f.verifiedOn === c.verifiedOn ? c.verifiedAt : fromLocal(f.verifiedOn),
      closureRemarks: f.remarks
    };
  }

  protected toggleCheck(ref: string, on: boolean): void {
    const next = new Set(this.checked());
    if (on) next.add(ref); else next.delete(ref);
    this.checked.set(next);
  }

  protected toggleAll(on: boolean): void {
    this.checked.set(on ? new Set(this.paged().map((r) => r.ref)) : new Set());
  }

  protected allChecked(): boolean {
    return this.paged().length > 0 && this.paged().every((r) => this.checked().has(r.ref));
  }

  protected invalid(field: keyof ResolutionForm): boolean {
    return this.submitted() && !this.form[field].trim();
  }

  protected saveResolution(): void {
    this.submitted.set(true);
    const r = this.selected();
    if (!r?.closure || REQUIRED.some((f) => !this.form[f].trim())) return;
    if (this.store.api) {
      this.store.change('closures', r.id!, r.id!, this.resolution(r), () => { this.resetResolution(); this.toast.show(`Resolution saved for ${r.ref}`); });
      return;
    }
    this.patchClosure(r.ref, { ...this.trimmed() }, 'Resolution & verification updated');
    this.toast.show(`Resolution saved for ${r.ref}`);
  }

  protected resetResolution(): void {
    this.form = this.filled.again(this.selected()?.ref, this.formOf(this.selected()));
    this.submitted.set(false);
  }

  /** Validates the required resolution fields, then moves the record to Closed */
  protected closeRecord(): void {
    const r = this.selected();
    if (!r?.closure) {
      this.toast.show('Select a record to close');
      return;
    }
    if (r.closure.status === 'Closed') {
      this.toast.show(`${r.ref} is already closed`);
      return;
    }
    this.submitted.set(true);
    if (REQUIRED.some((f) => !this.form[f].trim())) {
      this.detailTab.set('resolution');
      this.toast.show('Complete the required resolution fields before closing');
      return;
    }
    if (this.store.api) {
      this.store.close(r, this.filled.edited(this.form) ? this.resolution(r) : null, () => {
        this.resetResolution();
        this.menuRef.set(null);
        this.toast.show(`${r.ref} closed`);
      });
      return;
    }
    const now = new Date();
    const closedOn = dateTimeLabel(now).replace(',', '');
    this.store.update(r.ref, (x) => ({
      ...x, status: 'Closed', slaMins: null, updated: dateTimeLabel(now).replace(/ \d{4},/, ''),
      inv: x.inv ? { ...x.inv, phase: 'Completed' } : x.inv,
      closure: {
        ...x.closure!, ...this.trimmed(), status: 'Closed', resolution: 'Resolved', closedOn, totalTime: durationLabel(x.closure!.openedOn, now)
      },
      history: [...x.history, { at: closedOn, text: 'Record closed', by: 'Demo Admin' }]
    }));
    this.menuRef.set(null);
    this.toast.show(`${r.ref} closed`);
  }

  protected askReopen(r: IeeRecord): void {
    if (!this.store.api) { this.reopen(r); return; }
    this.reason.set('');
    this.reopening.set(r.ref);
  }

  protected reopen(r: IeeRecord): void {
    if (this.store.api) {
      this.store.reopen(r, this.reason().trim(), () => {
        this.menuRef.set(null);
        this.reopening.set(null);
        this.toast.show(`${r.ref} reopened`);
      });
      return;
    }
    this.store.update(r.ref, (x) => ({
      ...x, status: 'In Progress',
      closure: { ...x.closure!, status: 'Pending Closure', closedOn: '–', totalTime: '–' },
      history: [...x.history, { at: dateTimeLabel(), text: 'Record reopened', by: 'Demo Admin' }]
    }));
    this.menuRef.set(null);
    this.toast.show(`${r.ref} reopened`);
  }

  protected approve(index: number): void {
    const r = this.selected();
    if (!r?.closure) return;
    if (this.store.api) {
      const role = r.closure.approvals[index]!.role;
      this.store.create('closures', `/${r.id}/approve`, r.id!, { role }, () => this.toast.show(`Approval recorded for ${role}`));
      return;
    }
    const approvals = r.closure.approvals.map((a, i) => (i === index ? { ...a, state: 'Approved' as const, on: dateTimeLabel().replace(',', '') } : a));
    this.patchClosure(r.ref, { approvals }, `Approved by ${approvals[index]!.name}`);
    this.toast.show(`Approval recorded for ${approvals[index]!.role}`);
  }

  protected reject(): void {
    const r = this.selected();
    const comment = this.rejectComment().trim();
    if (!this.store.api || !r?.id || !comment) return;
    this.store.create('closures', `/${r.id}/reject`, r.id, { comment }, () => {
      this.rejectOpen.set(false);
      this.rejectComment.set('');
      this.toast.show(`Closure of ${r.ref} rejected – back to verification`);
    });
  }

  protected upload(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    const r = this.selected();
    if (!file || !r?.closure) return;
    if (this.store.api) {
      input.value = '';
      this.store.attach(r, 'closures', file, () => this.toast.show(`${file.name} uploaded`));
      return;
    }
    const size = `${(file.size / 1048576).toFixed(1)} MB`;
    const kind = file.type.startsWith('image') ? 'photo' : file.name.toLowerCase().endsWith('.pdf') ? 'pdf' : 'doc';
    this.patchClosure(r.ref, { attachments: [...r.closure.attachments, { name: file.name, size, kind }] }, `${file.name} attached`);
    input.value = '';
    this.toast.show(`${file.name} uploaded`);
  }

  protected download(name: string, url?: string | null): void {
    if (this.store.api) { this.store.openFile({ name, url }); return; }
    downloadText(`${name}.txt`, `${name}\nRecord: ${this.selected()?.ref ?? ''}`);
    this.toast.show(`Downloading ${name}`);
  }

  protected setNow(): void {
    this.form.verifiedOn = nowLocal();
  }

  private trimmed(): ResolutionForm {
    const f = this.form;
    return { summary: f.summary.trim(), method: f.method, verifiedBy: f.verifiedBy, verifiedOn: f.verifiedOn, remarks: f.remarks.trim() };
  }

  private patchClosure(ref: string, patch: Partial<NonNullable<IeeRecord['closure']>>, note: string): void {
    this.store.update(ref, (x) => ({
      ...x, closure: { ...x.closure!, ...patch }, history: [...x.history, { at: dateTimeLabel(), text: note, by: 'Demo Admin' }]
    }));
  }

  private formOf(r: IeeRecord | null): ResolutionForm {
    const c = r?.closure;
    return { summary: c?.summary ?? '', method: c?.method ?? '', verifiedBy: c?.verifiedByKey ?? c?.verifiedBy ?? '', verifiedOn: c?.verifiedOn ?? '', remarks: c?.remarks ?? '' };
  }
}
