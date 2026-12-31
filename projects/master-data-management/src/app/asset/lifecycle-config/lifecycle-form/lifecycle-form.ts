import { Component, EventEmitter, Input, OnChanges, Output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideAngularModule, X } from 'lucide-angular';
import { LIFECYCLE_FIELD_OPTIONS, LifecycleStage } from 'shared-ui';
import { LIFECYCLE_API_ACTIONS } from '../lifecycle-api.service';
import { HEX_COLOR } from '../../level-icons';

export type LifecycleFormTab = 'basic' | 'transitions' | 'rules';
type FieldKey = 'code' | 'name' | 'sequence' | 'color' | 'next' | 'previous' | 'approvalWorkflow';

const TAB_OF: Record<FieldKey, LifecycleFormTab> = {
  code: 'basic',
  name: 'basic',
  sequence: 'basic',
  color: 'basic',
  next: 'transitions',
  previous: 'transitions',
  approvalWorkflow: 'rules'
};

const CODE_PATTERN = /^[A-Z0-9_]+$/;

export interface LifecycleFormResult {
  stage: LifecycleStage;
  originalCode: string | null;
  /** Codes of the stages that may move into this one. */
  previous: string[];
}

function blankStage(sequence: number): LifecycleStage {
  return {
    code: '',
    name: '',
    description: '',
    sequence,
    categories: [],
    next: [],
    mandatoryFields: [],
    approvalRequired: false,
    approvalWorkflow: '',
    requiredDocuments: [],
    automaticActions: [],
    color: '#64748B',
    status: 'Active',
    terminal: false
  };
}

/** Right-hand "Add / Edit Lifecycle Stage" panel. Emits the finished stage; the page saves it. */
@Component({
  selector: 'app-lifecycle-form',
  imports: [FormsModule, LucideAngularModule],
  templateUrl: './lifecycle-form.html',
  styleUrls: [
    '../../../shared/styles/mdm-drawer.css',
    '../../../shared/styles/mdm-drawer-extras.css',
    '../../level-form.css',
    './lifecycle-form.css',
    '../../../shared/styles/mdm-purple-theme.css'
  ]
})
export class LifecycleForm implements OnChanges {
  @Input() stage: LifecycleStage | null = null;
  /** Every configured stage (for uniqueness checks and the transition lists). */
  @Input() stages: LifecycleStage[] = [];
  @Output() saved = new EventEmitter<LifecycleFormResult>();
  @Output() cancelled = new EventEmitter<void>();

  readonly icons = { X };
  /** Automatic actions the API stores. */
  readonly actionOptions = LIFECYCLE_API_ACTIONS;
  readonly tabs: { id: LifecycleFormTab; label: string }[] = [
    { id: 'basic', label: 'Basic Information' },
    { id: 'transitions', label: 'Transitions' },
    { id: 'rules', label: 'Rules & Actions' }
  ];

  tab: LifecycleFormTab = 'basic';
  form: LifecycleStage = blankStage(1);
  previous: string[] = [];
  docDraft = '';
  errors: Partial<Record<FieldKey, string>> = {};
  private original: LifecycleStage | null = null;

  ngOnChanges(): void {
    this.original = this.stage;
    const nextSeq = Math.max(0, ...this.stages.map((s) => s.sequence)) + 1;
    this.form = this.stage ? structuredClone(this.stage) : blankStage(nextSeq);
    this.form.terminal = !!this.form.terminal;
    this.previous = this.stage ? this.stages.filter((s) => s.code !== this.stage!.code && s.next.includes(this.stage!.code)).map((s) => s.code) : [];
    this.docDraft = '';
    this.errors = {};
    this.tab = 'basic';
  }

  /** The standard fields plus any field the saved stages already require, so none is dropped on save. */
  get fieldOptions(): string[] {
    return [...new Set<string>([...LIFECYCLE_FIELD_OPTIONS, ...this.stages.flatMap((s) => s.mandatoryFields), ...this.form.mandatoryFields])];
  }

  /** Approver roles already used by the saved stages, offered as suggestions. */
  get workflowTemplates(): string[] {
    const roles = this.stages.flatMap((s) => s.approvalWorkflow.split(',').map((r) => r.trim())).filter(Boolean);
    return [...new Set(roles)].sort((a, b) => a.localeCompare(b));
  }

  get isEdit(): boolean {
    return this.original !== null;
  }

  get pickerColor(): string {
    return HEX_COLOR.test(this.form.color) ? this.form.color.toLowerCase() : '#000000';
  }

  /** Every other stage, for the previous / next lists. */
  get others(): LifecycleStage[] {
    return this.stages.filter((s) => s.code !== this.original?.code);
  }

  has(list: string[], value: string): boolean {
    return list.includes(value);
  }

  toggle(key: 'categories' | 'next' | 'mandatoryFields' | 'automaticActions', value: string): void {
    const current = this.form[key];
    this.form[key] = current.includes(value) ? current.filter((v) => v !== value) : [...current, value];
  }

  togglePrevious(code: string): void {
    this.previous = this.previous.includes(code) ? this.previous.filter((c) => c !== code) : [...this.previous, code];
  }

  onTerminalChange(terminal: boolean): void {
    this.form.terminal = terminal;
    if (terminal) this.form.next = [];
  }

  addDocument(event?: Event): void {
    event?.preventDefault();
    const doc = this.docDraft.trim();
    if (doc && !this.form.requiredDocuments.some((d) => d.toLowerCase() === doc.toLowerCase())) {
      this.form.requiredDocuments = [...this.form.requiredDocuments, doc];
    }
    this.docDraft = '';
  }

  removeDocument(doc: string): void {
    this.form.requiredDocuments = this.form.requiredDocuments.filter((d) => d !== doc);
  }

  get isLastTab(): boolean {
    return this.tab === this.tabs[this.tabs.length - 1].id;
  }

  next(): void {
    const i = this.tabs.findIndex((t) => t.id === this.tab);
    if (i < this.tabs.length - 1) this.tab = this.tabs[i + 1].id;
  }

  submit(): void {
    if (!this.isLastTab) {
      this.next();
      return;
    }
    const f = this.form;
    const code = f.code.trim().toUpperCase();
    const others = this.others;
    const errors: Partial<Record<FieldKey, string>> = {};
    if (!code) errors.code = 'Enter a stage code.';
    else if (!CODE_PATTERN.test(code)) errors.code = 'Use uppercase letters, digits and underscores only.';
    else if (others.some((s) => s.code === code)) errors.code = `${code} is already used.`;
    if (!f.name.trim()) errors.name = 'Enter a stage name.';
    const seq = Number(f.sequence);
    if (!Number.isInteger(seq) || seq < 1) errors.sequence = 'Enter a whole number of 1 or more.';
    else {
      const clash = others.find((s) => s.sequence === seq);
      if (clash) errors.sequence = `Sequence ${seq} is used by ${clash.name}.`;
    }
    if (!HEX_COLOR.test(f.color.trim())) errors.color = 'Enter a colour like #16A34A.';
    if (f.next.includes(code) || (this.original && f.next.includes(this.original.code))) errors.next = 'A stage cannot list itself as a next stage.';
    else if (f.terminal && f.next.length) errors.next = 'A terminal stage has no next stages.';
    const terminalPrev = this.previous.map((c) => others.find((s) => s.code === c)).find((s) => s?.terminal);
    if (terminalPrev) errors.previous = `${terminalPrev.name} is terminal and cannot move to another stage.`;
    if (f.approvalRequired && !f.approvalWorkflow.trim()) errors.approvalWorkflow = 'Enter at least one approver role.';
    if (!f.terminal && !f.next.length) errors.next = 'Pick at least one next stage, or mark the stage as terminal.';
    this.errors = errors;

    const keys = Object.keys(errors) as FieldKey[];
    if (keys.length) {
      this.tab = this.tabs.find((t) => keys.some((k) => TAB_OF[k] === t.id))!.id;
      return;
    }

    const known = new Set(this.stages.map((s) => s.code));
    this.saved.emit({
      stage: {
        ...f,
        code,
        name: f.name.trim(),
        description: f.description.trim(),
        sequence: seq,
        color: f.color.trim().toUpperCase(),
        next: f.terminal ? [] : f.next.filter((c) => known.has(c)),
        approvalWorkflow: f.approvalRequired ? f.approvalWorkflow.trim() : '',
        terminal: f.terminal || undefined
      },
      originalCode: this.original?.code ?? null,
      previous: this.previous
    });
  }
}
