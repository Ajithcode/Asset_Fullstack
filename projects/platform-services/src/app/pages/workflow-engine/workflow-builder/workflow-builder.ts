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
  API_ACTIONS, API_ASSIGNEE_TYPES, ApiDefinition, ApiGraph, ApiVersion, BY_RULE, CONDITION_OPERATORS, Choice, NO_DEFAULT_SLA, definitionRow, graphFromApi, graphToApi, settingsFromApi, withRejections
} from '../workflow-api';
import { WorkflowStore } from '../workflow-store';
import { batchText } from '../../../shared/platform-api';
import {
  ASSIGNEE_TYPES, CALENDARS, DUE_OPTIONS, KIND_LABEL, MODULES, NodeKind, PALETTE, PRIORITIES, PaletteItem, ROLES, SEED_WORKFLOWS, SETTINGS, Side,
  TASK_ACTIONS, WORKFLOW_FORM, WORKFLOW_TYPES, WfCondition, WfEdge, WfNode, WorkflowSettings, WorkflowSummary, makeNode, seedEdges, seedNodes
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
  protected readonly store = inject(WorkflowStore);
  protected readonly api = this.store.api;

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
  protected readonly modules = computed(() => {
    const list = this.api ? this.store.modules() : MODULES;
    const own = this.current()?.module;
    return own && !list.includes(own) ? [...list, own] : list;
  });
  protected readonly types = WORKFLOW_TYPES;
  protected readonly priorities = this.api ? (['Critical', ...PRIORITIES] as const) : PRIORITIES;
  protected readonly assigneeTypes = this.api ? API_ASSIGNEE_TYPES : ASSIGNEE_TYPES;
  protected readonly operators = CONDITION_OPERATORS;
  /** Values every request has; others come from the module that starts the workflow */
  protected readonly dataFields = ['estimatedCost', 'priority', 'location', 'assetCode', 'module'];
  protected readonly taskActions = this.api ? API_ACTIONS : TASK_ACTIONS;
  protected readonly settingsSlas = this.api ? [NO_DEFAULT_SLA, ...DUE_OPTIONS] : DUE_OPTIONS;
  protected readonly calendars = computed<Choice[]>(() =>
    this.api ? [{ key: '', name: 'Every hour (24 × 7)' }, ...this.store.calendars().map((c) => ({ key: c.code, name: c.name }))] : CALENDARS.map((c) => ({ key: c, name: c })));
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
  /** The opened workflow (api mode) */
  protected readonly current = signal<ApiDefinition | null>(null);
  protected readonly versionLabel = computed(() => {
    if (this.api && !this.current()) return '—';
    const status = this.current()?.status === 'Archived' ? 'Inactive' : this.status();
    return `v${this.version().major}.${this.version().minor} (${status})`;
  });
  protected readonly menuOpen = signal(false);

  protected form: WorkflowForm = this.api ? { name: '', module: '', type: WORKFLOW_TYPES[0], description: '' } : { ...WORKFLOW_FORM };
  private savedForm: WorkflowForm = { ...this.form };
  protected formTried = false;

  // ----- Canvas state -----
  protected readonly nodes = signal<WfNode[]>(this.api ? [] : seedNodes());
  protected readonly edges = signal<WfEdge[]>(this.api ? [] : seedEdges());
  private saved: Snapshot = { nodes: this.nodes(), edges: this.edges() };
  /** Form and drawing as last saved, to see whether something changed (api mode) */
  private savedKey = '';
  private readonly past = signal<Snapshot[]>([]);
  private readonly future = signal<Snapshot[]>([]);
  private lastEditKey = '';
  protected readonly canUndo = computed(() => this.past().length > 0);
  protected readonly canRedo = computed(() => this.future().length > 0);

  protected readonly selectedId = signal<string | null>(this.api ? null : 'n5');
  protected readonly zoom = signal(100);
  protected readonly grid = signal(true);
  protected readonly dropping = signal(false);

  protected readonly paletteQuery = signal('');
  protected readonly collapsed = signal<ReadonlySet<string>>(new Set());
  protected readonly propsTab = signal<PropsTab>('general');
  protected readonly propsOpen = signal(true);

  // ----- Workflow list / settings -----
  private readonly mockWorkflows = signal<WorkflowSummary[]>(SEED_WORKFLOWS);
  protected readonly workflows = computed(() => (this.api ? this.store.workflows() : this.mockWorkflows()));
  private added = 0;
  protected readonly listQuery = signal('');
  protected readonly listMenu = signal<string | null>(null);
  protected readonly drawerOpen = signal(false);
  protected newWf: WorkflowForm = { name: '', module: '', type: WORKFLOW_TYPES[0], description: '' };
  protected newWfTried = false;
  protected settings: WorkflowSettings = { ...SETTINGS, ...(this.api ? { defaultSla: NO_DEFAULT_SLA, calendar: '' } : {}) };
  protected settingsTried = false;

  constructor() {
    this.store.open('builder', () => {
      this.resetSettings();
      const first = this.workflows()[0];
      if (first) this.load(first.id);
    });
  }

  // ----- Opened workflow (api mode) -----
  private opening = '';

  private load(id: string, ok?: () => void): void {
    this.opening = id;
    this.store.loadDefinition(id, (d) => {
      if (this.opening !== d.id) return;  // another one was opened meanwhile
      this.show(d);
      ok?.();
    });
  }

  private show(d: ApiDefinition): void {
    this.opening = d.id;
    this.form = { name: d.name, module: d.module ?? '', type: d.workflowType, description: d.description ?? '' };
    this.savedForm = { ...this.form };
    this.formTried = false;
    const drawn = graphFromApi(d.draft);
    this.nodes.set(drawn.nodes);
    this.edges.set(drawn.edges);
    this.past.set([]);
    this.future.set([]);
    this.lastEditKey = '';
    this.saved = this.snapshot();
    this.selectedId.set(drawn.nodes.find((n) => n.kind === 'user')?.id ?? null);
    this.setState(d);
    this.savedKey = this.key();
  }

  private setState(d: ApiDefinition): void {
    const row = definitionRow({ ...d, instances: 0 });
    this.current.set(d);
    this.status.set(row.status === 'Published' ? 'Published' : 'Draft');
    this.version.set({ major: parseInt(row.version.slice(1), 10), minor: 0 });
  }

  private graph(): ApiGraph {
    return graphToApi(this.nodes(), this.edges(), this.store.setup()?.calendarCode ?? null);
  }

  private key(): string {
    return JSON.stringify([this.form, this.graph()]);
  }

  /** Before another workflow takes the canvas */
  private mayLeave(): boolean {
    return !this.current() || this.key() === this.savedKey || window.confirm(`Discard the unsaved changes to "${this.form.name}"?`);
  }

  /** After a save: what was changed meanwhile stays, as unsaved */
  private keepSaved(d: ApiDefinition, sent: { key: string; form: WorkflowForm; drawing: Snapshot }): void {
    if (this.current()?.id !== d.id) return;
    const untouched = this.key() === sent.key;
    this.savedKey = sent.key;
    this.savedForm = sent.form;
    this.saved = sent.drawing;
    if (untouched) this.setState(d);
    else this.current.set(d);
  }

  private sent(): { key: string; form: WorkflowForm; drawing: Snapshot } {
    return { key: this.key(), form: { ...this.form }, drawing: this.snapshot() };
  }

  // ----- Choices of the selected element -----
  protected dueOptions(n: WfNode): string[] {
    const list = this.api ? (n.kind === 'timer' ? DUE_OPTIONS : [BY_RULE, ...DUE_OPTIONS]) : DUE_OPTIONS;
    return list.includes(n.dueIn) ? list : [n.dueIn, ...list];
  }

  protected roleChoices(value: string): Choice[] {
    return this.withValue(this.api ? this.store.options()?.roles ?? [] : ROLES, value);
  }

  /** null: this kind of assignee needs no value */
  protected assigneeChoices(n: WfNode): Choice[] | null {
    if (!this.api) return this.roleChoices(n.assignee);
    const o = this.store.options();
    switch (n.assigneeType) {
      case 'Role': return this.roleChoices(n.assignee);
      case 'User': return this.withValue(this.store.people(), n.assignee);
      case 'User Group': return this.withValue((o?.groups ?? []).map((g) => ({ key: g.id, name: g.name })), n.assignee);
      case 'Data Field': return this.withValue(this.dataFields, n.assignee);
      default: return null;
    }
  }

  private withValue(list: (string | Choice)[], value: string): Choice[] {
    const all = list.map((x) => (typeof x === 'string' ? { key: x, name: x } : x));
    return !value || all.some((c) => c.key === value) ? all : [{ key: value, name: value }, ...all];
  }

  protected setAssigneeType(type: string): void {
    this.patch('assigneeType', type);
    if (this.api) this.patch('assignee', '');
  }

  // ----- Decisions (api mode) -----
  private branches(id: string): { yes?: WfEdge; no?: WfEdge } {
    const outs = this.edges().filter((e) => e.from === id);
    const yes = outs.find((e) => e.condition) ?? outs.find((e) => e.label === 'Yes') ?? outs[0];
    return { yes, no: outs.find((e) => e !== yes) };
  }

  protected readonly decision = computed(() => {
    const n = this.selected();
    if (!this.api || !n || (n.kind !== 'decision' && n.kind !== 'exclusive')) return null;
    const { yes, no } = this.branches(n.id);
    const condition: WfCondition = yes?.condition ?? { field: '', operator: 'gt', value: '' };
    const targets = this.nodes().filter((t) => t.id !== n.id && t.id !== yes?.to && t.kind !== 'start').map((t) => ({ key: t.id, name: t.name || KIND_LABEL[t.kind] }));
    return { condition, needsValue: !condition.operator.toLowerCase().endsWith('exists'), no: no?.to ?? '', targets };
  });

  protected setCondition(part: Partial<WfCondition>): void {
    const n = this.selected();
    const yes = n && this.branches(n.id).yes;
    const d = this.decision();
    if (!n || !yes || !d) return;
    const field = `${n.id}:condition.${Object.keys(part)[0]}`;
    if (field !== this.lastEditKey) {
      this.record();
      this.lastEditKey = field;
    } else this.markDirty();
    const condition = { ...d.condition, ...part };
    this.edges.update((list) => list.map((e) => (e === yes ? { ...e, label: 'Yes', condition } : e)));
  }

  protected setNo(to: string): void {
    const n = this.selected();
    if (!n) return;
    const { yes, no } = this.branches(n.id);
    const target = this.nodes().find((t) => t.id === to);
    this.record();
    this.lastEditKey = '';
    const kept = this.edges().filter((e) => e !== no).map((e) => (e === yes ? { ...e, label: 'Yes', condition: e.condition ?? { field: '', operator: 'gt', value: '' } } : e));
    const side: Side = target && target.x < n.x ? 'left' : 'right';
    this.commit(this.nodes(), target ? [...kept, { from: n.id, to, fromSide: side, toSide: target.x === n.x ? 'right' : 'top', label: 'No' }] : kept);
  }

  /** Sets the drawing; in api mode with the "Rejected" ways its approvals need */
  private commit(nodes: WfNode[], edges: WfEdge[]): void {
    const next = this.api ? withRejections(nodes, edges) : { nodes, edges };
    this.nodes.set(next.nodes);
    this.edges.set(next.edges);
  }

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
      if (e.fromSide === 'right' && e.toSide === 'right') {
        // Around the elements in between
        const x = Math.max(p1.x, p2.x) + 18;
        return [{ d: `M ${p1.x} ${p1.y} H ${x} V ${p2.y} H ${p2.x}`, label: e.label, lx: x, ly: p1.y }];
      }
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
      this.version.update((v) => (this.api ? { major: (this.current()?.latestVersion ?? 0) + 1, minor: 0 } : { ...v, minor: v.minor + 1 }));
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
    const ways = edges.filter((e) => e.outcome !== 'Rejected');
    const sel = this.selected();
    const selOut = sel ? ways.filter((e) => e.from === sel.id) : [];
    const endEdge = ways.find((e) => nodes.find((n) => n.id === e.to)?.kind === 'end');
    const edge = sel && sel.kind !== 'end' && selOut.length === 1 ? selOut[0] : endEdge;
    if (!edge) {
      if (this.api) this.toast.show('Open or create a workflow first');
      return;
    }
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
    const id = `n${Math.max(0, ...nodes.map((n) => Number(/^n(\d+)$/.exec(n.id)?.[1] ?? 0))) + 1}`;
    const count = nodes.filter((n) => n.kind === item.kind).length + 1;
    const node = makeNode(id, item.kind, `${item.label} ${count}`, KIND_LABEL[item.kind], x, y, w, h,
      this.api ? { dueIn: item.kind === 'timer' ? '1 Business Day' : BY_RULE, assignee: '', escalateTo: '', reminderHrs: 0 } : {});
    const decides = this.api && (item.kind === 'decision' || item.kind === 'exclusive');

    this.record();
    this.commit([...nodes.map((n) => (n.y >= shiftFrom && n.id !== source.id ? { ...n, y: n.y + h + GAP } : n)), node], [
      ...edges.filter((e) => e !== edge),
      { ...edge, to: id, toSide: 'top' },
      { from: id, to: edge.to, fromSide: 'bottom', toSide: edge.toSide, label: decides ? 'Yes' : undefined }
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
    const outs = this.edges().filter((e) => e.from === n.id && e.outcome !== 'Rejected');
    if (ins.length !== 1 || outs.length !== 1) {
      this.toast.show('Remove the branches of this element first');
      return;
    }
    const [inE, outE] = [ins[0], outs[0]];
    const others = this.nodes().filter((x) => x.id !== n.id);
    // Close the gap when nothing else shares this row
    const alone = !others.some((x) => x.y < n.y + n.h && x.y + x.h > n.y);
    this.record();
    this.commit(others.map((x) => (alone && x.y >= n.y + n.h ? { ...x, y: x.y - n.h - GAP } : x)), [
      ...this.edges().filter((e) => e !== inE && e.from !== n.id),
      { ...inE, to: outE.to, toSide: outE.toSide }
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
    if (this.api) this.commit(this.nodes(), this.edges());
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
    if (this.api && !this.current()) return 'open a workflow from the Workflow List or create a new one first';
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
    if (this.api) {
      const sample = { estimatedCost: 12500, priority: 'Medium', module: this.form.module };
      this.store.testRun(this.graph(), sample, (r) => {
        const issue = r.issues.find((i) => i.severity === 'Error');
        if (issue?.stepKey && this.nodes().some((n) => n.id === issue.stepKey)) this.selectedId.set(issue.stepKey);
        this.toast.show(r.passed ? `Test run passed: ${r.path.length} steps, ending ${r.result} (sample cost INR 12,500, every approval approved)`
          : `Test run failed: ${issue?.message ?? 'the flow does not reach End'}`);
      });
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
    if (this.api) {
      const sent = this.sent();
      this.store.saveDefinition(this.current()!, sent.form, this.graph(), (d) => {
        this.keepSaved(d, sent);
        const open = d.issues.filter((i) => i.severity === 'Error');
        this.toast.show(`"${d.name}" saved` + (open.length ? `; to fix before publishing (${open.length}): ${open[0].message}` : ''));
      });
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
    if (this.api) {
      const sent = this.sent();
      const changed = sent.key !== this.savedKey;
      if (this.status() === 'Published' && !changed) {
        this.toast.show(`${this.versionLabel()} is already published`);
        return;
      }
      this.store.publishDefinition(this.current()!, sent.form, changed ? this.graph() : null, (d) => {
        this.keepSaved(d, sent);
        this.toast.show(`"${d.name}" published as v${d.publishedVersion}.0`);
      });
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

  // ----- Version history (api mode) -----
  /** null: closed; [] while reading */
  protected readonly versions = signal<ApiVersion[] | null>(null);
  protected readonly versionsLoading = signal(false);
  protected readonly publishedAt = (v: ApiVersion) => dateLabel(new Date(v.publishedAt));

  protected openVersions(): void {
    const d = this.current();
    this.menuOpen.set(false);
    if (!d) return this.toast.show('Open a workflow first');
    this.versions.set([]);
    this.versionsLoading.set(true);
    this.store.loadVersions(d.id, (list) => {
      this.versionsLoading.set(false);
      if (this.current()?.id === d.id) this.versions.set(list);
    });
  }

  /** Puts a published version's design on the canvas as an unsaved change (Undo takes it back) */
  protected useVersion(v: ApiVersion): void {
    const d = this.current();
    if (!d) return;
    this.store.loadVersion(d.id, v.version, (full) => {
      if (this.current()?.id !== d.id) return;
      const drawn = graphFromApi(full.graph);
      this.record();
      this.restore({ nodes: drawn.nodes, edges: drawn.edges });
      this.versions.set(null);
      this.toast.show(`Design of v${full.version}.0 loaded – save or publish to keep it`);
    });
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
    if (this.api) {
      const d = this.current();
      this.menuOpen.set(false);
      if (d) this.store.cloneDefinition(d.id, `${d.name} (Copy)`, () => this.toast.show('Copy of the saved workflow added to the Workflow List'));
      return;
    }
    this.mockWorkflows.update((list) => [
      { id: this.newId(), name: `${this.form.name} (Copy)`, module: this.form.module, type: this.form.type, version: 'v1.0', status: 'Draft', instances: 0, updated: dateLabel() },
      ...list
    ]);
    this.menuOpen.set(false);
    this.toast.show('Copy added to the Workflow List');
  }

  private newId(): string {
    return `new-${++this.added}`;
  }

  private syncList(): void {
    const v = `v${this.version().major}.${this.version().minor}`;
    const row: WorkflowSummary = { id: this.newId(), name: this.form.name.trim(), module: this.form.module, type: this.form.type, version: v, status: this.status(), instances: 0, updated: dateLabel() };
    this.mockWorkflows.update((list) => {
      const i = list.findIndex((w) => w.name === row.name || w.name === this.savedForm.name);
      return i < 0 ? [row, ...list] : list.map((w, j) => (j === i ? { ...row, id: w.id, instances: w.instances } : w));
    });
  }

  // ----- Workflow list -----
  protected setTab(key: string): void {
    this.tab.set(key as TabKey);
  }

  protected openWorkflow(w: WorkflowSummary): void {
    if (this.api) {
      this.listMenu.set(null);
      if (w.id === this.current()?.id) this.tab.set('builder');
      else if (this.mayLeave()) this.load(w.id, () => { this.tab.set('builder'); this.toast.show(`Opened ${w.name}`); });
      return;
    }
    this.form = { name: w.name, module: w.module, type: w.type, description: this.form.description };
    this.status.set(w.status === 'Published' ? 'Published' : 'Draft');
    const [major, minor] = w.version.slice(1).split('.').map(Number);
    this.version.set({ major: major || 1, minor: minor || 0 });
    this.listMenu.set(null);
    this.tab.set('builder');
    this.toast.show(`Opened ${w.name}`);
  }

  protected deleteWorkflow(w: WorkflowSummary): void {
    if (this.api) {
      this.listMenu.set(null);
      this.store.deleteDefinition(w.id, () => {
        if (this.current()?.id === w.id) this.clear();
        this.toast.show(`${w.name} deleted`);
      });
      return;
    }
    this.mockWorkflows.update((list) => list.filter((x) => x !== w));
    this.listMenu.set(null);
    this.toast.show(`${w.name} deleted`);
  }

  /** The opened workflow is gone: show the first one left, or none */
  private clear(): void {
    this.current.set(null);
    this.opening = '';
    this.nodes.set([]);
    this.edges.set([]);
    this.form = { name: '', module: '', type: WORKFLOW_TYPES[0], description: '' };
    const first = this.workflows()[0];
    if (first) this.load(first.id);
  }

  protected toggleActive(w: WorkflowSummary): void {
    const status: WorkflowSummary['status'] = w.status === 'Inactive' ? 'Published' : 'Inactive';
    if (this.api) {
      this.listMenu.set(null);
      this.store.setActive(w.id, w.status === 'Inactive', () => {
        if (this.current()?.id === w.id) this.store.loadDefinition(w.id, (d) => { if (this.current()?.id === d.id) { if (this.key() === this.savedKey) this.setState(d); else this.current.set(d); } });
        this.toast.show(`${w.name} ${status === 'Inactive' ? 'deactivated' : 'activated'}`);
      });
      return;
    }
    this.mockWorkflows.update((list) => list.map((x) => (x === w ? { ...x, status } : x)));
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
    if (this.api) {
      this.store.createDefinition(f, (d) => {
        this.drawerOpen.set(false);
        this.toast.show(`Workflow "${d.name}" created as draft`);
        if (this.mayLeave()) { this.show(d); this.tab.set('builder'); }
      });
      return;
    }
    this.mockWorkflows.update((list) => [{ id: this.newId(), name: f.name.trim(), module: f.module, type: f.type, version: 'v1.0', status: 'Draft', instances: 0, updated: dateLabel() }, ...list]);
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
    if (this.api) {
      const rows = data.filter((c) => c[n]).map((c) => ({ name: c[n], module: c[m] || 'Maintenance', type: c[t] || WORKFLOW_TYPES[0], description: '' }));
      this.store.importDefinitions(rows, (refused) => this.toast.show(batchText(rows.length, refused, 'workflow(s) imported')));
      return;
    }
    const added: WorkflowSummary[] = data
      .filter((c) => c[n])
      .map((c) => ({ id: this.newId(), name: c[n], module: c[m] || 'Maintenance', type: c[t] || WORKFLOW_TYPES[0], version: 'v1.0', status: 'Draft', instances: 0, updated: dateLabel() }));
    this.mockWorkflows.update((list) => [...added, ...list]);
    this.toast.show(`${added.length} workflow(s) imported`);
  }

  // ----- Settings -----
  protected saveSettings(): void {
    this.settingsTried = true;
    if (!this.settings.numberPrefix.trim() || !(this.settings.retainDays > 0)) return;
    if (this.api) {
      this.store.saveSettings({ ...this.settings }, () => this.toast.show('Workflow settings saved'));
      return;
    }
    this.toast.show('Workflow settings saved');
  }

  protected resetSettings(): void {
    const saved = this.store.setup();
    this.settings = saved ? settingsFromApi(saved) : { ...SETTINGS, ...(this.api ? { defaultSla: NO_DEFAULT_SLA, calendar: '' } : {}) };
    this.settingsTried = false;
  }
}
