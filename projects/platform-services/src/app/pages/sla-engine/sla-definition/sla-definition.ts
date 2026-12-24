import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  ArrowRight, ChartColumn, CircleAlert, CircleCheck, CircleSlash, Clock, Copy, EllipsisVertical, FilePenLine, Layers,
  LayoutGrid, List, LucideAngularModule, Pencil, Plus, Save, Search, ShieldCheck, Target, Timer, Trash2, TriangleAlert, X
} from 'lucide-angular';
import { DonutChart, Kpi, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, downloadCsv, num } from '../../../kit';
import { batchText } from '../../../shared/platform-api';
import { SlaTabs, SlaView } from '../common/sla-common';
import { PolicyInput } from '../common/sla-api';
import {
  DUR_UNITS, PolicyStatus, RecordType, SlaPolicy,
  fmtDur, hoursText, percentText, priorityTone, slaStatusTone, splitDur, toMinutes, typeTone
} from '../common/sla-common.data';
import { SlaConfig } from '../common/sla-config';
import { SlaStore } from '../common/sla-store';
import {
  AVG_RESOLUTION, COMPLIANCE_30D, COMPLIANCE_RATE, DETAIL_TABS, DetailTab, EMPTY_FORM, PAGE_SIZES, PolicyForm, SLA_FLOW
} from './sla-definition.data';

type FormErrors = Partial<Record<'name' | 'service' | 'priority' | 'targets' | 'applicableTo', string>>;

@Component({
  selector: 'sps-sla-sla-definition',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, DonutChart, SlaTabs, SlaConfig],
  templateUrl: './sla-definition.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../common/sla-common.css', './sla-definition.css']
})
export class SlaDefinitionPage {
  protected readonly store = inject(SlaStore);
  private readonly toast = inject(Toast);

  protected readonly crumbs = [
    { label: 'Shared Platform Services', link: '/platform-services' },
    { label: 'SLA Engine', link: '/platform-services/sla-engine' },
    { label: 'SLA Definition' }
  ];
  protected readonly icons = {
    ArrowRight, ChartColumn, CircleAlert, CircleCheck, CircleSlash, Clock, Copy, EllipsisVertical, FilePenLine, Layers,
    LayoutGrid, List, Pencil, Plus, Save, Search, ShieldCheck, Target, Timer, Trash2, TriangleAlert, X
  };
  protected readonly services = this.store.services;
  protected readonly priorities = this.store.priorities;
  protected readonly statuses = this.store.statuses;
  protected readonly recordTypes = this.store.recordTypes;
  protected readonly units = DUR_UNITS;
  protected readonly pageSizes = PAGE_SIZES;
  protected readonly detailTabs = DETAIL_TABS;
  protected readonly flow = SLA_FLOW;
  /** SLA Compliance (Last 30 Days): in api mode the breaches excluded from compliance are counted apart from Within SLA */
  protected readonly c30 = computed(() => {
    if (!this.store.api) return COMPLIANCE_30D;
    const s = this.store.overview()?.status;
    return {
      within: (s?.total ?? 0) - (s?.breached ?? 0) - (s?.excluded ?? 0), breached: s?.breached ?? 0, excluded: s?.excluded ?? 0, total: s?.total ?? 0,
      rate: percentText(s?.compliancePercent)
    };
  });
  protected readonly fmtDur = fmtDur;
  protected readonly num = num;
  protected readonly Math = Math;
  protected readonly priorityTone = priorityTone;
  protected readonly typeTone = typeTone;
  protected readonly slaStatusTone = slaStatusTone;

  /** In-page tab (Rules & Targets, Applicability, ...) or null for the SLA Definition content */
  protected readonly view = signal<SlaView | null>(null);

  // ===== Policies table =====
  protected readonly policies = this.store.policies;
  protected readonly search = signal('');
  protected readonly serviceFilter = signal('All');
  protected readonly statusFilter = signal('All');
  protected readonly layout = signal<'list' | 'grid'>('list');
  protected readonly page = signal(1);
  protected readonly pageSize = signal(5);
  private readonly ticked = signal<string[]>(this.store.api ? [] : ['SLA-001']);
  protected readonly checked = computed(() => this.ticked().filter((id) => this.policies().some((p) => p.id === id)));
  private readonly picked = signal<string | null>(null);
  protected readonly selected = computed(() => this.policies().find((p) => p.id === this.picked()) ?? this.policies()[0] ?? null);
  protected readonly selectedId = computed(() => this.selected()?.id ?? null);
  protected readonly menuFor = signal<string | null>(null);
  protected readonly confirmDelete = signal<string[] | null>(null);

  protected readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const svc = this.serviceFilter();
    const st = this.statusFilter();
    return this.policies().filter(
      (p) =>
        (svc === 'All' || p.service === svc) &&
        (st === 'All' || p.status === st) &&
        (!q || `${p.name} ${p.service} ${p.priority} ${p.applicableTo.join(' ')}`.toLowerCase().includes(q))
    );
  });
  protected readonly pageCount = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  protected readonly pageRows = computed(() => {
    const p = Math.min(this.page(), this.pageCount());
    return this.filtered().slice((p - 1) * this.pageSize(), p * this.pageSize());
  });
  protected readonly pageNumbers = computed(() => Array.from({ length: this.pageCount() }, (_, i) => i + 1));
  protected readonly showing = computed(() => {
    const total = this.filtered().length;
    if (!total) return 'Showing 0 of 0';
    const p = Math.min(this.page(), this.pageCount());
    const from = (p - 1) * this.pageSize() + 1;
    return `Showing ${from} – ${Math.min(total, p * this.pageSize())} of ${total}`;
  });
  protected readonly allOnPageChecked = computed(() => this.pageRows().length > 0 && this.pageRows().every((r) => this.checked().includes(r.id)));

  protected readonly kpis = computed<Kpi[]>(() => {
    const list = this.policies();
    const count = (s: PolicyStatus) => list.filter((p) => p.status === s).length;
    return [
      { label: 'Total SLA Policies', value: num(list.length), icon: Layers, tone: 'white' },
      { label: 'Active SLAs', value: num(count('Active')), icon: CircleCheck, tone: 'white' },
      { label: 'In Draft', value: num(count('Draft')), icon: FilePenLine, tone: 'white' },
      { label: 'Expired', value: num(count('Expired')), icon: Clock, tone: 'white' },
      { label: 'Compliance Rate', value: this.store.api ? this.c30().rate : COMPLIANCE_RATE, icon: Target, tone: 'white' },
      { label: 'Avg. Resolution Time', value: this.store.api ? hoursText(this.store.overview()?.status.averageResolutionHours) : AVG_RESOLUTION, icon: Timer, tone: 'white' }
    ];
  });

  setFilter(which: 'search' | 'service' | 'status', value: string): void {
    ({ search: this.search, service: this.serviceFilter, status: this.statusFilter })[which].set(value);
    this.page.set(1);
  }

  goTo(page: number): void {
    this.page.set(Math.min(Math.max(1, page), this.pageCount()));
  }

  setPageSize(size: number): void {
    this.pageSize.set(Number(size));
    this.page.set(1);
  }

  select(id: string): void {
    this.picked.set(id);
    this.cancelDetail();
  }

  toggleCheck(id: string): void {
    this.ticked.update((c) => (c.includes(id) ? c.filter((x) => x !== id) : [...c, id]));
    if (this.checked().includes(id)) this.select(id);
  }

  toggleAllOnPage(): void {
    const ids = this.pageRows().map((r) => r.id);
    this.ticked.update((c) => (this.allOnPageChecked() ? c.filter((x) => !ids.includes(x)) : [...new Set([...c, ...ids])]));
  }

  // ===== Bulk + row actions =====
  setStatus(ids: string[], status: PolicyStatus): void {
    this.menuFor.set(null);
    this.store.setPolicyStatus(ids, status, (refused) => this.toast.show(refused.length && ids.length === 1 ? refused[0]!
      : refused.length ? batchText(ids.length, refused, `policies set to ${status}`) : `${ids.length === 1 ? '1 policy' : ids.length + ' policies'} set to ${status}`));
  }

  clearChecked(): void {
    this.ticked.set([]);
  }

  duplicate(p: SlaPolicy): void {
    this.menuFor.set(null);
    const name = `${p.name} (Copy)`;
    this.store.duplicatePolicy(p, name, (id) => {
      this.page.set(1);
      this.select(id);
      this.toast.show(`Duplicated as "${name}"`);
    });
  }

  askDelete(ids: string[]): void {
    this.menuFor.set(null);
    this.confirmDelete.set(ids);
  }

  doDelete(): void {
    const ids = this.confirmDelete() ?? [];
    this.confirmDelete.set(null);
    this.store.deletePolicies(ids, (refused) => {
      this.goTo(this.page());
      this.toast.show(refused.length && ids.length === 1 ? refused[0]! : batchText(ids.length, refused, `SLA ${ids.length === 1 ? 'policy' : 'policies'} deleted`));
    });
  }

  exportCsv(): void {
    downloadCsv(
      'sla-policies',
      ['SLA Name', 'Business Service', 'Priority', 'Response Target', 'Resolution Target', 'Applicable To', 'Status', 'Description'],
      this.filtered().map((p) => [p.name, p.service, p.priority, fmtDur(p.response), fmtDur(p.resolution), p.applicableTo.join('; '), p.status, p.description])
    );
  }

  // ===== Detail panel =====
  protected readonly detailTab = signal<DetailTab>('details');
  /** Unsaved edits of the selected SLA (null: not editing), kept when the data is read again */
  private readonly detailEdit = signal<{ id: string; form: PolicyForm } | null>(null);
  /** Edits belong to one SLA: they never move to another that becomes the selected one */
  private readonly ownEdit = computed(() => (this.detailEdit()?.id === this.selectedId() ? this.detailEdit()?.form ?? null : null));
  protected readonly detailEditing = computed(() => this.ownEdit() !== null);
  protected readonly detailForm = computed(() => this.ownEdit() ?? this.toForm(this.selected() ?? undefined));
  protected readonly detailSubmitted = signal(false);
  protected readonly detailErrors = computed(() => this.validate(this.detailForm(), this.selectedId()));
  protected readonly defaultTarget = computed(() => {
    const p = this.selected();
    return p ? this.store.targets().find((t) => t.priority === p.priority) ?? null : null;
  });
  /** Escalation levels translated into elapsed time for the selected policy */
  protected readonly escalationTimes = computed(() => {
    const p = this.selected();
    return this.store.escalation().map((l) => ({ ...l, after: p ? fmtDur(Math.round((p.resolution * l.trigger) / 100)) : '' }));
  });

  patchDetail(patch: Partial<PolicyForm>): void {
    this.detailEdit.update((e) => (e ? { ...e, form: { ...e.form, ...patch } } : e));
  }

  toggleDetailType(t: RecordType): void {
    if (!this.detailEditing()) return;
    const cur = this.detailForm().applicableTo;
    this.patchDetail({ applicableTo: cur.includes(t) ? cur.filter((x) => x !== t) : [...cur, t] });
  }

  startEdit(): void {
    this.detailTab.set('details');
    const p = this.selected();
    if (!p) return;
    this.picked.set(p.id);
    this.detailEdit.set({ id: p.id, form: this.toForm(p) });
  }

  saveDetail(): void {
    const p = this.selected();
    if (!p) return;
    this.detailSubmitted.set(true);
    if (Object.keys(this.detailErrors()).length) return;
    const input = this.fromForm(this.detailForm());
    this.store.savePolicy(input, p.id, () => {
      if (this.selectedId() === p.id) this.cancelDetail();
      this.toast.show(`"${input.name}" saved`);
    });
  }

  cancelDetail(): void {
    this.detailEdit.set(null);
    this.detailSubmitted.set(false);
  }

  // ===== Create / edit drawer =====
  protected readonly drawerOpen = signal(false);
  protected readonly editingId = signal<string | null>(null);
  protected readonly form = signal<PolicyForm>({ ...EMPTY_FORM });
  protected readonly submitted = signal(false);
  protected readonly errors = computed(() => this.validate(this.form(), this.editingId()));

  openCreate(): void {
    this.editingId.set(null);
    this.form.set({ ...EMPTY_FORM, applicableTo: [] });
    this.submitted.set(false);
    this.drawerOpen.set(true);
  }

  openEdit(p: SlaPolicy): void {
    this.menuFor.set(null);
    this.editingId.set(p.id);
    this.form.set(this.toForm(p));
    this.submitted.set(false);
    this.drawerOpen.set(true);
  }

  patch(patch: Partial<PolicyForm>): void {
    this.form.update((f) => ({ ...f, ...patch }));
  }

  toggleFormType(t: RecordType): void {
    const cur = this.form().applicableTo;
    this.patch({ applicableTo: cur.includes(t) ? cur.filter((x) => x !== t) : [...cur, t] });
  }

  /** Response / resolution defaults follow the priority's targets when a priority is picked */
  pickPriority(priority: PolicyForm['priority']): void {
    const t = this.store.targets().find((x) => x.priority === priority);
    if (!t) return this.patch({ priority });
    const r = splitDur(t.response);
    const s = splitDur(t.resolution);
    this.patch({ priority, respVal: r.value, respUnit: r.unit, resVal: s.value, resUnit: s.unit });
  }

  saveDrawer(): void {
    this.submitted.set(true);
    if (Object.keys(this.errors()).length) return;
    const id = this.editingId();
    const input = this.fromForm(this.form());
    this.store.savePolicy(input, id, (saved) => {
      this.drawerOpen.set(false);
      if (!id) {
        this.search.set('');
        this.serviceFilter.set('All');
        this.statusFilter.set('All');
        this.page.set(1);
      }
      this.select(saved);
      this.toast.show(id ? `"${input.name}" updated` : `SLA "${input.name}" created`);
    });
  }

  constructor() {
    this.store.open([], '30d');
  }

  // ===== SLA flow =====
  protected readonly flowStep = signal(0);

  // ===== SLA Compliance donut =====
  protected readonly complianceSlices = computed(() => [
    { name: 'Within SLA', value: this.c30().within, color: RA_COLORS.green },
    { name: 'Breached', value: this.c30().breached, color: RA_COLORS.red },
    { name: 'Excluded', value: this.c30().excluded, color: RA_COLORS.grey }
  ]);
  protected readonly targets = this.store.targets;

  // ===== Helpers =====
  private toForm(p: SlaPolicy | undefined): PolicyForm {
    if (!p) return { ...EMPTY_FORM, applicableTo: [] };
    const r = splitDur(p.response);
    const s = splitDur(p.resolution);
    return {
      name: p.name, service: p.service, priority: p.priority, respVal: r.value, respUnit: r.unit, resVal: s.value, resUnit: s.unit,
      applicableTo: [...p.applicableTo], status: p.status, description: p.description
    };
  }

  private fromForm(f: PolicyForm): PolicyInput {
    return {
      name: f.name.trim(), service: f.service, priority: f.priority || 'Normal', response: toMinutes(f.respVal, f.respUnit), resolution: toMinutes(f.resVal, f.resUnit),
      applicableTo: [...f.applicableTo], status: f.status, description: f.description.trim()
    };
  }

  /** `ownId` is the policy being edited (null when creating), so its own name is not a duplicate */
  private validate(f: PolicyForm, ownId: string | null): FormErrors {
    const e: FormErrors = {};
    const name = f.name.trim().toLowerCase();
    if (!name) e.name = 'SLA name is required';
    else if (this.policies().some((p) => p.name.toLowerCase() === name && p.id !== ownId)) e.name = 'An SLA with this name already exists';
    if (!f.service) e.service = 'Business service is required';
    if (!f.priority) e.priority = 'Priority is required';
    const resp = toMinutes(f.respVal, f.respUnit);
    const res = toMinutes(f.resVal, f.resUnit);
    if (!(resp > 0) || !(res > 0)) e.targets = 'Response and resolution targets are required';
    else if (res < resp) e.targets = 'Resolution target must not be shorter than the response target';
    if (!f.applicableTo.length) e.applicableTo = 'Select at least one record type';
    return e;
  }
}
