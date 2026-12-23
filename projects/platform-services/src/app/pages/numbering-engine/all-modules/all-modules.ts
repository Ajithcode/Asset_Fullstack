import { Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Ban, Binary, ChevronLeft, ChevronRight, CircleCheck, Copy, Download, EllipsisVertical, FileText, Hourglass, Layers, LucideAngularModule, Pencil, Plus,
  RotateCcw, Search, Settings2, Upload, X, Zap, CircleCheckBig, Clock
} from 'lucide-angular';
import { ChartSlice, DonutChart, Kpi, MkKpis, MkPageHead, MkToast, RA_COLORS, Toast, downloadCsv, num } from '../../../kit';
import { FRESH, NumberingExtra, NumberingTabs, confirmReset, nextNumber } from '../numbering-common';
import { PADDINGS, RESET_POLICIES, ResetPolicy, SAMPLE_DATE, insertToken, renderFormat } from '../numbering-format';
import { NumberingStore } from '../numbering-store';
import { MODULE_CONFIGS, ModuleConfig, ModuleStatus, PAGE_SIZES } from './all-modules.data';

type ModuleForm = Pick<ModuleConfig, 'module' | 'group' | 'format' | 'padding' | 'reset' | 'status' | 'site'>;

const BLANK: ModuleForm = { module: '', group: '', format: 'MOD-{YYYY}-{#####}', padding: 6, reset: 'Yearly', status: 'Active', site: 'S03' };
const STATUS_TONE: Record<ModuleStatus, string> = { Active: 'green', Pending: 'amber', Disabled: 'red' };
const TOKENS = ['{YYYY}', '{MM}', '{DD}', '{SITE}', '{WH}', '{DEPT}', '{#####}'];

export function moduleNext(r: Pick<ModuleConfig, 'format' | 'site' | 'padding'>, current: number): string {
  return renderFormat(r.format, { site: r.site, wh: r.site, dept: 'IT', date: SAMPLE_DATE, seq: current + 1, padding: r.padding });
}

@Component({
  selector: 'sps-numbering-all-modules',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkPageHead, MkKpis, MkToast, DonutChart, NumberingTabs, NumberingExtra],
  styleUrls: ['../../../shared/mnt-base.css', '../../../kit/kit.css', '../numbering-common.css', './all-modules.css'],
  templateUrl: './all-modules.html'
})
export class AllModulesPage {
  private readonly toast = inject(Toast);
  protected readonly store = inject(NumberingStore);
  private readonly fileInput = viewChild<ElementRef<HTMLInputElement>>('fileInput');

  protected readonly crumbs = [
    { label: 'Shared Platform Services', link: '/platform-services' },
    { label: 'Numbering Engine', link: '/platform-services/numbering-engine' },
    { label: 'All Modules' }
  ];
  protected readonly Binary = Binary;
  protected readonly Plus = Plus;
  protected readonly Search = Search;
  protected readonly Layers = Layers;
  protected readonly Download = Download;
  protected readonly Upload = Upload;
  protected readonly Pencil = Pencil;
  protected readonly EllipsisVertical = EllipsisVertical;
  protected readonly ChevronLeft = ChevronLeft;
  protected readonly ChevronRight = ChevronRight;
  protected readonly CircleCheck = CircleCheck;
  protected readonly Clock = Clock;
  protected readonly Ban = Ban;
  protected readonly Zap = Zap;
  protected readonly Settings2 = Settings2;
  protected readonly Copy = Copy;
  protected readonly RotateCcw = RotateCcw;
  protected readonly FileText = FileText;
  protected readonly X = X;

  protected readonly groups = this.store.moduleGroups;
  protected readonly paddings = PADDINGS;
  protected readonly resets = RESET_POLICIES;
  protected readonly tokens = TOKENS;
  protected readonly pageSizes = PAGE_SIZES;
  protected readonly statusTone = STATUS_TONE;
  protected readonly tab = signal('all-modules');

  protected readonly rows = this.store.api ? this.store.modules : signal<ModuleConfig[]>(MODULE_CONFIGS.map((r) => ({ ...r })));

  constructor() {
    this.store.load();
  }

  protected readonly selectedId = signal(1);
  protected readonly selected = computed(() => this.rows().find((r) => r.id === this.selectedId()) ?? null);
  protected next(r: ModuleConfig): string {
    return this.store.api ? r.next || '–' : moduleNext(r, r.current);
  }

  // ===== KPIs + coverage =====
  private readonly counts = computed(() => {
    const rows = this.rows();
    return { total: rows.length, active: rows.filter((r) => r.status === 'Active').length, pending: rows.filter((r) => r.status === 'Pending').length, disabled: rows.filter((r) => r.status === 'Disabled').length };
  });
  protected readonly kpis = computed<Kpi[]>(() => {
    const c = this.counts();
    return [
      { label: 'Total Modules', value: num(c.total), icon: Layers, tone: 'purple' },
      { label: 'Configured', value: num(c.active), icon: CircleCheckBig, tone: 'green' },
      { label: 'Pending', value: num(c.pending), icon: Hourglass, tone: 'amber' },
      { label: 'Disabled', value: num(c.disabled), icon: Ban, tone: 'red' }
    ];
  });
  protected readonly slices = computed<ChartSlice[]>(() => {
    const c = this.counts();
    return [
      { name: `Configured (${c.active})`, value: c.active, color: RA_COLORS.green },
      { name: `Pending (${c.pending})`, value: c.pending, color: RA_COLORS.orange },
      { name: `Disabled (${c.disabled})`, value: c.disabled, color: RA_COLORS.red }
    ];
  });
  protected readonly totalLabel = computed(() => num(this.counts().total));

  // ===== Table =====
  protected readonly query = signal('');
  protected readonly groupFilter = signal('');
  protected readonly statusFilter = signal('');
  protected readonly page = signal(1);
  protected readonly pageSize = signal(10);
  protected readonly menuFor = signal<number | null>(null);

  protected readonly filtered = computed(() => {
    const q = this.query().trim().toLowerCase();
    return this.rows().filter((r) =>
      (!q || `${r.module} ${r.format} ${this.next(r)}`.toLowerCase().includes(q)) &&
      (!this.groupFilter() || r.group === this.groupFilter()) &&
      (!this.statusFilter() || r.status === this.statusFilter())
    );
  });
  protected readonly pageCount = computed(() => Math.max(1, Math.ceil(this.filtered().length / this.pageSize())));
  protected readonly pages = computed(() => Array.from({ length: this.pageCount() }, (_, i) => i + 1));
  protected readonly pageStart = computed(() => (Math.min(this.page(), this.pageCount()) - 1) * this.pageSize());
  protected readonly pageRows = computed(() => this.filtered().slice(this.pageStart(), this.pageStart() + this.pageSize()));
  protected readonly rangeLabel = computed(() => {
    const total = this.filtered().length;
    return total ? `Showing ${this.pageStart() + 1} – ${Math.min(this.pageStart() + this.pageSize(), total)} of ${total}` : 'Showing 0 of 0';
  });

  protected setFilter(which: 'query' | 'group' | 'status', value: string): void {
    ({ query: this.query, group: this.groupFilter, status: this.statusFilter })[which].set(value);
    this.page.set(1);
  }
  protected goPage(p: number): void {
    this.page.set(Math.min(Math.max(1, p), this.pageCount()));
  }

  /** Api mode: a module without a format has nothing to change yet */
  private configured(r: ModuleConfig): r is ModuleConfig & { ruleId: string } {
    this.menuFor.set(null);
    if (r.ruleId) return true;
    this.toast.show(`${r.module} has no number format yet – configure it first`);
    return false;
  }

  protected setStatus(id: number, status: ModuleStatus): void {
    const r = this.rows().find((x) => x.id === id);
    if (this.store.api) {
      if (r && this.configured(r)) {
        this.store.setRuleStatus([r.ruleId], status === 'Active' ? 'Active' : 'Inactive', () => this.toast.show(`${r.module} set to ${status === 'Active' ? 'Configured' : status}`));
      }
      return;
    }
    this.rows.update((list) => list.map((x) => (x.id === id ? { ...x, status } : x)));
    this.menuFor.set(null);
    this.toast.show(`${r?.module} set to ${status === 'Active' ? 'Configured' : status}`);
  }
  protected resetSequence(id = this.selectedId()): void {
    const r = this.rows().find((x) => x.id === id);
    if (!r) return;
    if (this.store.api) {
      if (this.configured(r) && confirmReset(`${r.module} numbering`)) {
        this.store.sequence('reset', { ruleId: r.ruleId }, () => this.toast.show(`${r.module} sequence reset – next number ${this.next(this.rows().find((x) => x.id === id) ?? r)}`));
      }
      return;
    }
    this.rows.update((list) => list.map((x) => (x.id === id ? { ...x, current: 0 } : x)));
    this.menuFor.set(null);
    this.toast.show(`${r.module} sequence reset – next number ${moduleNext(r, 0)}`);
  }
  protected clone(id = this.selectedId()): void {
    const r = this.rows().find((x) => x.id === id);
    if (!r) return;
    if (this.store.api) {
      if (!this.configured(r)) return;
      const entity = `${r.module} (Copy)`;
      this.store.duplicateRule(r.ruleId, { name: `${entity} No.`, entity, status: 'Pending' }, () => {
        const copy = this.rows().find((x) => x.module === entity && x.group === r.group);
        if (copy) this.selectedId.set(copy.id);
        this.toast.show(`Cloned as ${entity} (Pending)`);
      });
      return;
    }
    const copy: ModuleConfig = { ...r, id: this.newId(), module: `${r.module} (Copy)`, current: 0, status: 'Pending' };
    this.rows.update((list) => [...list, copy]);
    this.selectedId.set(copy.id);
    this.menuFor.set(null);
    this.toast.show(`Cloned as ${copy.module} (Pending)`);
  }
  protected remove(id: number): void {
    const r = this.rows().find((x) => x.id === id);
    if (this.store.api) {
      if (r && this.configured(r)) this.store.deleteRule(r.ruleId, () => this.toast.show(`${r.module} number format removed`));
      return;
    }
    this.rows.update((list) => list.filter((x) => x.id !== id));
    this.menuFor.set(null);
    this.toast.show(`${r?.module} removed`);
  }

  // ===== Export / import =====
  protected readonly ioOpen = signal(false);
  protected exportCsv(): void {
    downloadCsv('module-numbering-configuration', ['#', 'Module / Entity', 'Group', 'Number Format', 'Next Number', 'Sequence', 'Reset Policy', 'Status'],
      this.filtered().map((r) => [r.id, r.module, r.group, r.format || r.source || '', this.next(r), r.padding || '', r.reset ?? '', r.status]));
  }
  protected pickFile(): void {
    this.fileInput()?.nativeElement.click();
  }
  /** CSV columns: Module, Group, Number Format, Sequence, Reset Policy, Status (header row optional), or a file made by Export */
  protected importCsv(ev: Event): void {
    const input = ev.target as HTMLInputElement;
    const file = input.files?.[0];
    if (!file) return;
    file.text().then((text) => {
      const lines = text.split(/\r?\n/).map((l) => l.trim()).filter(Boolean);
      const header = lines[0] ?? '';
      const body = /module/i.test(header) ? lines.slice(1) : lines;
      const exported = /^\W*#/.test(header);  // Export adds a leading # and Next Number
      const added: ModuleConfig[] = [];
      body.forEach((line) => {
        const cells = line.split(',').map((c) => c.replace(/^"|"$/g, '').trim());
        const [module, group, format, padding, reset, status] = exported ? [...cells.slice(1, 4), ...cells.slice(5)] : cells;
        if (!module || !format) return;
        added.push({
          id: this.newId() + added.length, module, group: group || 'Operations', icon: this.FileText, format, current: 0,
          padding: Number(padding) || 6, reset: (RESET_POLICIES as string[]).includes(reset ?? '') ? (reset as ResetPolicy) : 'Yearly',
          status: status === 'Active' || status === 'Disabled' ? status : 'Pending', site: this.store.api ? '' : 'S03'
        });
      });
      if (this.store.api) {
        const rows = added.filter((r) => r.format.includes('{'));  // exported modules without a format of their own
        if (!rows.length) { this.toast.show('No valid rows found in the file'); return; }
        this.store.importModules(rows, (refused) => this.toast.show(refused.length
          ? `Imported ${rows.length - refused.length} of ${rows.length}. ${refused[0]}` : `Imported ${rows.length} module configuration(s)`));
        return;
      }
      this.rows.update((list) => [...list, ...added]);
      this.toast.show(added.length ? `Imported ${added.length} module configuration(s)` : 'No valid rows found in the file');
    });
    input.value = '';
  }

  // ===== Configure drawer =====
  protected readonly drawerOpen = signal(false);
  protected readonly editingId = signal<number | null>(null);
  protected readonly form = signal<ModuleForm>({ ...BLANK });
  protected readonly formTried = signal(false);
  protected readonly formPreview = computed(() => {
    const id = this.editingId();
    if (this.store.api) {
      const f = this.form();
      const rule = this.store.rules().find((r) => r.id === this.rows().find((x) => x.id === id)?.ruleId);
      return nextNumber({ format: f.format, padding: f.padding, site: f.site, zeros: rule?.zeros, start: rule?.start ?? 1, current: 0, server: rule?.server ?? FRESH });
    }
    const current = id ? this.rows().find((r) => r.id === id)?.current ?? 0 : 0;
    return moduleNext(this.form(), current);
  });
  protected readonly formatError = computed(() => {
    const f = this.form().format;
    return !f.trim() ? 'Number format is required' : !/\{#+\}/.test(f) ? 'Format needs a sequence token {#####}' : '';
  });

  protected openConfigure(id: number | null = null): void {
    const r = id ? this.rows().find((x) => x.id === id) : null;
    this.editingId.set(r ? r.id : null);
    this.form.set(r ? { module: r.module, group: r.group, format: r.format, padding: r.padding, reset: r.reset, status: r.status, site: r.site } : { ...BLANK });
    if (this.store.api && !r?.ruleId) {
      const s = this.store.settings();
      this.form.set({ ...BLANK, site: '', padding: s.padding, reset: s.reset, ...(r ? { module: r.module, group: r.group } : {}) });
    }
    this.formTried.set(false);
    this.menuFor.set(null);
    this.drawerOpen.set(true);
  }
  protected setForm<K extends keyof ModuleForm>(key: K, value: ModuleForm[K]): void {
    this.form.update((f) => ({ ...f, [key]: value }));
  }
  protected addToken(code: string): void {
    this.form.update((f) => {
      if (code.startsWith('{#')) return /\{#+\}/.test(f.format) ? f : { ...f, format: `${f.format}-${code}` };
      return { ...f, format: insertToken(f.format, code) };
    });
  }
  protected saveForm(): void {
    this.formTried.set(true);
    const f = this.form();
    if (!f.module.trim() || !f.group || this.formatError()) return;
    const id = this.editingId();
    if (this.store.api) {
      this.store.saveModule(this.rows().find((r) => r.id === id) ?? null, f, (rowId) => {
        this.selectedId.set(rowId);
        this.drawerOpen.set(false);
        this.toast.show(`${f.module.trim()} ${id ? 'numbering updated' : 'configured'}`);
      });
      return;
    }
    if (id) {
      this.rows.update((list) => list.map((r) => (r.id === id ? { ...r, ...f, module: f.module.trim() } : r)));
      this.toast.show(`${f.module.trim()} numbering updated`);
    } else {
      const row: ModuleConfig = { ...f, id: this.newId(), module: f.module.trim(), icon: FileText, current: 0 };
      this.rows.update((list) => [...list, row]);
      this.selectedId.set(row.id);
      this.page.set(this.pageCount());
      this.toast.show(`${row.module} configured`);
    }
    this.drawerOpen.set(false);
  }

  private newId(): number {
    return this.rows().reduce((m, r) => Math.max(m, r.id), 0) + 1;
  }
}
