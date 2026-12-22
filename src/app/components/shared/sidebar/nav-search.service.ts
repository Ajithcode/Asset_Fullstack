import { Injectable, signal } from '@angular/core';
import type { LucideIconData } from 'lucide-angular';

/** A page the topbar search can open (from the sidebar menu the signed-in user can see). */
export interface NavPage {
  label: string;
  path: string;
  /** Where it sits in the menu, e.g. "Tracking & IoT". */
  section: string;
  /** The module is not part of the licence (its page shows "Module not activated"). */
  locked: boolean;
}

/** A top-level module of the menu, for the topbar apps launcher. */
export interface NavModule {
  label: string;
  path: string;
  icon?: LucideIconData;
  locked: boolean;
}

/**
 * The sidebar publishes its current menu (already filtered by role access and licence) here, and the topbar search
 * reads it, so search only finds pages the user can open from the sidebar.
 */
@Injectable({ providedIn: 'root' })
export class NavSearchService {
  readonly pages = signal<NavPage[]>([]);
  /** The modules the signed-in user can open (same icons as the sidebar), for the apps launcher in the topbar. */
  readonly modules = signal<NavModule[]>([]);
}
