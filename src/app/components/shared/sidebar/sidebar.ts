import { Component, ElementRef, HostListener, Output, EventEmitter, OnDestroy, inject, Input } from '@angular/core';
import { NavSearchService } from './nav-search.service';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { NavigationEnd, Router, RouterModule } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { filter } from 'rxjs';
import {
  LucideAngularModule,
  LucideIconData,
  LayoutDashboard,
  Boxes,
  RadioTower,
  ArrowLeftRight,
  Wrench,
  ClipboardCheck,
  Warehouse,
  Factory,
  ShieldCheck,
  FilePen,
  CircleDollarSign,
  Layers,
  ChartColumn,
  Settings,
  Database,
  Lock
} from 'lucide-angular';
import { isModuleLicensed } from '../../../licence/licence.config';
import { ADMINISTRATION_BASE_PATH, ADMINISTRATION_MENU, AccessService, MASTER_DATA_BASE_PATH, isCreatePath, MASTER_DATA_MENU, REPORTS_ANALYTICS_BASE_PATH, REPORTS_ANALYTICS_MENU, PLATFORM_SERVICES_BASE_PATH, PLATFORM_SERVICES_MENU } from 'shared-ui';

export interface NavItem {
  label: string;
  path: string;
  // Lucide icon, only used for top-level items
  icon?: LucideIconData;
  children?: NavItem[];
  // The item has its own page: clicking it opens that page as well as its submenu
  hasPage?: boolean;
  // Page opened (with the submenu expanded) when the item is clicked from outside its section
  landing?: string;
  // Expand inline under the item even though the submenu has a second level
  inline?: boolean;
  // Small pill shown after the label (e.g. 'New')
  badge?: string;
  // Not part of the licence: shown with a lock icon, its pages show "Module not activated" (see licence.config.ts)
  locked?: boolean;
}

@Component({
  selector: 'app-sidebar',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule],
  templateUrl: './sidebar.html',
  styleUrls: ['./sidebar-component.scss'],
  host: {
    '[class.collapsed]': 'collapsed'
  }
})
export class Sidebar implements OnDestroy {
  @Output() collapsedChange = new EventEmitter<boolean>();
  /** Set by the layout (topbar menu button); toggleCollapse() still reports changes made here. */
  @Input() collapsed = false;
  isCollapsing = false;

  // label of the top-level item whose flyout is open (e.g. 'Administration')
  openDropdown: string | null = null;
  // label of the nested sub-item that's expanded inside the open flyout (e.g. 'User Management')
  openSubDropdown: string | null = null;
  // label of the third-level item expanded inside the open sub-dropdown (e.g. 'Assets')
  openSubSubDropdown: string | null = null;
  // viewport coordinates for the currently open flyout, computed from the clicked trigger element
  flyoutPosition: { top: number; left: number } | null = null;

  private readonly access = inject(AccessService);
  private readonly navSearch = inject(NavSearchService);

  // ===== Menu search (header box) =====

  /** Text in the "Search menu" box; empty shows the whole menu. */
  menuQuery = '';

  /**
   * The menu as shown: everything, or while searching only what matches. A module stays when its name matches (with
   * all its pages) or when pages under it match (with only those pages); groups inside it keep their matching pages.
   */
  get shownNavItems(): NavItem[] {
    const items = this.navItems;
    const q = this.menuQuery.trim().toLowerCase();
    if (!q) return items;
    if (q === this.shownFor.q && items === this.shownFor.items) return this.shownFor.list;
    const hit = (i: NavItem) => i.label.toLowerCase().includes(q);
    const keep = (i: NavItem): NavItem | null => {
      if (hit(i)) return i;
      const children = (i.children ?? []).map(keep).filter((c): c is NavItem => !!c);
      return children.length ? { ...i, children } : null;
    };
    const list = items.map(keep).filter((i): i is NavItem => !!i);
    this.shownFor = { q, items, list };
    return list;
  }
  private shownFor: { q: string; items: NavItem[]; list: NavItem[] } = { q: '', items: [], list: [] };

  get searching(): boolean {
    return !!this.menuQuery.trim();
  }

  clearMenuSearch(): void {
    this.menuQuery = '';
  }

  /** The module's number in the full menu (01, 02 …), so it stays the same while searching. */
  numberOf(item: NavItem): string {
    return this.moduleNumber(this.navItems.findIndex((i) => i.label === item.label));
  }

  /** 01, 02, 03 … in front of each main module. */
  moduleNumber(index: number): string {
    return String(index + 1).padStart(2, '0');
  }

  readonly lockIcon = Lock;

  /** Sections the signed-in user may open (role-based access); none until their access has loaded. */
  get navItems(): NavItem[] {
    const access = this.access.access();
    if (!access) return [];
    // Rebuilt only when the access changes, so the menu keeps its items between change-detection runs
    if (this.menuFor !== access) {
      this.menuFor = access;
      this.menu = this.allNavItems
        .filter((item) => this.access.canView(item.label, access))
        .map((item) =>
          item.children && !this.access.can(item.label, 'create')
            ? { ...item, children: item.children.filter((child) => !isCreatePath(child.path)) }
            : item
        )
        // Locked modules: clicking opens the lock page (the module path) as well as expanding the submenu
        .map((item) => (isModuleLicensed(item.label) ? item : { ...item, locked: true, hasPage: true, landing: undefined }));
      this.publishPages(this.menu);
    }
    return this.menu;
  }

  /** Every page of the menu, flattened for the topbar search. */
  private publishPages(menu: NavItem[]): void {
    const pages: { label: string; path: string; section: string; locked: boolean }[] = [];
    const walk = (items: NavItem[], section: string, locked: boolean) => {
      for (const i of items) {
        if (i.children?.length) {
          if (i.hasPage && i.path) pages.push({ label: i.label, path: i.path, section, locked });
          walk(i.children, section ? `${section} › ${i.label}` : i.label, locked);
        } else if (i.path) pages.push({ label: i.label, path: i.path, section, locked });
      }
    };
    for (const top of menu) walk([top], '', !!top.locked);
    // Queue it: the menu is rebuilt inside a getter during change detection
    queueMicrotask(() => this.navSearch.pages.set(pages));
  }

  private menuFor: object | null = null;
  private menu: NavItem[] = [];

  private readonly allNavItems: NavItem[] = [
    {
      label: 'Dashboard',
      path: '/dashboard',
      icon: LayoutDashboard,
      landing: '/dashboard/iot-tracking-overview',
      children: [
        { label: 'IoT & Tracking Overview', path: '/dashboard/iot-tracking-overview' },
        { label: 'Asset Overview', path: '/dashboard/asset-overview' },
        // DEMO-HIDDEN: Dashboard > Reports hidden for the demo (route/component kept)
        // Hidden for now: the Reports dashboard's APIs are not ready
        // { label: 'Reports', path: '/dashboard/reports' },
      ],
    },
    {
      label: 'Assets',
      path: '/assets',
      icon: Boxes,
      children: [
        { label: 'Asset Registration', path: '/assets/registration' },
        { label: 'Asset List', path: '/assets/list' },
        { label: 'Asset Categories', path: '/assets/categories' },
        { label: 'Asset Types & Models', path: '/assets/types-models' },
        { label: 'Asset Hierarchy', path: '/assets/hierarchy' },
        { label: 'Asset Components', path: '/assets/components' },
        { label: 'Location History', path: '/assets/location-history' },
        { label: 'Assignment', path: '/assets/assignment' },
        // { label: 'Maintenance', path: '/assets/maintenance' },
        { label: 'Asset Relationship', path: '/assets/asset-relationships' },
        { label: 'Custom Fields', path: '/assets/custom-fields' },
        { label: 'Asset Documents', path: '/assets/all-documents' },
        { label: 'Asset Images', path: '/assets/all-images' },
        { label: 'Asset Status & Condition', path: '/assets/asset-status-condition' },
        { label: 'Asset Criticality', path: '/assets/criticality' },
        { label: 'Asset Health Score', path: '/assets/health-score' },
        { label: 'Asset Lifecycle', path: '/assets/lifecycle' },
        { label: 'Bulk Import / Export', path: '/assets/bulk-import-export' },
        { label: 'Asset Merge / Dedup', path: '/assets/merge-dedup' },
        // { label: 'Service Requests', path: '/assets/service-requests' },
        // { label: 'Asset Audit', path: '/assets/audit' },
        // { label: 'Disposal', path: '/assets/disposal' },
      ]
    },
    {
      label: 'Tracking & IoT',
      path: '/tracking-iot',
      icon: RadioTower,
      children: [
        { label: 'Tag Management', path: '/tracking-iot/tag-management' },
        { label: 'IoT Device Management', path: '/tracking-iot/device-management' },
        { label: 'Device Type & Model', path: '/tracking-iot/device-type-model' },
        { label: 'Device Configuration', path: '/tracking-iot/device-configuration' },
        { label: 'Device Health & Status', path: '/tracking-iot/device-health' },
        { label: 'Firmware & Connectivity', path: '/tracking-iot/firmware-connectivity' },
        { label: 'Sensor Management', path: '/tracking-iot/sensor-management' },
        { label: 'Tracking & Telemetry', path: '/tracking-iot/tracking-telemetry' },
        { label: 'Real-Time Location', path: '/tracking-iot/real-time-location' },
        { label: 'Geofence & Alerts', path: '/tracking-iot/geofence-alerts' },
        { label: 'Analytics & Insights', path: '/tracking-iot/analytics-insights' },
        { label: 'Device Maintenance', path: '/tracking-iot/device-maintenance' },
        { label: 'Device Replacement', path: '/tracking-iot/device-replacement' }
      ]
    },
    {
      label: 'Movement & Custody',
      path: '/movement-custody',
      icon: ArrowLeftRight,
      children: [
        { label: 'Current Location', path: '/movement-custody/current-location' },
        { label: 'Location History', path: '/movement-custody/location-history' },
        { label: 'Asset Movement', path: '/movement-custody/asset-movement' },
        { label: 'Assignment / Ownership', path: '/movement-custody/assignment-ownership' },
        { label: 'Custody Management', path: '/movement-custody/custody-management' },
        { label: 'Check-Out / Check-In', path: '/movement-custody/check-out-check-in' },
        { label: 'Reservation Management', path: '/movement-custody/reservation-management' },
        { label: 'Asset Verification', path: '/movement-custody/asset-verification' },
        { label: 'Temporary Asset Transfer', path: '/movement-custody/temporary-transfer' },
        { label: 'Asset Utilization', path: '/movement-custody/asset-utilization' },
        { label: 'Movement Planning', path: '/movement-custody/movement-planning' },
        { label: 'Custody Compliance', path: '/movement-custody/custody-compliance' },
        { label: 'Movement & Custody Exceptions', path: '/movement-custody/exceptions' },
        { label: 'Movement & Custody Reports', path: '/movement-custody/reports' }
      ]
    },
    {
      label: 'Maintenance',
      path: '/maintenance',
      icon: Wrench,
      children: [
        { label: 'Maintenance', path: '/maintenance/overview' },
        { label: 'Predictive Maintenance', path: '/maintenance/predictive' },
        { label: 'Preventive Maintenance', path: '/maintenance/preventive' },
        { label: 'Service Requests', path: '/maintenance/service-requests' },
        { label: 'Work Orders', path: '/maintenance/work-orders' }
      ]
    },
    {
      label: 'Inspection',
      path: '/inspection',
      icon: ClipboardCheck,
      children: [
        { label: 'Overview', path: '/inspection/overview' },
        { label: 'Inspection Type', path: '/inspection/inspection-types' },
        { label: 'Inspection Plan & Schedule', path: '/inspection/plans-schedules' },
        { label: 'Inspection Task', path: '/inspection/tasks' },
        { label: 'Checklist (Central)', path: '/inspection/checklists' },
        { label: 'Inspection Execution', path: '/inspection/execution' },
        { label: 'Inspection Findings', path: '/inspection/findings' },
        { label: 'Signature & Stamp', path: '/inspection/signatures-stamps' },
        { label: 'Notification Template', path: '/inspection/notification-templates' },
        { label: 'Report Template', path: '/inspection/report-templates' },
        { label: 'Numbering Sequence', path: '/inspection/numbering-sequences' },
        { label: 'Holiday & Working Calendar', path: '/inspection/working-calendar' },
        { label: 'Calibration Management', path: '/inspection/calibration' }
      ]
    },
    { label: 'Inventory', path: '/inventory', icon: Warehouse },
    {
      label: 'WIP / Operations',
      path: '/wip-operations',
      icon: Factory,
      // Process Master has its own sub-items, so the menu expands in place
      inline: true,
      children: [
        { label: 'Job Master (Template)', path: '/wip-operations/job-templates' },
        { label: 'Job Order (Instance)', path: '/wip-operations/job-orders' },
        { label: 'Task Master', path: '/wip-operations/task-master' },
        { label: 'Job Planning & Scheduling', path: '/wip-operations/job-planning' },
        { label: 'Job Execution / Operator Console', path: '/wip-operations/job-execution' },
        { label: 'WIP Item Register', path: '/wip-operations/wip-items' },
        { label: 'Live WIP Tracking', path: '/wip-operations/live-tracking' },
        { label: 'WIP Queue & Aging', path: '/wip-operations/queue-aging' },
        { label: 'Material Requirements / BOM', path: '/wip-operations/material-requirements' },
        { label: 'Quality Gate & Rework', path: '/wip-operations/quality-gate' },
        { label: 'Job Costing', path: '/wip-operations/job-costing' },

        { label: 'Process Master', path: '/wip-operations/process-master/details' },
        { label: 'Process Stage / Routing', path: '/wip-operations/process-master/routing' },
        { label: 'Resource Management', path: '/wip-operations/resources' },
        { label: 'Material Consumption', path: '/wip-operations/material-consumption' },
        { label: 'Location Management', path: '/wip-operations/location-management' },
        { label: 'Asset Linking', path: '/wip-operations/asset-linking' },
        { label: 'SLA & Performance', path: '/wip-operations/sla-management' },
        { label: 'Issues & Delays', path: '/wip-operations/issues-delays' },
        { label: 'Permits & Compliance', path: '/wip-operations/permit-compliance' },
        { label: 'Progress Log', path: '/wip-operations/progress-log' },
        { label: 'Production / Output', path: '/wip-operations/product-output' },
        { label: 'Traceability', path: '/wip-operations/traceability' },
        { label: 'Alerts & Notifications', path: '/wip-operations/alerts-notifications' },
        { label: 'KPI Configuration', path: '/wip-operations/kpi-configuration' }
      ]
    },
    { label: 'Audit & Compliance', path: '/audit-compliance', icon: ShieldCheck },
    { label: 'Contracts & Warranty', path: '/contracts-warranty', icon: FilePen },
    { label: 'Financial', path: '/financial', icon: CircleDollarSign },
    {
      label: 'Shared Platform Services',
      path: PLATFORM_SERVICES_BASE_PATH,
      icon: Layers,
      // Expands in place; each engine opens its own sub pages
      inline: true,
      children: PLATFORM_SERVICES_MENU.map((m) => {
        const path = `${PLATFORM_SERVICES_BASE_PATH}/${m.slug}`;
        return { label: m.label, path, children: m.children?.map((c) => ({ label: c.label, path: `${path}/${c.slug}` })) };
      })
    },
    {
      label: 'Reports & Analytics',
      path: REPORTS_ANALYTICS_BASE_PATH,
      icon: ChartColumn,
      // no overview page: the section opens on its first page
      landing: `${REPORTS_ANALYTICS_BASE_PATH}/standard-reports`,
      children: REPORTS_ANALYTICS_MENU.map((m) => ({ label: m.label, path: `${REPORTS_ANALYTICS_BASE_PATH}/${m.slug}` }))
    },
    // { label: 'Locating', path: '/locating', icon: this.assetUrl('trackingpurple.png') },
    // { label: 'Events', path: '/events', icon: this.assetUrl('Events-purple.png') },
    // { label: 'Report', path: '/report', icon: this.assetUrl('reports-purple.png') },
    // { label: 'Process & Automation', path: '/process-automation', icon: this.assetUrl('Process&auto-purple.png') },
    {
      label: 'Administration',
      path: ADMINISTRATION_BASE_PATH,
      icon: Settings,
      // Expands in place under the item (like Master Data Management) instead of the flyout
      inline: true,
      children: ADMINISTRATION_MENU.map((m) => {
        const path = `${ADMINISTRATION_BASE_PATH}/${m.slug}`;
        return {
          label: m.label,
          path,
          badge: m.badge,
          children: m.children?.map((c) => ({ label: c.label, path: `${path}/${c.slug}` }))
        };
      })
    },
    {
      label: 'Master Data Management',
      path: MASTER_DATA_BASE_PATH,
      icon: Database,
      inline: true,
      children: MASTER_DATA_MENU.map((group) => ({
        label: group.label,
        path: `${MASTER_DATA_BASE_PATH}/${group.slug}`,
        children: group.items.map((item) => ({
          label: item.label,
          path: `${MASTER_DATA_BASE_PATH}/${group.slug}/${item.slug}`
        }))
      }))
    }
  ];

  // labels of the top-level items whose submenu is expanded inline inside the sidebar (e.g. 'Assets')
  openInline = new Set<string>();
  // path of the second-level group expanded inside an inline menu (e.g. '/master-data-management/asset')
  openInlineGroup: string | null = null;

  constructor(private router: Router, private elementRef: ElementRef) {
    // Pages opened straight from a link (no fresh sign-in) load the access here
    this.access.ensureLoaded().pipe(takeUntilDestroyed()).subscribe();
    // Keep the section that contains the current page expanded, including on first load / deep links
    this.router.events
      .pipe(
        filter((e): e is NavigationEnd => e instanceof NavigationEnd),
        takeUntilDestroyed()
      )
      .subscribe(() => {
        this.navItems
          .filter((item) => this.isInline(item) && this.isSectionActive(item))
          .forEach((item) => {
            this.openInline.add(item.label);
            const activeGroup = item.children?.find((child) => child.children && this.isSectionActive(child));
            if (activeGroup) this.openInlineGroup = activeGroup.path;
          });
      });
  }

  // Items with a single level of children expand inline; deeper menus keep the flyout
  // unless they opt in with `inline`
  isInline(item: NavItem): boolean {
    return !!item.children?.length && (!!item.inline || item.children.every((child) => !child.children));
  }

  // True when the current page is this item's page or one of its sub pages
  isSectionActive(item: NavItem): boolean {
    const url = this.router.url.split('?')[0];
    return url === item.path || url.startsWith(item.path + '/');
  }

  isInlineOpen(label: string): boolean {
    // while searching every matching module shows its matching pages
    return !this.collapsed && (this.searching || this.openInline.has(label));
  }

  // Inline items expand in place without navigating; when the sidebar is collapsed there is no room,
  // so they use the flyout
  toggleInline(item: NavItem, triggerEl: EventTarget | null): void {
    if (this.collapsed) {
      this.toggleDropdown(item.label, triggerEl);
      return;
    }
    // Items with a landing page open it and expand; clicking again inside the section collapses
    if (item.landing && !this.isSectionActive(item)) {
      this.openInline.add(item.label);
      this.router.navigateByUrl(item.landing);
      return;
    }
    // Items with their own page open it and expand; clicking again while on that page collapses
    if (item.hasPage && this.router.url.split('?')[0] !== item.path) {
      this.openInline.add(item.label);
      this.router.navigate([item.path]);
      return;
    }
    if (this.openInline.has(item.label)) {
      this.openInline.delete(item.label);
    } else {
      this.openInline.add(item.label);
    }
  }

  isInlineGroupOpen(group: NavItem): boolean {
    return this.searching || this.openInlineGroup === group.path;
  }

  // Second-level groups (e.g. Master Data Management > Asset): one open at a time. Clicking only
  // expands or collapses the group; navigation happens only from its leaf items.
  toggleInlineGroup(group: NavItem): void {
    this.openInlineGroup = this.isInlineGroupOpen(group) ? null : group.path;
  }

  private assetUrl(fileName: string): string {
    return `/assets/${encodeURIComponent(fileName)}`;
  }


  // ---- name tooltip: full menu / sub-menu name after ~300 ms, always (expanded and collapsed) ----
  private static readonly TIP_ITEMS = '.nav-item, .nav-dropdown-item, .nav-flyout-item, .nav-flyout-sublist-item, .nav-flyout-subsublist-item';
  private tipTimer?: ReturnType<typeof setTimeout>;
  private tipEl: HTMLElement | null = null;
  private tipFor: Element | null = null;

  @HostListener('mouseover', ['$event'])
  @HostListener('focusin', ['$event'])
  onTipEnter(e: Event): void {
    const item = (e.target as Element | null)?.closest?.(Sidebar.TIP_ITEMS) ?? null;
    if (item === this.tipFor) return;
    this.hideTip();
    if (!item) return;
    this.tipFor = item;
    this.tipTimer = setTimeout(() => this.showTip(item), 300);
  }

  @HostListener('mouseleave')
  @HostListener('click')
  @HostListener('document:keydown')
  @HostListener('window:scroll')
  hideTip(): void {
    clearTimeout(this.tipTimer);
    this.tipEl?.remove();
    this.tipEl = null;
    this.tipFor = null;
  }

  ngOnDestroy(): void {
    this.hideTip();
  }

  private showTip(item: Element): void {
    if (!item.isConnected || this.tipFor !== item) return;
    const labelEl = (item.querySelector('.nav-label, .nav-dropdown-group__label, .nav-flyout-label') as HTMLElement | null) ?? (item as HTMLElement);
    const text = (item.getAttribute('data-tip') ?? labelEl.textContent ?? '').replace(/\s+/g, ' ').trim();
    if (!text) return;

    const tip = document.createElement('div');
    tip.setAttribute('role', 'tooltip');
    tip.textContent = text;
    // same look as the app's tooltips (white card, soft border and shadow)
    Object.assign(tip.style, {
      position: 'fixed', zIndex: '3000', left: '0px', top: '0px', visibility: 'hidden', pointerEvents: 'none', boxSizing: 'border-box',
      maxWidth: 'min(320px, calc(100vw - 16px))', padding: '7px 10px', background: '#fff', color: '#111827', border: '1px solid #e6e8ef',
      borderRadius: '8px', boxShadow: '0 8px 20px rgba(15, 23, 42, 0.12)', fontFamily: "'Red Hat Display', sans-serif", fontSize: '13px',
      fontWeight: '500', lineHeight: '1.3', overflowWrap: 'anywhere',
    } as Partial<CSSStyleDeclaration>);
    document.body.appendChild(tip);
    this.tipEl = tip;

    // right of the item; never outside the screen (flips left / is clamped when there is no room)
    const r = item.getBoundingClientRect();
    const w = tip.offsetWidth;
    const h = tip.offsetHeight;
    let left = r.right + 10;
    if (left + w > window.innerWidth - 8) left = Math.max(8, Math.min(r.left - w - 10, window.innerWidth - w - 8));
    const top = Math.min(Math.max(8, r.top + (r.height - h) / 2), Math.max(8, window.innerHeight - h - 8));
    tip.style.left = `${Math.round(left)}px`;
    tip.style.top = `${Math.round(top)}px`;
    tip.style.visibility = 'visible';
  }

  toggleCollapse(): void {
    this.isCollapsing = true;
    this.collapsed = !this.collapsed;
    this.collapsedChange.emit(this.collapsed);
    setTimeout(() => {
      this.isCollapsing = false;
    }, 320);
  }

  // Opens/closes the top-level flyout (e.g. clicking "Administration")
  // `triggerEl` is the clicked row element (passed as $event.currentTarget from the
  // template, which TypeScript types as EventTarget | null), used to position the
  // fixed flyout beside it.
  toggleDropdown(label: string, triggerEl: EventTarget | null): void {
    if (this.openDropdown === label) {
      this.openDropdown = null;
      this.openSubDropdown = null;
      this.openSubSubDropdown = null;
      this.flyoutPosition = null;
      return;
    }

    if (!(triggerEl instanceof HTMLElement)) {
      // Defensive fallback: still open the dropdown, just without a measured
      // position (template guards on `flyoutPosition` before rendering anyway).
      this.openDropdown = label;
      this.openSubDropdown = null;
      this.openSubSubDropdown = null;
      this.flyoutPosition = null;
      return;
    }

    const sidebar = document.querySelector('.sidebar');
    const width = sidebar?.getBoundingClientRect().width || 280;

    this.flyoutPosition = {
      top: 0,
      left: width
    };
    this.openDropdown = label;
    this.openSubDropdown = null;
    this.openSubSubDropdown = null;
  }

  isDropdownOpen(label: string): boolean {
    return this.openDropdown === label;
  }

  // Expands/collapses a nested item inside the open flyout (e.g. "User Management")
  toggleSubDropdown(label: string): void {
    this.openSubDropdown = this.openSubDropdown === label ? null : label;
    this.openSubSubDropdown = null;
  }

  isSubDropdownOpen(label: string): boolean {
    return this.openSubDropdown === label;
  }

  // Expands/collapses a third-level item inside the open sub-dropdown (e.g. "Assets")
  toggleSubSubDropdown(label: string): void {
    this.openSubSubDropdown = this.openSubSubDropdown === label ? null : label;
  }

  isSubSubDropdownOpen(label: string): boolean {
    return this.openSubSubDropdown === label;
  }

  // Navigates to a leaf item's route and closes the whole flyout stack
  navigateAndClose(path: string): void {
    this.openDropdown = null;
    this.openSubDropdown = null;
    this.openSubSubDropdown = null;
    this.flyoutPosition = null;
    this.router.navigateByUrl(path);
  }

  @HostListener('document:click', ['$event'])
  onDocumentClick(event: MouseEvent): void {
    if (!this.openDropdown || !event.target) {
      return;
    }
    const clickedInsideSidebar = this.elementRef.nativeElement.contains(event.target);
    const clickedInsideFlyout = !!(event.target as HTMLElement).closest('.nav-flyout');
    if (!clickedInsideSidebar && !clickedInsideFlyout) {
      this.openDropdown = null;
      this.openSubDropdown = null;
      this.openSubSubDropdown = null;
      this.flyoutPosition = null;
    }
  }

  @HostListener('window:resize')
  @HostListener('window:scroll')
  onViewportChange(): void {
    // Fixed-position flyouts go stale on scroll/resize since they no longer
    // track the trigger; simplest correct behavior is to close them.
    if (this.openDropdown) {
      this.openDropdown = null;
      this.openSubDropdown = null;
      this.openSubSubDropdown = null;
      this.flyoutPosition = null;
    }
  }

  @HostListener('document:keydown.escape')
  onEscapeKey(): void {
    if (this.openDropdown) {
      this.openDropdown = null;
      this.openSubDropdown = null;
      this.openSubSubDropdown = null;
      this.flyoutPosition = null;
    }
  }
}