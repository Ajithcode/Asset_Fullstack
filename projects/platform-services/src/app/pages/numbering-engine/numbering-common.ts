import { Component, EventEmitter, Input, Output, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Download, Lock, LockOpen, LucideAngularModule, Plus, RotateCcw, Search, SkipForward, Trash2 } from 'lucide-angular';
import { isMockMode } from 'shared-ui';
import { MkCard, Toast, dateTimeLabel, downloadCsv, num, pct, toneOf } from '../../kit';
import {
  NUMBERING_AUDIT, NUMBERING_RULES, NUMBERING_TABS, NUMBER_SERIES, NumberingRule, NumberingSettings, PREFIXES, PrefixRow, SEQUENCES, SequenceRow
} from './numbering-common.data';
import { codesOf } from './numbering-api';
import { PADDINGS, RESET_POLICIES, SAMPLE_DATE, renderFormat } from './numbering-format';
import { NumberingStore } from './numbering-store';

type Numbered = Pick<NumberingRule, 'format' | 'padding' | 'site' | 'zeros' | 'server'>;

/** A rule with nothing issued yet, for previews of new rules in api mode */
export const FRESH: NonNullable<NumberingRule['server']> = { issued: 0, step: 1, next: null, codes: {} };

/** The rule's number for a sequence value. Api mode: today, with the codes the server would use (X when there is none). */
export function numberAt(r: Numbered, seq: number): string {
  if (!r.server) return renderFormat(r.format, { site: r.site, wh: r.site === 'S03' ? 'MA1' : r.site, date: SAMPLE_DATE, seq, padding: r.padding });
  const codes = codesOf(r.format, r.site, r.server.codes);
  const code = (key: string) => (codes[key] ?? '').toUpperCase().replace(/[^A-Z0-9]/g, '') || 'X';
  return renderFormat(r.format, { site: code('site'), wh: code('wh'), org: code('org'), dept: code('dept'), type: code('type'), date: new Date(), seq, padding: r.padding, zeros: r.zeros });
}

/** Next number a rule will issue, as it is filled in */
export function nextNumber(r: Numbered & Pick<NumberingRule, 'current' | 'start'>): string {
  return numberAt(r, r.server ? (Number(r.start) || 0) + r.server.issued * r.server.step : r.current + 1);
}

/** Next number of a saved rule: as the server gives it, in api mode */
export function savedNext(r: NumberingRule): string {
  return r.server?.next ?? nextNumber(r);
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
  /** Issued Numbers lists what the server issued: api mode only */
  protected readonly tabs = isMockMode() ? NUMBERING_TABS.filter((t) => t.key !== 'issued') : NUMBERING_TABS;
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
  @Input() set rules(value: NumberingRule[] | null) { if (value && !this.store.api) this.ruleList.set(value); }

  protected readonly store = inject(NumberingStore);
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
  protected readonly savedNext = savedNext;
  protected readonly modules = this.store.moduleNames;
  protected readonly paddings = PADDINGS;
  protected readonly resets = RESET_POLICIES;
  protected readonly scopes = this.store.scopes;

  constructor() {
    if (!this.store.api) return;
    this.store.load();
    // The form starts from the saved settings, also when they arrive after this tab was opened
    effect(() => { const s = this.store.settings(); untracked(() => this.settings.set({ ...s })); });
  }

  // Numbering Rules
  protected readonly ruleList = this.store.api ? this.store.rules : signal<NumberingRule[]>(NUMBERING_RULES);
  protected readonly ruleQuery = signal('');
  protected readonly filteredRules = computed(() => {
    const q = this.ruleQuery().trim().toLowerCase();
    return this.ruleList().filter((r) => !q || `${r.name} ${r.module} ${r.format}`.toLowerCase().includes(q));
  });
  protected readonly resetMix = computed(() =>
    RESET_POLICIES.map((p) => ({ policy: p, count: this.ruleList().filter((r) => r.reset === p).length }))
  );

  // Number Series
  protected readonly series = this.store.api ? this.store.series : signal(NUMBER_SERIES);
  protected usage(current: number, end: number): number {
    return end ? Math.min(100, (current / end) * 100) : 0;
  }

  // Sequence Control
  protected readonly sequences = this.store.api ? this.store.sequences : signal<SequenceRow[]>(SEQUENCES.map((s) => ({ ...s })));
  protected skip(row: SequenceRow): void {
    if (row.locked) { this.toast.show(`${row.name} (${row.scope}) is locked`); return; }
    if (this.store.api) {
      this.store.sequence('skip', { ruleId: row.ruleId, counter: row.counter }, () => this.toast.show(`Skipped one number for ${row.name} (${row.scope})`));
      return;
    }
    this.patchSeq(row, { current: row.current + 1 });
    this.toast.show(`Skipped number ${row.current + 1} for ${row.name} (${row.scope})`);
  }
  protected resetSeq(row: SequenceRow): void {
    if (row.locked) { this.toast.show(`${row.name} (${row.scope}) is locked`); return; }
    if (this.store.api) {
      if (!confirmReset(`${row.name} (${row.scope})`)) return;
      this.store.sequence('reset', { ruleId: row.ruleId, counter: row.counter }, () => this.toast.show(`${row.name} (${row.scope}) reset – next number starts at ${row.start}`));
      return;
    }
    this.patchSeq(row, { current: 0 });
    this.audit.update((a) => [{ when: dateTimeLabel(), user: 'Demo Admin', action: 'Sequence Reset', target: row.name, detail: `${row.scope} reset to 1` }, ...a]);
    this.toast.show(`${row.name} (${row.scope}) reset – next number starts at 1`);
  }
  protected toggleLock(row: SequenceRow): void {
    if (this.store.api) {
      this.store.sequence('lock', { ruleId: row.ruleId, counter: row.counter, locked: !row.locked },
        () => this.toast.show(`${row.name} (${row.scope}) ${row.locked ? 'unlocked' : 'locked'}`));
      return;
    }
    this.patchSeq(row, { locked: !row.locked });
  }
  private patchSeq(row: SequenceRow, patch: Partial<SequenceRow>): void {
    this.sequences.update((list) => list.map((s) => (s === row ? { ...s, ...patch } : s)));
  }

  // Prefixes & Suffixes
  protected readonly prefixes = this.store.api ? this.store.prefixes : signal<PrefixRow[]>(PREFIXES);
  protected readonly prefixDraft = signal<PrefixRow>({ module: '', prefix: '', suffix: '', separator: '-' });
  protected readonly prefixTried = signal(false);
  protected setPrefix<K extends keyof PrefixRow>(key: K, value: PrefixRow[K]): void {
    this.prefixDraft.update((d) => ({ ...d, [key]: value }));
  }
  protected addPrefix(): void {
    this.prefixTried.set(true);
    const d = this.prefixDraft();
    if (!d.module || !d.prefix.trim()) return;
    const done = () => {
      this.prefixDraft.set({ module: '', prefix: '', suffix: '', separator: '-' });
      this.prefixTried.set(false);
      this.toast.show(`Prefix ${d.prefix.toUpperCase()} added for ${d.module}`);
    };
    if (this.store.api) { this.store.addPrefix(d, done); return; }
    this.prefixes.update((list) => [...list, { ...d, prefix: d.prefix.trim().toUpperCase(), suffix: d.suffix.trim().toUpperCase() }]);
    done();
  }
  protected removePrefix(row: PrefixRow): void {
    if (this.store.api) { this.store.removePrefix(row, () => this.toast.show(`Prefix ${row.prefix} removed`)); return; }
    this.prefixes.update((list) => list.filter((p) => p !== row));
    this.toast.show(`Prefix ${row.prefix} removed`);
  }

  // Issued Numbers (api mode)
  protected readonly issuedQuery = signal('');
  protected readonly issuedStatus = signal('');
  protected readonly voiding = signal<string | null>(null);
  protected readonly voidReason = signal('');
  protected readonly issuedWhen = (iso: string | null): string => (iso ? dateTimeLabel(new Date(iso)) : '—');
  protected readIssued(): void {
    this.store.loadIssued({ search: this.issuedQuery().trim(), status: this.issuedStatus() });
  }
  /** The Issued Numbers tab reads its list each time it is opened */
  ngOnChanges(): void {
    if (this.tab === 'issued' && this.store.api) this.readIssued();
  }
  protected confirmVoid(id: string): void {
    const reason = this.voidReason().trim();
    if (!reason) { this.toast.show('Give the reason for voiding the number'); return; }
    this.store.voidNumber(id, reason, () => { this.voiding.set(null); this.voidReason.set(''); this.toast.show('Number voided'); this.readIssued(); });
  }

  // Reset & Audit
  protected readonly audit = this.store.api ? this.store.audit : signal(NUMBERING_AUDIT);
  protected readonly auditQuery = signal('');
  protected readonly filteredAudit = computed(() => {
    const q = this.auditQuery().trim().toLowerCase();
    return this.audit().filter((a) => !q || `${a.user} ${a.action} ${a.target} ${a.detail}`.toLowerCase().includes(q));
  });
  protected exportAudit(): void {
    downloadCsv('numbering-audit-log', ['When', 'User', 'Action', 'Target', 'Detail'], this.filteredAudit().map((a) => [a.when, a.user, a.action, a.target, a.detail]));
  }

  // Settings
  protected readonly settings = signal<NumberingSettings>({ ...this.store.settings() });
  protected setSetting<K extends keyof NumberingSettings>(key: K, value: NumberingSettings[K]): void {
    this.settings.update((s) => ({ ...s, [key]: value }));
  }
  protected saveSettings(): void {
    const t = Number(this.settings().threshold);
    if (!(t >= 1 && t <= 100)) { this.toast.show('Threshold must be between 1 and 100'); return; }
    if (this.store.api) { this.store.saveSettings(this.settings(), () => this.toast.show('Numbering settings saved')); return; }
    this.toast.show('Numbering settings saved');
  }
  protected cancelSettings(): void {
    this.settings.set({ ...this.store.settings() });
  }
}

/** Real numbers are at stake in api mode: resetting gives out numbers records already have */
export function confirmReset(what: string): boolean {
  return window.confirm(`Reset ${what}?\n\nNumbering starts again from the rule's starting number, so numbers already given in this period will be given again to new records.`);
}
