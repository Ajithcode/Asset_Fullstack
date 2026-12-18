import { Component, EventEmitter, Input, Output, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Download, Lock, LockOpen, LucideAngularModule, Plus, RotateCcw, Search, SkipForward, Trash2 } from 'lucide-angular';
import { MkCard, Toast, dateTimeLabel, downloadCsv, num, pct, toneOf } from '../../kit';
import {
  NUMBERING_AUDIT, NUMBERING_MODULES, NUMBERING_RULES, NUMBERING_TABS, NUMBER_SERIES, NumberingRule, PREFIXES, PrefixRow, SEQUENCES, SequenceRow
} from './numbering-common.data';
import { PADDINGS, RESET_POLICIES, ResetPolicy, SAMPLE_DATE, SEQUENCE_SCOPES, SequenceScope, renderFormat } from './numbering-format';

interface NumberingSettings {
  padding: number;
  reset: ResetPolicy;
  scope: SequenceScope;
  threshold: number;
  manual: boolean;
  lock: boolean;
  gapFree: boolean;
  notify: boolean;
}

/** Next number a rule will issue */
export function nextNumber(r: Pick<NumberingRule, 'format' | 'current' | 'padding' | 'site'>, offset = 1): string {
  return renderFormat(r.format, { site: r.site, wh: r.site === 'S03' ? 'MA1' : r.site, date: SAMPLE_DATE, seq: r.current + offset, padding: r.padding });
}

/** Tab bar shared by all Numbering Engine pages; menu pages are router links, the rest emit `select` */
@Component({
  selector: 'sps-numbering-tabs',
  standalone: true,
  imports: [RouterLink, LucideAngularModule],
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './numbering-common.css'],
  template: `
    <nav class="etabs" aria-label="Numbering Engine">
      @for (t of tabs; track t.key) {
        @if (t.route) {
          <a class="etab" [class.active]="active === t.key" [routerLink]="t.route" (click)="select.emit(t.key)"><lucide-icon [img]="t.icon" [size]="18" />{{ t.label }}</a>
        } @else {
          <button type="button" class="etab" [class.active]="active === t.key" (click)="select.emit(t.key)"><lucide-icon [img]="t.icon" [size]="18" />{{ t.label }}</button>
        }
      }
    </nav>
  `
})
export class NumberingTabs {
  @Input({ required: true }) active = '';
  @Output() readonly select = new EventEmitter<string>();
  protected readonly tabs = NUMBERING_TABS;
}

/** Content of the in-page tabs (Numbering Rules, Number Series, Sequence Control, Prefixes & Suffixes, Reset & Audit, Settings) */
@Component({
  selector: 'sps-numbering-extra',
  standalone: true,
  imports: [FormsModule, LucideAngularModule, MkCard],
  styleUrls: ['../../shared/mnt-base.css', '../../kit/kit.css', './numbering-common.css'],
  templateUrl: './numbering-common.html'
})
export class NumberingExtra {
  @Input({ required: true }) tab = '';
  /** Live rules of the host page (defaults to the seed list) */
  @Input() set rules(value: NumberingRule[] | null) { if (value) this.ruleList.set(value); }

  private readonly toast = inject(Toast);
  protected readonly Search = Search;
  protected readonly Download = Download;
  protected readonly Plus = Plus;
  protected readonly Trash2 = Trash2;
  protected readonly RotateCcw = RotateCcw;
  protected readonly SkipForward = SkipForward;
  protected readonly Lock = Lock;
  protected readonly LockOpen = LockOpen;
  protected readonly toneOf = toneOf;
  protected readonly num = num;
  protected readonly pct = pct;
  protected readonly nextNumber = nextNumber;
  protected readonly modules = NUMBERING_MODULES;
  protected readonly paddings = PADDINGS;
  protected readonly resets = RESET_POLICIES;
  protected readonly scopes = SEQUENCE_SCOPES;

  // Numbering Rules
  protected readonly ruleList = signal<NumberingRule[]>(NUMBERING_RULES);
  protected readonly ruleQuery = signal('');
  protected readonly filteredRules = computed(() => {
    const q = this.ruleQuery().trim().toLowerCase();
    return this.ruleList().filter((r) => !q || `${r.name} ${r.module} ${r.format}`.toLowerCase().includes(q));
  });
  protected readonly resetMix = computed(() =>
    RESET_POLICIES.map((p) => ({ policy: p, count: this.ruleList().filter((r) => r.reset === p).length }))
  );

  // Number Series
  protected readonly series = NUMBER_SERIES;
  protected usage(current: number, end: number): number {
    return end ? Math.min(100, (current / end) * 100) : 0;
  }

  // Sequence Control
  protected readonly sequences = signal<SequenceRow[]>(SEQUENCES.map((s) => ({ ...s })));
  protected skip(row: SequenceRow): void {
    if (row.locked) { this.toast.show(`${row.name} (${row.scope}) is locked`); return; }
    this.patchSeq(row, { current: row.current + 1 });
    this.toast.show(`Skipped number ${row.current + 1} for ${row.name} (${row.scope})`);
  }
  protected resetSeq(row: SequenceRow): void {
    if (row.locked) { this.toast.show(`${row.name} (${row.scope}) is locked`); return; }
    this.patchSeq(row, { current: 0 });
    this.audit.update((a) => [{ when: dateTimeLabel(), user: 'Demo Admin', action: 'Sequence Reset', target: row.name, detail: `${row.scope} reset to 1` }, ...a]);
    this.toast.show(`${row.name} (${row.scope}) reset – next number starts at 1`);
  }
  protected toggleLock(row: SequenceRow): void {
    this.patchSeq(row, { locked: !row.locked });
  }
  private patchSeq(row: SequenceRow, patch: Partial<SequenceRow>): void {
    this.sequences.update((list) => list.map((s) => (s === row ? { ...s, ...patch } : s)));
  }

  // Prefixes & Suffixes
  protected readonly prefixes = signal<PrefixRow[]>(PREFIXES);
  protected readonly prefixDraft = signal<PrefixRow>({ module: '', prefix: '', suffix: '', separator: '-' });
  protected readonly prefixTried = signal(false);
  protected setPrefix<K extends keyof PrefixRow>(key: K, value: PrefixRow[K]): void {
    this.prefixDraft.update((d) => ({ ...d, [key]: value }));
  }
  protected addPrefix(): void {
    this.prefixTried.set(true);
    const d = this.prefixDraft();
    if (!d.module || !d.prefix.trim()) return;
    this.prefixes.update((list) => [...list, { ...d, prefix: d.prefix.trim().toUpperCase(), suffix: d.suffix.trim().toUpperCase() }]);
    this.prefixDraft.set({ module: '', prefix: '', suffix: '', separator: '-' });
    this.prefixTried.set(false);
    this.toast.show(`Prefix ${d.prefix.toUpperCase()} added for ${d.module}`);
  }
  protected removePrefix(row: PrefixRow): void {
    this.prefixes.update((list) => list.filter((p) => p !== row));
    this.toast.show(`Prefix ${row.prefix} removed`);
  }

  // Reset & Audit
  protected readonly audit = signal(NUMBERING_AUDIT);
  protected readonly auditQuery = signal('');
  protected readonly filteredAudit = computed(() => {
    const q = this.auditQuery().trim().toLowerCase();
    return this.audit().filter((a) => !q || `${a.user} ${a.action} ${a.target} ${a.detail}`.toLowerCase().includes(q));
  });
  protected exportAudit(): void {
    downloadCsv('numbering-audit-log', ['When', 'User', 'Action', 'Target', 'Detail'], this.filteredAudit().map((a) => [a.when, a.user, a.action, a.target, a.detail]));
  }

  // Settings
  private readonly settingsInit: NumberingSettings = { padding: 6, reset: 'Yearly', scope: 'By Site', threshold: 90, manual: false, lock: true, gapFree: true, notify: true };
  protected readonly settings = signal({ ...this.settingsInit });
  protected setSetting<K extends keyof NumberingSettings>(key: K, value: NumberingSettings[K]): void {
    this.settings.update((s) => ({ ...s, [key]: value }));
  }
  protected saveSettings(): void {
    const t = Number(this.settings().threshold);
    if (!(t >= 1 && t <= 100)) { this.toast.show('Threshold must be between 1 and 100'); return; }
    this.toast.show('Numbering settings saved');
  }
  protected cancelSettings(): void {
    this.settings.set({ ...this.settingsInit });
  }
}
