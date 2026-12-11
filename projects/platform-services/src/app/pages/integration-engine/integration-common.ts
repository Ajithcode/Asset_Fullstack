import { Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import {
  ChartNoAxesColumnIncreasing, Code, Cog, Layers, Link, LucideAngularModule, LucideIconData, RefreshCw, Settings, Waypoints, Workflow, Network
} from 'lucide-angular';
import { Crumb } from '../../kit';

/** Integration Engine sub pages that have their own route */
export type IeRoute = 'apis' | 'erp-integration' | 'third-party-systems' | 'data-sync';
/** Tabs that are not menu pages: they switch content in-page */
export type IeSectionKey = 'connectors' | 'data-mapping' | 'integration-flows' | 'message-broker' | 'logs' | 'settings';

interface IeTab {
  label: string;
  icon: LucideIconData;
  route?: IeRoute;
  section?: IeSectionKey;
}

export const IE_TABS: IeTab[] = [
  { label: 'APIs', icon: Code, route: 'apis' },
  { label: 'Connectors', icon: Link, section: 'connectors' },
  { label: 'Data Mapping', icon: Waypoints, section: 'data-mapping' },
  { label: 'ERP Integration', icon: Cog, route: 'erp-integration' },
  { label: 'Third-Party Systems', icon: Network, route: 'third-party-systems' },
  { label: 'Data Sync', icon: RefreshCw, route: 'data-sync' },
  { label: 'Integration Flows', icon: Workflow, section: 'integration-flows' },
  { label: 'Message Broker', icon: Layers, section: 'message-broker' },
  { label: 'Logs & Monitoring', icon: ChartNoAxesColumnIncreasing, section: 'logs' },
  { label: 'Settings', icon: Settings, section: 'settings' }
];

export function ieCrumbs(page: string): Crumb[] {
  return [
    { label: 'Shared Platform Services', link: '/platform-services' },
    { label: 'Integration Engine', link: '/platform-services/integration-engine' },
    { label: page }
  ];
}

/** "20 Nov 2026, 14:30" style stamp for "now" (used when a run / sync is triggered) */
export function stampNow(withYear = true): string {
  const d = new Date();
  const date = d.toLocaleDateString('en-GB', withYear ? { day: '2-digit', month: 'short', year: 'numeric' } : { day: '2-digit', month: 'short' });
  return `${date}, ${d.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })}`;
}

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

/** Sort key for "20 Nov 2026, 14:30" / "20 Nov, 14:30" stamps (year defaults to 2026); unparseable → 0 */
export function stampValue(stamp: string): number {
  const m = /(\d{1,2}) (\w{3})(?: (\d{4}))?,? (\d{1,2}):(\d{2})/.exec(stamp);
  if (!m) return 0;
  return new Date(Number(m[3] ?? new Date().getFullYear()), MONTHS.indexOf(m[2]), Number(m[1]), Number(m[4]), Number(m[5])).getTime();
}

/** Seconds as "00:03:12" */
export function hms(seconds: number): string {
  const s = Math.max(0, Math.round(seconds));
  return [Math.floor(s / 3600), Math.floor((s % 3600) / 60), s % 60].map((v) => String(v).padStart(2, '0')).join(':');
}

/** Random whole number in [min, max] for simulated run results */
export function randomInt(min: number, max: number): number {
  return Math.floor(min + Math.random() * (max - min + 1));
}

/** Engine tab bar shared by all Integration Engine pages: menu pages are router links, the rest switch content in-page. */
@Component({
  selector: 'ie-tabs',
  standalone: true,
  imports: [RouterLink, LucideAngularModule],
  styleUrls: ['../../shared/mnt-base.css', './integration-common.css'],
  template: `
    <nav class="ie-tabs" aria-label="Integration Engine">
      @for (t of tabs; track t.label) {
        @if (t.route) {
          <a class="ie-tab" [class.active]="t.route === current() && !section()" [routerLink]="'/platform-services/integration-engine/' + t.route"
            (click)="t.route === current() && sectionChange.emit(null)">
            <lucide-icon [img]="t.icon" [size]="18" />{{ t.label }}
          </a>
        } @else {
          <button type="button" class="ie-tab" [class.active]="section() === t.section" (click)="sectionChange.emit(t.section ?? null)">
            <lucide-icon [img]="t.icon" [size]="18" />{{ t.label }}
          </button>
        }
      }
    </nav>
  `
})
export class IeTabs {
  readonly current = input.required<IeRoute>();
  readonly section = input<IeSectionKey | null>(null);
  readonly sectionChange = output<IeSectionKey | null>();
  protected readonly tabs = IE_TABS;
}

/** Vendor "logo" as a styled text badge (no images available) */
@Component({
  selector: 'ie-logo',
  standalone: true,
  styleUrls: ['./integration-common.css'],
  template: `
    @switch (vendor()) {
      @case ('SAP') { <span class="logo logo--sap">SAP</span> }
      @case ('Oracle') { <span class="logo logo--oracle">ORACLE</span> }
      @case ('Dynamics') { <span class="logo logo--dyn"><i class="dyn-mark"></i><span>Microsoft<br /><b>Dynamics 365</b></span></span> }
      @case ('Microsoft') { <span class="logo logo--ms" title="Microsoft"><i></i><i></i><i></i><i></i></span> }
      @default { <span class="logo logo--text">{{ vendor() }}</span> }
    }
  `
})
export class IeLogo {
  readonly vendor = input.required<string>();
}
