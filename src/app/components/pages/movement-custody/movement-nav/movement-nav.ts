import { Component, input } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';

@Component({
  selector: 'app-movement-nav',
  standalone: true,
  imports: [RouterLink, RouterLinkActive],
  template: `
    <nav class="crumbs" aria-label="Breadcrumb">
      <a routerLink="/movement-custody">Movement &amp; Custody</a><span aria-hidden="true">›</span>
      <a routerLink="/movement-custody/asset-movement">Asset Movement</a><span aria-hidden="true">›</span>
      <strong>{{ current() }}</strong>
    </nav>
    <nav class="rtabs" aria-label="Asset movement pages">
      <a routerLink="/movement-custody/asset-movement/movement-request" routerLinkActive="on">1. Movement Request</a>
      <a routerLink="/movement-custody/asset-movement/approval" routerLinkActive="on">2. Approval</a>
      <a routerLink="/movement-custody/asset-movement/dispatch-transit" routerLinkActive="on">3. Dispatch / Transit</a>
      <a routerLink="/movement-custody/asset-movement/receipt-history" routerLinkActive="on">4. Receipt / History</a>
      <a routerLink="/movement-custody/asset-movement/gate-pass" routerLinkActive="on">5. Gate Pass</a>
    </nav>`,
  styles: [`
    :host { display: block; font-family: var(--piq-font, sans-serif); }
    .crumbs { display: flex; align-items: center; gap: 8px; font-size: 13px; color: #6b6478; margin-bottom: 10px; }
    .crumbs a { color: #4c1d95; text-decoration: none; font-weight: 600; } .crumbs a:hover { text-decoration: underline; }
    .crumbs strong { color: #211d2b; }
    .rtabs { display: flex; gap: 6px; flex-wrap: wrap; border-bottom: 1px solid #eee9f5; }
    .rtabs a { padding: 10px 16px; font-size: 13px; font-weight: 700; color: #6b6478; text-decoration: none; border-bottom: 2px solid transparent; }
    .rtabs a:hover { color: #4c1d95; } .rtabs a.on { color: #4c1d95; border-bottom-color: #6d28d9; }`]
})
export class MovementNav { readonly current = input.required<string>(); }
