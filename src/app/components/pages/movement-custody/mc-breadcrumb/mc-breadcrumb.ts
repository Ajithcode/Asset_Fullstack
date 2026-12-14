import { Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';

@Component({
  selector: 'app-mc-breadcrumb',
  standalone: true,
  imports: [RouterLink],
  template: `<nav class="crumbs" aria-label="Breadcrumb"><a routerLink="/movement-custody">Movement &amp; Custody</a><span aria-hidden="true">›</span><strong>{{ current() }}</strong></nav>`,
  styles: [`
    :host { display: block; font-family: var(--piq-font, sans-serif); }
    .crumbs { display: flex; align-items: center; gap: 8px; font-size: 13px; color: #6b6478; }
    .crumbs a { color: #4c1d95; text-decoration: none; font-weight: 600; } .crumbs a:hover { text-decoration: underline; }
    .crumbs strong { color: #211d2b; }`]
})
export class McBreadcrumb { readonly current = input.required<string>(); }
