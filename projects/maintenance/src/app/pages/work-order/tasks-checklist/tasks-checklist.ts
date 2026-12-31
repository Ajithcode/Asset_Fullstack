import { Component, computed, effect, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { forkJoin } from 'rxjs';
import { isMockMode } from 'shared-ui';
import { ApiAssets } from '../../../shared/api-assets';
import { apiErrorMessage } from '../../../shared/maintenance-api';
import { MaintenanceTaskApi, assetTypeOf, taskFromApi, taskToApi } from './tasks-checklist.api';
import {
  Activity, AirVent, ArrowDown, ArrowUp, ArrowUpDown, CalendarDays, ChevronDown, ChevronLeft, ChevronRight, ChevronsLeft, Circle, CircleCheck,
  CirclePause, CirclePlay, ClipboardCheck, ClipboardList, Clock, Cog, Coins, Disc3, Download, EllipsisVertical, Fan, FileText, Flag, Funnel,
  Gauge, History, Hourglass, Layers, LayoutGrid, Link2, List, ListChecks, LoaderCircle, LucideAngularModule, LucideIconData, MapPin,
  Maximize2, MessageSquare, Minimize2, Package, Paperclip, Pencil, Plus, RefreshCw, Save, Search, Snowflake, TriangleAlert, Upload,
  UserRound, Wrench, X, Zap
} from 'lucide-angular';
import {
  ChecklistItem, ChecklistStatus, Kpi, MkCrumbs, MkKpis, MkPageHead, MkToast, Toast, WorkOrderStore, inr, dateLabel, dateTimeLabel,
  downloadCsv, initials, nextId, pct
} from '../../../kit';
import {
  ASSETS_BY_TYPE, ASSET_TYPES, AssetType, CHECKLIST_TEMPLATES, FREQUENCIES, MAINT_TYPES, MaintTask, MaintType, PRIORITIES, Priority,
  STATUS_TONE, TASK_STATUSES, TECHNICIANS, TYPE_PILL, TaskEvent, TaskStatus, WO_ASSET_META, WO_COMMENTS, WO_COUNT, WO_HISTORY,
  buildTaskLibrary, checklistFor
} from './tasks-checklist.data';

type View = 'library' | 'wo';
type DetailTab = 'Details' | 'Checklist' | 'Assignment' | 'Resources' | 'History';
type WoTab = 'Overview' | 'Tasks / Checklist' | 'Costs' | 'Attachments' | 'Activity & Comments' | 'History';

interface TaskForm {
  name: string;
  description: string;
  type: MaintType | '';
  assetType: AssetType | '';
  asset: string;
  minutes: number | null;
  frequency: string;
  priority: Priority;
  assignee: string;
  status: TaskStatus;
  /** Api mode: asset tag, checklist steps / safety procedures (one per line) and tools (comma separated). */
  assetId: string;
  steps: string;
  tools: string;
  safety: string;
}

interface ItemForm {
  title: string;
  instruction: string;
  required: boolean;
  status: ChecklistStatus;
  notes: string;
}

const EMPTY_TASK: TaskForm = {
  name: '', description: '', type: '', assetType: '', asset: '', minutes: null, frequency: 'Monthly', priority: 'Medium', assignee: 'Rohan Desai', status: 'Open',
  assetId: '', steps: '', tools: '', safety: ''
};
const lines = (s: string): string[] => s.split(/\r?\n/).map((l) => l.trim()).filter(Boolean);
const EMPTY_ITEM: ItemForm = { title: '', instruction: '', required: true, status: 'Pending', notes: '' };

const ASSET_ICONS: Record<AssetType, LucideIconData> = {
  Chiller: Snowflake, AHU: AirVent, Pump: Cog, Generator: Zap, UPS: Gauge, Forklift: Disc3, HVAC: Fan
};
const ASSET_TONES: Partial<Record<AssetType, string>> = { Pump: 'blue', Generator: 'amber' };
const STATUS_ICONS: Record<TaskStatus, LucideIconData> = {
  Completed: CircleCheck, 'In Progress': CirclePlay, 'On Hold': CirclePause, Scheduled: CalendarDays, Overdue: TriangleAlert, Open: CirclePlay
};

@Component({
  selector: 'mnt-tasks-checklist',
  standalone: true,
  imports: [FormsModule, RouterLink, LucideAngularModule, MkPageHead, MkCrumbs, MkKpis, MkToast],
  templateUrl: './tasks-checklist.html',
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', './tasks-checklist.css']
})
export class TasksChecklistPage {
  private readonly toast = inject(Toast);
  readonly wo = inject(WorkOrderStore);
  /** Api mode: the task library is the Maintenance service's /api/maintenance-tasks; the work-order checklist view stays local. */
  readonly apiMode = !isMockMode();
  private readonly store = inject(MaintenanceTaskApi).store;
  private readonly assets = inject(ApiAssets);
  readonly saving = signal(false);

  readonly view = signal<View>(inject(ActivatedRoute).snapshot.queryParamMap.get('view') === 'checklist' ? 'wo' : 'library');

  // ===== Task library =====
  readonly tasks = signal<MaintTask[]>(buildTaskLibrary());
  readonly fAssetType = signal('');
  readonly fAsset = signal('');
  readonly fType = signal('');
  readonly fStatus = signal('');
  readonly fPriority = signal('');
  readonly search = signal('');
  readonly showFilterMenu = signal(false);
  readonly layout = signal<'list' | 'grid'>('list');
  readonly pageSize = signal(10);
  readonly page = signal(1);
  readonly checked = signal<Set<string>>(new Set());
  readonly selectedId = signal<string | null>(this.apiMode ? null : 'TSK-01024');
  readonly panelOpen = signal(true);
  readonly panelWide = signal(false);
  readonly detailTab = signal<DetailTab>('Details');
  readonly rowMenu = signal<string | null>(null);
  readonly headMenu = signal<'create' | 'export' | 'more' | null>(null);

  readonly kpis = computed<Kpi[]>(() => {
    const rows = this.tasks();
    const count = (...s: TaskStatus[]) => String(rows.filter((r) => s.includes(r.status)).length);
    return [
      { label: 'Total Tasks', value: String(rows.length), icon: ClipboardList, tone: 'purple' },
      { label: 'Completed', value: count('Completed'), icon: CircleCheck, tone: 'green' },
      // Open and Scheduled tasks are active work, counted with In Progress
      { label: 'In Progress', value: count('In Progress', 'Open', 'Scheduled'), icon: RefreshCw, tone: 'blue' },
      { label: 'On Hold', value: count('On Hold'), icon: CirclePause, tone: 'amber' },
      { label: 'Overdue', value: count('Overdue'), icon: TriangleAlert, tone: 'red' }
    ];
  });

  readonly assetOptions = computed(() => {
    const t = this.fAssetType() as AssetType | '';
    if (this.apiMode) return [...new Set(this.tasks().filter((r) => !t || r.assetType === t).map((r) => r.asset))].sort();
    return t ? ASSETS_BY_TYPE[t] : ASSET_TYPES.flatMap((a) => ASSETS_BY_TYPE[a]);
  });
  readonly assetPicker = this.assets.items;

  readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.tasks().filter((t) =>
      (!this.fAssetType() || t.assetType === this.fAssetType()) &&
      (!this.fAsset() || t.asset === this.fAsset()) &&
      (!this.fType() || t.type === this.fType()) &&
      (!this.fStatus() || t.status === this.fStatus()) &&
      (!this.fPriority() || t.priority === this.fPriority()) &&
      (!q || `${t.id} ${t.name} ${t.description} ${t.asset}`.toLowerCase().includes(q))
    );
  });

  readonly pageCount = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  readonly pageRows = computed(() => {
    const p = Math.min(this.page(), this.pageCount());
    return this.filtered().slice((p - 1) * this.pageSize(), p * this.pageSize());
  });
  readonly rangeLabel = computed(() => {
    const total = this.filtered().length;
    if (!total) return 'Showing 0 of 0';
    const start = (Math.min(this.page(), this.pageCount()) - 1) * this.pageSize() + 1;
    return `Showing ${start}–${Math.min(start + this.pageSize() - 1, total)} of ${total}`;
  });
  /** Page buttons: first five around the current page, an ellipsis (0) and the last page */
  readonly pageButtons = computed(() => {
    const last = this.pageCount();
    const cur = Math.min(this.page(), last);
    if (last <= 7) return Array.from({ length: last }, (_, i) => i + 1);
    const start = Math.max(1, Math.min(cur - 2, last - 5));
    const nums = Array.from({ length: 5 }, (_, i) => start + i);
    return start + 4 < last - 1 ? [...nums, 0, last] : [...nums, last];
  });
  readonly allOnPageChecked = computed(() => this.pageRows().length > 0 && this.pageRows().every((r) => this.checked().has(r.id)));

  readonly selected = computed(() => this.tasks().find((t) => t.id === this.selectedId()) ?? null);

  // ===== Task drawer =====
  readonly taskDrawer = signal<'create' | 'edit' | null>(null);
  editingTaskId: string | null = null;
  taskForm: TaskForm = { ...EMPTY_TASK };
  taskSubmitted = false;

  // ===== Work order checklist =====
  readonly woTab = signal<WoTab>('Tasks / Checklist');
  readonly woIndex = signal(1);
  readonly reorderMode = signal(false);
  readonly woMenu = signal<'actions' | 'add' | 'templates' | null>(null);
  readonly statusMenu = signal<number | null>(null);
  readonly checklistClosed = signal(false);
  readonly comments = signal(WO_COMMENTS.map((c) => ({ ...c })));
  readonly woHistory = signal<TaskEvent[]>(WO_HISTORY.map((h) => ({ ...h })));
  newComment = '';

  readonly counts = this.wo.taskCounts;
  readonly progress = computed(() => {
    const c = this.counts();
    return c.total ? Math.round((c.completed / c.total) * 100) : 0;
  });
  readonly requiredTotal = computed(() => this.wo.checklist().filter((i) => i.required).length);
  /** Data-quality exceptions on finished work: completed items without a sign-off, or required items completed without notes */
  readonly exceptions = computed(() =>
    this.wo.checklist()
      .filter((i) => i.status === 'Completed' && (!i.signedBy || (i.required && !i.notes.trim())))
      .map((i) => `Item ${i.no} (${i.title}) ${i.signedBy ? 'has no notes' : 'is not signed off'}`)
  );
  readonly canComplete = computed(() => this.counts().requiredOpen === 0 && this.exceptions().length === 0);
  readonly attachmentsTotal = computed(() => this.wo.checklist().reduce((t, i) => t + i.attachments, 0));
  readonly allItemsChecked = computed(() => this.wo.checklist().length > 0 && this.wo.checklist().every((i) => i.status === 'Completed'));

  readonly itemDrawer = signal<'add' | 'edit' | null>(null);
  editingNo: number | null = null;
  itemForm: ItemForm = { ...EMPTY_ITEM };
  itemSubmitted = false;
  private attachTarget: number | null = null;

  // Static lists for the template
  readonly assetTypes = ASSET_TYPES;
  readonly maintTypes = MAINT_TYPES;
  readonly statuses = TASK_STATUSES;
  readonly priorities = PRIORITIES;
  readonly frequencies = FREQUENCIES;
  readonly technicians = TECHNICIANS;
  readonly templates = CHECKLIST_TEMPLATES;
  readonly meta = WO_ASSET_META;
  readonly woCount = WO_COUNT;
  // Api mode: no assignee / priority / due date on the record, so the Assignment tab is mock-only
  readonly detailTabs: DetailTab[] = this.apiMode ? ['Details', 'Checklist', 'Resources', 'History'] : ['Details', 'Checklist', 'Assignment', 'Resources', 'History'];
  readonly itemStatuses: ChecklistStatus[] = ['Pending', 'In Progress', 'Completed'];
  readonly woTabs: { label: string; icon: LucideIconData; route?: string }[] = [
    { label: 'Overview', icon: LayoutGrid },
    { label: 'Tasks / Checklist', icon: ListChecks },
    { label: 'Materials & Spares', icon: Package, route: '/maintenance/work-order/spare-parts-tools' },
    { label: 'Labor & Time', icon: Clock, route: '/maintenance/work-order/labor-cost' },
    { label: 'Costs', icon: Coins },
    { label: 'Attachments', icon: Paperclip },
    { label: 'Activity & Comments', icon: MessageSquare },
    { label: 'History', icon: History }
  ];
  readonly libraryCrumbs = [{ label: 'Maintenance', link: '/maintenance' }, { label: 'Tasks / Checklist', link: '/maintenance/work-order/tasks-checklist' }, { label: 'Maintenance Tasks' }];
  readonly woCrumbs = [{ label: 'Work Orders', link: '/maintenance/work-order/create-schedule' }, { label: 'WO-0004', link: '/maintenance/work-order/labor-cost' }, { label: 'Tasks / Checklist' }];

  // Helpers exposed to the template
  readonly inr = inr;
  readonly pct = pct;
  readonly initials = initials;
  assetIcon = (t: AssetType) => ASSET_ICONS[t] ?? ClipboardList;
  assetTone = (t: AssetType) => ASSET_TONES[t] ?? '';
  statusIcon = (s: TaskStatus) => STATUS_ICONS[s];
  statusTone = (s: TaskStatus) => STATUS_TONE[s];
  typePill = (t: MaintType) => TYPE_PILL[t] ?? 'grey';

  constructor() {
    if (!this.apiMode) return;
    this.store.load();
    this.assets.ensureLoaded();
    effect(() => {
      const rows = this.store.items().map(taskFromApi);
      this.tasks.set(rows);
      const sel = this.selectedId();
      if (!sel || !rows.some((r) => r.id === sel)) this.selectedId.set(rows[0]?.id ?? null);
    });
    effect(() => {
      const err = this.store.error();
      if (err) this.toast.show(err);
    });
  }

  /** Api mode: POST / PUT the full task, then run `done`. */
  private persist(t: MaintTask, done: () => void): void {
    this.saving.set(true);
    this.store.save(taskToApi(t)).subscribe({
      next: () => {
        this.saving.set(false);
        done();
      },
      error: (e) => {
        this.saving.set(false);
        this.toast.show(apiErrorMessage(e));
      }
    });
  }
  itemTone = (s: ChecklistStatus) => (s === 'Completed' ? 'green' : s === 'In Progress' ? 'blue' : 'grey');

  readonly anyMenuOpen = computed(() => !!(this.headMenu() || this.rowMenu() || this.showFilterMenu() || this.woMenu() || this.statusMenu() !== null));

  closeMenus(): void {
    this.headMenu.set(null);
    this.rowMenu.set(null);
    this.showFilterMenu.set(false);
    this.woMenu.set(null);
    this.statusMenu.set(null);
  }

  toggleHeadMenu(menu: 'create' | 'export' | 'more'): void {
    this.headMenu.set(this.headMenu() === menu ? null : menu);
  }

  toggleWoMenu(menu: 'actions' | 'add' | 'templates'): void {
    this.woMenu.set(this.woMenu() === menu ? null : menu);
  }

  doneSteps(t: MaintTask): number {
    return t.checklist.filter((c) => c.done).length;
  }

  clearSelection(): void {
    this.checked.set(new Set());
  }

  // ===== Library actions =====
  setFilter(which: 'assetType' | 'asset' | 'type' | 'status' | 'priority', value: string): void {
    const map = { assetType: this.fAssetType, asset: this.fAsset, type: this.fType, status: this.fStatus, priority: this.fPriority };
    map[which].set(value);
    if (which === 'assetType') this.fAsset.set('');
    this.page.set(1);
  }

  clearFilters(): void {
    [this.fAssetType, this.fAsset, this.fType, this.fStatus, this.fPriority, this.search].forEach((s) => s.set(''));
    this.page.set(1);
    this.showFilterMenu.set(false);
  }

  get activeFilterCount(): number {
    return [this.fAssetType(), this.fAsset(), this.fType(), this.fStatus(), this.fPriority()].filter(Boolean).length;
  }

  goPage(p: number): void {
    this.page.set(Math.min(Math.max(1, p), this.pageCount()));
  }

  setPageSize(size: number): void {
    this.pageSize.set(Number(size));
    this.page.set(1);
  }

  select(t: MaintTask): void {
    this.selectedId.set(t.id);
    this.panelOpen.set(true);
  }

  toggleCheck(id: string): void {
    const next = new Set(this.checked());
    if (next.has(id)) next.delete(id); else next.add(id);
    this.checked.set(next);
  }

  toggleAllOnPage(): void {
    const next = new Set(this.checked());
    const all = this.allOnPageChecked();
    this.pageRows().forEach((r) => (all ? next.delete(r.id) : next.add(r.id)));
    this.checked.set(next);
  }

  private patchTask(id: string, patch: Partial<MaintTask>, event?: string): void {
    this.tasks.update((rows) => rows.map((t) => (t.id === id ? { ...t, ...patch, history: event ? [...t.history, { label: event, time: dateTimeLabel() }] : t.history } : t)));
  }

  setTaskStatus(t: MaintTask, status: TaskStatus): void {
    if (this.apiMode) {
      this.rowMenu.set(null);
      if (status !== t.status) this.persist({ ...t, status }, () => this.toast.show(`${t.id} marked ${status}`));
      return;
    }
    this.patchTask(t.id, { status, checklist: status === 'Completed' ? t.checklist.map((c) => ({ ...c, done: true })) : t.checklist }, `Status set to ${status}`);
    this.rowMenu.set(null);
    this.toast.show(`${t.id} marked ${status}`);
  }

  toggleStep(t: MaintTask, index: number): void {
    this.patchTask(t.id, { checklist: t.checklist.map((c, i) => (i === index ? { ...c, done: !c.done } : c)) });
  }

  reassign(t: MaintTask, assignee: string): void {
    this.patchTask(t.id, { assignee }, `Reassigned to ${assignee}`);
    this.toast.show(`${t.id} assigned to ${assignee}`);
  }

  setPriority(t: MaintTask, priority: Priority): void {
    this.patchTask(t.id, { priority }, `Priority set to ${priority}`);
  }

  duplicate(t: MaintTask): void {
    if (this.apiMode) {
      this.rowMenu.set(null);
      this.headMenu.set(null);
      this.persist({ ...t, apiId: undefined, name: `${t.name} (Copy)`, status: 'Open' }, () => {
        this.page.set(1);
        this.toast.show(`Task created from ${t.id}`);
      });
      return;
    }
    const id = nextId(this.tasks().map((r) => r.id), 'TSK-', 5);
    const copy: MaintTask = { ...t, id, name: `${t.name} (Copy)`, status: 'Open', checklist: t.checklist.map((c) => ({ ...c, done: false })), history: [{ label: `Duplicated from ${t.id}`, time: dateTimeLabel() }] };
    this.tasks.update((rows) => [copy, ...rows]);
    this.selectedId.set(id);
    this.rowMenu.set(null);
    this.headMenu.set(null);
    this.page.set(1);
    this.toast.show(`${id} created from ${t.id}`);
  }

  deleteTask(t: MaintTask): void {
    if (this.apiMode && t.apiId) {
      this.rowMenu.set(null);
      if (!confirm(`Delete ${t.id} (${t.name})?`)) return;
      this.store.remove(t.apiId).subscribe({
        next: () => {
          const next = new Set(this.checked());
          next.delete(t.id);
          this.checked.set(next);
          this.toast.show(`${t.id} deleted`);
        },
        error: (e) => this.toast.show(apiErrorMessage(e))
      });
      return;
    }
    this.tasks.update((rows) => rows.filter((r) => r.id !== t.id));
    const next = new Set(this.checked());
    next.delete(t.id);
    this.checked.set(next);
    if (this.selectedId() === t.id) this.selectedId.set(this.pageRows()[0]?.id ?? null);
    this.rowMenu.set(null);
    this.toast.show(`${t.id} deleted`);
  }

  openCreate(): void {
    this.taskForm = { ...EMPTY_TASK };
    this.editingTaskId = null;
    this.taskSubmitted = false;
    this.headMenu.set(null);
    this.taskDrawer.set('create');
  }

  openEdit(t: MaintTask): void {
    this.taskForm = { name: t.name, description: t.description, type: t.type, assetType: t.assetType, asset: t.asset, minutes: t.minutes, frequency: t.frequency, priority: t.priority, assignee: t.assignee, status: t.status,
      assetId: t.assetId ?? '', steps: t.checklist.map((c) => c.text).join('\n'), tools: t.tools === '—' ? '' : t.tools, safety: (t.safety ?? []).join('\n') };
    this.editingTaskId = t.id;
    this.taskSubmitted = false;
    this.rowMenu.set(null);
    this.taskDrawer.set('edit');
  }

  formAssets(): string[] {
    return this.taskForm.assetType ? ASSETS_BY_TYPE[this.taskForm.assetType] : [];
  }

  /** Api mode: picking an asset tag fills the asset name from the register. */
  onTaskAsset(tag: string): void {
    const a = this.assets.find(tag);
    if (a) this.taskForm.asset = a.name;
  }

  taskInvalid(): boolean {
    const f = this.taskForm;
    // Api mode: the service requires AssetId + AssetName; type / asset type are not stored
    if (this.apiMode) return !f.name.trim() || !f.assetId.trim() || !f.asset.trim() || !f.minutes || f.minutes <= 0;
    return !f.name.trim() || !f.type || !f.assetType || !f.asset || !f.minutes || f.minutes <= 0;
  }

  resetTaskForm(): void {
    const t = this.editingTaskId ? this.tasks().find((r) => r.id === this.editingTaskId) : null;
    if (t) this.openEdit(t); else this.taskForm = { ...EMPTY_TASK };
    this.taskSubmitted = false;
    this.taskDrawer.set(null);
  }

  saveTask(): void {
    this.taskSubmitted = true;
    if (this.taskInvalid()) return;
    const f = this.taskForm;
    if (this.apiMode) {
      const prev = this.editingTaskId ? this.tasks().find((r) => r.id === this.editingTaskId) : undefined;
      const task: MaintTask = {
        ...(prev ?? taskFromApi({ id: '', assetId: '', assetName: '' })),
        name: f.name.trim(), description: f.description.trim(), assetId: f.assetId.trim(), asset: f.asset.trim(),
        assetType: assetTypeOf(f.asset), minutes: Number(f.minutes), status: f.status, tools: f.tools.trim() || '—',
        checklist: lines(f.steps).map((text) => ({ text, done: false })), safety: lines(f.safety)
      };
      this.persist(task, () => {
        this.toast.show(prev ? `${prev.id} updated` : 'Task created');
        if (!prev) this.page.set(1);
        this.taskDrawer.set(null);
      });
      return;
    }
    const fields = {
      name: f.name.trim(), description: f.description.trim(), details: f.description.trim(), type: f.type as MaintType, assetType: f.assetType as AssetType,
      asset: f.asset, minutes: Number(f.minutes), frequency: f.frequency, priority: f.priority, assignee: f.assignee, status: f.status
    };
    if (this.editingTaskId) {
      this.patchTask(this.editingTaskId, fields, 'Task details updated');
      this.toast.show(`${this.editingTaskId} updated`);
    } else {
      const id = nextId(this.tasks().map((r) => r.id), 'TSK-', 5);
      const due = new Date();
      due.setMonth(due.getMonth() + 1);
      const task: MaintTask = {
        id, ...fields, tools: '—', spares: '—', nextDue: dateLabel(due), workOrder: '—',
        checklist: checklistFor(fields.type, 6, fields.status), history: [{ label: 'Task created', time: dateTimeLabel() }]
      };
      this.tasks.update((rows) => [task, ...rows]);
      this.selectedId.set(id);
      this.page.set(1);
      this.toast.show(`${id} created`);
    }
    this.taskDrawer.set(null);
  }

  exportTasks(onlyChecked = false): void {
    const rows = onlyChecked ? this.tasks().filter((t) => this.checked().has(t.id)) : this.filtered();
    if (!rows.length) {
      this.toast.show('No tasks to export');
      return;
    }
    downloadCsv('maintenance-tasks', ['Task ID', 'Task Name', 'Description', 'Maintenance Type', 'Asset Type', 'Asset', 'Estimated Time (min)', 'Status', 'Priority', 'Assigned To'],
      rows.map((t) => [t.id, t.name, t.description, t.type, t.assetType, t.asset, t.minutes, t.status, t.priority, t.assignee]));
    this.headMenu.set(null);
  }

  /** CSV columns: Task Name, Description, Maintenance Type, Asset Type, Asset, Estimated Time (min), Status (header row optional) */
  importTasks(input: HTMLInputElement): void {
    const file = input.files?.[0];
    if (!file) return;
    file.text().then((text) => {
      const lines = text.split(/\r?\n/).filter((l) => l.trim());
      if (lines.length && /name/i.test(lines[0])) lines.shift();
      if (this.apiMode) {
        this.importToApi(lines, input);
        return;
      }
      const ids = this.tasks().map((t) => t.id);
      const added: MaintTask[] = [];
      for (const line of lines) {
        const [name, description = '', type, assetType, asset, minutes, status] = splitCsv(line);
        if (!name) continue;
        const mt = (MAINT_TYPES.includes(type as MaintType) ? type : 'Preventive') as MaintType;
        const at = (ASSET_TYPES.includes(assetType as AssetType) ? assetType : 'HVAC') as AssetType;
        const st = (TASK_STATUSES.includes(status as TaskStatus) ? status : 'Open') as TaskStatus;
        const id = nextId([...ids, ...added.map((a) => a.id)], 'TSK-', 5);
        added.push({
          id, name, description, details: description, type: mt, assetType: at, asset: asset || ASSETS_BY_TYPE[at][0], minutes: Number(minutes) || 30, status: st,
          frequency: 'Monthly', nextDue: dateLabel(), assignee: 'Unassigned', tools: '—', spares: '—', priority: 'Medium', workOrder: '—',
          checklist: checklistFor(mt, 5, st), history: [{ label: `Imported from ${file.name}`, time: dateTimeLabel() }]
        });
      }
      this.tasks.update((rows) => [...added, ...rows]);
      this.page.set(1);
      this.toast.show(added.length ? `${added.length} task(s) imported` : 'No valid rows found in the file');
      input.value = '';
    });
  }

  /** Api mode import: the Asset column must be a registered asset tag (or exact name); other rows are skipped. */
  private importToApi(rows: string[], input: HTMLInputElement): void {
    const blank = taskFromApi({ id: '', assetId: '', assetName: '' });
    const tasks: MaintTask[] = [];
    let skipped = 0;
    for (const line of rows) {
      const [name, description = '', , , asset = '', minutes, status] = splitCsv(line);
      const a = this.assets.find(asset) ?? this.assets.items().find((x) => x.name.toLowerCase() === asset.trim().toLowerCase());
      if (!name || !a) {
        skipped++;
        continue;
      }
      const st = (TASK_STATUSES.includes(status as TaskStatus) ? status : 'Open') as TaskStatus;
      tasks.push({ ...blank, name, description, assetId: a.tag, asset: a.name, minutes: Number(minutes) || 30, status: st });
    }
    input.value = '';
    if (!tasks.length) {
      this.toast.show(skipped ? `No rows imported: ${skipped} row(s) without a name or a registered asset` : 'No valid rows found in the file');
      return;
    }
    this.saving.set(true);
    forkJoin(tasks.map((t) => this.store.save(taskToApi(t)))).subscribe({
      next: () => {
        this.saving.set(false);
        this.page.set(1);
        this.toast.show(`${tasks.length} task(s) imported${skipped ? `, ${skipped} skipped` : ''}`);
      },
      error: (e) => {
        this.saving.set(false);
        this.store.load(true);
        this.toast.show(apiErrorMessage(e));
      }
    });
  }

  selectWoTab(label: string): void {
    this.woTab.set(label as WoTab);
  }

  openWorkOrder(): void {
    this.view.set('wo');
    this.woTab.set('Tasks / Checklist');
  }

  // ===== Work order checklist actions =====
  private patchItem(no: number, patch: Partial<ChecklistItem>): void {
    this.wo.checklist.update((items) => items.map((i) => (i.no === no ? { ...i, ...patch } : i)));
  }

  private logWo(label: string): void {
    this.woHistory.update((h) => [{ label, time: dateTimeLabel() }, ...h]);
  }

  private stamp(): string {
    const d = new Date();
    return `${d.toLocaleDateString('en-GB', { day: '2-digit', month: 'short' })}, ${d.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })}`;
  }

  setItemStatus(item: ChecklistItem, status: ChecklistStatus): void {
    const sign = status === 'Completed' ? { signedBy: item.signedBy || this.wo.header.technician, signedAt: item.signedAt || this.stamp() } : { signedBy: '', signedAt: '' };
    this.patchItem(item.no, { status, ...sign });
    this.statusMenu.set(null);
    this.checklistClosed.set(false);
    this.logWo(`Item ${item.no} (${item.title}) set to ${status}`);
  }

  toggleItem(item: ChecklistItem): void {
    this.setItemStatus(item, item.status === 'Completed' ? 'In Progress' : 'Completed');
  }

  toggleAllItems(): void {
    const complete = !this.allItemsChecked();
    this.wo.checklist.update((items) => items.map((i) => (complete
      ? (i.status === 'Completed' ? i : { ...i, status: 'Completed' as ChecklistStatus, signedBy: this.wo.header.technician, signedAt: this.stamp() })
      : { ...i, status: 'In Progress' as ChecklistStatus, signedBy: '', signedAt: '' })));
    this.logWo(complete ? 'All checklist items completed' : 'All checklist items reopened');
  }

  setNotes(item: ChecklistItem, notes: string): void {
    this.patchItem(item.no, { notes });
  }

  addAttachment(no: number, input: HTMLInputElement): void {
    this.attachTarget = no;
    input.click();
  }

  onAttachment(input: HTMLInputElement): void {
    const count = input.files?.length ?? 0;
    const no = this.attachTarget;
    if (count && no !== null) {
      const item = this.wo.checklist().find((i) => i.no === no);
      if (item) {
        this.patchItem(no, { attachments: item.attachments + count });
        this.logWo(`${count} attachment(s) added to item ${no}`);
        this.toast.show(`${count} file(s) attached to item ${no}`);
      }
    }
    input.value = '';
    this.attachTarget = null;
  }

  move(index: number, dir: -1 | 1): void {
    const items = [...this.wo.checklist()];
    const target = index + dir;
    if (target < 0 || target >= items.length) return;
    [items[index], items[target]] = [items[target], items[index]];
    this.wo.checklist.set(renumber(items));
  }

  toggleReorder(): void {
    const on = !this.reorderMode();
    this.reorderMode.set(on);
    if (!on) this.logWo('Checklist reordered');
    this.toast.show(on ? 'Use the arrows to reorder items, then click Done' : 'Checklist order saved');
  }

  openAddItem(): void {
    this.itemForm = { ...EMPTY_ITEM };
    this.editingNo = null;
    this.itemSubmitted = false;
    this.woMenu.set(null);
    this.itemDrawer.set('add');
  }

  openEditItem(item: ChecklistItem): void {
    this.itemForm = { title: item.title, instruction: item.instruction, required: item.required, status: item.status, notes: item.notes };
    this.editingNo = item.no;
    this.itemSubmitted = false;
    this.itemDrawer.set('edit');
  }

  resetItemForm(): void {
    const item = this.wo.checklist().find((i) => i.no === this.editingNo);
    if (item) this.openEditItem(item); else this.itemForm = { ...EMPTY_ITEM };
    this.itemSubmitted = false;
    this.itemDrawer.set(null);
  }

  saveItem(): void {
    this.itemSubmitted = true;
    const f = this.itemForm;
    if (!f.title.trim() || !f.instruction.trim()) return;
    const done = f.status === 'Completed';
    if (this.editingNo !== null) {
      const item = this.wo.checklist().find((i) => i.no === this.editingNo);
      const sign = done ? { signedBy: item?.signedBy || this.wo.header.technician, signedAt: item?.signedAt || this.stamp() } : { signedBy: '', signedAt: '' };
      this.patchItem(this.editingNo, { title: f.title.trim(), instruction: f.instruction.trim(), required: f.required, status: f.status, notes: f.notes, ...sign });
      this.logWo(`Item ${this.editingNo} updated`);
      this.toast.show(`Item ${this.editingNo} updated`);
    } else {
      this.appendItems([{ title: f.title.trim(), instruction: f.instruction.trim(), required: f.required, status: f.status, notes: f.notes }]);
      this.toast.show(`"${f.title.trim()}" added to the checklist`);
    }
    this.itemDrawer.set(null);
  }

  deleteItem(): void {
    if (this.editingNo === null) return;
    const no = this.editingNo;
    this.wo.checklist.set(renumber(this.wo.checklist().filter((i) => i.no !== no)));
    this.logWo(`Item ${no} removed`);
    this.toast.show(`Item ${no} removed`);
    this.itemDrawer.set(null);
  }

  private appendItems(items: { title: string; instruction: string; required: boolean; status?: ChecklistStatus; notes?: string }[]): void {
    const tech = this.wo.header.technician;
    const added: ChecklistItem[] = items.map((i) => {
      const status = i.status ?? 'Pending';
      return {
        no: 0, title: i.title, instruction: i.instruction, required: i.required, status, notes: i.notes ?? '', attachments: 0,
        signedBy: status === 'Completed' ? tech : '', signedAt: status === 'Completed' ? this.stamp() : ''
      };
    });
    this.wo.checklist.set(renumber([...this.wo.checklist(), ...added]));
    this.checklistClosed.set(false);
    this.logWo(`${added.length} checklist item(s) added`);
  }

  applyTemplate(index: number): void {
    const tpl = this.templates[index];
    const existing = new Set(this.wo.checklist().map((i) => i.title.toLowerCase()));
    const fresh = tpl.items.filter((i) => !existing.has(i.title.toLowerCase()));
    if (fresh.length) this.appendItems(fresh);
    this.woMenu.set(null);
    this.toast.show(fresh.length ? `${fresh.length} item(s) added from "${tpl.name}"` : `All items of "${tpl.name}" are already on the checklist`);
  }

  /** CSV columns: Title, Instruction, Required (Yes/No) */
  importChecklist(input: HTMLInputElement): void {
    const file = input.files?.[0];
    if (!file) return;
    file.text().then((text) => {
      const lines = text.split(/\r?\n/).filter((l) => l.trim());
      if (lines.length && /title|task/i.test(lines[0])) lines.shift();
      const items = lines.map(splitCsv).filter((c) => c[0]).map(([title, instruction = '', required = 'Yes']) => ({ title, instruction, required: !/^no$/i.test(required.trim()) }));
      if (items.length) this.appendItems(items);
      this.toast.show(items.length ? `${items.length} checklist item(s) imported` : 'No valid rows found in the file');
      input.value = '';
    });
  }

  exportChecklist(): void {
    downloadCsv('WO-0004-checklist', ['#', 'Task / Checklist Item', 'Description / Instruction', 'Required', 'Status', 'Notes', 'Attachments', 'Signed By', 'Signed At'],
      this.wo.checklist().map((i) => [i.no, i.title, i.instruction, i.required ? 'Yes' : 'No', i.status, i.notes, i.attachments, i.signedBy, i.signedAt]));
    this.woMenu.set(null);
  }

  markComplete(): void {
    const missing = this.wo.checklist().filter((i) => i.required && i.status !== 'Completed');
    if (missing.length) {
      this.toast.show(`Complete required item(s) first: ${missing.map((i) => `${i.no}. ${i.title}`).join(', ')}`);
      return;
    }
    if (this.exceptions().length) {
      this.toast.show(`Resolve validation issues: ${this.exceptions().join('; ')}`);
      return;
    }
    this.checklistClosed.set(true);
    this.logWo('Checklist marked complete');
    this.toast.show('Checklist marked complete – ready for Closure / Approval');
  }

  saveChecklist(): void {
    const c = this.counts();
    this.logWo('Checklist saved');
    this.toast.show(`Checklist saved: ${c.completed} completed, ${c.inProgress} in progress, ${c.pending} pending`);
  }

  stepWo(dir: -1 | 1): void {
    const n = this.woIndex() + dir;
    if (n < 1 || n > this.woCount) return;
    this.woIndex.set(n);
    this.toast.show(`Work order ${n} of ${this.woCount} – only WO-0004 is available in this demo`);
  }

  addComment(): void {
    const text = this.newComment.trim();
    if (!text) {
      this.toast.show('Write a comment first');
      return;
    }
    this.comments.update((c) => [...c, { who: 'Demo Admin', text, time: dateTimeLabel() }]);
    this.newComment = '';
  }

  print(): void {
    this.woMenu.set(null);
    window.print();
  }

  // Icons
  protected readonly I = {
    Activity, ArrowDown, ArrowUp, ArrowUpDown, CalendarDays, ChevronDown, ChevronLeft, ChevronRight, ChevronsLeft, Circle, CircleCheck, ClipboardCheck,
    ClipboardList, Clock, Download, EllipsisVertical, FileText, Flag, Funnel, Hourglass, Layers, LayoutGrid, Link2, List, LoaderCircle, MapPin,
    Maximize2, Minimize2, Paperclip, Pencil, Plus, Save, Search, Snowflake, Upload, UserRound, Wrench, X, Package, TriangleAlertIcon: TriangleAlert
  };
}

function renumber(items: ChecklistItem[]): ChecklistItem[] {
  return items.map((i, idx) => ({ ...i, no: idx + 1 }));
}

/** Splits one CSV line, honouring double-quoted fields */
function splitCsv(line: string): string[] {
  const out: string[] = [];
  let cur = '';
  let quoted = false;
  for (let i = 0; i < line.length; i++) {
    const ch = line[i];
    if (quoted && ch === '"' && line[i + 1] === '"') { cur += '"'; i++; }
    else if (ch === '"') quoted = !quoted;
    else if (ch === ',' && !quoted) { out.push(cur.trim()); cur = ''; }
    else cur += ch;
  }
  out.push(cur.trim());
  return out;
}
