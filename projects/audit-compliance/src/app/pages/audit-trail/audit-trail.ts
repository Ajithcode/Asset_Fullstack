import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { DateScopeService, sampleDay } from 'shared-ui';
import {
  ArrowLeftRight, ArrowRight, Calendar, CalendarClock, CalendarDays, ChartColumn, ChevronDown, ClipboardList, Cog, Database, Download,
  EllipsisVertical, KeyRound, List, LogIn, LucideAngularModule, Search, Settings, ShieldCheck, User
} from 'lucide-angular';
import { CartesianChart, DonutChart, Kpi, MkCard, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, downloadCsv, num, pct } from '../../kit';
import { AC_CRUMB, Aa2Modal, Aa2Pager, avatarOf, pageRows, tsLabel } from '../asset-audit/aa2-common';
import {
  ACTIONS, ACTION_TONES, AuditEvent, KPI_FIGURES, MODULES, MODULE_TONES, TrailTab, USERS, USER_COLORS, buildEvents
} from './audit-trail.data';

function isoDay(ts: number): string {
  const d = new Date(ts);
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

function isoToLabel(iso: string): string {
  const [y, m, d] = iso.split('-').map(Number);
  return y && m && d ? new Date(y, m - 1, d).toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' }) : '…';
}

@Component({
  selector: 'ac-audit-trail',
  standalone: true,
  imports: [NgTemplateOutlet, FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkCard, MkToast, CartesianChart, DonutChart, Aa2Pager, Aa2Modal],
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', '../asset-audit/aa2-common.css', './audit-trail.css'],
  templateUrl: './audit-trail.html'
})
export class AuditTrailPage {
  private readonly toast = inject(Toast);
  /** Date range chosen in the header (by event time); intersects the page's own From / To */
  private readonly dateScope = inject(DateScopeService);

  protected readonly crumbs = [AC_CRUMB, { label: 'Audit Trail' }];
  protected readonly icons = {
    ClipboardList, Download, CalendarClock, Settings, Search, EllipsisVertical, ArrowLeftRight, ArrowRight, Calendar, ChevronDown, ChartColumn
  };
  protected readonly modules = MODULES;
  protected readonly actions = ACTIONS;
  protected readonly users = USERS;
  protected readonly avatarOf = avatarOf;
  protected readonly tsLabel = tsLabel;
  protected readonly userColors = USER_COLORS;

  protected readonly events = signal<AuditEvent[]>(buildEvents());

  protected readonly tabs: { key: TrailTab; label: string; icon: typeof List }[] = [
    { key: 'log', label: 'Audit Log', icon: List },
    { key: 'access', label: 'Access Log', icon: KeyRound },
    { key: 'changes', label: 'Data Changes', icon: Database },
    { key: 'login', label: 'Login Activities', icon: LogIn },
    { key: 'reports', label: 'Reports', icon: ChartColumn }
  ];
  protected readonly tab = signal<TrailTab>('log');

  /* ----- filters ----- */
  protected readonly search = signal('');
  protected readonly module = signal('All');
  protected readonly action = signal('All');
  protected readonly user = signal('All');
  protected readonly from = signal(sampleDay(-7));
  protected readonly to = signal(sampleDay(0));
  protected readonly datesOpen = signal(false);
  protected readonly rangeLabel = computed(() => `${isoToLabel(this.from())} – ${isoToLabel(this.to())}`);

  protected readonly page = signal(1);
  protected readonly size = signal(8);
  protected readonly menuId = signal<string | null>(null);
  protected readonly selectedId = signal<string>('AUD-2026-845921');

  constructor() {
    // New header date range: back to page 1
    effect(() => {
      this.dateScope.value();
      untracked(() => this.page.set(1));
    });
  }

  protected readonly filtered = computed(() => {
    const q = this.search().trim().toLowerCase();
    const tab = this.tab();
    const mod = this.module();
    const act = this.action();
    const usr = this.user();
    const from = this.from() ? new Date(`${this.from()}T00:00`).getTime() : -Infinity;
    const to = this.to() ? new Date(`${this.to()}T23:59:59`).getTime() : Infinity;
    return this.events().filter((e) =>
      (tab === 'log' || tab === 'reports' ||
        (tab === 'access' && e.group === 'access') || (tab === 'changes' && e.changes.length > 0) || (tab === 'login' && e.group === 'login')) &&
      (mod === 'All' || e.module === mod) &&
      (act === 'All' || e.action === act) &&
      (usr === 'All' || e.user === usr) &&
      e.ts >= from && e.ts <= to && this.dateScope.matches(e.ts) &&
      (!q || `${e.user} ${e.action} ${e.module} ${e.record} ${e.id} ${e.details}`.toLowerCase().includes(q))
    );
  });
  protected readonly paged = computed(() => pageRows(this.filtered(), this.page(), this.size()));
  protected readonly offset = computed(() => {
    const last = Math.max(1, Math.ceil(this.filtered().length / this.size()));
    return (Math.min(Math.max(1, this.page()), last) - 1) * this.size();
  });
  protected readonly selected = computed<AuditEvent | null>(() => this.events().find((e) => e.id === this.selectedId()) ?? this.paged()[0] ?? null);

  protected readonly kpis = computed<Kpi[]>(() => {
    // A header date range counts only its events (the design figures are for all dates)
    const scoped = this.dateScope.isAll() ? null : this.dateScope.filter(this.events(), (e) => e.ts);
    const total = (scoped ?? this.events()).length;
    const kind = (k: AuditEvent['kind']) => scoped!.filter((e) => e.kind === k).length;
    const f = scoped ? { ...KPI_FIGURES, user: kind('user'), system: kind('system'), security: kind('security') } : KPI_FIGURES;
    return [
      { label: 'Total Events', value: num(total), icon: ClipboardList, tone: 'purple' },
      { label: 'User Actions', value: num(f.user), suffix: `(${pct((f.user / Math.max(1, total)) * 100)})`, icon: User, tone: 'green' },
      { label: 'System Actions', value: num(f.system), suffix: `(${pct((f.system / Math.max(1, total)) * 100)})`, icon: Cog, tone: 'purple' },
      { label: 'Security Events', value: num(f.security), suffix: `(${pct((f.security / Math.max(1, total)) * 100)})`, icon: ShieldCheck, tone: 'red' },
      { label: "Today's Events", value: num(f.today), icon: CalendarDays, tone: 'purple' }
    ];
  });

  /* ----- Reports tab (built from the filtered events) ----- */
  protected readonly moduleLabels = MODULES;
  protected readonly moduleSeries = computed(() => {
    const counts = new Map<string, number>();
    for (const e of this.filtered()) counts.set(e.module, (counts.get(e.module) ?? 0) + 1);
    return [{ name: 'Events', color: RA_COLORS.purple, type: 'bar' as const, values: MODULES.map((m) => counts.get(m) ?? 0) }];
  });
  protected readonly kindSlices = computed(() => {
    const c = { user: 0, system: 0, security: 0 };
    for (const e of this.filtered()) c[e.kind]++;
    return [
      { name: 'User Actions', value: c.user, color: RA_COLORS.green },
      { name: 'System Actions', value: c.system, color: RA_COLORS.violet },
      { name: 'Security Events', value: c.security, color: RA_COLORS.red }
    ];
  });
  protected readonly daily = computed(() => {
    const days = new Map<string, { all: number; security: number }>();
    for (const e of this.filtered()) {
      const k = isoDay(e.ts);
      const d = days.get(k) ?? { all: 0, security: 0 };
      d.all++;
      if (e.kind === 'security') d.security++;
      days.set(k, d);
    }
    const keys = [...days.keys()].sort();
    return {
      labels: keys.map((k) => isoToLabel(k).slice(0, 6)),
      series: [
        { name: 'All events', color: RA_COLORS.purple, type: 'bar' as const, values: keys.map((k) => days.get(k)!.all) },
        { name: 'Security events', color: RA_COLORS.red, type: 'line' as const, axis: 'right' as const, values: keys.map((k) => days.get(k)!.security) }
      ]
    };
  });
  protected readonly topUsers = computed(() => {
    const counts = new Map<string, number>();
    for (const e of this.filtered()) counts.set(e.user, (counts.get(e.user) ?? 0) + 1);
    const rows = [...counts.entries()].sort((a, b) => b[1] - a[1]).slice(0, 6);
    const max = rows[0]?.[1] ?? 1;
    return rows.map(([name, count]) => ({ name, count, share: (count / max) * 100 }));
  });

  /* ----- modals ----- */
  protected readonly modal = signal<'schedule' | 'settings' | null>(null);
  protected readonly schedule = signal({ name: 'Weekly Audit Trail Report', frequency: 'Weekly', recipients: 'compliance@asset360.local', format: 'PDF' });
  protected readonly config = signal({ retention: '7 years', alertSecurity: true, alertFailedLogin: true, maskIp: false });

  protected moduleTone(m: string): string {
    return MODULE_TONES[m] ?? 'grey';
  }

  protected actionTone(a: string): string {
    return ACTION_TONES[a] ?? 'grey';
  }

  protected setFilter(sig: { set(v: string): void }, value: string): void {
    sig.set(value);
    this.page.set(1);
  }

  protected setTab(t: TrailTab): void {
    this.tab.set(t);
    this.page.set(1);
  }

  protected resetDates(): void {
    this.from.set('');
    this.to.set('');
    this.page.set(1);
  }

  protected select(e: AuditEvent): void {
    this.selectedId.set(e.id);
    this.menuId.set(null);
  }

  protected copyId(e: AuditEvent): void {
    this.menuId.set(null);
    navigator.clipboard?.writeText(e.id).catch(() => undefined);
    this.toast.show(`Event ID ${e.id} copied`);
  }

  protected exportOne(e: AuditEvent): void {
    this.menuId.set(null);
    this.exportEvents([e], e.id);
  }

  protected exportAll(): void {
    this.exportEvents(this.filtered(), 'audit-trail');
  }

  private exportEvents(rows: AuditEvent[], name: string): void {
    downloadCsv(name, ['Event ID', 'Timestamp', 'User', 'Module', 'Action', 'Record / Asset', 'Details', 'IP Address', 'Device', 'Changes'],
      rows.map((e) => [e.id, tsLabel(e.ts), e.user, e.module, e.action, e.record, e.details, e.ip, e.device,
        e.changes.map((c) => `${c.field}: ${c.prev || '—'} -> ${c.next}`).join('; ')]));
    this.toast.show(`${num(rows.length)} event${rows.length === 1 ? '' : 's'} exported`);
  }

  protected patchSchedule(key: 'name' | 'frequency' | 'recipients' | 'format', value: string): void {
    this.schedule.update((s) => ({ ...s, [key]: value }));
  }

  protected saveSchedule(): void {
    const s = this.schedule();
    if (!s.name.trim() || !s.recipients.trim()) {
      this.toast.show('Report name and recipients are required');
      return;
    }
    this.modal.set(null);
    this.toast.show(`"${s.name}" scheduled ${s.frequency.toLowerCase()} (${s.format}) to ${s.recipients}`);
  }

  protected patchConfig(key: 'retention' | 'alertSecurity' | 'alertFailedLogin' | 'maskIp', value: string | boolean): void {
    this.config.update((c) => ({ ...c, [key]: value }));
  }

  protected saveConfig(): void {
    this.modal.set(null);
    this.toast.show(`Audit trail settings saved (retention ${this.config().retention})`);
  }
}
