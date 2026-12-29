import { Component, EventEmitter, Output, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Lock, LucideAngularModule } from 'lucide-angular';
import { apiMessage } from '../shared/analytics-api.service';
import { LIVE } from '../shared/analytics-common';
import { ConnectionType } from './data-export-api.model';
import { ConnectionForm, DataExportService } from './data-export-api.service';

export const AUTH_METHODS = ['OAuth 2.0 (client credentials)', 'API key', 'Basic', 'Key pair', 'Service principal', 'Personal access token'];

/**
 * Add API Connection. The secret field is write-only: demo mode checks that it is there and drops it. In api mode it is optional
 * and never leaves the browser, because the service stores no secrets.
 */
@Component({
  standalone: true,
  selector: 'dx-connection-dialog',
  imports: [FormsModule, LucideAngularModule],
  styleUrls: ['../shared/analytics-page.css', './data-export-api.css'],
  template: `
    <div class="overlay" (click)="cancel()">
      <form class="dialog" role="dialog" aria-modal="true" aria-labelledby="dx-con-title" (click)="$event.stopPropagation()" (ngSubmit)="save()" autocomplete="off">
        <h2 id="dx-con-title">Add API Connection</h2>
        <p class="muted">Connect a reporting or analytics system that receives Asset360 data feeds.</p>
        <div class="dx-form-grid">
          <div class="field" [class.invalid]="submitted && nameError">
            <label for="dx-con-name">Connection name <span class="req">*</span></label>
            <input id="dx-con-name" name="name" [(ngModel)]="form.name" maxlength="60" />
            @if (submitted && nameError) {
              <small>{{ nameError }}</small>
            }
          </div>
          <div class="field" [class.invalid]="submitted && !form.type">
            <label for="dx-con-type">Type</label>
            <select id="dx-con-type" name="type" [(ngModel)]="form.type">
              <option value="" disabled>Select Type</option>
              @for (t of types; track t) {
                <option [value]="t">{{ t }}</option>
              }
            </select>
            @if (submitted && !form.type) {
              <small>Choose a type.</small>
            }
          </div>
        </div>
        <div class="field" [class.invalid]="submitted && urlError">
          <label for="dx-con-url">Base URL <span class="req">*</span></label>
          <input id="dx-con-url" name="baseUrl" [(ngModel)]="form.baseUrl" placeholder="https://api.example.com/v1" inputmode="url" />
          <small>{{ submitted && urlError ? urlError : 'Must use HTTPS. Do not put keys or tokens in the URL.' }}</small>
        </div>
        <div class="dx-form-grid">
          <div class="field" [class.invalid]="submitted && !form.auth">
            <label for="dx-con-auth">Authentication</label>
            <select id="dx-con-auth" name="auth" [(ngModel)]="form.auth">
              <option value="" disabled>Select Authentication</option>
              @for (a of authMethods; track a) {
                <option [value]="a">{{ a }}</option>
              }
            </select>
            @if (submitted && !form.auth) {
              <small>Choose an authentication method.</small>
            }
          </div>
          <div class="field">
            <label for="dx-con-client">Client ID / user <span class="muted">(optional)</span></label>
            <input id="dx-con-client" name="clientId" [(ngModel)]="form.clientId" maxlength="120" />
          </div>
        </div>
        <div class="field" [class.invalid]="submitted && secretError">
          <label for="dx-con-secret">{{ secretLabel }} @if (demo) { <span class="req">*</span> } @else { <span class="muted">(optional)</span> }</label>
          <input id="dx-con-secret" name="secret" type="password" [(ngModel)]="form.secret" autocomplete="new-password" />
          <small>
            <lucide-icon [img]="icons.Lock" [size]="11"></lucide-icon>
            {{ submitted && secretError ? secretError : secretNote }}
          </small>
        </div>
        @if (demo) {
          <p class="muted dx-small">DEMO MODE: the connection is simulated and the secret is discarded after saving.</p>
        }
        @if (failed) {
          <p class="dx-error">{{ failed }}</p>
        }
        <div class="dialog__actions">
          <button type="button" class="btn" (click)="cancel()">Cancel</button>
          <button type="submit" class="btn btn--primary">Add connection</button>
        </div>
      </form>
    </div>
  `
})
export class ConnectionDialog {
  private readonly service = inject(DataExportService);
  @Output() saved = new EventEmitter<string>();
  @Output() closed = new EventEmitter<void>();

  readonly icons = { Lock };
  readonly types: ConnectionType[] = ['REST', 'OData', 'JDBC'];
  readonly authMethods = AUTH_METHODS;
  form: Omit<ConnectionForm, 'type'> & { type: ConnectionType | '' } = { name: '', type: '', baseUrl: 'https://', auth: '', clientId: '', secret: '' };
  submitted = false;
  readonly demo = !LIVE;
  readonly secretNote = LIVE ? 'Not needed: connections are checked without signing in, and secrets are not saved.' : 'Stored in the secrets vault and never shown again.';
  /** Why saving failed */
  failed = '';
  private saving = false;

  get secretLabel(): string {
    if (this.form.auth === 'Basic') return 'Password';
    if (this.form.auth === 'Key pair') return 'Private key';
    if (this.form.auth === 'API key' || this.form.auth === 'Personal access token') return 'Token';
    return 'Client secret';
  }

  get nameError(): string {
    const n = this.form.name.trim();
    if (!n) return 'Enter a connection name.';
    if (this.service.connectionNameTaken(n)) return 'A connection with this name already exists.';
    return '';
  }

  get urlError(): string {
    const raw = this.form.baseUrl.trim();
    let url: URL;
    try {
      url = new URL(raw);
    } catch {
      return 'Enter a valid URL.';
    }
    if (url.protocol !== 'https:') return 'Only https:// endpoints are allowed.';
    if (!url.hostname.includes('.')) return 'Enter a full host name.';
    if (url.username || url.password || url.search) return 'Remove credentials and query parameters from the URL.';
    return '';
  }

  get secretError(): string {
    if (LIVE) return '';
    return this.form.secret.length < 8 ? 'Enter the secret (at least 8 characters).' : '';
  }

  save(): void {
    this.submitted = true;
    if (this.nameError || !this.form.type || this.urlError || !this.form.auth || this.secretError) return;
    if (LIVE) {
      this.store({ ...this.form, type: this.form.type });
      return;
    }
    const con = this.service.addConnection({ ...this.form, type: this.form.type });
    this.form.secret = '';
    this.saved.emit(con.name);
  }

  private store(form: ConnectionForm): void {
    if (this.saving) return;
    this.saving = true;
    this.failed = '';
    this.form.secret = '';
    this.service.storeConnection(form).subscribe({
      next: (con) => this.saved.emit(con.name),
      error: (err) => {
        this.saving = false;
        this.failed = apiMessage(err, 'Could not add the connection.');
      }
    });
  }

  cancel(): void {
    this.form.secret = '';
    this.closed.emit();
  }
}
