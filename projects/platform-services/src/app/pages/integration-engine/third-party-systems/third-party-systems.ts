import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DateScopeService } from 'shared-ui';
import {
  ArrowLeftRight, Box, Boxes, Building2, CalendarDays, Cctv, ChevronLeft, ChevronRight, CircleCheck, CirclePause, Cog, Database, DoorClosed,
  EllipsisVertical, Leaf, LucideAngularModule, LucideIconData, MapPin, Monitor, Network, Plus, Search, Settings, Share2, Timer, TriangleAlert, Users,
  Wifi, X
} from 'lucide-angular';
import { Kpi, MkKpis, MkPageHead, MkToast, Toast, downloadCsv, num } from '../../../kit';
import { rangeParams } from '../../iot-engine/iot-store';
import { ApiPage, ApiRunRow, ApiSystemSync, IntegrationApi, percent, runTone, syncText, when } from '../integration-api';
import { IeSectionKey, IeTabs, ieCrumbs, randomInt, stampNow } from '../integration-common';
import { IeSection, IntegrationStore } from '../integration-sections';
import {
  ARCH_SYSTEMS, ApiThirdPartyRow, AVG_LATENCY_MS, CATEGORIES, DATA_EXCHANGED, DIRECTIONS, ENGINE_FEATURES, INTEGRATIONS, KIND_TYPES, PLATFORM_MODULES, STATUSES, SUCCESS_RATE,
  SystemKind, TILES, TP_JOBS, ThirdPartyIntegration, TpJob, TpStatus, USE_CASES
} from './third-party-systems.data';

interface TpForm { name: string; code: string; kind: SystemKind; category: string; type: string; direction: string; data: string; status: TpStatus; systemType: string; baseUrl: string }

interface Summary {
  total: number; active: number; inProgress: number; failed: number; inactive: number; avgLatencyMs: number | null; successRate: number | null; dataExchanged30DaysLabel: string;
  commonSystems: { systemType: string; total: number; connected: number }[];
}
interface Options { systemTypes: string[]; categories: string[]; integrationTypes: string[]; directions: string[]; categoryOfType: Record<string, string> }

const EMPTY_FORM: TpForm = { name: '', code: '', kind: 'VMS', category: 'Security', type: 'REST API', direction: 'Inbound', data: '', status: 'In Progress', systemType: '', baseUrl: '' };
const PAGE_SIZE = 5;

const KIND_ICONS: Record<SystemKind, LucideIconData> = {
  VMS: Cctv, ACS: DoorClosed, BMS: Building2, NMS: Wifi, GIS: MapPin, HRIS: Users, ITSM: Monitor, CMMS: Cog, Other: Database
};
const STATUS_TONE: Record<TpStatus, string> = { Active: 'green', 'In Progress': 'amber', Failed: 'red', Inactive: 'grey' };
const CATEGORY_TONE: Record<string, string> = {
  CMMS: 'teal', Security: 'purple', Facilities: 'blue', Location: 'green', 'IT / Network': 'amber', HR: 'pink', ITSM: 'sky', 'CMMS / EAM': 'teal', Enterprise: 'grey'
};

const kindOf = (type: string | null): SystemKind => (Object.entries(KIND_TYPES).find(([, t]) => t === type)?.[0] as SystemKind | undefined) ?? 'Other';
const integrationOf = (r: ApiThirdPartyRow): ThirdPartyIntegration => ({
  id: r.id, name: r.name, code: r.code, kind: kindOf(r.systemType), category: r.category, type: r.integrationType ?? '–', status: r.status as TpStatus, lastSync: when(r.lastSyncAt),
  direction: r.direction ?? '–', data: r.dataExchanged || '–', row: r
});

@Component({
  selector: 'sps-integration-third-party-systems',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, IeTabs, IeSection],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../integration-common.css', './third-party-systems.css'],
  templateUrl: './third-party-systems.html',
  host: { '(document:click)': 'menuFor.set(null)' }
})
export class ThirdPartySystemsPage {
  private readonly toast = inject(Toast);
  private readonly store = inject(IntegrationStore);
  private readonly dateScope = inject(DateScopeService);
  protected readonly live = inject(IntegrationApi);
  protected readonly api = this.live.api;
  protected readonly runTone = runTone;

  protected readonly crumbs = ieCrumbs('Third-Party Systems');
  protected readonly section = signal<IeSectionKey | null>(null);
  protected readonly i = {
    Share2, Plus, Search, EllipsisVertical, ChevronLeft, ChevronRight, CircleCheck, ArrowLeftRight, Settings, Boxes, Box, Users, Leaf, CalendarDays, X
  };
  protected readonly num = num;
  protected readonly options = signal<Options>({ systemTypes: [], categories: this.api ? [] : CATEGORIES, integrationTypes: [], directions: this.api ? [] : DIRECTIONS, categoryOfType: {} });
  /** Failed isn't set by hand: the server works it out from the last runs and checks */
  protected readonly statuses = this.api ? STATUSES.filter((s) => s !== 'Failed') : STATUSES;
  private readonly counts = signal<Summary | null>(null);
  private readonly total = signal(0);
  /** The integration a second click removes */
  protected readonly confirmRemove = signal<string | null>(null);
  protected readonly tiles = TILES;
  protected readonly archSystems = ARCH_SYSTEMS;
  protected readonly engineFeatures = ENGINE_FEATURES;
  protected readonly platformModules = PLATFORM_MODULES;
  protected readonly platformIcons: LucideIconData[] = [Users, Box, Leaf];

  protected readonly rows = signal<ThirdPartyIntegration[]>(INTEGRATIONS.map((r) => ({ ...r })));
  protected readonly jobs = signal<TpJob[]>(TP_JOBS.map((j) => ({ ...j })));
  protected readonly selectedId = signal(this.api ? '' : 'TP-01');
  protected readonly checked = signal<Set<string>>(new Set());
  protected readonly query = signal('');
  protected readonly category = signal('');
  protected readonly kind = signal<SystemKind | ''>('');
  protected readonly page = signal(1);
  protected readonly menuFor = signal<string | null>(null);

  constructor() {
    effect(() => { if (!this.section()) { this.listParams(); this.page(); untracked(() => this.readRows()); } });
    effect(() => { if (!this.section()) { this.dateScope.range(); untracked(() => this.readRuns()); } });
    effect(() => {
      if (this.section()) return;
      untracked(() => {
        this.live.read<Options>('tp-options', 'third-party-systems/options', (o) => this.options.set(o));
        this.readSummary();
      });
    });
  }

  private readonly listParams = computed<Record<string, string>>(() => ({
    ...(this.query().trim() ? { search: this.query().trim() } : {}), ...(this.category() ? { category: this.category() } : {}), ...(this.kind() ? { systemType: this.typesOf(this.kind() as SystemKind) } : {})
  }));

  /** Other: every type that has no tile of its own, and systems without a type */
  private typesOf(kind: SystemKind): string {
    if (kind !== 'Other') return KIND_TYPES[kind];
    const own = Object.values(KIND_TYPES);
    return [...this.options().systemTypes.filter((t) => !own.includes(t) && t !== 'Other'), 'Other'].join(',');
  }

  private readRows(): void {
    this.live.read<ApiPage<ApiThirdPartyRow>>('tp-rows', 'third-party-systems', (p) => {
      this.total.set(p.total);
      if (!p.items.length && p.total && this.page() > 1) { this.page.set(this.pageCount()); return; }
      this.rows.set(p.items.map(integrationOf));
    }, { ...this.listParams(), page: this.page(), pageSize: PAGE_SIZE });
  }

  private readRuns(): void {
    this.live.read<{ items: ApiRunRow[] }>('tp-runs', 'third-party-systems/sync-jobs', (r) => this.jobs.set(r.items.map((x) => ({
      name: x.jobName, system: x.systemCode ?? '–', type: x.type as TpJob['type'], records: x.records, success: x.status === 'Success', time: when(x.startTime), status: x.status, message: x.message
    }))), { ...rangeParams(this.dateScope), limit: 20 });
  }

  private readSummary(): void {
    this.live.read<Summary>('tp-summary', 'third-party-systems/summary', (s) => this.counts.set(s));
  }

  private refresh(): void {
    this.readRows();
    this.readRuns();
    this.readSummary();
  }

  protected readonly kpis = computed<Kpi[]>(() => {
    if (this.api) {
      const s = this.counts();
      const n = (v: number | undefined) => (v === undefined ? '–' : num(v));
      const latency = s?.avgLatencyMs ?? null;
      return [
        { label: 'Total Integrations', value: n(s?.total), icon: Boxes, tone: 'white' },
        { label: 'Active', value: n(s?.active), icon: CircleCheck, tone: 'white' },
        { label: 'In Progress', value: n(s?.inProgress), icon: CirclePause, tone: 'white' },
        { label: 'Failed', value: n(s?.failed), icon: TriangleAlert, tone: 'white' },
        { label: 'Data Exchanged (30 Days)', value: s?.dataExchanged30DaysLabel ?? '–', suffix: 'Records', icon: ArrowLeftRight, tone: 'white' },
        { label: 'Avg. Latency', value: latency === null ? '–' : num(latency), ...(latency === null ? {} : { suffix: 'ms' }), icon: Timer, tone: 'white' },
        { label: 'Success Rate', value: percent(s?.successRate), icon: CircleCheck, tone: 'white' }
      ];
    }
    const r = this.rows();
    const count = (s: TpStatus) => String(r.filter((x) => x.status === s).length);
    return [
      { label: 'Total Integrations', value: String(r.length), icon: Boxes, tone: 'white' },
      { label: 'Active', value: count('Active'), icon: CircleCheck, tone: 'white' },
      { label: 'In Progress', value: count('In Progress'), icon: CirclePause, tone: 'white' },
      { label: 'Failed', value: count('Failed'), icon: TriangleAlert, tone: 'white' },
      { label: 'Data Exchanged (30 Days)', value: DATA_EXCHANGED, suffix: 'Records', icon: ArrowLeftRight, tone: 'white' },
      { label: 'Avg. Latency', value: String(AVG_LATENCY_MS), suffix: 'ms', icon: Timer, tone: 'white' },
      { label: 'Success Rate', value: SUCCESS_RATE, icon: CircleCheck, tone: 'white' }
    ];
  });

  protected readonly filtered = computed(() => {
    const q = this.query().trim().toLowerCase();
    return this.rows().filter((r) =>
      (!q || `${r.name} ${r.code} ${r.category} ${r.type}`.toLowerCase().includes(q)) &&
      (!this.category() || r.category === this.category()) &&
      (!this.kind() || r.kind === this.kind()));
  });
  protected readonly pageCount = computed(() => Math.max(1, Math.ceil((this.api ? this.total() : this.filtered().length) / PAGE_SIZE)));
  protected readonly pageNumbers = computed(() => Array.from({ length: this.pageCount() }, (_, k) => k + 1));
  protected readonly pageRows = computed(() => {
    if (this.api) return this.rows();
    const p = Math.min(this.page(), this.pageCount());
    return this.filtered().slice((p - 1) * PAGE_SIZE, p * PAGE_SIZE);
  });
  protected readonly rangeLabel = computed(() => {
    const n = this.api ? this.total() : this.filtered().length;
    const p = Math.min(this.page(), this.pageCount());
    return n ? `Showing ${(p - 1) * PAGE_SIZE + 1} – ${Math.min(p * PAGE_SIZE, n)} of ${n}` : 'Showing 0 of 0';
  });
  protected readonly allOnPageChecked = computed(() => this.pageRows().length > 0 && this.pageRows().every((r) => this.checked().has(r.id)));
  protected readonly selected = computed(() => this.rows().find((r) => r.id === this.selectedId()) ?? this.rows()[0] ?? null);
  protected readonly kindCount = (k: SystemKind): number => {
    if (!this.api) return this.rows().filter((r) => r.kind === k).length;
    const s = this.counts();
    const own = Object.values(KIND_TYPES);
    const listed = (s?.commonSystems ?? []).filter((c) => own.includes(c.systemType));
    return k === 'Other' ? (s?.active ?? 0) - listed.reduce((a, c) => a + c.connected, 0) : listed.find((c) => c.systemType === KIND_TYPES[k])?.connected ?? 0;
  };

  protected iconOf(k: SystemKind): LucideIconData {
    return KIND_ICONS[k];
  }
  protected useCases(k: SystemKind): string[] {
    return USE_CASES[k];
  }
  protected statusTone(s: TpStatus): string {
    return STATUS_TONE[s];
  }
  protected categoryTone(c: string): string {
    return CATEGORY_TONE[c] ?? 'grey';
  }

  protected setQuery(v: string): void {
    this.query.set(v);
    this.page.set(1);
  }
  protected setCategory(v: string): void {
    this.category.set(v);
    this.page.set(1);
  }
  /** Tile / architecture click: filter the table to that kind of system (click again to clear) */
  protected filterKind(k: SystemKind): void {
    this.kind.set(this.kind() === k ? '' : k);
    this.page.set(1);
    if (this.api) return;
    const first = this.filtered()[0];
    if (first) this.selectedId.set(first.id);
  }
  protected kindLabel(k: SystemKind | ''): string {
    return TILES.find((t) => t.kind === k)?.label ?? '';
  }

  protected goPage(p: number): void {
    this.page.set(Math.min(Math.max(1, p), this.pageCount()));
  }

  protected toggleCheck(r: ThirdPartyIntegration, event: Event): void {
    event.stopPropagation();
    const next = new Set(this.checked());
    if (next.has(r.id)) next.delete(r.id);
    else next.add(r.id);
    this.checked.set(next);
    this.selectedId.set(r.id);
  }

  protected toggleAll(): void {
    const next = new Set(this.checked());
    const all = this.allOnPageChecked();
    this.pageRows().forEach((r) => (all ? next.delete(r.id) : next.add(r.id)));
    this.checked.set(next);
  }

  protected openMenu(id: string, event: Event): void {
    event.stopPropagation();
    this.confirmRemove.set(null);
    this.menuFor.set(this.menuFor() === id ? null : id);
  }

  // ===== Row actions =====
  protected syncNow(r: ThirdPartyIntegration): void {
    if (r.status === 'Inactive' || r.status === 'In Progress') {
      this.toast.show(`${r.name} is ${r.status.toLowerCase()} — activate it before syncing`);
      return;
    }
    if (this.api) {
      this.live.save(this.live.post<ApiSystemSync>(`third-party-systems/${r.id}/sync`), (x) => this.toast.show(syncText(r.name, x)), () => this.refresh());
      return;
    }
    const records = randomInt(500, 60_000);
    const now = new Date();
    const time = `${now.toLocaleDateString('en-GB', { day: '2-digit', month: 'short' })} ${now.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })}`;
    this.rows.update((list) => list.map((x) => (x.id === r.id ? { ...x, status: 'Active', lastSync: stampNow() } : x)));
    this.jobs.update((list) => [{ name: `${r.code} ${r.status === 'Failed' ? 'Retry' : 'Manual'} Sync`, system: r.code, type: 'Manual', records, success: true, time }, ...list]);
    this.store.log('INFO', r.name, `Sync completed: ${num(records)} records`, randomInt(800, 9000));
    this.toast.show(`${r.name} synced: ${num(records)} records`);
  }

  protected setStatus(r: ThirdPartyIntegration, status: TpStatus): void {
    if (this.api) {
      this.live.save(this.live.put(`third-party-systems/${r.id}/status`, { status }), () => this.toast.show(`${r.name} is now ${status}`), () => this.refresh());
      return;
    }
    this.rows.update((list) => list.map((x) => (x.id === r.id ? { ...x, status } : x)));
    this.toast.show(`${r.name} is now ${status}`);
  }

  protected remove(r: ThirdPartyIntegration): void {
    if (this.api) {
      if (this.confirmRemove() !== r.id) { this.confirmRemove.set(r.id); return; }
      this.menuFor.set(null);
      this.live.save(this.live.remove(`third-party-systems/${r.id}`), () => {
        this.checked.update((ids) => new Set([...ids].filter((id) => id !== r.id)));
        this.toast.show(`${r.name} removed`);
      }, () => this.refresh());
      return;
    }
    this.menuFor.set(null);
    this.rows.update((list) => list.filter((x) => x.id !== r.id));
    if (this.selectedId() === r.id) this.selectedId.set(this.rows()[0]?.id ?? '');
    this.goPage(this.page());
    this.toast.show(`${r.name} removed`);
  }

  protected exportCsv(): void {
    if (this.api) {
      this.live.file('third-party-systems/export', 'third-party-integrations.csv', { format: 'csv', ...(this.checked().size ? { ids: [...this.checked()].join(',') } : this.listParams()) });
      return;
    }
    const rows = this.checked().size ? this.rows().filter((r) => this.checked().has(r.id)) : this.filtered();
    downloadCsv('third-party-integrations', ['System / Application', 'Category', 'Integration Type', 'Status', 'Last Sync', 'Direction', 'Data'],
      rows.map((r) => [r.name, r.category, r.type, r.status, r.lastSync, r.direction, r.data]));
  }

  // ===== Drawer =====
  protected readonly drawerOpen = signal(false);
  protected readonly editingId = signal<string | null>(null);
  protected form: TpForm = { ...EMPTY_FORM };
  protected readonly errors = signal<Record<string, string>>({});

  protected openCreate(): void {
    this.editingId.set(null);
    this.form = { ...EMPTY_FORM };
    if (this.api) this.chooseType(this.options().systemTypes[0] ?? 'Other');
    this.errors.set({});
    this.drawerOpen.set(true);
  }

  protected openEdit(r: ThirdPartyIntegration): void {
    this.editingId.set(r.id);
    this.form = { name: r.name, code: r.code, kind: r.kind, category: r.category, type: r.type, direction: r.direction, data: r.data, status: r.status, systemType: '', baseUrl: '' };
    if (r.row) {
      const x = r.row;
      this.form = {
        ...this.form, type: x.integrationType ?? '', direction: x.direction ?? 'Inbound', data: x.dataExchanged ?? '', status: r.status === 'Failed' ? 'Active' : r.status, systemType: x.systemType ?? 'Other',
        baseUrl: x.baseUrl ?? ''
      };
    }
    this.errors.set({});
    this.drawerOpen.set(true);
  }

  /** Choosing the type also proposes its category */
  protected chooseType(type: string): void {
    this.form.systemType = type;
    this.form.category = this.options().categoryOfType[type] ?? this.form.category;
  }

  private saveLive(): void {
    const f = this.form;
    const errors: Record<string, string> = {};
    if (!f.name.trim()) errors['name'] = 'System name is required';
    if (!f.code.trim()) errors['code'] = 'Short code is required';
    if (!f.type.trim()) errors['type'] = 'Integration type is required';
    if (f.baseUrl.trim() && !/^https?:\/\/[^\s/]+/i.test(f.baseUrl.trim())) errors['url'] = 'Enter an address that starts with https://';
    this.errors.set(errors);
    if (Object.keys(errors).length) return;
    const id = this.editingId();
    const body = {
      systemName: f.name.trim(), shortCode: f.code.trim().toUpperCase(), systemType: f.systemType, category: f.category, integrationType: f.type.trim(), direction: f.direction, dataExchanged: f.data.trim(),
      status: f.status, baseUrl: f.baseUrl.trim()
    };
    this.live.save(id ? this.live.put<{ id: string }>(`third-party-systems/${id}`, body) : this.live.post<{ id: string }>('third-party-systems', body), (saved) => {
      this.drawerOpen.set(false);
      this.selectedId.set(saved.id);
      this.toast.show(`${body.systemName} ${id ? 'updated' : 'added – set its sign-in on the Connectors tab'}`);
      if (!id) this.page.set(1);
      this.refresh();
    });
  }

  protected save(): void {
    if (this.api) { this.saveLive(); return; }
    const f = this.form;
    const errors: Record<string, string> = {};
    if (!f.name.trim()) errors['name'] = 'System name is required';
    if (!f.code.trim()) errors['code'] = 'Short code is required';
    else if (this.rows().some((r) => r.id !== this.editingId() && r.code.toLowerCase() === f.code.trim().toLowerCase())) errors['code'] = 'Code already used';
    if (!f.type.trim()) errors['type'] = 'Integration type is required';
    this.errors.set(errors);
    if (Object.keys(errors).length) return;
    const { systemType: _type, baseUrl: _url, ...shown } = f;
    const values = { ...shown, name: f.name.trim(), code: f.code.trim().toUpperCase(), type: f.type.trim(), data: f.data.trim() || '—' };
    const id = this.editingId();
    if (id) {
      this.rows.update((list) => list.map((r) => (r.id === id ? { ...r, ...values } : r)));
      this.toast.show(`${values.name} updated`);
    } else {
      const newId = `TP-${Date.now()}`;
      this.rows.update((list) => [{ id: newId, ...values, lastSync: '—' }, ...list]);
      this.selectedId.set(newId);
      this.page.set(1);
      this.toast.show(`${values.name} added`);
    }
    this.drawerOpen.set(false);
  }
}
