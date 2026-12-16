import { Component, DestroyRef, HostListener, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Box, Check, ChevronDown, Clock, Layers, LucideAngularModule, LucideIconData, MapPin, MapPinned, Plus, RotateCcw, Settings, Shield, SquareStack } from 'lucide-angular';
import { ADMINISTRATION_BASE_PATH, ADMINISTRATION_MENU, MAPS_FLOOR_PLANS_TABS } from 'shared-ui';
import { MapsTabId } from './maps.data';
import { MapsStore } from './maps.store';
import { FloorPlansTab } from './tabs/floor-plans';
import { LayersTab } from './tabs/layers';
import { MapLibraryTab } from './tabs/map-library';
import { PlottingTab } from './tabs/plotting';
import { SettingsTab } from './tabs/settings';
import { VersionsTab } from './tabs/versions';
import { ZonesTab } from './tabs/zones';
import { UploadDialog } from './upload-dialog/upload-dialog';

const MODULE = ADMINISTRATION_MENU.find((m) => m.slug === 'maps-floor-plans')!;

const TAB_ICONS: Record<MapsTabId, LucideIconData> = {
  'map-library': Box,
  'floor-plans': SquareStack,
  'zones-geofences': Shield,
  'device-asset-plotting': MapPin,
  layers: Layers,
  'versions-publishing': Clock,
  settings: Settings
};

/**
 * Administration > Maps & Floor Plans. One page per sub module: the route's `:tab` (the sidebar child slug)
 * picks the tab, and the tab bar navigates, so the sidebar and the tabs always agree.
 */
@Component({
  standalone: true,
  selector: 'app-mapsandfloorplan',
  imports: [RouterLink, LucideAngularModule, MapLibraryTab, FloorPlansTab, ZonesTab, PlottingTab, LayersTab, VersionsTab, SettingsTab, UploadDialog],
  providers: [MapsStore],
  templateUrl: './mapsandfloorplan.html',
  styleUrls: ['../shared/admin-workspace.css', './maps.css', './mapsandfloorplan.css']
})
export class Mapsandfloorplan {
  readonly store = inject(MapsStore);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);

  readonly icons = { Check, ChevronDown, MapPin, MapPinned, Plus, RotateCcw };
  readonly basePath = `${ADMINISTRATION_BASE_PATH}/${MODULE.slug}`;
  readonly tabs = MAPS_FLOOR_PLANS_TABS.map((c) => ({ id: c.slug as MapsTabId, label: c.label, icon: TAB_ICONS[c.slug as MapsTabId] ?? Box }));

  active: MapsTabId = this.tabs[0].id;
  /** Map Library header: Upload Map dialog and its options menu. */
  uploadOpen = false;
  uploadMenu = false;
  /** Floor Plans header: Bulk Actions menu. */
  bulkMenu = false;

  constructor() {
    this.route.paramMap.pipe(takeUntilDestroyed(inject(DestroyRef))).subscribe((params) => {
      const tab = params.get('tab') as MapsTabId | null;
      if (tab && this.tabs.some((t) => t.id === tab)) this.active = tab;
      // Unknown sub page: fall back to the first tab without leaving a bad entry in history
      else void this.router.navigate([this.basePath, this.tabs[0].id], { replaceUrl: true });
    });
  }

  get activeLabel(): string {
    return this.tabs.find((t) => t.id === this.active)!.label;
  }

  @HostListener('document:click')
  closeMenus(): void {
    this.uploadMenu = false;
    this.bulkMenu = false;
  }

  toggleBulkMenu(event: MouseEvent): void {
    event.stopPropagation();
    this.bulkMenu = !this.bulkMenu;
  }

  /** Draft plans on the location picked in the tree. */
  get draftsHere() {
    return this.store.plansOf(this.store.selectedFloorId).filter((p) => p.status === 'Draft');
  }

  publishDraftsHere(): void {
    this.bulkMenu = false;
    this.draftsHere.forEach((p) => this.store.publishPlan(p));
  }

  toggleUploadMenu(event: MouseEvent): void {
    event.stopPropagation();
    this.uploadMenu = !this.uploadMenu;
  }

  /** No GIS connector yet: says so instead of doing nothing. */
  importGis(): void {
    this.store.notify('Import from GIS is not connected yet - upload the map file with Upload Map');
  }

  /** Cross-tab links (e.g. "View on Map", "Manage Zones") go through the router like the tab bar. */
  goTo(tab: string): void {
    void this.router.navigate([this.basePath, tab]);
  }
}
