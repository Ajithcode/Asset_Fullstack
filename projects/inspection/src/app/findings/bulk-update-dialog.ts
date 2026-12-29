import { Component, OnInit, computed, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideAngularModule, X } from 'lucide-angular';
import { FindingBulkUpdate, FindingScreenApi, InspectionApi, apiErrorMessage, bulkMessage } from '../shared/inspection-api';

/** POST /api/inspection-findings/bulk-update for the checked findings; empty fields are left unchanged. */
@Component({
  selector: 'app-insp-bulk-update-dialog',
  imports: [FormsModule, LucideAngularModule],
  template: `
    <div class="backdrop" (click)="closed.emit()"></div>
    <aside class="drawer" role="dialog" aria-label="Bulk update findings">
      <div class="drawer-head">
        <h2 class="grow">Bulk Update ({{ ids().length }} finding{{ ids().length === 1 ? '' : 's' }})</h2>
        <button type="button" class="icon-btn" aria-label="Close" (click)="closed.emit()"><lucide-icon [img]="icons.X" [size]="18"></lucide-icon></button>
      </div>
      <div class="drawer-body">
        @if (error()) { <div class="alert">{{ error() }}</div> }
        <p class="muted">Only the fields you fill in are changed. Findings close through verification, not here.</p>
        <div class="form-grid">
          <label class="field"><span class="field-label">Status</span>
            <select class="control" [(ngModel)]="form.status">
              <option value="">Keep</option>
              @for (s of statuses(); track s) { <option [value]="s">{{ s }}</option> }
            </select></label>
          <label class="field"><span class="field-label">Priority</span>
            <select class="control" [(ngModel)]="form.priority">
              <option value="">Keep</option>
              @for (p of priorities(); track p) { <option [value]="p">{{ p }}</option> }
            </select></label>
          <label class="field"><span class="field-label">Owner</span>
            <select class="control" [(ngModel)]="form.owner">
              <option value="">Keep</option>
              @for (p of owners(); track p) { <option [value]="p">{{ p }}</option> }
            </select></label>
          <label class="field"><span class="field-label">Action assigned to</span>
            <select class="control" [(ngModel)]="form.assignedTo">
              <option value="">Keep</option>
              @for (p of assignees(); track p) { <option [value]="p">{{ p }}</option> }
            </select></label>
          <label class="field"><span class="field-label">Due date</span><input class="control" type="date" [(ngModel)]="form.dueDate" /></label>
          <label class="field"><span class="field-label">Action target date</span><input class="control" type="date" [(ngModel)]="form.actionTargetDate" /></label>
        </div>
      </div>
      <div class="drawer-foot">
        <button type="button" class="btn btn-outline" (click)="closed.emit()">Cancel</button>
        <button type="button" class="btn btn-primary" [disabled]="saving() || !ids().length" (click)="apply()">{{ saving() ? 'Updating...' : 'Apply' }}</button>
      </div>
    </aside>
  `,
  styleUrls: ['../shared/insp-page.css']
})
export class BulkUpdateDialog implements OnInit {
  private readonly screen = inject(FindingScreenApi);
  private readonly api = inject(InspectionApi);
  readonly ids = input.required<string[]>();
  readonly done = output<string>();
  readonly closed = output<void>();

  readonly icons = { X };
  readonly saving = signal(false);
  readonly error = signal<string | null>(null);
  form = { status: '', priority: '', owner: '', assignedTo: '', dueDate: '', actionTargetDate: '' };

  private readonly opts = this.screen.options;
  readonly statuses = computed(() => (this.opts()?.statuses ?? ['Open', 'In Progress', 'Pending Verification']).filter((s) => s !== 'Closed'));
  readonly priorities = computed(() => this.opts()?.priorities ?? ['Critical', 'High', 'Medium', 'Low']);
  readonly owners = computed(() => this.opts()?.owners ?? []);
  readonly assignees = computed(() => this.opts()?.assignees ?? []);

  ngOnInit(): void {
    this.screen.loadOptions();
  }

  apply(): void {
    const body: FindingBulkUpdate = { ids: this.ids() };
    for (const [k, v] of Object.entries(this.form)) if (v) (body as unknown as Record<string, string>)[k] = v;
    if (Object.keys(body).length === 1) return this.error.set('Choose at least one field to change.');
    this.saving.set(true);
    this.error.set(null);
    this.screen.bulkUpdate(body).subscribe({
      next: (rows) => {
        this.saving.set(false);
        this.done.emit(bulkMessage(rows, 'updated', (id) => this.api.findings.byId(id)?.findingCode ?? id));
      },
      error: (e) => {
        this.saving.set(false);
        this.error.set(apiErrorMessage(e));
      }
    });
  }
}
