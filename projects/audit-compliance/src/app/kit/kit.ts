import { Component, Input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ArrowDown, ArrowUp, Check, ChevronRight, CircleCheck, House, LucideAngularModule, LucideIconData } from 'lucide-angular';

export interface Crumb {
  label: string;
  /** Absolute router link; the last crumb is the current page and needs none */
  link?: string;
}

export type KpiTone = 'purple' | 'green' | 'blue' | 'amber' | 'red' | 'white';

export interface Kpi {
  label: string;
  value: string;
  icon: LucideIconData;
  tone?: KpiTone;
  /** Small text after the value, e.g. "(92.1%)" */
  suffix?: string;
  /** Change line, e.g. "+12.3%"; `deltaGood` colours it green (true) or red (false) and sets the arrow from the sign */
  delta?: string;
  deltaGood?: boolean;
  /** Muted text after the delta, e.g. "vs. prior period" */
  deltaNote?: string;
  sub?: string;
}

export interface TimelineStep {
  label: string;
  time?: string;
  state: 'done' | 'current' | 'todo';
}

/** Breadcrumb: home icon, then the crumbs; the last crumb is the current page */
@Component({
  selector: 'mk-crumbs',
  standalone: true,
  imports: [RouterLink, LucideAngularModule],
  styleUrls: ['../shared/mnt-base.css', './kit.css'],
  styles: [`.breadcrumb { flex-wrap: wrap; } .breadcrumb a { display: inline-flex; align-items: center; }`],
  template: `
    <nav class="breadcrumb" aria-label="Breadcrumb">
      <a routerLink="/dashboard" aria-label="Home"><lucide-icon [img]="House" [size]="16" /></a>
      @for (c of crumbs; track c.label; let last = $last) {
        <lucide-icon class="sep" [img]="ChevronRight" [size]="14" />
        @if (c.link && !last) { <a [routerLink]="c.link">{{ c.label }}</a> } @else { <span [class.current]="last">{{ c.label }}</span> }
      }
    </nav>
  `
})
export class MkCrumbs {
  @Input() crumbs: Crumb[] = [];
  protected readonly House = House;
  protected readonly ChevronRight = ChevronRight;
}

/** Breadcrumb + page header (icon, title, subtitle). Header buttons go inside the element. */
@Component({
  selector: 'mk-page-head',
  standalone: true,
  imports: [LucideAngularModule, MkCrumbs],
  styleUrls: ['../shared/mnt-base.css', './kit.css'],
  styles: [`
    :host { display: flex; flex-direction: column; gap: 12px; }
    .page-head { padding: 12px 16px; }
    .head-icon { background: var(--mp-purple-soft); color: var(--mp-purple); }
    .page-head h1 { color: var(--mp-ink); font-size: 21px; }
  `],
  template: `
    <mk-crumbs [crumbs]="crumbs" />
    <header class="page-head">
      @if (icon) { <span class="head-icon"><lucide-icon [img]="icon" [size]="28" /></span> }
      <div class="grow">
        <h1>{{ title }}</h1>
        @if (subtitle) { <p class="subtitle">{{ subtitle }}</p> }
      </div>
      <div class="head-actions"><ng-content /></div>
    </header>
  `
})
export class MkPageHead {
  @Input() crumbs: Crumb[] = [];
  @Input({ required: true }) title = '';
  @Input() subtitle = '';
  @Input() icon: LucideIconData | null = null;
}

/** Strip of key figure cards */
@Component({
  selector: 'mk-kpis',
  standalone: true,
  imports: [LucideAngularModule],
  styleUrls: ['../shared/mnt-base.css', './kit.css'],
  template: `
    <section class="kpis" [style.--kpi-count]="items.length" aria-label="Key figures">
      @for (k of items; track k.label) {
        <div class="kpi" [class]="'kpi kpi--' + (k.tone ?? 'purple')">
          <span class="kpi-icon"><lucide-icon [img]="k.icon" [size]="28" /></span>
          <div class="kpi-text">
            <span class="kpi-label">{{ k.label }}</span>
            <span class="kpi-value">{{ k.value }}@if (k.suffix) { <small> {{ k.suffix }}</small> }</span>
            @if (k.delta) {
              <span class="kpi-delta" [class.t-good]="k.deltaGood !== false" [class.t-bad]="k.deltaGood === false">
                <lucide-icon [img]="k.delta.trim().startsWith('-') ? ArrowDown : ArrowUp" [size]="14" />{{ k.delta }}
                @if (k.deltaNote) { <span>{{ k.deltaNote }}</span> }
              </span>
            }
            @if (k.sub) { <span class="kpi-sub">{{ k.sub }}</span> }
          </div>
        </div>
      }
    </section>
  `
})
export class MkKpis {
  @Input({ required: true }) items: Kpi[] = [];
  protected readonly ArrowUp = ArrowUp;
  protected readonly ArrowDown = ArrowDown;
}

/** Horizontal status timeline (Reported → Assigned → In Progress → ...) */
@Component({
  selector: 'mk-timeline',
  standalone: true,
  imports: [LucideAngularModule],
  styleUrls: ['../shared/mnt-base.css', './kit.css'],
  template: `
    <ol class="timeline" [style.--steps]="steps.length" style="margin:0;padding:0;list-style:none">
      @for (s of steps; track s.label) {
        <li class="tl-step" [class.done]="s.state === 'done'" [class.current]="s.state === 'current'">
          <span class="tl-dot">@if (s.state === 'done') { <lucide-icon [img]="Check" [size]="16" [strokeWidth]="3" /> }</span>
          <span class="tl-label">{{ s.label }}</span>
          <span class="tl-time">{{ s.time || '–' }}</span>
        </li>
      }
    </ol>
  `
})
export class MkTimeline {
  @Input({ required: true }) steps: TimelineStep[] = [];
  protected readonly Check = Check;
}

/** Card with a title row; extra header buttons go in an element marked `card-actions` */
@Component({
  selector: 'mk-card',
  standalone: true,
  imports: [LucideAngularModule],
  styleUrls: ['../shared/mnt-base.css', './kit.css'],
  styles: [`:host { display: block; min-width: 0; } :host > .card { height: 100%; box-sizing: border-box; }`],
  template: `
    <section class="card">
      @if (title) {
        <div class="card-head">
          <h2 class="card-title">@if (icon) { <lucide-icon [img]="icon" [size]="20" /> }{{ title }}@if (note) { <small>{{ note }}</small> }</h2>
          <ng-content select="[card-actions]" />
        </div>
      }
      <ng-content />
    </section>
  `
})
export class MkCard {
  @Input() title = '';
  @Input() note = '';
  @Input() icon: LucideIconData | null = null;
}

/** "Key Insights" style list with green ticks */
@Component({
  selector: 'mk-insights',
  standalone: true,
  imports: [LucideAngularModule],
  styleUrls: ['../shared/mnt-base.css', './kit.css'],
  template: `
    <ul class="checks">
      @for (i of items; track i) { <li><lucide-icon class="tick" [img]="CircleCheck" [size]="18" />{{ i }}</li> }
    </ul>
  `
})
export class MkInsights {
  @Input({ required: true }) items: string[] = [];
  protected readonly CircleCheck = CircleCheck;
}

