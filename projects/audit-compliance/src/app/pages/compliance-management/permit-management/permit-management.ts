import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Anchor, ChartPie, CircleCheck, CirclePause, CircleX, ClipboardCheck, ClipboardList, CloudUpload, Construction, Container, Download, EllipsisVertical,
  ExternalLink, Eye, FileText, Flame, HardHat, Hourglass, Layers, ListChecks, LucideAngularModule, LucideIconData, Paperclip, Pencil, Plus, Printer,
  RefreshCw, Search, Settings, ShieldCheck, TriangleAlert, Upload, Wrench, X, Zap
} from 'lucide-angular';
import { CartesianChart, DonutChart, Kpi, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, Tone, downloadCsv, nextId, pct } from '../../../kit';
import {
  CM2_CRUMBS, Cm2Pager, Cm2Thumb, REF_TODAY, addDays, attachFiles, chooseImportFile, dLabel, daysBetween, daysLeft, docsOf, downloadText, dtLabel, eventsOf,
  fileSize, openDoc, pageRows
} from '../cm2-common';
import {
  COMPLIANCE_CHECKS, CONTRACTORS, EMPTY_PERMIT_FORM, PERMIT_STATUSES, PERMIT_TYPES, Permit, PermitDetailTab, PermitForm, PermitStatus, PermitTab, PermitType,
  RISK_LEVELS, SEED_PERMITS, SITES, STATUS_TONES, TYPE_CONDITIONS, TYPE_SAFETY, TYPE_TONES, makePermit
} from './permit-management.data';
import { SiteScopeService, siteOfLocation } from 'shared-ui';
import { AcApi, ImportResult, LIVE, distinct, fill, importNote, seg, withDefaults } from '../../../api/ac-api';

const TYPE_ICONS: Record<PermitType, LucideIconData> = {
  'Hot Work': Flame, 'Confined Space': Container, 'Height Work': HardHat, Electrical: Zap, Excavation: Construction, Lifting: Anchor
};
const TYPE_ICON_TONES: Record<PermitType, Tone> = {
  'Hot Work': 'red', 'Confined Space': 'grey', 'Height Work': 'amber', Electrical: 'amber', Excavation: 'amber', Lifting: 'amber'
};
const STATUS_ICONS: Record<PermitStatus, LucideIconData> = {
  Active: CircleCheck, 'Pending Approval': Hourglass, Expiring: TriangleAlert, Expired: CircleX, 'On Hold': CirclePause, Closed: CircleCheck
};

type Decision = 'approve' | 'reject' | 'hold';

const PERMITS = 'compliance-management/permits';

/** One permit as the service sends it; the list has only the `permit` part */
interface PermitDetail {
  permit: object;
  checks: boolean[];
  conditions: Permit['conditions'];
  approvals: object[];
  documents: object[];
  history: object[];
}

function rowOf(row: object): Permit {
  const blank = { site: '', contractor: '–', issuedBy: '–', description: '–', safety: '–', workOrder: '–', checks: [], approvals: [], conditions: [], documents: [], history: [] };
  return withDefaults(blank as unknown as Permit, row);
}

function detailOf(d: PermitDetail): Permit {
  return {
    ...rowOf(d.permit), loaded: true, checks: d.checks, conditions: d.conditions, documents: docsOf(d.documents), history: eventsOf(d.history),
    approvals: d.approvals.map((a) => withDefaults({ role: '', name: '', state: 'Pending', date: '' }, a))
  };
}

const pathOf = (p: Permit) => `${PERMITS}/${seg(p.key ?? p.id)}`;

@Component({
  selector: 'ac-permit-management',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, DonutChart, CartesianChart, Cm2Pager, Cm2Thumb],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../cm2-common.css', './permit-management.css'],
  templateUrl: './permit-management.html'
})
export class PermitManagementPage {
  private readonly toast = inject(Toast);
  private readonly api = inject(AcApi);

  protected readonly crumbs = [...CM2_CRUMBS, { label: 'Permit Management' }];
  protected readonly icons = {
    ClipboardList, ClipboardCheck, Plus, CloudUpload, Download, Settings, Search, Pencil, EllipsisVertical, Eye, Printer, RefreshCw, Wrench, ShieldCheck,
    ExternalLink, FileText, Paperclip, Upload, X, ListChecks, Layers, ChartPie, Hourglass, CircleCheck, CircleX
  };
  protected readonly typeIcons = TYPE_ICONS;
  protected readonly typeIconTones = TYPE_ICON_TONES;
  protected readonly statusIcons = STATUS_ICONS;
  protected readonly typeTones = TYPE_TONES;
  protected readonly statusTones = STATUS_TONES;
  protected readonly types = PERMIT_TYPES;
  protected readonly statuses = PERMIT_STATUSES;
  protected readonly sites = SITES;
  protected readonly risks = RISK_LEVELS;
  protected readonly contractors = CONTRACTORS;
  protected readonly complianceChecks = COMPLIANCE_CHECKS;
  protected readonly dLabel = dLabel;
  protected readonly dtLabel = dtLabel;
  protected readonly daysLeft = daysLeft;

  protected readonly permits = signal<Permit[]>(structuredClone(SEED_PERMITS));

  private readonly siteScope = inject(SiteScopeService);

  /** Rows of the site chosen in the header site selector. */

  protected readonly scoped = computed(() => this.siteScope.filter(this.permits(), (r) => siteOfLocation(r.site)));

  /* ----- tabs ----- */
  protected readonly tab = signal<PermitTab>('permits');
  protected readonly detailTab = signal<PermitDetailTab>('overview');
  protected readonly queueCount = computed(() => this.scoped().filter((p) => p.status === 'Pending Approval').length);
  protected readonly tabs = computed(() => [
    { key: 'permits' as const, label: 'Permits', icon: ClipboardList },
    { key: 'requests' as const, label: 'Permit Requests', icon: FileText },
    { key: 'queue' as const, label: `Approval Queue (${this.queueCount()})`, icon: RefreshCw },
    { key: 'expiring' as const, label: 'Expiring / Renewal', icon: ClipboardCheck },
    { key: 'types' as const, label: 'Permit Types', icon: Layers },
    { key: 'reports' as const, label: 'Reports', icon: ChartPie }
  ]);
  protected readonly detailTabs: { key: PermitDetailTab; label: string; icon: LucideIconData }[] = [
    { key: 'overview', label: 'Overview', icon: ClipboardList },
    { key: 'approvals', label: 'Approvals', icon: RefreshCw },
    { key: 'conditions', label: 'Conditions', icon: Wrench },
    { key: 'documents', label: 'Documents', icon: FileText },
    { key: 'workorder', label: 'Linked Work Order', icon: ListChecks }
  ];

  /* ----- list ----- */
  protected readonly search = signal('');
  protected readonly type = signal('All');
  protected readonly status = signal('All');
  protected readonly site = signal('All');
  protected readonly page = signal(1);
  protected readonly size = signal(6);
  protected readonly checked = signal<Set<string>>(new Set());
  protected readonly menuId = signal<string | null>(null);
  protected readonly dpMenu = signal(false);
  protected readonly selectedId = signal(LIVE ? '' : 'PER-2026-0145');

  private readonly tabRows = computed(() => {
    const rows = this.scoped();
    switch (this.tab()) {
      case 'requests': return rows.filter((p) => p.status === 'Pending Approval' || p.status === 'On Hold');
      case 'queue': return rows.filter((p) => p.status === 'Pending Approval');
      case 'expiring': return rows.filter((p) => p.status === 'Expiring' || p.status === 'Expired');
      default: return rows;
    }
  });
  protected readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.tabRows().filter((p) =>
      (this.type() === 'All' || p.type === this.type()) &&
      (this.status() === 'All' || p.status === this.status()) &&
      (this.site() === 'All' || p.site === this.site() || (LIVE && p.location === this.site())) &&
      (!q || `${p.id} ${p.title} ${p.asset} ${p.location} ${p.contractor}`.toLowerCase().includes(q))
    );
  });
  protected readonly paged = computed(() => pageRows(this.filtered(), this.page(), this.size()));
  protected readonly offset = computed(() => {
    const last = Math.max(1, Math.ceil(this.filtered().length / this.size()));
    return (Math.min(Math.max(1, this.page()), last) - 1) * this.size();
  });
  protected readonly selected = computed<Permit | null>(() => this.scoped().find((p) => p.id === this.selectedId()) ?? this.filtered()[0] ?? null);
  protected readonly allChecked = computed(() => this.paged().length > 0 && this.paged().every((p) => this.checked().has(p.id)));

  protected readonly kpis = computed<Kpi[]>(() => {
    const rows = this.scoped();
    const total = rows.length;
    const n = (...s: PermitStatus[]) => rows.filter((p) => s.includes(p.status)).length;
    const share = (v: number) => `(${pct(total ? (v / total) * 100 : 0)})`;
    const active = n('Active', 'Expiring');
    return [
      { label: 'Total Permits', value: String(total), icon: FileText, tone: 'purple' },
      { label: 'Active', value: String(active), suffix: share(active), icon: CircleCheck, tone: 'green' },
      { label: 'Pending Approval', value: String(n('Pending Approval')), suffix: share(n('Pending Approval')), icon: Hourglass, tone: 'amber' },
      { label: 'Expiring (≤ 30 Days)', value: String(n('Expiring')), suffix: share(n('Expiring')), icon: TriangleAlert, tone: 'amber' },
      { label: 'Expired', value: String(n('Expired')), suffix: share(n('Expired')), icon: CircleX, tone: 'red' },
      { label: 'On Hold', value: String(n('On Hold')), suffix: share(n('On Hold')), icon: CirclePause, tone: 'blue' }
    ];
  });

  /* ----- permit types / reports ----- */
  protected readonly typeStats = computed(() => PERMIT_TYPES.map((t) => {
    const rows = this.scoped().filter((p) => p.type === t);
    return { type: t, total: rows.length, active: rows.filter((p) => p.status === 'Active' || p.status === 'Expiring').length, conditions: TYPE_CONDITIONS[t].length };
  }));
  protected readonly statusSlices = computed(() => {
    const colors: Record<PermitStatus, string> = {
      Active: RA_COLORS.green, 'Pending Approval': RA_COLORS.orange, Expiring: '#fbbf24', Expired: RA_COLORS.red, 'On Hold': RA_COLORS.violet, Closed: RA_COLORS.grey
    };
    return PERMIT_STATUSES.map((s) => ({ name: s, value: this.scoped().filter((p) => p.status === s).length, color: colors[s] }));
  });
  protected readonly typeLabels = PERMIT_TYPES;
  protected readonly typeSeries = computed(() => [
    { name: 'Active', type: 'bar' as const, color: RA_COLORS.green, values: this.typeStats().map((t) => t.active) },
    { name: 'Other', type: 'bar' as const, color: RA_COLORS.lavender, values: this.typeStats().map((t) => t.total - t.active) }
  ]);

  /* ----- create / edit ----- */
  protected readonly formOpen = signal(false);
  protected readonly formTried = signal(false);
  protected form: PermitForm = { ...EMPTY_PERMIT_FORM };
  protected readonly editing = signal<string | null>(null);

  /* ----- approval decision ----- */
  protected readonly decision = signal<Decision>('approve');
  protected decisionNote = '';
  protected newCondition = '';
  protected readonly previewOpen = signal(false);

  /* ----- live data ----- */
  private places: string[] = [];
  private contractorNames: string[] = [];
  /** The permit shown, while it isn't the selected one or parts of it are still to be loaded */
  private readonly toOpen = computed(() => {
    const p = this.selected();
    return p && (!p.loaded || p.id !== this.selectedId()) ? p.key ?? '' : '';
  });

  constructor() {
    if (!LIVE) return;
    effect(() => {
      if (!this.toOpen()) return;
      untracked(() => {
        const p = this.selected()!;
        if (p.id !== this.selectedId()) this.select(p);
        if (!p.loaded) void this.api.read(() => this.load(p));
      });
    });
    void this.api.read(async () => {
      const options = await this.api.get<{ contractors: string[]; places: { sites: string[]; locations: string[] } }>(`${PERMITS}/options`);
      this.places = [...options.places.sites, ...options.places.locations];
      this.contractorNames = options.contractors;
      this.fillLists();
    });
    void this.api.read(() => this.reload());
  }

  private async reload(): Promise<void> {
    this.permits.set((await this.api.all<object>(PERMITS)).map(rowOf));
    this.fillLists();
  }

  /** Pick lists: the register's places and the contractors known, with those the permits have */
  private fillLists(): void {
    const rows = this.permits();
    fill(SITES, distinct([...this.places, ...rows.flatMap((p) => [p.site, p.location])]));
    fill(CONTRACTORS, distinct([...this.contractorNames, ...rows.map((p) => p.contractor)]));
  }

  private async load(p: Permit): Promise<Permit> {
    const full = detailOf(await this.api.get<PermitDetail>(pathOf(p)));
    this.update(p.id, () => full);
    return full;
  }

  /** Sends a change of one permit; the service answers with the permit as it is now */
  private change(p: Permit, send: (path: string) => Promise<PermitDetail>, done: (saved: Permit) => string | void): void {
    this.menuId.set(null);
    this.dpMenu.set(false);
    void this.api.run(async () => {
      const saved = detailOf(await send(pathOf(p)));
      this.update(p.id, () => saved);
      return done(saved);
    });
  }

  protected setFilter(sig: { set(v: string): void }, value: string): void {
    sig.set(value);
    this.page.set(1);
  }

  protected setTab(t: PermitTab): void {
    this.tab.set(t);
    this.page.set(1);
    this.status.set('All');
    if (t === 'queue') this.detailTab.set('approvals');
    const first = this.filtered()[0];
    if (first && !this.filtered().some((p) => p.id === this.selectedId())) this.selectedId.set(first.id);
  }

  protected showType(t: PermitType): void {
    this.type.set(t);
    this.setTab('permits');
  }

  protected select(p: Permit, tab?: PermitDetailTab): void {
    this.selectedId.set(p.id);
    this.menuId.set(null);
    this.dpMenu.set(false);
    if (tab) this.detailTab.set(tab);
  }

  protected toggleCheck(id: string, on: boolean): void {
    const next = new Set(this.checked());
    if (on) next.add(id); else next.delete(id);
    this.checked.set(next);
  }

  protected toggleAll(on: boolean): void {
    const next = new Set(this.checked());
    for (const p of this.paged()) { if (on) next.add(p.id); else next.delete(p.id); }
    this.checked.set(next);
  }

  protected statusText(p: Permit): string {
    return p.status === 'Expiring' ? `Expiring (${Math.max(0, daysLeft(p.to.slice(0, 10)))} Days)` : p.status;
  }

  private update(id: string, change: (p: Permit) => Permit): void {
    this.permits.update((rows) => rows.map((p) => (p.id === id ? change(p) : p)));
  }

  private log(p: Permit, text: string): Permit {
    return { ...p, history: [{ date: REF_TODAY, text, by: 'Demo Admin' }, ...p.history] };
  }

  protected setStatus(p: Permit, status: PermitStatus, note = `Status changed to ${status}`): void {
    if (LIVE) {
      this.change(p, (path) => this.api.put(`${path}/status`, { status }), (saved) =>
        `${p.id} – ${status === 'Active' && saved.status === 'Pending Approval' ? 'Permit resumed, waiting for approval' : note}`);
      return;
    }
    this.update(p.id, (x) => this.log({ ...x, status }, note));
    this.menuId.set(null);
    this.dpMenu.set(false);
    this.toast.show(`${p.id} – ${note}`);
  }

  protected renew(p: Permit): void {
    if (LIVE) return this.change(p, (path) => this.api.put(`${path}/renew`), (saved) => `${p.id} renewed until ${dtLabel(saved.to)}`);
    const fromDay = p.from.slice(0, 10);
    const length = Math.max(1, daysBetween(fromDay, p.to.slice(0, 10)));
    const base = daysLeft(p.to.slice(0, 10)) < 0 ? REF_TODAY : p.to.slice(0, 10);
    const to = `${addDays(base, length)}T${p.to.split('T')[1] ?? '17:00'}`;
    this.update(p.id, (x) => this.log({ ...x, to, status: 'Active' }, `Permit renewed until ${dLabel(to)}`));
    this.menuId.set(null);
    this.dpMenu.set(false);
    this.toast.show(`${p.id} renewed until ${dtLabel(to)}`);
  }

  protected remove(p: Permit): void {
    if (LIVE) {
      this.menuId.set(null);
      this.dpMenu.set(false);
      if (!confirm(`Delete ${p.id} – ${p.title}?`)) return;
      void this.api.run(async () => {
        await this.api.delete(pathOf(p));
        this.permits.update((rows) => rows.filter((x) => x.id !== p.id));
        this.toggleCheck(p.id, false);
        return `${p.id} deleted`;
      });
      return;
    }
    this.permits.update((rows) => rows.filter((x) => x.id !== p.id));
    this.menuId.set(null);
    this.dpMenu.set(false);
    if (this.selectedId() === p.id) this.selectedId.set(this.filtered()[0]?.id ?? '');
    this.toast.show(`${p.id} deleted`);
  }

  protected toggleCompliance(i: number): void {
    const p = this.selected();
    if (!p) return;
    if (LIVE) {
      if (p.loaded) this.change(p, (path) => this.api.put(`${path}/checks/${i}`, { done: !p.checks[i] }), () => undefined);
      return;
    }
    this.update(p.id, (x) => ({ ...x, checks: x.checks.map((c, j) => (j === i ? !c : c)) }));
  }

  protected toggleCondition(i: number): void {
    const p = this.selected();
    if (!p) return;
    if (LIVE) return this.change(p, (path) => this.api.put(`${path}/conditions/${i}`, { done: !p.conditions[i]!.done }), () => undefined);
    this.update(p.id, (x) => ({ ...x, conditions: x.conditions.map((c, j) => (j === i ? { ...c, done: !c.done } : c)) }));
  }

  protected addCondition(): void {
    const p = this.selected();
    const text = this.newCondition.trim();
    if (!p || !text) return;
    if (LIVE) {
      this.change(p, (path) => this.api.post(`${path}/conditions`, { text }), () => {
        this.newCondition = '';
        return 'Condition added';
      });
      return;
    }
    this.update(p.id, (x) => ({ ...x, conditions: [...x.conditions, { text, done: false }] }));
    this.newCondition = '';
    this.toast.show('Condition added');
  }

  protected submitDecision(): void {
    const p = this.selected();
    if (!p) return;
    const d = this.decision();
    const note = this.decisionNote.trim();
    if (LIVE) {
      this.change(p, (path) => this.api.post(`${path}/decision`, { decision: d, note }), () => {
        this.decisionNote = '';
        return `${p.id} ${d === 'approve' ? 'approved and issued' : d === 'reject' ? 'rejected' : 'put on hold'}`;
      });
      return;
    }
    if (d === 'approve') {
      this.update(p.id, (x) => this.log({
        ...x,
        status: x.status === 'Pending Approval' || x.status === 'On Hold' ? 'Active' : x.status,
        approvals: x.approvals.map((a) => (a.state === 'Approved' ? a : { ...a, state: 'Approved', date: REF_TODAY }))
      }, `Permit approved${note ? ': ' + note : ''}`));
      this.toast.show(`${p.id} approved and issued`);
    } else if (d === 'reject') {
      this.update(p.id, (x) => this.log({
        ...x,
        status: 'Closed',
        approvals: x.approvals.map((a) => (a.state === 'Pending' ? { ...a, state: 'Rejected', date: REF_TODAY } : a))
      }, `Permit rejected${note ? ': ' + note : ''}`));
      this.toast.show(`${p.id} rejected`);
    } else {
      this.update(p.id, (x) => this.log({ ...x, status: 'On Hold' }, `Permit put on hold${note ? ': ' + note : ''}`));
      this.toast.show(`${p.id} put on hold`);
    }
    this.decisionNote = '';
  }

  protected checkedDone(p: Permit): number {
    return p.checks.filter(Boolean).length;
  }

  /* ----- documents ----- */
  protected downloadDoc(name: string, url?: string): void {
    if (LIVE) return openDoc(this.api, name, url);
    const p = this.selected();
    downloadText(name.replace(/\.\w+$/, '') + '.txt', `${name}\nPermit: ${p?.id ?? ''}\nExported from Asset360 Permit Management`);
    this.toast.show(`Downloading ${name}`);
  }

  protected downloadPermit(p: Permit): void {
    if (LIVE && !p.loaded) {
      void this.api.read(async () => this.downloadPermit(await this.load(p)));
      return;
    }
    downloadText(`${p.id}_permit.txt`, [
      `${p.title.toUpperCase()}`, `Permit No.: ${p.id}`, `Type: ${p.type}`, `Asset / Location: ${p.asset} (${p.location})`, `Contractor: ${p.contractor}`,
      `Valid From: ${dtLabel(p.from)}`, `Valid To: ${dtLabel(p.to)}`, `Issued By: ${p.issuedBy}`, `Status: ${p.status}`,
      '', 'Conditions:', ...p.conditions.map((c) => `- [${c.done ? 'x' : ' '}] ${c.text}`)
    ].join('\n'));
    this.toast.show(`Downloading ${p.id} permit document`);
  }

  protected print(): void {
    this.toast.show('Opening print dialog…');
    setTimeout(() => window.print(), 50);
  }

  protected upload(event: Event): void {
    const input = event.target as HTMLInputElement;
    const p = this.selected();
    const files = Array.from(input.files ?? []);
    if (!p || !files.length) return;
    if (LIVE) {
      input.value = '';
      void this.api.run(async () => {
        await attachFiles(this.api, pathOf(p), files);
        await this.load(p);
        return `${files.length} document${files.length > 1 ? 's' : ''} attached to ${p.id}`;
      });
      return;
    }
    this.update(p.id, (x) => ({ ...x, documents: [...x.documents, ...files.map((f) => ({ name: f.name, size: fileSize(f.size), date: REF_TODAY }))] }));
    input.value = '';
    this.toast.show(`${files.length} document${files.length > 1 ? 's' : ''} attached to ${p.id}`);
  }

  /* ----- header actions ----- */
  protected openCreate(): void {
    this.form = { ...EMPTY_PERMIT_FORM, from: `${REF_TODAY}T08:00`, to: `${addDays(REF_TODAY, 2)}T17:00` };
    this.editing.set(null);
    this.formTried.set(false);
    this.formOpen.set(true);
  }

  protected openEdit(p: Permit): void {
    this.form = {
      id: p.id, title: p.title, type: p.type, asset: p.asset, location: p.location, contractor: p.contractor, from: p.from, to: p.to, risk: p.risk,
      description: p.description, safety: p.safety, workOrder: p.workOrder
    };
    this.editing.set(p.id);
    this.selectedId.set(p.id);
    this.menuId.set(null);
    this.dpMenu.set(false);
    this.formTried.set(false);
    this.formOpen.set(true);
  }

  protected onFormType(t: PermitType | ''): void {
    this.form.type = t;
    if (t && !this.form.title) this.form.title = `${t} Permit`;
    if (t && !this.form.safety) this.form.safety = TYPE_SAFETY[t];
  }

  protected invalid(key: keyof PermitForm): boolean {
    return this.formTried() && !String(this.form[key]).trim();
  }

  protected readonly dateOrderBad = () => this.formTried() && !!this.form.from && !!this.form.to && this.form.to < this.form.from;

  protected saveForm(): void {
    this.formTried.set(true);
    const f = this.form;
    const required: (keyof PermitForm)[] = ['title', 'type', 'asset', 'location', 'from', 'to', 'risk'];
    if (required.some((k) => !String(f[k]).trim()) || f.to < f.from) return;
    const id = this.editing();
    if (LIVE) {
      const old = this.permits().find((p) => p.id === id);
      void this.api.run(async () => {
        const saved = detailOf(old ? await this.api.put<PermitDetail>(pathOf(old), f) : await this.api.post<PermitDetail>(PERMITS, f));
        this.permits.update((rows) => (old ? rows.map((p) => (p.id === old.id ? saved : p)) : [saved, ...rows]));
        this.fillLists();
        this.selectedId.set(saved.id);
        this.formOpen.set(false);
        if (old) return `${saved.id} updated`;
        this.tab.set('permits');
        this.page.set(1);
        return `${saved.id} created and sent for approval`;
      });
      return;
    }
    const values = {
      title: f.title.trim(), type: f.type as PermitType, asset: f.asset.trim(), location: f.location.trim(), contractor: f.contractor || 'In-house Team',
      from: f.from, to: f.to, risk: f.risk as Permit['risk'], description: f.description.trim() || '–', safety: f.safety.trim() || '–', workOrder: f.workOrder.trim() || '–'
    };
    if (id) {
      this.update(id, (x) => this.log({ ...x, ...values, site: SITES.includes(values.location) ? values.location : x.site }, 'Permit details updated'));
      this.toast.show(`${id} updated`);
    } else {
      const newId = nextId(this.scoped().map((p) => p.id), 'PER-2026-', 4);
      const permit = makePermit({ id: newId, ...values, site: values.location, status: 'Pending Approval', issuedBy: 'Safety Officer' });
      this.permits.update((rows) => [permit, ...rows]);
      this.selectedId.set(newId);
      this.tab.set('permits');
      this.page.set(1);
      this.toast.show(`${newId} created and sent for approval`);
    }
    this.formOpen.set(false);
  }

  protected exportCsv(): void {
    const rows = this.checked().size ? this.filtered().filter((p) => this.checked().has(p.id)) : this.filtered();
    if (LIVE) {
      void this.api.run(async () => {
        await this.api.exportRows(`${PERMITS}/export`, 'permits.csv', rows.map((p) => p.id));
        return `${rows.length} permits exported`;
      });
      return;
    }
    downloadCsv('permits', ['Permit No.', 'Permit Title', 'Permit Type', 'Asset', 'Location', 'Contractor', 'Valid From', 'Valid To', 'Status', 'Risk'],
      rows.map((p) => [p.id, p.title, p.type, p.asset, p.location, p.contractor, dtLabel(p.from), dtLabel(p.to), this.statusText(p), p.risk]));
    this.toast.show(`${rows.length} permits exported`);
  }

  protected bulkImport(): void {
    if (LIVE) {
      chooseImportFile((file) => void this.api.run(async () => {
        const result = await this.api.sendFile<ImportResult>(`${PERMITS}/import`, file);
        await this.reload();
        return importNote(file.name, result);
      }));
      return;
    }
    this.toast.show('Bulk import: upload a permit CSV using the import template (coming soon)');
  }

  protected settings(): void {
    if (LIVE) return this.toast.show('Permit settings are not available yet');
    this.toast.show('Permit settings: approval workflow and validity rules are managed by the HSE administrator');
  }

  /** The demo derives it from the permit; the service doesn't know the work order's own status */
  protected workOrderStatus(p: Permit): { text: string; tone: Tone } {
    if (LIVE) return { text: '–', tone: 'grey' };
    if (p.status === 'Closed') return { text: 'Completed', tone: 'green' };
    return p.status === 'Pending Approval' || p.status === 'On Hold' ? { text: 'Awaiting Permit', tone: 'amber' } : { text: 'In Progress', tone: 'blue' };
  }

  protected openWorkOrder(p: Permit): void {
    if (LIVE) return this.toast.show('Opening a work order from here is not available yet');
    this.toast.show(`Opening work order ${p.workOrder}`);
  }
}
