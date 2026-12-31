import { Component, OnInit, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ChevronRight, House, LucideAngularModule, Plus, RotateCcw, Save, Settings, Trash2 } from 'lucide-angular';
import { FINANCIAL_BASE_PATH } from 'shared-ui';
import { ApiFinSettings, FinApi, FinSettingsBody, finApiError, stampOf } from './fin-api';

type RateKey = 'exchangeRates' | 'energyRates' | 'emissionFactors' | 'downtimeCostPerHour';

interface RateEntry {
  key: string;
  value: string;
}

interface RateSection {
  key: RateKey;
  title: string;
  hint: string;
  keyLabel: string;
  keyPlaceholder: string;
  valueLabel: string;
}

/** The rate tables of the settings, as the Financial service keeps them (FinancialSettings) */
const SECTIONS: RateSection[] = [
  {
    key: 'exchangeRates', title: 'Exchange Rates', keyLabel: 'Currency', keyPlaceholder: 'e.g. USD', valueLabel: 'Rate',
    hint: 'Units of the reporting currency for one unit of the other currency. Amounts in a currency without a rate are left out of the figures.'
  },
  {
    key: 'energyRates', title: 'Energy Rates', keyLabel: 'Energy Source', keyPlaceholder: 'e.g. Electricity', valueLabel: 'Price per kWh / L',
    hint: 'Price of one kWh or litre in the reporting currency, used for energy readings without a unit cost.'
  },
  {
    key: 'emissionFactors', title: 'Emission Factors', keyLabel: 'Energy Source', keyPlaceholder: 'e.g. Diesel', valueLabel: 'kg CO₂e per kWh / L',
    hint: 'Used for the estimated CO₂ emission; it is shown only when every energy source used has a factor.'
  },
  {
    key: 'downtimeCostPerHour', title: 'Downtime Cost per Hour', keyLabel: 'Asset Criticality', keyPlaceholder: 'e.g. High', valueLabel: 'Cost per Hour',
    hint: 'Cost of one hour of downtime in the reporting currency, by asset criticality, used for downtime events without a cost per hour.'
  }
];

/**
 * Financial Settings (api builds): the reporting currency and the rates no other module keeps, GET / PUT /api/financial/settings.
 * The whole form is sent on save (an emptied table clears that setting). Users limited to some sites or categories are refused by the service.
 */
@Component({
  selector: 'fin-settings',
  imports: [FormsModule, RouterLink, LucideAngularModule],
  template: `
    <div class="mp-page fin">
      <nav class="breadcrumb" aria-label="Breadcrumb">
        <a routerLink="/dashboard" aria-label="Home"><lucide-icon [img]="icons.House" [size]="16" /></a>
        <lucide-icon class="sep" [img]="icons.ChevronRight" [size]="14" />
        <a [routerLink]="basePath">Financial</a>
        <lucide-icon class="sep" [img]="icons.ChevronRight" [size]="14" />
        <span class="current">Financial Settings</span>
      </nav>

      <header class="page-head">
        <span class="head-icon"><lucide-icon [img]="icons.Settings" [size]="28" /></span>
        <div class="grow">
          <h1>Financial Settings</h1>
          <p class="subtitle">The reporting currency and the rates the Financial figures use where no other module keeps them.</p>
        </div>
        <div class="head-actions">
          <button type="button" class="btn btn-outline" [disabled]="loading || saving" (click)="load()"><lucide-icon [img]="icons.RotateCcw" [size]="16" />Reset</button>
          <button type="button" class="btn btn-primary" [disabled]="loading || saving || !!loadError" (click)="save()">
            <lucide-icon [img]="icons.Save" [size]="16" />{{ saving ? 'Saving…' : 'Save Settings' }}
          </button>
        </div>
      </header>

      @if (loadError) { <div class="alert" role="alert">{{ loadError }}</div> }
      @if (saveError) { <div class="alert" role="alert">{{ saveError }}</div> }

      @if (loading) {
        <p class="muted">Loading the settings…</p>
      } @else if (!loadError) {
        <section class="card">
          <div class="card-head"><h3>General</h3>
            @if (updated) { <span class="muted">Last changed {{ updated }}</span> }
          </div>
          <div class="form-grid">
            <label class="field">
              <span class="field-label">Reporting Currency</span>
              <input class="control" [(ngModel)]="currency" maxlength="3" placeholder="e.g. INR" aria-label="Reporting currency" />
              <span class="field-hint">Three-letter code. When you change it, update the exchange rates for the new currency too.</span>
            </label>
            <span></span>
            <label class="field">
              <span class="field-label">OPEX Growth (% per year)</span>
              <input class="control" type="number" step="0.1" [(ngModel)]="opexGrowth" aria-label="OPEX growth percent" />
              <span class="field-hint">Projects OPEX from last year's spend for years without an OPEX budget.</span>
            </label>
            <label class="field">
              <span class="field-label">Replacement Uplift (%)</span>
              <input class="control" type="number" step="0.1" [(ngModel)]="uplift" aria-label="Replacement uplift percent" />
              <span class="field-hint">Added to the purchase cost to estimate the cost of a replacement.</span>
            </label>
          </div>
        </section>

        @for (sec of sections; track sec.key) {
          <section class="card">
            <div class="card-head">
              <h3>{{ sec.title }}</h3>
              <button type="button" class="btn btn-accent-outline btn-sm" (click)="addEntry(sec.key)"><lucide-icon [img]="icons.Plus" [size]="14" />Add</button>
            </div>
            <p class="field-hint">{{ sec.hint }}</p>
            @if (rates[sec.key].length) {
              <table class="rates">
                <thead><tr><th>{{ sec.keyLabel }}</th><th>{{ sec.valueLabel }}</th><th aria-label="Actions"></th></tr></thead>
                <tbody>
                  @for (e of rates[sec.key]; track $index) {
                    <tr>
                      <td><input class="control" [(ngModel)]="e.key" [placeholder]="sec.keyPlaceholder" [attr.aria-label]="sec.keyLabel" /></td>
                      <td><input class="control" type="number" step="any" min="0" [(ngModel)]="e.value" [attr.aria-label]="sec.valueLabel" /></td>
                      <td><button type="button" class="icon-btn" aria-label="Remove" (click)="removeEntry(sec.key, $index)"><lucide-icon [img]="icons.Trash2" [size]="16" /></button></td>
                    </tr>
                  }
                </tbody>
              </table>
            } @else {
              <p class="muted">None set yet. The figures that need one stay empty until it is added.</p>
            }
          </section>
        }
      }

      @if (toast) { <div class="toast" role="status">{{ toast }}</div> }
    </div>
  `,
  styleUrls: ['./fin-base.css'],
  styles: [`
    .breadcrumb a { display: inline-flex; align-items: center; }
    .card { display: flex; flex-direction: column; gap: 12px; padding: 16px 18px; background: #fff; border: 1px solid var(--mp-border); border-radius: 12px; margin-top: 16px; }
    .card-head { display: flex; align-items: center; justify-content: space-between; gap: 12px; }
    .card-head h3 { margin: 0; font-size: 15px; font-weight: 800; color: #2a1fa8; }
    .card .field-hint { margin: -4px 0 0; }
    .rates { width: 100%; max-width: 720px; border-collapse: collapse; }
    .rates th { text-align: left; font-size: 12.5px; font-weight: 700; color: var(--mp-muted); padding: 0 8px 6px 0; }
    .rates td { padding: 4px 8px 4px 0; }
    .rates td:last-child, .rates th:last-child { width: 40px; }
  `]
})
export class FinSettingsPage implements OnInit {
  private readonly api = inject(FinApi);
  readonly icons = { ChevronRight, House, Plus, RotateCcw, Save, Settings, Trash2 };
  readonly basePath = FINANCIAL_BASE_PATH;
  readonly sections = SECTIONS;

  loading = false;
  saving = false;
  loadError = '';
  saveError = '';
  toast = '';
  updated = '';

  currency = '';
  opexGrowth: number | null = 0;
  uplift: number | null = 0;
  rates: Record<RateKey, RateEntry[]> = { exchangeRates: [], energyRates: [], emissionFactors: [], downtimeCostPerHour: [] };

  private toastTimer: ReturnType<typeof setTimeout> | null = null;

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.loading = true;
    this.loadError = '';
    this.saveError = '';
    this.api.settings().subscribe({
      next: (s) => {
        this.loading = false;
        this.fill(s);
      },
      error: (err) => {
        this.loading = false;
        this.loadError = finApiError(err, 'The Financial settings could not be loaded.');
      }
    });
  }

  addEntry(key: RateKey): void {
    this.rates[key] = [...this.rates[key], { key: '', value: '' }];
  }

  removeEntry(key: RateKey, index: number): void {
    this.rates[key] = this.rates[key].filter((_, i) => i !== index);
  }

  save(): void {
    this.saveError = '';
    const body: FinSettingsBody = {
      currency: this.currency.trim() ? this.currency.trim().toUpperCase() : null,
      opexGrowthPercent: this.numberOf(this.opexGrowth),
      replacementUpliftPercent: this.numberOf(this.uplift)
    };
    for (const sec of SECTIONS) {
      const map: Record<string, number> = {};
      for (const e of this.rates[sec.key]) {
        const key = e.key.trim();
        const value = Number(e.value);
        if (!key && String(e.value ?? '').trim() === '') continue;
        if (!key || String(e.value ?? '').trim() === '' || !Number.isFinite(value)) {
          this.saveError = `${sec.title}: fill in both the ${sec.keyLabel.toLowerCase()} and a number, or remove the row.`;
          return;
        }
        map[sec.key === 'exchangeRates' ? key.toUpperCase() : key] = value;
      }
      body[sec.key] = map;
    }
    this.saving = true;
    this.api.saveSettings(body).subscribe({
      next: (s) => {
        this.saving = false;
        this.fill(s);
        this.notify('Financial settings saved');
      },
      error: (err) => {
        this.saving = false;
        this.saveError = finApiError(err, 'The Financial settings could not be saved.');
      }
    });
  }

  private fill(s: ApiFinSettings): void {
    this.currency = s.currency ?? '';
    this.opexGrowth = s.opexGrowthPercent ?? 0;
    this.uplift = s.replacementUpliftPercent ?? 0;
    for (const sec of SECTIONS) {
      this.rates[sec.key] = Object.entries(s[sec.key] ?? {}).map(([key, value]) => ({ key, value: String(value) }));
    }
    this.updated = s.updatedAt ? `${stampOf(s.updatedAt)}${s.updatedBy ? ` by ${s.updatedBy}` : ''}` : '';
  }

  private numberOf(v: number | string | null): number | null {
    if (v === null || v === undefined || String(v).trim() === '') return null;
    const n = Number(v);
    return Number.isFinite(n) ? n : null;
  }

  private notify(message: string): void {
    this.toast = message;
    if (this.toastTimer) clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 3000);
  }
}
