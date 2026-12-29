import { Component, OnInit, computed, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideAngularModule, Pencil, Plus, Trash2, X } from 'lucide-angular';
import { InspectionApi, ResourceStore, apiErrorMessage } from '../shared/inspection-api';
import { InspectionAudit } from '../shared/inspection.models';

export interface MasterField {
  key: string;
  label: string;
  type?: 'text' | 'number' | 'textarea' | 'bool' | 'select';
  options?: string[];
  required?: boolean;
  /** Shown as a table column. */
  column?: boolean;
}

/** One lookup master (severities, defects, failure reasons) edited in the dialog. */
export interface MasterDef {
  label: string;
  store: ResourceStore<InspectionAudit>;
  codeKey: string;
  fields: MasterField[];
}

type Row = InspectionAudit & Record<string, unknown>;

/** Side drawer listing one or more lookup masters with add / edit / delete (Settings on the Findings pages). */
@Component({
  selector: 'app-insp-master-dialog',
  imports: [FormsModule, LucideAngularModule],
  template: `
    <div class="backdrop" (click)="closed.emit()"></div>
    <aside class="drawer md" role="dialog" [attr.aria-label]="heading()">
      <div class="drawer-head">
        <h2 class="grow">{{ heading() }}</h2>
        <button type="button" class="icon-btn" aria-label="Close" (click)="closed.emit()"><lucide-icon [img]="icons.X" [size]="18"></lucide-icon></button>
      </div>
      @if (masters().length > 1) {
        <div class="tabs md-tabs">
          @for (m of masters(); track m.label; let i = $index) {
            <button type="button" [class.is-active]="active() === i" (click)="pick(i)">{{ m.label }} ({{ m.store.count() }})</button>
          }
        </div>
      }
      <div class="drawer-body">
        @if (error()) { <div class="alert">{{ error() }}</div> }
        @if (def().store.error(); as err) { <div class="alert">{{ err }}</div> }
        @if (editing()) {
          <div class="form-grid">
            @for (f of def().fields; track f.key) {
              @switch (f.type) {
                @case ('textarea') {
                  <label class="field span-2"><span class="field-label">{{ f.label }}@if (f.required) { <span class="req">*</span> }</span>
                    <textarea class="control" rows="2" [(ngModel)]="form[f.key]"></textarea></label>
                }
                @case ('number') {
                  <label class="field"><span class="field-label">{{ f.label }}</span><input class="control" type="number" [(ngModel)]="form[f.key]" /></label>
                }
                @case ('bool') {
                  <label class="field md-check"><input type="checkbox" [(ngModel)]="form[f.key]" /><span>{{ f.label }}</span></label>
                }
                @case ('select') {
                  <label class="field"><span class="field-label">{{ f.label }}</span>
                    <select class="control" [(ngModel)]="form[f.key]">
                      <option value="">—</option>
                      @for (o of f.options ?? []; track o) { <option [value]="o">{{ o }}</option> }
                    </select></label>
                }
                @default {
                  <label class="field"><span class="field-label">{{ f.label }}@if (f.required) { <span class="req">*</span> }</span>
                    <input class="control" [(ngModel)]="form[f.key]" /></label>
                }
              }
            }
          </div>
          <div class="md-row">
            <button type="button" class="btn btn-outline btn-sm" (click)="editing.set(false)">Cancel</button>
            <button type="button" class="btn btn-primary btn-sm" [disabled]="saving()" (click)="save()">{{ saving() ? 'Saving...' : form['id'] ? 'Update' : 'Add' }}</button>
          </div>
        } @else {
          <div class="md-row">
            <button type="button" class="btn btn-primary btn-sm" (click)="startNew()"><lucide-icon [img]="icons.Plus" [size]="15"></lucide-icon>Add {{ def().label }}</button>
          </div>
        }
        <div class="table-wrap md-table">
          <table class="table">
            <thead>
              <tr>
                <th>Code</th>
                @for (c of columns(); track c.key) { <th>{{ c.label }}</th> }
                <th></th>
              </tr>
            </thead>
            <tbody>
              @for (r of rows(); track r.id) {
                <tr (click)="edit(r)">
                  <td class="code nowrap">{{ r[def().codeKey] }}</td>
                  @for (c of columns(); track c.key) { <td>{{ cell(r, c) }}</td> }
                  <td class="nowrap" (click)="$event.stopPropagation()">
                    <button type="button" class="icon-btn" aria-label="Edit" (click)="edit(r)"><lucide-icon [img]="icons.Pencil" [size]="15"></lucide-icon></button>
                    @if (confirmId() === r.id) {
                      <button type="button" class="btn btn-outline btn-sm" (click)="confirmId.set(null)">Keep</button>
                      <button type="button" class="btn btn-primary btn-sm" (click)="remove(r)">Delete</button>
                    } @else {
                      <button type="button" class="icon-btn" aria-label="Delete" (click)="confirmId.set(r.id)"><lucide-icon [img]="icons.Trash2" [size]="15"></lucide-icon></button>
                    }
                  </td>
                </tr>
              }
            </tbody>
          </table>
          @if (def().store.loading()) { <div class="empty">Loading...</div> } @else if (!rows().length) { <div class="empty">No {{ def().label.toLowerCase() }} records yet.</div> }
        </div>
      </div>
    </aside>
  `,
  styles: [
    `.drawer.md { width: min(760px, 100vw); }
     .md-tabs { padding: 0 20px; }
     .md-row { display: flex; justify-content: flex-end; gap: 8px; }
     .md-check { flex-direction: row; align-items: center; gap: 8px; }
     .md-table { padding: 0; }`
  ],
  styleUrls: ['../shared/insp-page.css']
})
export class MasterDialog implements OnInit {
  readonly heading = input('Settings');
  readonly masters = input.required<MasterDef[]>();
  readonly notify = output<string>();
  readonly closed = output<void>();

  readonly icons = { Pencil, Plus, Trash2, X };
  readonly active = signal(0);
  readonly saving = signal(false);
  readonly error = signal<string | null>(null);
  readonly confirmId = signal<string | null>(null);
  readonly editing = signal(false);
  form: Record<string, unknown> = {};

  readonly def = computed(() => this.masters()[this.active()] ?? this.masters()[0]!);
  readonly columns = computed(() => this.def().fields.filter((f) => f.column));
  readonly rows = computed(() => this.def().store.items() as Row[]);

  ngOnInit(): void {
    this.masters().forEach((m) => m.store.load());
  }

  pick(i: number): void {
    this.active.set(i);
    this.editing.set(false);
    this.error.set(null);
    this.confirmId.set(null);
  }

  cell(r: Row, f: MasterField): string {
    const v = r[f.key];
    if (f.type === 'bool') return v ? 'Yes' : 'No';
    return v === null || v === undefined || v === '' ? '—' : String(v);
  }

  startNew(): void {
    const blank: Record<string, unknown> = {};
    for (const f of this.def().fields) blank[f.key] = f.type === 'bool' ? f.key === 'isActive' : f.type === 'number' ? 0 : '';
    this.form = blank;
    this.editing.set(true);
    this.error.set(null);
  }

  edit(r: Row): void {
    this.form = { ...r };
    this.editing.set(true);
    this.error.set(null);
  }

  save(): void {
    const form = this.form;
    const missing = this.def().fields.find((f) => f.required && !String(form[f.key] ?? '').trim());
    if (missing) return this.error.set(`${missing.label} is required.`);
    const record: Record<string, unknown> = { ...form };
    for (const f of this.def().fields) if (f.type === 'number') record[f.key] = Number(record[f.key]) || 0;
    this.saving.set(true);
    this.error.set(null);
    this.def()
      .store.save(record as Partial<InspectionAudit>)
      .subscribe({
        next: (saved) => {
          this.saving.set(false);
          this.editing.set(false);
          this.notify.emit(`${this.def().label} ${String((saved as Row)[this.def().codeKey] ?? '')} saved.`);
        },
        error: (e) => {
          this.saving.set(false);
          this.error.set(apiErrorMessage(e));
        }
      });
  }

  remove(r: Row): void {
    this.confirmId.set(null);
    this.def()
      .store.remove(r.id)
      .subscribe({
        next: () => {
          if (this.form['id'] === r.id) this.editing.set(false);
          this.notify.emit(`${this.def().label} ${String(r[this.def().codeKey] ?? '')} deleted.`);
        },
        error: (e) => this.error.set(apiErrorMessage(e))
      });
  }
}

const SEVERITY_WORDS = ['Critical', 'High', 'Medium', 'Low'];

/** /api/severities, edited from Findings › Severity Settings. */
export function severityMasters(api: InspectionApi): MasterDef[] {
  return [
    {
      label: 'Severity',
      store: api.severities as unknown as ResourceStore<InspectionAudit>,
      codeKey: 'severityCode',
      fields: [
        { key: 'severityName', label: 'Severity name', required: true, column: true },
        { key: 'score', label: 'Score', type: 'number', column: true },
        { key: 'colourIndicator', label: 'Colour indicator', column: true },
        { key: 'resolutionSla', label: 'Resolution SLA', column: true },
        { key: 'escalationLevel', label: 'Escalation level' },
        { key: 'isActive', label: 'Active', type: 'bool', column: true }
      ]
    }
  ];
}

/** /api/defects and /api/failure-reasons, edited from Findings › Defects Settings. */
export function defectMasters(api: InspectionApi): MasterDef[] {
  return [
    {
      label: 'Defect',
      store: api.defects as unknown as ResourceStore<InspectionAudit>,
      codeKey: 'defectCode',
      fields: [
        { key: 'defectName', label: 'Defect name', required: true, column: true },
        { key: 'defectCategory', label: 'Category', column: true },
        { key: 'severity', label: 'Severity', type: 'select', options: SEVERITY_WORDS, column: true },
        { key: 'riskRating', label: 'Risk rating' },
        { key: 'defaultResolutionPeriod', label: 'Default resolution period', column: true },
        { key: 'isActive', label: 'Active', type: 'bool', column: true },
        { key: 'description', label: 'Description', type: 'textarea' },
        { key: 'recommendedCorrectiveAction', label: 'Recommended corrective action', type: 'textarea' }
      ]
    },
    {
      label: 'Failure Reason',
      store: api.failureReasons as unknown as ResourceStore<InspectionAudit>,
      codeKey: 'failureReasonCode',
      fields: [
        { key: 'failureReasonName', label: 'Failure reason', required: true, column: true },
        { key: 'failureCategory', label: 'Category', column: true },
        { key: 'severity', label: 'Severity', type: 'select', options: SEVERITY_WORDS, column: true },
        { key: 'defaultResponsibleTeam', label: 'Default responsible team', column: true },
        { key: 'isCorrectiveActionRequired', label: 'Corrective action required', type: 'bool' },
        { key: 'isEscalationRequired', label: 'Escalation required', type: 'bool' },
        { key: 'isActive', label: 'Active', type: 'bool', column: true }
      ]
    }
  ];
}
