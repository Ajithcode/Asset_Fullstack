import { SAMPLE_SITES } from 'shared-ui';
import { Directive, Injectable, OnDestroy, inject } from '@angular/core';
import { Observable, Subscription, map, of, shareReplay } from 'rxjs';

// Static demo data: tenant lookups shared by every Administration page.
// AdminLookupService keeps the full-stack API but serves these seed values (no backend).

export const ORGANIZATIONS: string[] = ['Demo Manufacturing Co.'];

/** The signed-in administrator shown as owner / "updated by" on new records. */
export const CURRENT_USER = { id: 'USR-000121', name: 'Demo Admin', role: 'System Administrator', email: 'sarah.ahmed@example.com' };

/** Shared people pool so owners, approvers and audit actors line up across the Administration pages. */
export const ADMIN_PEOPLE: string[] = [
  'Demo Admin', 'Rohan Desai', 'Isha Verma', 'James Tan', 'Kabir Shah', 'Neha Kulkarni', 'Vikram Joshi',
  'Aarav Mehta', 'Rahul Mehta', 'Priya Patil', 'Lisa Wong', 'Rakesh Bhatia', 'Pranav Kulkarni', 'Harsh Vyas',
  'Michael Chen', 'Ananya Rao', 'Sanjay Patil', 'Sonal Deshmukh', 'Arjun Nair', 'Meera Iyer', 'James Wilson'
];

export const ADMIN_LOCATIONS: string[] = SAMPLE_SITES.map((x) => x.name);

export const ADMIN_DEPARTMENTS: string[] = ['Administration', 'Operations', 'Maintenance', 'Finance', 'IT', 'Compliance', 'Inventory', 'HR', 'Procurement'];

/** Asset categories, used by the role data scope. */
export const ASSET_CATEGORIES: string[] = ['IT Equipment', 'Vehicles', 'Furniture', 'Machinery', 'Medical Equipment', 'HVAC', 'Tools', 'Facilities'];

/** The Asset360 modules, used by access policies, roles and numbering. */
export const ASSET360_MODULES = [
  'Dashboard', 'Assets', 'Tracking & IoT', 'Movement & Custody', 'Maintenance', 'Inspection', 'Inventory',
  'Audit & Compliance', 'Contracts & Warranty', 'Financial', 'Reports & Analytics', 'Administration', 'Master Data Management'
];

/**
 * Shared Administration lookups: organizations, locations, departments, people, asset categories and the current user.
 * Static demo: the seed lists above are already in place, so loading completes immediately.
 */
@Injectable({ providedIn: 'root' })
export class AdminLookupService {
  private request: Observable<void> | null = null;

  ensureLoaded(): Observable<void> {
    return this.request ?? this.reload();
  }

  /** Reads every source again (static demo: nothing to fetch). */
  reload(): Observable<void> {
    this.request = of(undefined).pipe(shareReplay(1));
    return this.request;
  }

  /** Name of the signed-in tenant's organization (for the hidden organization root location). */
  organizationName(): Observable<string> {
    return this.ensureLoaded().pipe(map(() => ORGANIZATIONS[0] || CURRENT_USER.name || 'Organization'));
  }
}

export function initials(name: string): string {
  return name.split(/\s+/).filter(Boolean).slice(0, 2).map((p) => p[0].toUpperCase()).join('');
}

const AVATAR_TONES = ['#ede7fb', '#e6effe', '#fde8f2', '#e4f7ef', '#fef1dc'];
const AVATAR_INKS = ['#5b2aa8', '#2563eb', '#db2777', '#059669', '#d97706'];

/** Stable soft background / ink pair for an avatar, picked from the name. */
export function avatarTone(name: string): { bg: string; ink: string } {
  let h = 0;
  for (const c of name) h = (h * 31 + c.charCodeAt(0)) >>> 0;
  const i = h % AVATAR_TONES.length;
  return { bg: AVATAR_TONES[i], ink: AVATAR_INKS[i] };
}

/** "12 Mar 2026" for an ISO date. */
export function formatDate(iso: string): string {
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? iso : d.toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
}

export function todayIso(): string {
  return new Date().toISOString().slice(0, 10);
}

export type ToastTone = 'info' | 'success' | 'error';

/** Base for the Administration pages: organization picker + toast. Loads the shared lookups on first use. */
@Directive()
export abstract class AdminPage implements OnDestroy {
  readonly organizations = ORGANIZATIONS;
  organization = ORGANIZATIONS[0] ?? '';
  toast: string | null = null;
  /** Colour of the toast: info (dark), success (green) or error (red). */
  toastTone: ToastTone = 'info';
  private toastTimer: ReturnType<typeof setTimeout> | null = null;
  private readonly lookupSub: Subscription = inject(AdminLookupService)
    .ensureLoaded()
    .subscribe(() => {
      if (!this.organization) this.organization = ORGANIZATIONS[0] ?? '';
    });

  notify(message: string, tone: ToastTone = 'info'): void {
    this.toast = message;
    this.toastTone = tone;
    if (this.toastTimer) clearTimeout(this.toastTimer);
    // errors stay a little longer so the reason can be read
    this.toastTimer = setTimeout(() => (this.toast = null), tone === 'error' ? 5000 : 3200);
  }

  ngOnDestroy(): void {
    if (this.toastTimer) clearTimeout(this.toastTimer);
    this.lookupSub.unsubscribe();
  }
}
