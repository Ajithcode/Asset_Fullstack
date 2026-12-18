import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService } from 'shared-ui';
import {
  ArrowRight, Calendar, ChartColumnIncreasing, CircleCheck, ClipboardCheck, ClipboardList, Clock, Download, EllipsisVertical, LayoutGrid, List,
  LucideAngularModule, LucideIconData, Paperclip, Pencil, RefreshCw, Search, Settings, SquareCheckBig, Target, Upload, Users
} from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, MkToast, Toast, dateTimeLabel, num } from '../../../kit';
import { IeeRecord, PEOPLE, PRIORITIES, REC_TYPES, VERIFY_METHODS } from '../iee-data';
import {
  IEE_CRUMBS, IeeExtraView, IeePager, IeeStatus, IeeStore, IeeTabs, IeeType, IeeView, KIND_ICONS, avatarOf, downloadText, ieeTone, isoDateTimeLabel, nowLocal, pageRows, zeroBase
} from '../iee-common';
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
  protected readonly priorities = PRIORITIES;
  protected readonly methods = VERIFY_METHODS;
  protected readonly people = PEOPLE;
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
    return [c.resolution === 'Resolved', !!c.verifiedBy && !!c.verifiedOn, c.approvals.every((a) => a.state === 'Approved'), c.status === 'Closed'];
  });

  /* ----- resolution form ----- */
  protected form: ResolutionForm = this.formOf(null);
  protected readonly submitted = signal(false);

  constructor() {
    // New header date range: back to page 1
    effect(() => {
      this.dateScope.value();
      untracked(() => this.page.set(1));
    });
    effect(() => {
      const r = this.selected();
      untracked(() => {
        this.form = this.formOf(r);
        this.submitted.set(false);
      });
    });
  }

  protected setFilter(sig: { set: (v: string) => void }, value: string): void {
    sig.set(value);
    this.page.set(1);
  }

  protected select(r: IeeRecord, tab?: ClosureDetailTab): void {
    this.store.selectedRef.set(r.ref);
    if (tab) this.detailTab.set(tab);
    this.menuRef.set(null);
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
    this.patchClosure(r.ref, { ...this.trimmed() }, 'Resolution & verification updated');
    this.toast.show(`Resolution saved for ${r.ref}`);
  }

  protected resetResolution(): void {
    this.form = this.formOf(this.selected());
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

  protected reopen(r: IeeRecord): void {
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
    const approvals = r.closure.approvals.map((a, i) => (i === index ? { ...a, state: 'Approved' as const, on: dateTimeLabel().replace(',', '') } : a));
    this.patchClosure(r.ref, { approvals }, `Approved by ${approvals[index]!.name}`);
    this.toast.show(`Approval recorded for ${approvals[index]!.role}`);
  }

  protected upload(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    const r = this.selected();
    if (!file || !r?.closure) return;
    const size = `${(file.size / 1048576).toFixed(1)} MB`;
    const kind = file.type.startsWith('image') ? 'photo' : file.name.toLowerCase().endsWith('.pdf') ? 'pdf' : 'doc';
    this.patchClosure(r.ref, { attachments: [...r.closure.attachments, { name: file.name, size, kind }] }, `${file.name} attached`);
    input.value = '';
    this.toast.show(`${file.name} uploaded`);
  }

  protected download(name: string): void {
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
    return { summary: c?.summary ?? '', method: c?.method ?? '', verifiedBy: c?.verifiedBy ?? '', verifiedOn: c?.verifiedOn ?? '', remarks: c?.remarks ?? '' };
  }
}
