import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService, SiteScopeService, siteOfLocation } from 'shared-ui';
import { RouterLink } from '@angular/router';
import {
  CalendarDays, Check, CircleCheck, ClipboardList, Download, EllipsisVertical, ExternalLink, FilePen, FileText, History, Info, ListChecks,
  LucideAngularModule, Paperclip, Plus, RefreshCw, Search, Settings, ShieldCheck, Target, TriangleAlert, Upload, Wrench, X
} from 'lucide-angular';
import { DonutChart, Kpi, MkCard, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, downloadCsv, nextId, num, pct } from '../../../kit';
import { Breakdown, CP_TODAY, CpPager, CpStatus, CpThumb, breakdown, cpTone, dueWithin30, isoLabel, isoShort, pageRows } from '../cp-common';
import {
  CA_CATEGORIES, CA_OWNERS, CA_PRIORITIES, CA_SEED, CA_SOURCES, CA_STATUSES, CA_STEPS, CaDetailTab, CaForm, CaStatus, CaView, CorrectiveAction,
  EMPTY_CA_FORM, Effectiveness
} from './corrective-action.data';
import { AcApi, LIVE, fill, withDefaults } from '../../../api/ac-api';
import { CapaLive } from '../../../api/capa-live';

@Component({
  selector: 'ac-corrective-action',
  standalone: true,
  imports: [FormsModule, RouterLink, LucideAngularModule, MkPageHead, MkKpis, MkCard, MkToast, DonutChart, CpPager, CpStatus, CpThumb],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../cp-common.css', './corrective-action.css'],
  templateUrl: './corrective-action.html'
})
export class CorrectiveActionPage {
  private readonly toast = inject(Toast);
  private readonly api = inject(AcApi);
  /** Date range chosen in the header (CAPAs, by raised date) */
  private readonly dateScope = inject(DateScopeService);
  private readonly siteScope = inject(SiteScopeService);

  protected readonly crumbs = [
    { label: 'Audit & Compliance', link: '/audit-compliance' },
    { label: 'CAPA Management', link: '/audit-compliance/capa-management' },
    { label: 'Corrective Action' }
  ];
  protected readonly icons = {
    Target, Plus, Upload, Download, Settings, Wrench, ShieldCheck, ClipboardList, ListChecks, FileText, Search, EllipsisVertical, Info, FilePen,
    Paperclip, History, ExternalLink, Check, CircleCheck, X
  };
  protected readonly sources = CA_SOURCES;
  protected readonly categories = CA_CATEGORIES;
  protected readonly statuses = CA_STATUSES;
  protected readonly priorities = CA_PRIORITIES;
  protected readonly owners = CA_OWNERS;
  protected readonly stepNames = CA_STEPS;
  protected readonly tone = cpTone;
  /** The picture's sample note is for the demo only */
  protected readonly demo = !LIVE;
  protected readonly isoLabel = isoLabel;
  protected readonly isoShort = isoShort;
  protected readonly detailTabs: { key: CaDetailTab; label: string; icon: typeof Info }[] = [
    { key: 'details', label: 'Details', icon: Info },
    { key: 'plan', label: 'Action Plan', icon: ClipboardList },
    { key: 'evidence', label: 'Evidence', icon: FilePen },
    { key: 'effectiveness', label: 'Effectiveness', icon: FileText },
    { key: 'history', label: 'History', icon: History }
  ];
  protected readonly effOptions: Effectiveness[] = ['Effective', 'Not Effective', 'Pending'];

  protected readonly rows = signal<CorrectiveAction[]>(CA_SEED);
  private readonly live = new CapaLive<CorrectiveAction>(this.api, 'capa-management/corrective-actions', this.rows, (sent) => withDefaults({
    relatedNc: '–', asset: '–', location: '–', owner: '–', rootCause: '–', closedOn: null, evidence: [] as string[], history: [] as CorrectiveAction['history']
  } as unknown as CorrectiveAction, sent));
  /** CAPAs raised in the header date range */
  protected readonly scoped = computed(() => this.dateScope.filter(this.siteScope.filter(this.rows(), (r) => siteOfLocation(r.location)), (r) => r.raised));
  protected readonly view = signal<CaView>('main');
  protected readonly detailTab = signal<CaDetailTab>('details');
  protected readonly selectedId = signal<string>(CA_SEED[0]?.id ?? '');
  protected readonly selected = computed(() => this.rows().find((r) => r.id === this.selectedId()) ?? null);

  /* ----- list ----- */
  protected readonly search = signal('');
  protected readonly source = signal('All');
  protected readonly category = signal('All');
  protected readonly status = signal('All');
  protected readonly priority = signal('All');
  protected readonly page = signal(1);
  protected readonly size = signal(6);
  protected readonly menuId = signal<string | null>(null);
  protected readonly headMenu = signal(false);
  protected readonly checked = signal<Set<string>>(new Set());

  constructor() {
    if (LIVE) {
      void this.api.read(async () => fill(CA_OWNERS, await this.live.owners()));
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
      (this.source() === 'All' || r.source === this.source()) &&
      (this.category() === 'All' || r.category === this.category()) &&
      (this.status() === 'All' || r.status === this.status()) &&
      (this.priority() === 'All' || r.priority === this.priority()) &&
      (!q || `${r.id} ${r.description} ${r.asset} ${r.source} ${r.relatedNc} ${r.owner}`.toLowerCase().includes(q)));
  });
  protected readonly paged = computed(() => pageRows(this.filtered(), this.page(), this.size()));
  protected readonly offset = computed(() => {
    const last = Math.max(1, Math.ceil(this.filtered().length / this.size()));
    return (Math.min(this.page(), last) - 1) * this.size();
  });

  protected readonly kpis = computed<Kpi[]>(() => {
    const rows = this.scoped();
    const total = rows.length || 1;
    const count = (s: CaStatus) => rows.filter((r) => r.status === s).length;
    const dueSoon = rows.filter((r) => r.status !== 'Closed' && r.status !== 'Overdue' && dueWithin30(r.due)).length;
    const share = (n: number) => `(${pct((n / total) * 100)})`;
    return [
      { label: 'Total CAPA', value: num(rows.length), icon: ClipboardList, tone: 'purple' },
      { label: 'Closed', value: num(count('Closed')), suffix: share(count('Closed')), icon: CircleCheck, tone: 'green' },
      { label: 'In Progress', value: num(count('In Progress')), suffix: share(count('In Progress')), icon: RefreshCw, tone: 'amber' },
      { label: 'Overdue', value: num(count('Overdue')), suffix: share(count('Overdue')), icon: TriangleAlert, tone: 'red' },
      { label: 'Due Next 30 Days', value: num(dueSoon), suffix: share(dueSoon), icon: CalendarDays, tone: 'purple' }
    ];
  });

  /** Step states for the selected CAPA's progress line */
  protected readonly stepStates = computed(() => {
    const r = this.selected();
    if (!r) return [];
    const current = r.status === 'Closed' ? -1 : r.steps.findIndex((s) => !s);
    return r.steps.map((s, i) => ({ label: this.stepNames[i]!, date: s, state: s ? 'done' : i === current ? 'current' : 'todo' }));
  });

  /* ----- secondary views ----- */
  protected readonly closedRows = computed(() => this.scoped().filter((r) => r.status === 'Closed'));
  protected readonly effPage = signal(1);
  protected readonly effSize = signal(6);
  protected readonly effPaged = computed(() => pageRows(this.closedRows(), this.effPage(), this.effSize()));
  protected readonly effSlices = computed(() => {
    const c = this.closedRows();
    const n = (e: Effectiveness) => c.filter((r) => r.effectiveness === e).length;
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
    const colors: Record<CaStatus, string> = { Closed: RA_COLORS.green, 'In Progress': RA_COLORS.blue, Overdue: RA_COLORS.red, Open: RA_COLORS.violet };
    return this.statuses.map((s) => ({ name: s, value: this.scoped().filter((r) => r.status === s).length, color: colors[s] }));
  });
  protected readonly bySource = computed<Breakdown[]>(() => breakdown(this.scoped(), (r) => r.source, (r) => r.status === 'Closed'));
  protected readonly byCategory = computed<Breakdown[]>(() => breakdown(this.scoped(), (r) => r.category, (r) => r.status === 'Closed'));

  /* ----- detail panel state ----- */
  protected newAction = '';
  protected effChoice: Effectiveness = 'Pending';
  protected effNote = '';

  /* ----- create / edit drawer ----- */
  protected readonly drawerOpen = signal(false);
  protected readonly editingId = signal<string | null>(null);
  protected readonly submitted = signal(false);
  protected form: CaForm = { ...EMPTY_CA_FORM };

  protected setFilter(sig: { set: (v: string) => void }, value: string): void {
    sig.set(value);
    this.page.set(1);
  }

  protected select(r: CorrectiveAction, tab?: CaDetailTab): void {
    this.selectedId.set(r.id);
    this.effChoice = r.effectiveness;
    this.effNote = '';
    if (tab) this.detailTab.set(tab);
    this.menuId.set(null);
  }

  protected openFromView(r: CorrectiveAction, tab: CaDetailTab): void {
    this.select(r, tab);
    this.view.set('main');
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

  /* ----- row updates ----- */
  private patch(id: string, fn: (r: CorrectiveAction) => CorrectiveAction, note?: string): void {
    this.rows.update((list) => list.map((r) => {
      if (r.id !== id) return r;
      const next = fn(r);
      return note ? { ...next, history: [...next.history, { at: isoLabel(CP_TODAY), text: note, by: 'Demo Admin' }] } : next;
    }));
  }

  protected setStatus(r: CorrectiveAction, status: CaStatus): void {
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
      ? { ...x, status, closedOn: CP_TODAY, steps: x.steps.map((s) => s ?? CP_TODAY), actions: x.actions.map((a) => ({ ...a, done: true })) }
      : { ...x, status, closedOn: null }, `Status set to ${status}`);
    this.menuId.set(null);
    this.headMenu.set(false);
    this.toast.show(`${r.id} marked ${status}`);
  }

  protected remove(r: CorrectiveAction): void {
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

  /** Completes the next step of the selected CAPA; the last step closes it */
  protected completeStep(): void {
    const r = this.selected();
    if (!r) return;
    const i = r.steps.findIndex((s) => !s);
    if (i < 0) return;
    if (LIVE) {
      const step = this.stepNames[i]!;
      void this.api.run(async () => {
        await this.live.change(r.id, 'complete-step', { step });
        return i === r.steps.length - 1 ? `${r.id} marked Closed` : `${step} completed for ${r.id}`;
      });
      return;
    }
    if (i === r.steps.length - 1) {
      this.setStatus(r, 'Closed');
      return;
    }
    this.patch(r.id, (x) => ({
      ...x, steps: x.steps.map((s, k) => (k === i ? CP_TODAY : s)), status: x.status === 'Open' ? 'In Progress' : x.status
    }), `${this.stepNames[i]} step completed`);
    this.toast.show(`${this.stepNames[i]} completed for ${r.id}`);
  }

  protected toggleAction(index: number): void {
    const r = this.selected();
    if (!r) return;
    const label = r.actions[index]!.label;
    const done = !r.actions[index]!.done;
    if (LIVE) return void this.api.run(async () => void (await this.live.change(r.id, `actions/${index}`, { done })));
    this.patch(r.id, (x) => ({ ...x, actions: x.actions.map((a, k) => (k === index ? { ...a, done } : a)) }), `Action "${label}" ${done ? 'done' : 'reopened'}`);
  }

  protected addAction(): void {
    const r = this.selected();
    const label = this.newAction.trim();
    if (!r || !label) return;
    if (LIVE) {
      void this.api.run(async () => {
        await this.live.addAction(r.id, label);
        this.newAction = '';
        return 'Action added to the plan';
      });
      return;
    }
    this.patch(r.id, (x) => ({ ...x, actions: [...x.actions, { label, done: false }] }), `Action "${label}" added`);
    this.newAction = '';
    this.toast.show('Action added to the plan');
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
    if (!r) return;
    if (LIVE) return void this.api.run(() => this.live.detach(r.id, name));
    this.patch(r.id, (x) => ({ ...x, evidence: x.evidence.filter((e) => e !== name) }), `Evidence "${name}" removed`);
  }

  protected submitEffectiveness(): void {
    const r = this.selected();
    if (!r) return;
    const result = this.effChoice;
    if (LIVE) {
      void this.api.run(async () => {
        await this.live.change(r.id, 'effectiveness', { effectiveness: result, note: this.effNote.trim() });
        this.effNote = '';
        return `Effectiveness of ${r.id} recorded as ${result}`;
      });
      return;
    }
    this.patch(r.id, (x) => ({ ...x, effectiveness: result }), `Effectiveness reviewed: ${result}${this.effNote.trim() ? ` – ${this.effNote.trim()}` : ''}`);
    this.effNote = '';
    this.toast.show(`Effectiveness of ${r.id} recorded as ${result}`);
  }

  /* ----- header actions ----- */
  protected openCreate(): void {
    this.form = LIVE ? { ...EMPTY_CA_FORM, source: 'Non-Conformance', category: 'Safety', status: 'Open', owner: CA_OWNERS[0]!, location: '' } : { ...EMPTY_CA_FORM };
    this.editingId.set(null);
    this.submitted.set(false);
    this.drawerOpen.set(true);
  }

  protected openEdit(r: CorrectiveAction): void {
    this.form = {
      title: r.title, description: r.description, source: r.source, category: r.category, priority: r.priority, status: r.status, due: r.due,
      owner: r.owner, asset: r.asset, location: r.location, relatedNc: r.relatedNc
    };
    this.editingId.set(r.id);
    this.submitted.set(false);
    this.menuId.set(null);
    this.headMenu.set(false);
    this.drawerOpen.set(true);
  }

  protected invalid(field: keyof CaForm): boolean {
    return this.submitted() && !String(this.form[field]).trim();
  }

  protected save(): void {
    this.submitted.set(true);
    const f = this.form;
    if (!f.title.trim() || !f.description.trim() || !f.priority || !f.due || !f.asset.trim()) return;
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
        ...x, title: f.title.trim(), description: f.description.trim(), source: f.source, category: f.category, priority, due: f.due,
        owner: f.owner, asset: f.asset.trim(), location: f.location, relatedNc: f.relatedNc.trim() || x.relatedNc
      }), 'CAPA details updated');
      const current = this.rows().find((r) => r.id === id);
      if (current && current.status !== f.status) this.setStatus(current, f.status);
      this.toast.show(`${id} updated`);
    } else {
      const newId = nextId(this.rows().map((r) => r.id), 'CAPA-2026-', 4);
      const row: CorrectiveAction = {
        id: newId, title: f.title.trim(), description: f.description.trim(), source: f.source, category: f.category, priority, status: 'Open',
        raised: CP_TODAY, due: f.due, closedOn: null, relatedNc: f.relatedNc.trim() || '–', asset: f.asset.trim(), location: f.location,
        owner: f.owner, kind: f.category === 'Environment' ? 'leak' : f.category === 'Calibration' ? 'gauge' : f.category === 'Regulatory' ? 'permit' : 'shield',
        steps: [CP_TODAY, null, null, null], rootCause: 'To be confirmed.',
        actions: [{ label: 'Contain the issue', done: false }, { label: 'Implement correction', done: false }, { label: 'Verify and close', done: false }],
        evidence: [], effectiveness: 'Pending', history: [{ at: isoLabel(CP_TODAY), text: `${newId} raised from ${f.source}`, by: 'Demo Admin' }]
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
        await this.api.exportRows(`${this.live.path}/export`, 'corrective-actions.csv', rows.map((r) => r.id));
        return `Exported ${rows.length} CAPA record(s)`;
      });
      return;
    }
    downloadCsv('corrective-actions', ['CAPA No.', 'Description', 'Source', 'Category', 'Priority', 'Raised', 'Due Date', 'Status', 'Owner', 'Asset', 'Related NC'],
      rows.map((r) => [r.id, r.description, r.source, r.category, r.priority, isoLabel(r.raised), isoLabel(r.due), r.status, r.owner, r.asset, r.relatedNc]));
    this.toast.show(`Exported ${rows.length} CAPA record(s)`);
  }

  protected exportOverdue(): void {
    const rows = this.scoped().filter((r) => r.status === 'Overdue');
    if (LIVE) {
      void this.api.run(async () => {
        await this.api.download(`${this.live.path}/export/overdue`, 'overdue-capa.csv', this.api.scope());
        return `Exported ${rows.length} overdue CAPA(s)`;
      });
      return;
    }
    downloadCsv('overdue-capa', ['CAPA No.', 'Description', 'Owner', 'Due Date', 'Priority'], rows.map((r) => [r.id, r.description, r.owner, isoLabel(r.due), r.priority]));
    this.toast.show(`Exported ${rows.length} overdue CAPA(s)`);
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
    if (LIVE) return void this.api.read(async () => this.toast.show(await this.live.settingsNote('CAPA settings')));
    this.toast.show('CAPA settings: numbering CAPA-2026-####, reminders 3 days before due date');
  }
}
