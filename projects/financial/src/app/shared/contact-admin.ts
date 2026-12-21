import { Component, inject } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { ChevronRight, House, LucideAngularModule, ShieldAlert } from 'lucide-angular';
import { FINANCIAL_BASE_PATH } from 'shared-ui';

/** Financial sub modules that are not available yet (no design); the title comes from route data `title`. */
@Component({
  selector: 'fin-contact-admin',
  imports: [RouterLink, LucideAngularModule],
  template: `
    <div class="mp-page">
      <nav class="breadcrumb" aria-label="Breadcrumb">
        <a routerLink="/dashboard" aria-label="Home"><lucide-icon [img]="icons.House" [size]="16" /></a>
        <lucide-icon class="sep" [img]="icons.ChevronRight" [size]="14" />
        <a [routerLink]="basePath">Financial</a>
        <lucide-icon class="sep" [img]="icons.ChevronRight" [size]="14" />
        <span class="current">{{ title }}</span>
      </nav>
      <section class="notice">
        <span class="notice-icon"><lucide-icon [img]="icons.ShieldAlert" [size]="34" /></span>
        <h1>{{ title }}</h1>
        <p>This module is not available for your account yet. Please contact the admin.</p>
      </section>
    </div>
  `,
  styleUrls: ['./fin-base.css'],
  styles: [`
    .breadcrumb a { display: inline-flex; align-items: center; }
    .notice { display: flex; flex-direction: column; align-items: center; gap: 10px; padding: 80px 24px; background: #fff; border: 1px solid var(--mp-border); border-radius: 12px; text-align: center; }
    .notice-icon { display: inline-flex; align-items: center; justify-content: center; width: 68px; height: 68px; border-radius: 16px; background: var(--mp-purple-soft); color: var(--mp-purple); }
    .notice h1 { margin: 6px 0 0; font-size: 22px; font-weight: 800; color: #2a1fa8; }
    .notice p { margin: 0; font-size: 14px; color: var(--mp-muted); }
  `]
})
export class ContactAdminPage {
  readonly icons = { ChevronRight, House, ShieldAlert };
  readonly basePath = FINANCIAL_BASE_PATH;
  readonly title: string = inject(ActivatedRoute).snapshot.data['title'] ?? 'Financial';
}
