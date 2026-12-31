import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService, SiteScopeService, siteOfLocation } from 'shared-ui';
import {
  CalendarDays, Check, CircleCheck, ClipboardList, Download, EllipsisVertical, FileText, History, Info, Layers, Link2, LucideAngularModule, MapPin,
  Paperclip, Pencil, Plus, RefreshCw, Search, Settings, Shield, ShieldCheck, TriangleAlert, Upload, User, X, ChartColumn, ClipboardCheck
} from 'lucide-angular';
import { DonutChart, Kpi, MkCard, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, downloadCsv, nextId, num, pct } from '../../../kit';
import { Breakdown, CP_TODAY, addDays, CpPager, CpStatus, CpThumb, breakdown, cpTone, dueWithin30, isoLabel, isoShort, pageRows } from '../cp-common';
import {
  EMPTY_PA_FORM, PA_CATEGORIES, PA_OWNERS, PA_PRIORITIES, PA_SEED, PA_SOURCES, PA_STATUSES, PA_STEPS, PaDetailTab, PaEffectiveness, PaForm, PaStatus,
  PaView, PreventiveAction
} from './preventive-action.data';
import { AcApi, LIVE, fill, withDefaults } from '../../../api/ac-api';
import { CapaLive } from '../../../api/capa-live';

@Component({
  selector: 'ac-preventive-action',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkCard, MkToast, DonutChart, CpPager, CpStatus, CpThumb],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../cp-common.css', './preventive-action.css'],
  templateUrl: './preventive-action.html'
})
export class PreventiveActionPage {
  private readonly toast = inject(Toast);
  private readonly api = inject(AcApi);
  /** Date range chosen in the header (preventive actions, by identified date: the first step date) */
  private readonly dateScope = inject(DateScopeService);
  private readonly siteScope = inject(SiteScopeService);

  protected readonly crumbs = [
    { label: 'Audit & Compliance', link: '/audit-compliance' },
    { label: 'CAPA Management', link: '/audit-compliance/capa-management' },
    { label: 'Preventive Action' }
  ];
  protected readonly icons = {
    ShieldCheck, Shield, Plus, Upload, Download, Settings, Layers, Link2, ChartColumn, FileText, Search, Pencil, EllipsisVertical, Info, ClipboardList,
    ClipboardCheck, Paperclip, History, MapPin, User, Check, CircleCheck, X
  };
  protected readonly sources = PA_SOURCES;
  protected readonly categories = PA_CATEGORIES;
  protected readonly statuses = PA_STATUSES;
  protected readonly priorities = PA_PRIORITIES;
  protected readonly owners = PA_OWNERS;
  protected readonly tone = cpTone;
  protected readonly isoLabel = isoLabel;
  protected readonly isoShort = isoShort;
  protected readonly detailTabs: { key: PaDetailTab; label: string; icon: typeof Info }[] = [
    { key: 'details', label: 'Details', icon: Info },
    { key: 'plan', label: 'Action Plan', icon: ClipboardList },
    { key: 'evidence', label: 'Evidence', icon: FileText },
    { key: 'history', label: 'History', icon: History }
  ];
  protected readonly effOptions: PaEffectiveness[] = ['Effective', 'Not Effective', 'Pending'];

  protected readonly rows = signal<PreventiveAction[]>(PA_SEED);
  private readonly live = new CapaLive<PreventiveAction>(this.api, 'capa-management/preventive-actions', this.rows, (sent) => withDefaults({
    asset: '–', location: '–', owner: '–', risk: '–', evidence: [] as string[], history: [] as PreventiveAction['history']
  } as unknown as PreventiveAction, sent));
  /** Actions identified in the header date range */
  protected readonly scoped = computed(() => this.dateScope.filter(this.siteScope.filter(this.rows(), (r) => siteOfLocation(r.location)), (r) => r.stepDates[0]));
  protected readonly view = signal<PaView>('main');
  protected readonly detailTab = signal<PaDetailTab>('details');
  protected readonly selectedId = signal<string>(PA_SEED[0]?.id ?? '');
  protected readonly selected = computed(() => this.rows().find((r) => r.id === this.selectedId()) ?? null);

  /* ----- list ----- */
  protected readonly search = signal('');
  protected readonly type = signal('All');
  protected readonly source = signal('All');
  protected readonly status = signal('All');
  protected readonly priority = signal('All');
  protected readonly page = signal(1);
  protected readonly size = signal(6);
  protected readonly menuId = signal<string | null>(null);
  protected readonly headMenu = signal(false);
  protected readonly checked = signal<Set<string>>(new Set());

  constructor() {
    if (LIVE) {
      void this.api.read(async () => fill(PA_OWNERS, await this.live.owners()));
      void this.api.read(async () => {
        await this.live.load();
        if (!this.selected()) this.selectedId.set(this.rows()[0]?.id ?? '');
      });
      effect(() => {
        const id = this.selectedId();
        if (id) untracked(() => void this.api.read(() => this.live.open(id)));
      });
    }
    // New header date range: back to page 1, and untick actions out of range
    effect(() => {
      this.dateScope.value();
      untracked(() => {
        this.page.set(1);
        this.effPage.set(1);
        const inScope = new Set(this.scoped().map((r) => r.id));
        this.checked.update((set) => new Set([...set].filter((id) => inScope.has(id))));
      });
    });
  }

  protected readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.scoped().filter((r) =>
      (this.type() === 'All' || r.category === this.type()) &&
      (this.source() === 'All' || r.source === this.source()) &&
      (this.status() === 'All' || r.status === this.status()) &&
      (this.priority() === 'All' || r.priority === this.priority()) &&
      (!q || `${r.id} ${r.title} ${r.description} ${r.asset} ${r.source} ${r.location}`.toLowerCase().includes(q)));
  });
  protected readonly paged = computed(() => pageRows(this.filtered(), this.page(), this.size()));
  protected readonly offset = computed(() => {
    const last = Math.max(1, Math.ceil(this.filtered().length / this.size()));
    return (Math.min(this.page(), last) - 1) * this.size();
  });

  protected readonly kpis = computed<Kpi[]>(() => {
    const rows = this.scoped();
    const total = rows.length || 1;
    const count = (s: PaStatus) => rows.filter((r) => r.status === s).length;
    const dueSoon = rows.filter((r) => r.status !== 'Closed' && r.status !== 'Overdue' && dueWithin30(r.due)).length;
    const share = (n: number) => `(${pct((n / total) * 100)})`;
    return [
      { label: 'Total Preventive Actions', value: num(rows.length), icon: ClipboardList, tone: 'purple' },
      { label: 'Closed', value: num(count('Closed')), suffix: share(count('Closed')), icon: CircleCheck, tone: 'green' },
      { label: 'In Progress', value: num(count('In Progress')), suffix: share(count('In Progress')), icon: RefreshCw, tone: 'amber' },
      { label: 'Overdue', value: num(count('Overdue')), suffix: share(count('Overdue')), icon: TriangleAlert, tone: 'red' },
      { label: 'Due Next 30 Days', value: num(dueSoon), suffix: share(dueSoon), icon: CalendarDays, tone: 'purple' }
    ];
  });

  protected readonly steps = computed(() => {
    const r = this.selected();
    if (!r) return [];
    return r.stepDates.map((d, i) => ({ label: PA_STEPS[i]!, date: d, state: i < r.stage ? 'done' : i === r.stage ? 'current' : 'todo' }));
  });

  protected progressOf(r: PreventiveAction): number {
    if (r.status === 'Closed') return 100;
    return r.actions.length ? Math.round((r.actions.filter((a) => a.done).length / r.actions.length) * 100) : 0;
  }

  /* ----- secondary views ----- */
  protected readonly byCategory = computed<Breakdown[]>(() => breakdown(this.scoped(), (r) => r.category, (r) => r.status === 'Closed'));
  protected readonly bySource = computed<Breakdown[]>(() => breakdown(this.scoped(), (r) => r.source, (r) => r.status === 'Closed'));
  protected readonly riskMatrix = computed(() => this.categories.map((c) => ({
    name: c,
    cells: this.priorities.map((p) => this.scoped().filter((r) => r.category === c && r.priority === p && r.status !== 'Closed').length)
  })));
  protected readonly closedRows = computed(() => this.scoped().filter((r) => r.status === 'Closed'));
  protected readonly effPage = signal(1);
  protected readonly effSize = signal(6);
  protected readonly effPaged = computed(() => pageRows(this.closedRows(), this.effPage(), this.effSize()));
  /** Review choices not yet submitted, by action id */
  protected readonly effDraft = signal<Record<string, PaEffectiveness>>({});
  protected readonly effSlices = computed(() => {
    const c = this.closedRows();
    const n = (e: PaEffectiveness) => c.filter((r) => r.effectiveness === e).length;
    return [
      { name: 'Effective', value: n('Effective'), color: RA_COLORS.green },
      { name: 'Not Effective', value: n('Not Effective'), color: RA_COLORS.red },
      { name: 'Pending', value: n('Pending'), color: RA_COLORS.grey }
    ];
  });
  protected readonly effRate = computed(() => {
    const c = this.closedRows();
    return c.length ? pct((c.filter((r) => r.effectiveness === 'Effective').length / c.length) * 100) : '–';
  });
  protected readonly statusSlices = computed(() => {
    const colors: Record<PaStatus, string> = {
      Open: RA_COLORS.sky, Planned: RA_COLORS.violet, 'In Progress': RA_COLORS.blue, Overdue: RA_COLORS.red, Closed: RA_COLORS.green
    };
    return this.statuses.map((s) => ({ name: s, value: this.scoped().filter((r) => r.status === s).length, color: colors[s] }));
  });

  /* ----- detail / drawer state ----- */
  protected newAction = '';
  protected readonly drawerOpen = signal(false);
  protected readonly editingId = signal<string | null>(null);
  protected readonly submitted = signal(false);
  protected form: PaForm = { ...EMPTY_PA_FORM };

  protected setFilter(sig: { set: (v: string) => void }, value: string): void {
    sig.set(value);
    this.page.set(1);
  }

  /** Opens the list filtered by a breakdown row */
  protected drill(kind: 'type' | 'source', value: string): void {
    this.type.set(kind === 'type' ? value : 'All');
    this.source.set(kind === 'source' ? value : 'All');
    this.page.set(1);
    this.view.set('main');
  }

  protected select(r: PreventiveAction, tab?: PaDetailTab): void {
    this.selectedId.set(r.id);
    if (tab) this.detailTab.set(tab);
    this.menuId.set(null);
  }

  protected toggleCheck(id: string, on: boolean): void {
    const next = new Set(this.checked());
    if (on) next.add(id); else next.delete(id);
    this.checked.set(next);
  }

  protected toggleAll(on: boolean): void {
    const next = new Set(this.checked());
    this.paged().forEach((r) => (on ? next.add(r.id) : next.delete(r.id)));
    this.checked.set(next);
  }

  protected allChecked(): boolean {
    return this.paged().length > 0 && this.paged().every((r) => this.checked().has(r.id));
  }

  private patch(id: string, fn: (r: PreventiveAction) => PreventiveAction, note?: string): void {
    this.rows.update((list) => list.map((r) => {
      if (r.id !== id) return r;
      const next = fn(r);
      return note ? { ...next, history: [...next.history, { at: isoLabel(CP_TODAY), text: note, by: 'Demo Admin' }] } : next;
    }));
  }

  protected setStatus(r: PreventiveAction, status: PaStatus): void {
    if (LIVE) {
      this.menuId.set(null);
      this.headMenu.set(false);
      void this.api.run(async () => {
        await this.live.change(r.id, 'status', { status });
        return `${r.id} marked ${status}`;
      });
      return;
    }
    this.patch(r.id, (x) => status === 'Closed'
      ? { ...x, status, stage: 4, actions: x.actions.map((a) => ({ ...a, done: true })) }
      : { ...x, status, stage: Math.min(x.stage, 3) }, `Status set to ${status}`);
    this.menuId.set(null);
    this.headMenu.set(false);
    this.toast.show(`${r.id} marked ${status}`);
  }

  protected remove(r: PreventiveAction): void {
    if (LIVE) {
      this.menuId.set(null);
      this.headMenu.set(false);
      if (!confirm(`Delete ${r.id} – ${r.title}?`)) return;
      void this.api.run(async () => {
        await this.live.remove(r.id);
        this.toggleCheck(r.id, false);
        if (this.selectedId() === r.id) this.selectedId.set(this.rows()[0]?.id ?? '');
        return `${r.id} deleted`;
      });
      return;
    }
    this.rows.update((list) => list.filter((x) => x.id !== r.id));
    if (this.selectedId() === r.id) this.selectedId.set(this.rows()[0]?.id ?? '');
    this.menuId.set(null);
    this.headMenu.set(false);
    this.toast.show(`${r.id} deleted`);
  }

  protected completeStep(): void {
    const r = this.selected();
    if (!r || r.stage >= 4) return;
    if (LIVE) {
      const step = PA_STEPS[r.stage]!;
      void this.api.run(async () => {
        await this.live.change(r.id, 'complete-step', { step });
        return r.stage === 3 ? `${r.id} marked Closed` : `${step} completed for ${r.id}`;
      });
      return;
    }
    if (r.stage === 3) {
      this.setStatus(r, 'Closed');
      return;
    }
    const label = PA_STEPS[r.stage]!;
    this.patch(r.id, (x) => ({
      ...x, stage: x.stage + 1, status: x.status === 'Open' || x.status === 'Planned' ? 'In Progress' : x.status
    }), `${label} step completed`);
    this.toast.show(`${label} completed for ${r.id}`);
  }

  protected toggleAction(index: number): void {
    const r = this.selected();
    if (!r) return;
    const a = r.actions[index]!;
    if (LIVE) return void this.api.run(async () => void (await this.live.change(r.id, `actions/${index}`, { done: !a.done })));
    this.patch(r.id, (x) => ({ ...x, actions: x.actions.map((y, k) => (k === index ? { ...y, done: !y.done } : y)) }), `Key action "${a.label}" ${a.done ? 'reopened' : 'done'}`);
  }

  protected addAction(): void {
    const r = this.selected();
    const label = this.newAction.trim();
    if (!r || !label) return;
    if (LIVE) {
      void this.api.run(async () => {
        await this.live.addAction(r.id, label);
        this.newAction = '';
        return 'Key action added';
      });
      return;
    }
    this.patch(r.id, (x) => ({ ...x, actions: [...x.actions, { label, done: false }] }), `Key action "${label}" added`);
    this.newAction = '';
    this.toast.show('Key action added');
  }

  protected addEvidence(event: Event): void {
    const input = event.target as HTMLInputElement;
    const r = this.selected();
    const picked = Array.from(input.files ?? []);
    const files = picked.map((f) => f.name);
    if (!r || !files.length) return;
    if (LIVE) {
      input.value = '';
      void this.api.run(async () => {
        await this.live.attach(r.id, picked);
        return `${files.length} file(s) attached to ${r.id}`;
      });
      return;
    }
    this.patch(r.id, (x) => ({ ...x, evidence: [...x.evidence, ...files] }), `${files.length} evidence file(s) attached`);
    input.value = '';
    this.toast.show(`${files.length} file(s) attached to ${r.id}`);
  }

  protected removeEvidence(name: string): void {
    const r = this.selected();
    if (LIVE) return void (r && this.api.run(() => this.live.detach(r.id, name)));
    if (r) this.patch(r.id, (x) => ({ ...x, evidence: x.evidence.filter((e) => e !== name) }), `Evidence "${name}" removed`);
  }

  protected viewOnMap(r: PreventiveAction): void {
    this.toast.show(`${r.asset} – ${r.location}`);
  }

  protected draftOf(r: PreventiveAction): PaEffectiveness {
    return this.effDraft()[r.id] ?? r.effectiveness;
  }

  protected setDraft(r: PreventiveAction, value: PaEffectiveness): void {
    this.effDraft.update((d) => ({ ...d, [r.id]: value }));
  }

  protected submitReviews(): void {
    const draft = this.effDraft();
    const ids = Object.keys(draft).filter((id) => this.rows().find((r) => r.id === id)?.effectiveness !== draft[id]);
    if (!ids.length) {
      this.toast.show('No review changes to submit');
      return;
    }
    if (LIVE) {
      void this.api.run(async () => {
        const reviews = ids.map((id) => ({ id, effectiveness: draft[id] }));
        const { done, failed } = await this.api.put<{ done: number; failed: { id: string; message: string }[] }>(`${this.live.path}/effectiveness`, { reviews });
        this.effDraft.set({});
        await this.live.load();
        return `${done} effectiveness review(s) submitted${failed.length ? `, ${failed.length} refused: ${failed[0]!.message}` : ''}`;
      });
      return;
    }
    ids.forEach((id) => this.patch(id, (x) => ({ ...x, effectiveness: draft[id]! }), `Effectiveness reviewed: ${draft[id]}`));
    this.effDraft.set({});
    this.toast.show(`${ids.length} effectiveness review(s) submitted`);
  }

  /* ----- create / edit ----- */
  protected openCreate(): void {
    this.form = LIVE ? { ...EMPTY_PA_FORM, source: 'Audit Finding', category: 'Safety', status: 'Planned', owner: PA_OWNERS[0]!, location: '' } : { ...EMPTY_PA_FORM };
    this.editingId.set(null);
    this.submitted.set(false);
    this.drawerOpen.set(true);
  }

  protected openEdit(r: PreventiveAction): void {
    this.form = {
      title: r.title, description: r.description, source: r.source, category: r.category, priority: r.priority, status: r.status, due: r.due,
      owner: r.owner, asset: r.asset, location: r.location
    };
    this.editingId.set(r.id);
    this.submitted.set(false);
    this.menuId.set(null);
    this.headMenu.set(false);
    this.drawerOpen.set(true);
  }

  protected invalid(field: keyof PaForm): boolean {
    return this.submitted() && !String(this.form[field]).trim();
  }

  protected save(): void {
    this.submitted.set(true);
    const f = this.form;
    if (!f.title.trim() || !f.priority || !f.due) return;
    const priority = f.priority;
    const id = this.editingId();
    if (LIVE) {
      void this.api.run(async () => {
        const row = id ? await this.live.change(id, '', f) : await this.live.create(f);
        this.drawerOpen.set(false);
        if (id) return `${id} updated`;
        this.selectedId.set(row.id);
        this.page.set(1);
        return `${row.id} created`;
      });
      return;
    }
    if (id) {
      this.patch(id, (x) => ({
        ...x, title: f.title.trim(), description: f.description.trim() || x.description, source: f.source, category: f.category, priority,
        due: f.due, owner: f.owner, asset: f.asset.trim(), location: f.location, stepDates: [...x.stepDates.slice(0, 3), f.due]
      }), 'Action details updated');
      const current = this.rows().find((r) => r.id === id);
      if (current && current.status !== f.status) this.setStatus(current, f.status);
      this.toast.show(`${id} updated`);
    } else {
      const newId = nextId(this.rows().map((r) => r.id), 'PA-2026-', 4);
      const row: PreventiveAction = {
        id: newId, title: f.title.trim(), description: f.description.trim() || f.title.trim(), source: f.source, category: f.category, priority,
        status: f.status, due: f.due, owner: f.owner, kind: f.category === 'Environment' ? 'leaf' : f.category === 'Security' ? 'access' : 'shield',
        assetKind: f.category === 'Environment' ? 'leak' : f.category === 'Security' ? 'access' : 'extinguisher', asset: f.asset.trim() || '–',
        location: f.location, stepDates: [CP_TODAY, addDays(CP_TODAY, 5), addDays(CP_TODAY, 12), f.due], stage: 1,
        actions: [{ label: 'Assess the risk', done: true }, { label: 'Implement the measure', done: false }, { label: 'Validate and close', done: false }],
        evidence: [], risk: 'To be assessed.', effectiveness: 'Pending',
        history: [{ at: isoLabel(CP_TODAY), text: `${newId} raised from ${f.source}`, by: 'Demo Admin' }]
      };
      this.rows.update((list) => [row, ...list]);
      this.selectedId.set(newId);
      this.page.set(1);
      this.toast.show(`${newId} created`);
    }
    this.drawerOpen.set(false);
  }

  protected exportCsv(): void {
    const picked = this.checked();
    const rows = picked.size ? this.filtered().filter((r) => picked.has(r.id)) : this.filtered();
    if (LIVE) {
      void this.api.run(async () => {
        await this.api.exportRows(`${this.live.path}/export`, 'preventive-actions.csv', rows.map((r) => r.id));
        return `Exported ${rows.length} preventive action(s)`;
      });
      return;
    }
    downloadCsv('preventive-actions', ['Action No.', 'Description', 'Source', 'Category', 'Priority', 'Due Date', 'Status', 'Owner', 'Progress %'],
      rows.map((r) => [r.id, r.title, r.source, r.category, r.priority, isoLabel(r.due), r.status, r.owner, this.progressOf(r)]));
    this.toast.show(`Exported ${rows.length} preventive action(s)`);
  }

  protected exportBreakdown(name: string, list: Breakdown[]): void {
    if (LIVE) {
      void this.api.run(async () => {
        await this.api.download(`${this.live.path}/export/${name.replace('preventive-', '')}`, `${name}.csv`, this.api.scope());
        return 'Report exported';
      });
      return;
    }
    downloadCsv(name, ['Name', 'Total', 'Closed', 'Open'], list.map((b) => [b.name, b.total, b.closed, b.open]));
    this.toast.show('Report exported');
  }

  protected importFile(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    if (!file) return;
    input.value = '';
    if (LIVE) return void this.api.run(() => this.live.import(file));
    this.toast.show(`${file.name} received – import queued for validation`);
  }

  protected settings(): void {
    if (LIVE) return void this.api.read(async () => this.toast.show(await this.live.settingsNote('Preventive action settings')));
    this.toast.show('Preventive action settings: numbering PA-2026-####, reminders 7 days before due date');
  }
}

