import { Component, Input } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ArrowDown, ArrowRight, ArrowUp, Building2, CalendarDays, ChevronRight, House, LucideAngularModule, MapPin, RefreshCw, UserRound } from 'lucide-angular';
import { isMockMode } from 'shared-ui';
import { Filters, OvKpi, OvPage, Panel, TONE_COLOR, Tone } from './board.model';
import { OvWidget } from './ov-widget';
import { OvLive } from './ov-api';
import { OvListDialog } from './ov-list-dialog';
import { MkToast } from '../kit/toast';

const PERIODS = ['Today', 'This Week', 'Last 7 Days', 'Last 30 Days', 'Last 90 Days', 'Last 12 Months', 'Year to Date'];
/** Site / organization choices; the real lists come with the dashboard APIs. */
const SITES = ['All Sites'];
const ORGS = ['All Organizations'];

/** KPI strip and the 12-column grid of panels */
@Component({
  selector: 'ov-content',
  standalone: true,
  imports: [LucideAngularModule, OvWidget],
  styleUrls: ['./ov-board.css'],
  styles: [':host { display: flex; flex-direction: column; gap: 12px; }'],
  template: `
    @if (status === 'error') {
      <p class="empty-state">Could not load this dashboard. Use Refresh to try again.</p>
    } @else if (!mock && !status) {
      <p class="empty-state">No data to show yet. This dashboard fills from the connected systems.</p>
    } @else {
    <section class="kpis" [style.--n]="kpis.length" aria-label="Key figures">
      @for (k of kpis; track k.label) {
        <div class="kpi">
          <span class="kpi-ic" [style.--tone]="color(k.tone)"><lucide-icon [img]="k.icon" [size]="28" /></span>
          <div class="kpi-txt">
            <span class="kpi-label">{{ k.label }}</span>
            <span class="kpi-val">
              <strong [style.color]="k.valueTone ? color(k.valueTone) : null">{{ k.value }}</strong>
              @if (k.suffix) { <small [style.color]="color(k.suffixTone ?? k.tone)">{{ k.suffix }}</small> }
              @if (k.delta) {
                <small class="delta" [class.good]="k.good !== false" [class.bad]="k.good === false">
                  <lucide-icon [img]="k.delta.trim().startsWith('-') ? ArrowDown : ArrowUp" [size]="14" />{{ k.delta }}</small>
              }
              @if (k.extra) { <b class="extra">{{ k.extra }}</b> }
            </span>
          </div>
        </div>
      }
    </section>

    <div class="grid" [class.busy]="status === 'loading'">
      @for (p of panels; track p.title) {
        <section class="panel" [style.--span]="p.span">
          <header class="phead">
            <h2><lucide-icon [img]="p.icon" [size]="22" />{{ p.title }}</h2>
            @if (p.viewAll) { <button type="button" class="view-all" [disabled]="!!status && !p.onViewAll" (click)="p.onViewAll?.()">View All <lucide-icon [img]="ArrowRight" [size]="14" /></button> }
            @if (p.delta) {
              <span class="pdelta"><b [class.good]="p.good !== false" [class.bad]="p.good === false">
                <lucide-icon [img]="p.delta.trim().startsWith('-') ? ArrowDown : ArrowUp" [size]="15" />{{ p.delta }}</b>
                @if (p.deltaNote) { <small>{{ p.deltaNote }}</small> }</span>
            }
          </header>
          <div class="pbody" [class.stack]="p.stack" [style.grid-template-columns]="cols(p)">
            @for (w of p.widgets; track $index) { <ov-widget [w]="w" [live]="!!status" /> }
          </div>
        </section>
      }
    </div>
    }
  `,
})
export class OvContent {
  /** false in dataMode 'api': the boards hold sample figures only, so they show an empty state instead. */
  protected readonly mock = isMockMode();
  @Input({ required: true }) kpis: OvKpi[] = [];
  @Input({ required: true }) panels: Panel[] = [];
  /** Set on boards fed by the Dashboard API: loading, ready or error (unset: the sample boards) */
  @Input() status?: 'loading' | 'ready' | 'error';

  protected readonly ArrowUp = ArrowUp;
  protected readonly ArrowDown = ArrowDown;
  protected readonly ArrowRight = ArrowRight;

  color(t: Tone): string {
    return TONE_COLOR[t];
  }

  cols(p: Panel): string | null {
    if (p.stack || p.widgets.length < 2) return null;
    const r = p.ratio ?? p.widgets.map(() => 1);
    return r.map((x) => `minmax(0, ${x}fr)`).join(' ');
  }
}

/** Organization / Site / period selects and the Refresh button of a dashboard header */
@Component({
  selector: 'ov-filters',
  standalone: true,
  imports: [LucideAngularModule, FormsModule],
  styleUrls: ['./ov-board.css'],
  template: `
    @if (live && !live.mock) {
      <div class="filters">
        @if (live.filters(); as v) {
          @if (f.organization) {
            <label class="flt"><span>Organization</span>
              <select class="ctl" [ngModel]="v.organizationId" (ngModelChange)="live!.set({ organizationId: $event })">
                <option value="">All Organizations</option>
                @for (o of v.organizations; track o.id) { <option [value]="o.id">{{ o.name }}</option> }
              </select></label>
          }
          @if (f.site) {
            <label class="flt"><span>Site</span>
              <select class="ctl" [ngModel]="v.siteId" (ngModelChange)="live!.set({ siteId: $event })">
                <option value="">All Sites</option>
                @for (o of live.sitesFor(v); track o.id) { <option [value]="o.id">{{ o.name }}</option> }
              </select></label>
          }
          @if (f.siteIcon === 'user') {
            @if (f.siteLabel) { <span class="flt"><span>{{ f.siteLabel }}</span></span> }
            <span class="ctl-ic"><lucide-icon [img]="UserRound" [size]="17" />
              <select class="ctl ctl--icon" aria-label="Organization" [ngModel]="v.organizationId" (ngModelChange)="live!.set({ organizationId: $event })">
                <option value="">All Organizations</option>
                @for (o of v.organizations; track o.id) { <option [value]="o.id">{{ o.name }}</option> }
              </select></span>
          }
          @if (f.siteIcon === 'pin') {
            @if (f.siteLabel) { <span class="flt"><span>{{ f.siteLabel }}</span></span> }
            <span class="ctl-ic"><lucide-icon [img]="MapPin" [size]="17" />
              <select class="ctl ctl--icon" aria-label="Site" [ngModel]="v.siteId" (ngModelChange)="live!.set({ siteId: $event })">
                <option value="">All Sites</option>
                @for (o of live.sitesFor(v); track o.id) { <option [value]="o.id">{{ o.name }}</option> }
              </select></span>
          }
          @if (f.period && v.periods.length) {
            @if (f.periodLabel) { <span class="flt"><span>{{ f.periodLabel }}</span></span> }
            <span class="ctl-ic"><lucide-icon [img]="CalendarDays" [size]="17" />
              <select class="ctl ctl--icon" aria-label="Period" [ngModel]="v.period" (ngModelChange)="live!.set({ period: $event })">
                @for (p of v.periods; track p.id) { <option [value]="p.id">{{ p.name }}</option> }
              </select></span>
          }
        }
        @if (f.refresh) {
          <button type="button" class="refresh" (click)="spin(); live!.reload()"><lucide-icon [class.spin]="spinning" [img]="RefreshCw" [size]="17" />Refresh</button>
        }
      </div>
    } @else {
    <div class="filters">
      @if (f.organization) {
        <label class="flt"><span>Organization</span>
          <select class="ctl">@for (o of orgs; track o) { <option>{{ o }}</option> }</select></label>
      }
      @if (f.site) {
        <label class="flt"><span>Site</span>
          <select class="ctl">@for (s of sites; track s) { <option [value]="s" [selected]="s === (f.siteValue ?? 'All Sites')">{{ s }}</option> }</select></label>
      }
      @if (f.siteIcon) {
        @if (f.siteLabel) { <span class="flt"><span>{{ f.siteLabel }}</span></span> }
        <span class="ctl-ic"><lucide-icon [img]="f.siteIcon === 'pin' ? MapPin : UserRound" [size]="17" />
          <select class="ctl ctl--icon" aria-label="Site">@for (s of siteChoices; track s) { <option [value]="s" [selected]="s === (f.siteValue ?? siteChoices[0])">{{ s }}</option> }</select></span>
      }
      @if (f.period) {
        @if (f.periodLabel) { <span class="flt"><span>{{ f.periodLabel }}</span></span> }
        <span class="ctl-ic"><lucide-icon [img]="CalendarDays" [size]="17" />
          <select class="ctl ctl--icon" aria-label="Period">@for (p of periods(f.period); track p) { <option [value]="p" [selected]="p === f.period">{{ p }}</option> }</select></span>
      }
      @if (f.refresh) {
        <button type="button" class="refresh" (click)="spin()"><lucide-icon [class.spin]="spinning" [img]="RefreshCw" [size]="17" />Refresh</button>
      }
    </div>
    }
  `,
})
export class OvFilters {
  @Input({ required: true }) f!: Filters;
  /** Board fed by the Dashboard API: the selects show its organizations, sites and periods and reload it */
  // eslint-disable-next-line @typescript-eslint/no-explicit-any
  @Input() live?: OvLive<any>;

  protected readonly orgs = ORGS;
  protected readonly sites = SITES;
  protected readonly CalendarDays = CalendarDays;
  protected readonly RefreshCw = RefreshCw;
  protected readonly MapPin = MapPin;
  protected readonly UserRound = UserRound;
  spinning = false;

  get siteChoices(): string[] {
    return this.f.siteOptions ?? SITES;
  }

  periods(current: string): string[] {
    return PERIODS.includes(current) ? PERIODS : [current, ...PERIODS];
  }

  spin(): void {
    this.spinning = true;
    setTimeout(() => (this.spinning = false), 700);
  }
}

/** Breadcrumb, header with filters, KPI strip and panels of one overview dashboard */
@Component({
  selector: 'ov-board',
  standalone: true,
  imports: [RouterLink, LucideAngularModule, OvContent, OvFilters, OvListDialog, MkToast],
  styleUrls: ['./ov-board.css'],
  template: `
    <div class="page">
      <nav class="crumbs" aria-label="Breadcrumb">
        <a routerLink="/dashboard" aria-label="Dashboard home"><lucide-icon [img]="House" [size]="16" /></a>
        <a routerLink="/dashboard">Dashboard</a><lucide-icon [img]="ChevronRight" [size]="14" /><strong>{{ page.crumb }}</strong>
      </nav>
      <header class="head">
        <span class="head-ic"><lucide-icon [img]="page.icon" [size]="40" /></span>
        <div class="grow"><h1>{{ page.title }}</h1><p>{{ page.subtitle }}</p></div>
        <ov-filters [f]="page.filters" [live]="live" />
      </header>
      <ov-content [kpis]="page.kpis" [panels]="page.panels" [status]="live && !live.mock ? live.status() : undefined" />
    </div>
    @if (live && !live.mock) { <ov-list-dialog /><mk-toast /> }
  `,
})
export class OvBoard {
  @Input({ required: true }) page!: OvPage;
  /** Set when the board is fed by the Dashboard API (see OvLive) */
  // eslint-disable-next-line @typescript-eslint/no-explicit-any
  @Input() live?: OvLive<any>;
  protected readonly House = House;
  protected readonly ChevronRight = ChevronRight;
  protected readonly Building2 = Building2;
}
