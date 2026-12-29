import { Component, EventEmitter, Input, Output, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideAngularModule, X } from 'lucide-angular';
import { ContractDto, ContractsApi, contractsError } from '../contracts.api';

/** POST /api/asset-contracts/{id}/terminate: reason required (at most 500 characters), date optional (default now). */
@Component({
  selector: 'app-terminate-dialog',
  standalone: true,
  imports: [FormsModule, LucideAngularModule],
  template: `
    <div class="cf-backdrop" (click)="closed.emit()"></div>
    <div class="cf small" role="dialog" aria-modal="true" aria-label="Terminate contract">
      <header class="cf-head"><h2>Terminate {{ contract.contractNumber }}</h2>
        <button class="cf-x" (click)="closed.emit()" aria-label="Close"><lucide-icon [img]="X" [size]="18" /></button></header>
      <div class="cf-body">
        @if (error()) { <div class="cf-err">{{ error() }}</div> }
        <p class="muted" style="margin-top:0">Terminating ends the contract now and reports it to the ERP. A terminated contract cannot be changed.</p>
        <div class="cf-grid">
          <label class="wide">Reason * <textarea rows="3" maxlength="500" [(ngModel)]="reason"></textarea>
            @if (reasonError()) { <small class="bad">{{ reasonError() }}</small> }</label>
          <label>Terminated On <input type="date" [(ngModel)]="date" /><small class="muted">Empty: today.</small></label>
        </div>
      </div>
      <footer class="cf-foot">
        <button class="btn" (click)="closed.emit()" [disabled]="saving()">Cancel</button>
        <button class="btn primary" (click)="submit()" [disabled]="saving()">{{ saving() ? 'Terminating…' : 'Terminate Contract' }}</button>
      </footer>
    </div>`,
  styleUrls: ['./contract-form.css']
})
export class TerminateDialog {
  private readonly api = inject(ContractsApi);
  @Input({ required: true }) contract!: ContractDto;
  @Output() done = new EventEmitter<ContractDto>();
  @Output() closed = new EventEmitter<void>();
  readonly X = X;
  reason = '';
  date = '';
  saving = signal(false);
  error = signal('');
  reasonError = signal('');

  submit(): void {
    const reason = this.reason.trim();
    if (!reason || reason.length > 500) { this.reasonError.set('Give the reason (at most 500 characters).'); return; }
    this.reasonError.set('');
    this.saving.set(true);
    this.api.terminate(this.contract.id, reason, this.date || null).subscribe({
      next: (c) => { this.saving.set(false); this.done.emit(c); },
      error: (err) => { this.saving.set(false); this.error.set(contractsError(err, 'The contract could not be terminated.')); }
    });
  }
}
