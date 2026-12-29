import { Directive, EventEmitter, Input, OnChanges, Output, inject } from '@angular/core';
import { CodeStore } from '../shared/code-store';
import { nowStamp } from '../people/people.data';
import { StepOf, errorsOnStep } from '../shared/step-validation';
import { MdmExtras } from './mdm-extras';

/**
 * Add/edit drawer behaviour shared by the Maintenance masters: copy the record in, check the
 * required name and code, stamp dates and emit. Subclasses add their own fields and checks.
 */
@Directive()
export abstract class MasterForm<T extends { code: string; name: string; createdOn: string; updatedOn: string }, Tab extends string> implements OnChanges {
  // 'edit' changes `record`; 'add' creates a new one, pre-filled from it if given (Duplicate)
  @Input() mode: 'add' | 'edit' = 'add';
  @Input() record: T | null = null;
  @Output() saved = new EventEmitter<{ record: T; originalCode: string | null; originalName: string | null }>();
  @Output() cancelled = new EventEmitter<void>();

  abstract readonly tabs: { id: Tab; label: string }[];
  tab!: Tab;
  form!: T;
  errors: Record<string, string> = {};
  protected original: T | null = null;
  protected readonly extras = inject(MdmExtras);
  /** Resource whose GET next-code fills an empty code on Add; null where the server has no next-code. */
  protected readonly nextCodeResource: string | null = null;
  /** The code last filled in from next-code, so a change that alters the series can replace it. */
  protected autoCode: string | null = null;

  protected abstract store: CodeStore<T>;
  protected abstract blank(): T;
  /** Extra checks; return the error messages keyed by field, with the tab each one is on. */
  protected abstract validate(f: T): { errors: Record<string, string>; tab?: Tab };
  /** Clean-up before saving (trimming, dropping empty rows). */
  protected tidy(f: T): T {
    return f;
  }
  /** Query for next-code (e.g. the priority/severity type). */
  protected nextCodeQuery(_f: T): Record<string, string> {
    return {};
  }

  ngOnChanges(): void {
    this.original = this.mode === 'edit' ? this.record : null;
    this.form = this.record ? structuredClone(this.record) : this.blank();
    this.errors = {};
    this.tab = this.tabs[0].id;
    if (!this.isEdit && !this.form.code) this.fillNextCode();
  }

  /** Asks the server for the next free code and puts it in the form, unless the user has typed one meanwhile. */
  protected fillNextCode(): void {
    if (!this.nextCodeResource) return;
    const form = this.form;
    this.extras.nextCode(this.nextCodeResource, this.nextCodeQuery(form)).subscribe({
      next: (code) => {
        if (this.form === form && !form.code && code) form.code = this.autoCode = code;
      },
      // Without it the code field just stays empty for the user to fill in
      error: () => undefined
    });
  }

  get isEdit(): boolean {
    return this.original !== null;
  }

  // Overridden where names only need to be unique within a group
  protected nameTaken(f: T): boolean {
    return this.store.isNameTaken(f.name, this.original?.code ?? null);
  }

  /** True on the final tab, where the primary button saves instead of advancing. */
  get isLastTab(): boolean {
    return this.tab === this.tabs[this.tabs.length - 1].id;
  }

  /** Move to the next tab. */
  next(): void {
    const i = this.tabs.findIndex((t) => t.id === this.tab);
    if (i < this.tabs.length - 1) this.tab = this.tabs[i + 1].id;
  }

  submit(): void {
    const f = this.form;
    const errors: Record<string, string> = {};
    if (!f.name.trim()) errors['name'] = 'Enter a name.';
    else if (this.nameTaken(f)) errors['name'] = `${f.name.trim()} already exists.`;
    if (!f.code.trim()) errors['code'] = 'Enter a code.';
    else if (this.store.isCodeTaken(f.code, this.original?.code ?? null)) errors['code'] = `${f.code.trim()} is already used.`;
    const extra = this.validate(f);
    const first = this.tabs[0].id;
    // Name and code are on the first step; the subclass says which step its own checks belong to
    const stepOf: StepOf = (key) => (key in errors ? first : (extra.tab ?? first));
    const all = { ...errors, ...extra.errors };

    // Next: the mandatory fields of this step must be valid first
    if (!this.isLastTab) {
      this.errors = errorsOnStep(all, this.tab, stepOf, first);
      if (!Object.keys(this.errors).length) this.next();
      return;
    }

    this.errors = all;
    if (Object.keys(errors).length) {
      this.tab = first;
      return;
    }
    if (Object.keys(extra.errors).length) {
      this.tab = extra.tab ?? first;
      return;
    }

    const stamp = nowStamp();
    this.saved.emit({
      record: this.tidy({ ...f, name: f.name.trim(), code: f.code.trim().toUpperCase(), createdOn: this.original?.createdOn ?? stamp, updatedOn: stamp }),
      originalCode: this.original?.code ?? null,
      originalName: this.original?.name ?? null
    });
  }
}
