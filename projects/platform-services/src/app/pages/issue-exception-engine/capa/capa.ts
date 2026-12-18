import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService } from 'shared-ui';
import { RouterLink } from '@angular/router';
import {
  ArrowRight, Calendar, ChartColumnIncreasing, CircleCheck, ClipboardList, EllipsisVertical, ExternalLink, LayoutGrid, List, LucideAngularModule,
  LucideIconData, Pencil, Plus, RefreshCw, Search, Settings, ShieldCheck, Target, Trash2, User, Wrench, X, CalendarCheck
} from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, MkToast, Toast, dateTimeLabel, num } from '../../../kit';
import { DonutChart, RA_COLORS } from '../../../kit/charts';
import { CAPA_STATUSES, CAPA_TYPES, CapaStatus, CapaTask, IeeRecord, PEOPLE, PRIORITIES } from '../iee-data';
import { IEE_BASE, IEE_CRUMBS, IeeExtraView, IeePager, IeeStatus, IeeStore, IeeTabs, IeeView, avatarOf, ieeTone, isoDateLabel, pageRows, zeroBase } from '../iee-common';
import {
  CAPA_DETAIL_TABS, CAPA_EFFECTIVENESS, CAPA_KPI_BASE, CAPA_WORKFLOW, CapaDetailTab, CapaForm, EMPTY_CAPA, NewCapaForm, TODAY_ISO
} from './capa.data';

const WORKFLOW_ICONS: LucideIconData[] = [ClipboardList, User, Settings, ChartColumnIncreasing, CircleCheck];

@Component({
  selector: 'sps-issue-exception-capa',
  standalone: true,
  imports: [FormsModule, RouterLink, LucideAngularModule, MkPageHead, MkKpis, MkToast, DonutChart, IeeTabs, IeeExtraView, IeeStatus, IeePager],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../iee-common.css', './capa.css'],
  templateUrl: './capa.html'
})
export class CapaPage {
  protected readonly store = inject(IeeStore);
  private readonly toast = inject(Toast);
  /** Date range chosen in the header (by the record's created date) */
  private readonly dateScope = inject(DateScopeService);

  protected readonly crumbs = [...IEE_CRUMBS, { label: 'Corrective & Preventive Action (CAPA)' }];
  protected readonly base = IEE_BASE;
  protected readonly icons = {
    Target, Plus, Search, List, LayoutGrid, Pencil, EllipsisVertical, X, Calendar, ExternalLink, Wrench, ShieldCheck, Settings, ArrowRight,
    ChartColumnIncreasing, RefreshCw, CircleCheck, Trash2, CalendarCheck
  };
  protected readonly workflowIcons = WORKFLOW_ICONS;
  protected readonly workflow = CAPA_WORKFLOW;
  protected readonly detailTabs = CAPA_DETAIL_TABS;
  protected readonly capaTypes = CAPA_TYPES;
  protected readonly capaStatuses = CAPA_STATUSES;
  protected readonly priorities = PRIORITIES;
  protected readonly people = PEOPLE;
  protected readonly avatarOf = avatarOf;
  protected readonly tone = ieeTone;
  protected readonly isoDateLabel = isoDateLabel;

  protected readonly view = signal<IeeView>('main');
  protected readonly detailTab = signal<CapaDetailTab>('details');

  /* ----- list ----- */
  protected readonly search = signal('');
  protected readonly type = signal('All');
  protected readonly priority = signal('All');
  protected readonly status = signal('All');
  protected readonly layout = signal<'list' | 'grid'>('list');
  protected readonly page = signal(1);
  protected readonly size = signal(10);
  protected readonly menuRef = signal<string | null>(null);
  protected readonly checked = signal<Set<string>>(new Set());

  protected readonly withCapa = computed(() => this.store.lifecycle().filter((r) => !!r.capa && this.dateScope.matches(r.createdOn)));
  protected readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.withCapa().filter((r) => {
      const c = r.capa!;
      return (this.type() === 'All' || c.type === this.type()) &&
        (this.priority() === 'All' || c.priority === this.priority()) &&
        (this.status() === 'All' || c.status === this.status()) &&
        (!q || `${c.id} ${c.title} ${r.ref} ${r.asset} ${c.owner}`.toLowerCase().includes(q));
    });
  });
  protected readonly paged = computed(() => pageRows(this.filtered(), this.page(), this.size()));
  protected readonly selected = this.store.selected;

  protected readonly kpis = computed<Kpi[]>(() => {
    const rows = this.withCapa().map((r) => r.capa!);
    const count = (s: CapaStatus) => rows.filter((c) => c.status === s).length;
    // The base figures are for all dates; a header date range counts only its records
    const b = this.dateScope.isAll() ? CAPA_KPI_BASE : zeroBase(CAPA_KPI_BASE);
    return [
      { label: 'Total CAPAs', value: num(b.total + rows.length), icon: ClipboardList, tone: 'white' },
      { label: 'Open', value: num(b.open + count('Open')), icon: CircleCheck, tone: 'white' },
      { label: 'In Progress', value: num(b.inProgress + count('In Progress')), icon: RefreshCw, tone: 'white' },
      { label: 'Completed', value: num(b.completed + count('Completed')), icon: CalendarCheck, tone: 'white' },
      { label: 'Effectiveness', value: CAPA_EFFECTIVENESS, icon: Target, tone: 'white' },
      { label: 'Overdue', value: num(b.overdue + rows.filter((c) => this.isOverdue(c.due, c.status)).length), icon: ChartColumnIncreasing, tone: 'white' }
    ];
  });

  /** Index of the current workflow step for the selected CAPA */
  protected readonly workflowAt = computed(() => {
    const c = this.selected()?.capa;
    if (!c) return 0;
    if (c.status === 'Completed') return 4;
    if (c.status === 'In Progress') return c.tasks.length && c.tasks.every((t) => t.done) ? 3 : 2;
    return 1;
  });

  protected readonly effSlices = computed(() => {
    const e = this.selected()?.capa?.effectiveness ?? 0;
    return [
      { name: 'Effective', value: e, color: RA_COLORS.green },
      { name: 'Gap', value: Math.max(0, 100 - e), color: '#d9d4e6' }
    ];
  });
  protected readonly effStatus = computed(() => {
    const e = this.selected()?.capa?.effectiveness ?? 0;
    return e === 0 ? 'Pending' : e >= 85 ? 'Effective' : 'Monitor';
  });

  /* ----- details form ----- */
  protected form: CapaForm = this.formOf(null);
  protected readonly formSubmitted = signal(false);
  protected newTask = '';

  /* ----- create drawer ----- */
  protected readonly drawerOpen = signal(false);
  protected create: NewCapaForm = { ...EMPTY_CAPA };
  protected readonly createSubmitted = signal(false);
  protected readonly candidates = computed(() => this.store.records().filter((r) => !r.capa && r.status !== 'Closed'));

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
        this.formSubmitted.set(false);
      });
    });
  }

  protected doneCount(tasks: CapaTask[]): number {
    return tasks.filter((t) => t.done).length;
  }

  protected isOverdue(due: string, status: CapaStatus): boolean {
    return status !== 'Completed' && due < TODAY_ISO;
  }

  protected setFilter(sig: { set: (v: string) => void }, value: string): void {
    sig.set(value);
    this.page.set(1);
  }

  protected select(r: IeeRecord, tab?: CapaDetailTab): void {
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

  protected fieldInvalid(value: string): boolean {
    return this.formSubmitted() && !value;
  }

  protected saveDetails(): void {
    this.formSubmitted.set(true);
    const r = this.selected();
    const f = this.form;
    if (!r?.capa || !f.type || !f.priority || !f.due) return;
    const type = f.type;
    const priority = f.priority;
    this.patchCapa(r.ref, { type, priority, owner: f.owner, due: f.due, description: f.description }, 'CAPA details updated');
    this.toast.show(`${r.capa.id} saved`);
  }

  protected resetDetails(): void {
    this.form = this.formOf(this.selected());
    this.formSubmitted.set(false);
  }

  protected setStatus(r: IeeRecord, status: CapaStatus): void {
    if (!r.capa) return;
    this.patchCapa(r.ref, { status }, `CAPA status set to ${status}`);
    this.menuRef.set(null);
    this.toast.show(`${r.capa.id} set to ${status}`);
  }

  protected removeCapa(r: IeeRecord): void {
    const id = r.capa?.id;
    this.store.update(r.ref, (x) => ({ ...x, capa: undefined, history: [...x.history, { at: dateTimeLabel(), text: `${id} deleted`, by: 'Demo Admin' }] }));
    this.menuRef.set(null);
    this.toast.show(`${id} deleted`);
  }

  protected toggleTask(index: number): void {
    const r = this.selected();
    if (!r?.capa) return;
    const tasks = r.capa.tasks.map((t, i) => (i === index ? { ...t, done: !t.done } : t));
    this.patchCapa(r.ref, { tasks }, `Task "${tasks[index]!.label}" ${tasks[index]!.done ? 'completed' : 'reopened'}`);
  }

  protected addTask(): void {
    const r = this.selected();
    const label = this.newTask.trim();
    if (!r?.capa || !label) return;
    this.patchCapa(r.ref, { tasks: [...r.capa.tasks, { label, owner: r.capa.owner, done: false }] }, `Task "${label}" added`);
    this.newTask = '';
    this.toast.show('Task added');
  }

  protected openCreate(): void {
    const first = this.candidates()[0];
    this.create = { ...EMPTY_CAPA, ref: first?.ref ?? '' };
    this.createSubmitted.set(false);
    this.drawerOpen.set(true);
  }

  protected createInvalid(field: keyof NewCapaForm): boolean {
    return this.createSubmitted() && !String(this.create[field]).trim();
  }

  protected saveCreate(): void {
    this.createSubmitted.set(true);
    const f = this.create;
    if (!f.ref || !f.title.trim() || !f.type || !f.priority || !f.owner || !f.due) return;
    const type = f.type;
    const priority = f.priority;
    const id = `CAPA-${f.ref.replace(/\D/g, '')}`;
    this.store.update(f.ref, (x) => ({
      ...x,
      // A record needs an investigation to appear in the lifecycle lists
      inv: x.inv ?? { phase: 'Analysis', owner: f.owner, startTime: new Date().toISOString().slice(0, 16), type: 'Technical', severity: x.priority, currentPhase: 'Review', notes: '', age: '0h 00m' },
      capa: {
        id, title: f.title.trim(), type, priority, status: 'Open', due: f.due, owner: f.owner, description: f.description,
        tasks: [], effectiveness: 0, observationDays: 30, recurrence: '–'
      },
      history: [...x.history, { at: dateTimeLabel(), text: `${id} created`, by: 'Demo Admin' }]
    }));
    this.store.selectedRef.set(f.ref);
    this.drawerOpen.set(false);
    this.toast.show(`${id} created`);
  }

  private patchCapa(ref: string, patch: Partial<NonNullable<IeeRecord['capa']>>, note: string): void {
    this.store.update(ref, (x) => ({
      ...x, capa: { ...x.capa!, ...patch }, history: [...x.history, { at: dateTimeLabel(), text: note, by: 'Demo Admin' }]
    }));
  }

  private formOf(r: IeeRecord | null): CapaForm {
    const c = r?.capa;
    return { type: c?.type ?? '', priority: c?.priority ?? '', owner: c?.owner ?? '', due: c?.due ?? '', description: c?.description ?? '' };
  }
}
