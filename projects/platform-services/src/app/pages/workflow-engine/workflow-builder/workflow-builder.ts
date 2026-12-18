import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Check, ChevronDown, ChevronUp, CirclePlay, ClipboardCheck, Clock, Database, Diamond, Download, EllipsisVertical, FileText, Flag, LayoutGrid,
  Layers, Link, List, LucideAngularModule, LucideIconData, Mail, Play, Plus, Redo2, Save, Scan, Search, Settings, Shuffle, Square, Trash2,
  Undo2, Upload, User, Users, Workflow, X, ZoomIn, ZoomOut
} from 'lucide-angular';
import { MkPageHead, MkToast, Toast, dateLabel, downloadCsv, toneOf } from '../../../kit';
import { WF_ROUTES, WfTab, WfTabs, readCsv, wfCrumbs } from '../workflow-common';
import {
  ASSIGNEE_TYPES, CALENDARS, DUE_OPTIONS, KIND_LABEL, MODULES, NodeKind, PALETTE, PRIORITIES, PaletteItem, ROLES, SEED_WORKFLOWS, SETTINGS, Side,
  TASK_ACTIONS, WORKFLOW_FORM, WORKFLOW_TYPES, WfEdge, WfNode, WorkflowSettings, WorkflowSummary, makeNode, seedEdges, seedNodes
} from './workflow-builder.data';

type TabKey = 'builder' | 'list' | 'settings';
type PropsTab = 'general' | 'assignment' | 'actions' | 'sla';

interface Snapshot {
  nodes: WfNode[];
  edges: WfEdge[];
}

interface WorkflowForm {
  name: string;
  module: string;
  type: string;
  description: string;
}

interface EdgePath {
  d: string;
  label?: string;
  lx: number;
  ly: number;
}

const KIND_ICONS: Record<NodeKind, LucideIconData> = {
  start: CirclePlay, end: Square, user: User, system: Settings, service: FileText, decision: Diamond, parallel: Plus, exclusive: Shuffle,
  join: Plus, timer: Clock, notification: Mail, integration: Link, data: Database
};
const CANVAS_W = 740;
const GAP = 26;
const DIAMONDS: NodeKind[] = ['decision', 'parallel', 'exclusive'];

@Component({
  selector: 'sps-workflow-workflow-builder',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkToast, WfTabs],
  templateUrl: './workflow-builder.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../workflow-common.css', './workflow-builder.css']
})
export class WorkflowBuilderPage {
  private readonly toast = inject(Toast);

  protected readonly crumbs = wfCrumbs('Workflow Builder');
  protected readonly icons = {
    Workflow, Play, Save, Check, EllipsisVertical, Search, ChevronDown, ChevronUp, Undo2, Redo2, Scan, ZoomIn, ZoomOut, LayoutGrid, Settings, Flag,
    Clock, Trash2, Users, Mail, X, Download, Upload, Plus
  };
  protected readonly tabs: WfTab[] = [
    { label: 'Workflow Builder', icon: Workflow, key: 'builder' },
    { label: 'Workflow List', icon: List, key: 'list' },
    { label: 'Workflow Instances', icon: Layers, route: WF_ROUTES.instances },
    { label: 'Approvals', icon: ClipboardCheck, route: WF_ROUTES.approvals },
    { label: 'Settings', icon: Settings, key: 'settings' }
  ];
  protected readonly modules = MODULES;
  protected readonly types = WORKFLOW_TYPES;
  protected readonly priorities = PRIORITIES;
  protected readonly dueOptions = DUE_OPTIONS;
  protected readonly assigneeTypes = ASSIGNEE_TYPES;
  protected readonly roles = ROLES;
  protected readonly taskActions = TASK_ACTIONS;
  protected readonly calendars = CALENDARS;
  protected readonly zoomOptions = [50, 75, 90, 100, 125, 150];
  protected readonly canvasW = CANVAS_W;
  protected readonly kindIcon = (k: NodeKind) => KIND_ICONS[k];
  protected readonly kindLabel = (k: NodeKind) => KIND_LABEL[k];
  protected readonly isDiamond = (k: NodeKind) => DIAMONDS.includes(k);
  protected readonly toneOf = toneOf;

  // ----- Page state -----
  protected readonly tab = signal<TabKey>('builder');
  protected readonly status = signal<'Draft' | 'Published'>('Draft');
  protected readonly version = signal({ major: 1, minor: 0 });
  protected readonly versionLabel = computed(() => `v${this.version().major}.${this.version().minor} (${this.status()})`);
  protected readonly menuOpen = signal(false);

  protected form: WorkflowForm = { ...WORKFLOW_FORM };
  private savedForm: WorkflowForm = { ...WORKFLOW_FORM };
  protected formTried = false;

  // ----- Canvas state -----
  protected readonly nodes = signal<WfNode[]>(seedNodes());
  protected readonly edges = signal<WfEdge[]>(seedEdges());
  private saved: Snapshot = { nodes: seedNodes(), edges: seedEdges() };
  private readonly past = signal<Snapshot[]>([]);
  private readonly future = signal<Snapshot[]>([]);
  private lastEditKey = '';
  protected readonly canUndo = computed(() => this.past().length > 0);
  protected readonly canRedo = computed(() => this.future().length > 0);

  protected readonly selectedId = signal<string | null>('n5');
  protected readonly zoom = signal(100);
  protected readonly grid = signal(true);
  protected readonly dropping = signal(false);

  protected readonly paletteQuery = signal('');
  protected readonly collapsed = signal<ReadonlySet<string>>(new Set());
  protected readonly propsTab = signal<PropsTab>('general');
  protected readonly propsOpen = signal(true);

  // ----- Workflow list / settings -----
  protected readonly workflows = signal<WorkflowSummary[]>(SEED_WORKFLOWS);
  protected readonly listQuery = signal('');
  protected readonly listMenu = signal<string | null>(null);
  protected readonly drawerOpen = signal(false);
  protected newWf: WorkflowForm = { name: '', module: '', type: WORKFLOW_TYPES[0], description: '' };
  protected newWfTried = false;
  protected settings: WorkflowSettings = { ...SETTINGS };
  protected settingsTried = false;

  // ----- Derived -----
  protected readonly selected = computed(() => this.nodes().find((n) => n.id === this.selectedId()) ?? null);
  protected readonly canvasH = computed(() => Math.max(560, ...this.nodes().map((n) => n.y + n.h)) + 24);

  protected readonly palette = computed(() => {
    const q = this.paletteQuery().trim().toLowerCase();
    return PALETTE.map((g) => ({ ...g, items: g.items.filter((i) => !q || i.label.toLowerCase().includes(q) || g.title.toLowerCase().includes(q)) })).filter(
      (g) => g.items.length
    );
  });

  protected readonly paths = computed<EdgePath[]>(() => {
    const byId = new Map(this.nodes().map((n) => [n.id, n]));
    return this.edges().flatMap((e) => {
      const a = byId.get(e.from);
      const b = byId.get(e.to);
      if (!a || !b) return [];
      const p1 = this.anchor(a, e.fromSide);
      const p2 = this.anchor(b, e.toSide);
      let d: string;
      if (e.fromSide === 'left' || e.fromSide === 'right') d = `M ${p1.x} ${p1.y} H ${p2.x} V ${p2.y}`;
      else if (e.toSide === 'left' || e.toSide === 'right') d = `M ${p1.x} ${p1.y} V ${p2.y} H ${p2.x}`;
      else if (p1.x === p2.x) d = `M ${p1.x} ${p1.y} V ${p2.y}`;
      else {
        const mid = (p1.y + p2.y) / 2;
        d = `M ${p1.x} ${p1.y} V ${mid} H ${p2.x} V ${p2.y}`;
      }
      // Branch labels sit on the corner where the line turns down
      return [{ d, label: e.label, lx: p2.x, ly: p1.y }];
    });
  });

  protected readonly filteredWorkflows = computed(() => {
    const q = this.listQuery().trim().toLowerCase();
    return this.workflows().filter((w) => !q || `${w.name} ${w.module} ${w.type} ${w.status}`.toLowerCase().includes(q));
  });

  private anchor(n: WfNode, side: Side): { x: number; y: number } {
    switch (side) {
      case 'top': return { x: n.x, y: n.y };
      case 'bottom': return { x: n.x, y: n.y + n.h };
      case 'left': return { x: n.x - n.w / 2, y: n.y + n.h / 2 };
      case 'right': return { x: n.x + n.w / 2, y: n.y + n.h / 2 };
    }
  }

  // ----- History -----
  private snapshot(): Snapshot {
    return { nodes: this.nodes().map((n) => ({ ...n, actions: [...n.actions] })), edges: this.edges().map((e) => ({ ...e })) };
  }

  private record(): void {
    this.past.update((p) => [...p.slice(-49), this.snapshot()]);
    this.future.set([]);
    this.markDirty();
  }

  protected undo(): void {
    const p = this.past();
    if (!p.length) return;
    this.future.update((f) => [...f, this.snapshot()]);
    this.restore(p[p.length - 1]);
    this.past.set(p.slice(0, -1));
    this.lastEditKey = '';
  }

  protected redo(): void {
    const f = this.future();
    if (!f.length) return;
    this.past.update((p) => [...p, this.snapshot()]);
    this.restore(f[f.length - 1]);
    this.future.set(f.slice(0, -1));
    this.lastEditKey = '';
  }

  private restore(s: Snapshot): void {
    this.nodes.set(s.nodes);
    this.edges.set(s.edges);
    if (!s.nodes.some((n) => n.id === this.selectedId())) this.selectedId.set(null);
  }

  /** Any change to a published workflow starts a new draft version */
  private markDirty(): void {
    if (this.status() === 'Published') {
      this.status.set('Draft');
      this.version.update((v) => ({ ...v, minor: v.minor + 1 }));
    }
  }

  // ----- Canvas -----
  protected selectNode(n: WfNode): void {
    this.selectedId.set(n.id);
    this.propsOpen.set(true);
  }

  protected setZoom(z: number): void {
    this.zoom.set(Math.max(50, Math.min(150, z)));
  }

  protected stepZoom(dir: 1 | -1): void {
    const opts = this.zoomOptions;
    const i = opts.indexOf(this.zoom());
    const next = i < 0 ? 100 : opts[Math.max(0, Math.min(opts.length - 1, i + dir))];
    this.setZoom(next);
  }

  protected toggleGroup(title: string): void {
    const next = new Set(this.collapsed());
    if (next.has(title)) next.delete(title);
    else next.add(title);
    this.collapsed.set(next);
  }

  protected onDragStart(ev: DragEvent, item: PaletteItem): void {
    ev.dataTransfer?.setData('text/plain', item.kind);
  }

  protected onDrop(ev: DragEvent): void {
    ev.preventDefault();
    this.dropping.set(false);
    const kind = ev.dataTransfer?.getData('text/plain') as NodeKind | undefined;
    const item = PALETTE.flatMap((g) => g.items).find((i) => i.kind === kind);
    if (item) this.addNode(item);
  }

  /**
   * Adds an element after the selected node when it has a single outgoing line,
   * otherwise just before the End event. Nodes below move down to make room.
   */
  protected addNode(item: PaletteItem): void {
    if (item.kind === 'start' || item.kind === 'end') {
      this.toast.show(`This workflow already has a${item.kind === 'end' ? 'n' : ''} ${item.label} event`);
      return;
    }
    const nodes = this.nodes();
    const edges = this.edges();
    const sel = this.selected();
    const selOut = sel ? edges.filter((e) => e.from === sel.id) : [];
    const endEdge = edges.find((e) => nodes.find((n) => n.id === e.to)?.kind === 'end');
    const edge = sel && sel.kind !== 'end' && selOut.length === 1 ? selOut[0] : endEdge;
    if (!edge) return;
    const source = nodes.find((n) => n.id === edge.from)!;
    const target = nodes.find((n) => n.id === edge.to)!;

    const diamond = DIAMONDS.includes(item.kind);
    const w = diamond ? 190 : 270;
    const h = diamond ? 84 : 52;
    // Take the target's place (or sit just under the source) and push everything below down
    const intoTop = edge.toSide === 'top';
    const x = intoTop ? target.x : source.x;
    const y = intoTop ? target.y : source.y + source.h + GAP;
    const shiftFrom = intoTop ? target.y : source.y + source.h;
    const id = `n${Math.max(0, ...nodes.map((n) => Number(n.id.slice(1)))) + 1}`;
    const count = nodes.filter((n) => n.kind === item.kind).length + 1;
    const node = makeNode(id, item.kind, `${item.label} ${count}`, KIND_LABEL[item.kind], x, y, w, h);

    this.record();
    this.nodes.set([...nodes.map((n) => (n.y >= shiftFrom && n.id !== source.id ? { ...n, y: n.y + h + GAP } : n)), node]);
    this.edges.set([
      ...edges.filter((e) => e !== edge),
      { from: edge.from, to: id, fromSide: edge.fromSide, toSide: 'top', label: edge.label },
      { from: id, to: edge.to, fromSide: 'bottom', toSide: edge.toSide }
    ]);
    this.selectedId.set(id);
    this.propsTab.set('general');
    this.toast.show(`${item.label} added after ${source.name || 'merge point'}`);
  }

  protected deleteSelected(): void {
    const n = this.selected();
    if (!n) return;
    if (n.kind === 'start' || n.kind === 'end' || n.kind === 'join') {
      this.toast.show('Start, End and merge points cannot be removed');
      return;
    }
    const ins = this.edges().filter((e) => e.to === n.id);
    const outs = this.edges().filter((e) => e.from === n.id);
    if (ins.length !== 1 || outs.length !== 1) {
      this.toast.show('Remove the branches of this element first');
      return;
    }
    const [inE, outE] = [ins[0], outs[0]];
    const others = this.nodes().filter((x) => x.id !== n.id);
    // Close the gap when nothing else shares this row
    const alone = !others.some((x) => x.y < n.y + n.h && x.y + x.h > n.y);
    this.record();
    this.nodes.set(others.map((x) => (alone && x.y >= n.y + n.h ? { ...x, y: x.y - n.h - GAP } : x)));
    this.edges.set([
      ...this.edges().filter((e) => e !== inE && e !== outE),
      { from: inE.from, to: outE.to, fromSide: inE.fromSide, toSide: outE.toSide, label: inE.label }
    ]);
    this.selectedId.set(null);
    this.toast.show(`${n.name} removed`);
  }

  /** Edits the selected node; consecutive edits of one field share one undo step */
  protected patch(field: keyof WfNode, value: WfNode[keyof WfNode]): void {
    const n = this.selected();
    if (!n) return;
    const key = `${n.id}:${field}`;
    if (key !== this.lastEditKey) {
      this.record();
      this.lastEditKey = key;
    } else this.markDirty();
    this.nodes.update((list) => list.map((x) => (x.id === n.id ? { ...x, [field]: value } : x)));
  }

  protected toggleAction(a: string): void {
    const n = this.selected();
    if (!n) return;
    this.patch('actions', n.actions.includes(a) ? n.actions.filter((x) => x !== a) : [...n.actions, a]);
  }

  // ----- Header actions -----
  private nodesValid(): boolean {
    return this.nodes().every((n) => n.kind === 'join' || n.name.trim());
  }

  private formValid(): boolean {
    this.formTried = true;
    return !!this.form.name.trim() && !!this.form.module;
  }

  private invalidMessage(): string | null {
    if (!this.formValid()) return 'Workflow Name and Applicable Module are required';
    if (!this.nodesValid()) {
      const bad = this.nodes().find((n) => n.kind !== 'join' && !n.name.trim());
      if (bad) this.selectedId.set(bad.id);
      return 'Every element needs a name';
    }
    return null;
  }

  protected testRun(): void {
    const err = this.invalidMessage();
    if (err) {
      this.toast.show(`Test run failed: ${err}`);
      return;
    }
    // Walk from Start, taking the "Yes" branch at decisions (sample work order cost INR 12,500)
    const nodes = new Map(this.nodes().map((n) => [n.id, n]));
    let cur = this.nodes().find((n) => n.kind === 'start');
    const path: string[] = [];
    const seen = new Set<string>();
    while (cur && !seen.has(cur.id)) {
      seen.add(cur.id);
      if (cur.kind !== 'join') path.push(cur.name);
      const outs = this.edges().filter((e) => e.from === cur!.id);
      const next: WfEdge | undefined = outs.find((e) => e.label === 'Yes') ?? outs[0];
      cur = next ? nodes.get(next.to) : undefined;
    }
    const reachedEnd = path[path.length - 1] === 'End';
    this.toast.show(reachedEnd ? `Test run passed: ${path.length} steps executed (sample cost INR 12,500 → Yes branch)` : 'Test run failed: the flow does not reach End');
  }

  protected save(): void {
    const err = this.invalidMessage();
    if (err) {
      this.toast.show(err);
      return;
    }
    this.savedForm = { ...this.form };
    this.saved = this.snapshot();
    this.syncList();
    this.toast.show(`Workflow saved (${this.versionLabel()})`);
  }

  protected publish(): void {
    const err = this.invalidMessage();
    if (err) {
      this.toast.show(`Cannot publish: ${err}`);
      return;
    }
    if (this.status() === 'Published') {
      this.toast.show(`${this.versionLabel()} is already published`);
      return;
    }
    this.status.set('Published');
    this.savedForm = { ...this.form };
    this.saved = this.snapshot();
    this.syncList();
    this.toast.show(`"${this.form.name}" published as v${this.version().major}.${this.version().minor}`);
  }

  /** Header switch: on = Draft, off = publish */
  protected toggleDraft(draft: boolean): void {
    if (draft) {
      if (this.status() === 'Published') {
        this.markDirty();
        this.toast.show(`New draft ${this.versionLabel()} started`);
      }
    } else this.publish();
  }

  protected resetChanges(): void {
    this.form = { ...this.savedForm };
    this.formTried = false;
    this.record();
    this.restore({ nodes: this.saved.nodes.map((n) => ({ ...n })), edges: this.saved.edges.map((e) => ({ ...e })) });
    this.menuOpen.set(false);
    this.toast.show('Changes since the last save were discarded');
  }

  protected exportDefinition(): void {
    downloadCsv(
      'workflow-definition',
      ['Element ID', 'Type', 'Name', 'Priority', 'Due In', 'Assignee', 'Next'],
      this.nodes().map((n) => [n.id, KIND_LABEL[n.kind], n.name, n.priority, n.dueIn, n.assignee, this.edges().filter((e) => e.from === n.id).map((e) => e.to).join(' | ')])
    );
    this.menuOpen.set(false);
  }

  protected duplicate(): void {
    this.workflows.update((list) => [
      { name: `${this.form.name} (Copy)`, module: this.form.module, type: this.form.type, version: 'v1.0', status: 'Draft', instances: 0, updated: dateLabel() },
      ...list
    ]);
    this.menuOpen.set(false);
    this.toast.show('Copy added to the Workflow List');
  }

  private syncList(): void {
    const v = `v${this.version().major}.${this.version().minor}`;
    const row: WorkflowSummary = { name: this.form.name.trim(), module: this.form.module, type: this.form.type, version: v, status: this.status(), instances: 0, updated: dateLabel() };
    this.workflows.update((list) => {
      const i = list.findIndex((w) => w.name === row.name || w.name === this.savedForm.name);
      return i < 0 ? [row, ...list] : list.map((w, j) => (j === i ? { ...row, instances: w.instances } : w));
    });
  }

  // ----- Workflow list -----
  protected setTab(key: string): void {
    this.tab.set(key as TabKey);
  }

  protected openWorkflow(w: WorkflowSummary): void {
    this.form = { name: w.name, module: w.module, type: w.type, description: this.form.description };
    this.status.set(w.status === 'Published' ? 'Published' : 'Draft');
    const [major, minor] = w.version.slice(1).split('.').map(Number);
    this.version.set({ major: major || 1, minor: minor || 0 });
    this.listMenu.set(null);
    this.tab.set('builder');
    this.toast.show(`Opened ${w.name}`);
  }

  protected deleteWorkflow(w: WorkflowSummary): void {
    this.workflows.update((list) => list.filter((x) => x !== w));
    this.listMenu.set(null);
    this.toast.show(`${w.name} deleted`);
  }

  protected toggleActive(w: WorkflowSummary): void {
    const status: WorkflowSummary['status'] = w.status === 'Inactive' ? 'Published' : 'Inactive';
    this.workflows.update((list) => list.map((x) => (x === w ? { ...x, status } : x)));
    this.listMenu.set(null);
    this.toast.show(`${w.name} ${status === 'Inactive' ? 'deactivated' : 'activated'}`);
  }

  protected openNew(): void {
    this.newWf = { name: '', module: '', type: WORKFLOW_TYPES[0], description: '' };
    this.newWfTried = false;
    this.drawerOpen.set(true);
  }

  protected createWorkflow(): void {
    this.newWfTried = true;
    const f = this.newWf;
    if (!f.name.trim() || !f.module) return;
    if (this.workflows().some((w) => w.name.toLowerCase() === f.name.trim().toLowerCase())) {
      this.toast.show('A workflow with this name already exists');
      return;
    }
    this.workflows.update((list) => [{ name: f.name.trim(), module: f.module, type: f.type, version: 'v1.0', status: 'Draft', instances: 0, updated: dateLabel() }, ...list]);
    this.drawerOpen.set(false);
    this.toast.show(`Workflow "${f.name.trim()}" created as draft`);
  }

  protected exportList(): void {
    downloadCsv(
      'workflows',
      ['Workflow Name', 'Module', 'Type', 'Version', 'Status', 'Instances', 'Last Updated'],
      this.filteredWorkflows().map((w) => [w.name, w.module, w.type, w.version, w.status, w.instances, w.updated])
    );
  }

  /** CSV columns: Workflow Name, Module, Type (others optional) */
  protected async importList(input: HTMLInputElement): Promise<void> {
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    const [header, ...data] = await readCsv(file);
    const col = (name: string) => (header ?? []).findIndex((h) => h.toLowerCase() === name.toLowerCase());
    const [n, m, t] = ['Workflow Name', 'Module', 'Type'].map(col);
    if (n < 0) {
      this.toast.show('CSV needs a "Workflow Name" column');
      return;
    }
    const added: WorkflowSummary[] = data
      .filter((c) => c[n])
      .map((c) => ({ name: c[n], module: c[m] || 'Maintenance', type: c[t] || WORKFLOW_TYPES[0], version: 'v1.0', status: 'Draft', instances: 0, updated: dateLabel() }));
    this.workflows.update((list) => [...added, ...list]);
    this.toast.show(`${added.length} workflow(s) imported`);
  }

  // ----- Settings -----
  protected saveSettings(): void {
    this.settingsTried = true;
    if (!this.settings.numberPrefix.trim() || !(this.settings.retainDays > 0)) return;
    this.toast.show('Workflow settings saved');
  }

  protected resetSettings(): void {
    this.settings = { ...SETTINGS };
    this.settingsTried = false;
  }
}
