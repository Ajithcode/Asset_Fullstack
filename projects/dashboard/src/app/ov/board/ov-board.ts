import { Component, Input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ArrowDown, ArrowRight, ArrowUp, Building2, CalendarDays, ChevronRight, House, LucideAngularModule, MapPin, RefreshCw, UserRound } from 'lucide-angular';
import { SAMPLE_COMPANY, SAMPLE_SITES, isMockMode } from 'shared-ui';
import { Filters, OvKpi, OvPage, Panel, TONE_COLOR, Tone } from './board.model';
import { OvWidget } from './ov-widget';

const PERIODS = ['Today', 'This Week', 'Last 7 Days', 'Last 30 Days', 'Last 90 Days', 'Last 12 Months', 'Year to Date'];
const SITES = ['All Sites', ...SAMPLE_SITES.map((s) => s.name)];
const ORGS = ['All Organizations', SAMPLE_COMPANY.name];

/** KPI strip and the 12-column grid of panels */
@Component({
  selector: 'ov-content',
  standalone: true,
  imports: [LucideAngularModule, OvWidget],
  styleUrls: ['./ov-board.css'],
  styles: [':host { display: flex; flex-direction: column; gap: 12px; }'],
  template: `
    @if (!mock) {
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

    <div class="grid">
      @for (p of panels; track p.title) {
        <section class="panel" [style.--span]="p.span">
          <header class="phead">
            <h2><lucide-icon [img]="p.icon" [size]="22" />{{ p.title }}</h2>
            @if (p.viewAll) { <button type="button" class="view-all">View All <lucide-icon [img]="ArrowRight" [size]="14" /></button> }
            @if (p.delta) {
              <span class="pdelta"><b [class.good]="p.good !== false" [class.bad]="p.good === false">
                <lucide-icon [img]="p.delta.trim().startsWith('-') ? ArrowDown : ArrowUp" [size]="15" />{{ p.delta }}</b>
                @if (p.deltaNote) { <small>{{ p.deltaNote }}</small> }</span>
            }
          </header>
          <div class="pbody" [class.stack]="p.stack" [style.grid-template-columns]="cols(p)">
            @for (w of p.widgets; track $index) { <ov-widget [w]="w" /> }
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
  imports: [LucideAngularModule],
  styleUrls: ['./ov-board.css'],
  template: `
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
  `,
})
export class OvFilters {
  @Input({ required: true }) f!: Filters;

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
  imports: [RouterLink, LucideAngularModule, OvContent, OvFilters],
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
        <ov-filters [f]="page.filters" />
      </header>
      <ov-content [kpis]="page.kpis" [panels]="page.panels" />
    </div>
  `,
})
export class OvBoard {
  @Input({ required: true }) page!: OvPage;
  protected readonly House = House;
  protected readonly ChevronRight = ChevronRight;
  protected readonly Building2 = Building2;
}
