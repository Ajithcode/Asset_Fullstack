import { Component, ElementRef, HostListener, Output, EventEmitter, inject, Input } from '@angular/core';
import { NavPage, NavSearchService } from '../sidebar/nav-search.service';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  LucideAngularModule,
  Bell,
  Check,
  ChevronRight,
  CircleQuestionMark,
  ExternalLink,
  Eye,
  EyeOff,
  FileText,
  Globe,
  Landmark,
  LayoutGrid,
  Lock,
  LogOut,
  Moon,
  Palette,
  Settings,
  Sparkles,
  Sun,
  User,
  Users,
  X,
} from 'lucide-angular';
import { Router, NavigationEnd, RouterModule } from '@angular/router';
import { filter } from 'rxjs';
import { AccessService, AuthService, DateScopeService, DatePreset, DesktopAlertsService, LiveDataService, SiteScopeService, dateScopeRange } from 'shared-ui';
import { environment } from '../../../../environments/environment';
import { NotificationService, AppNotification } from '../../services/notification.service';
import { ThemeService } from '../../services/theme.service';
import { LANGUAGES, LANG_KEY, Lang, currentLang } from '../../../i18n/i18n';
import { Accent } from '../../services/dark-contrast';
import { AlertPopups } from '../alert-popups/alert-popups';

type ProfileSection = '' | 'site' | 'help';
type ProfileDialog = '' | 'language' | 'profile' | 'preferences' | 'whatsNew' | 'docs' | 'password';

interface Profile {
  displayName: string;
  phone: string;
}

interface Preferences {
  landing: string;
  timeFormat: '12h' | '24h';
  notifySound: boolean;
}

const PROFILE_KEY = 'a360.profile';
const PREFS_KEY = 'a360.prefs';
const SITE_KEY = 'a360.site';
const WHATS_NEW_KEY = 'a360.whatsNewSeen';
/** Bump when the release notes below change; the red dot shows until the user opens them. */
const WHATS_NEW_VERSION = '2026.10';

function readJson<T>(key: string, fallback: T): T {
  try {
    const v = localStorage.getItem(key);
    return v ? { ...fallback, ...JSON.parse(v) } : fallback;
  } catch {
    return fallback;
  }
}

function writeValue(key: string, value: unknown): void {
  try {
    localStorage.setItem(key, typeof value === 'string' ? value : JSON.stringify(value));
  } catch {}
}

interface BreadcrumbItem {
  label: string;
  path: string;
}

@Component({
  selector: 'app-topbar',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, LucideAngularModule, AlertPopups],
  templateUrl: './topbar.html',
  styleUrls: ['./topbar.scss']
})
export class Topbar {
  @Output() toggleSidebar = new EventEmitter<void>();
  /** Sidebar state, for the menu button's label. */
  @Input() sidebarCollapsed = false;

  // ---- light / dark theme for the header and sidebar (moon / sun button)
  private readonly theme = inject(ThemeService);

  get isDark(): boolean {
    return this.theme.isDark;
  }

  // Appearance panel (palette button)
  appearanceOpen = false;

  get appearance(): 'light' | 'dark' | 'system' {
    return this.theme.appearance();
  }

  setAppearance(choice: 'light' | 'dark' | 'system'): void {
    this.theme.setAppearance(choice);
  }

  readonly accents = this.theme.accents;

  get accent(): Accent {
    return this.theme.accent();
  }

  setAccent(accent: Accent): void {
    this.theme.setAccent(accent);
  }

  toggleTheme(): void {
    this.theme.toggle();
  }

  // ---- site for the whole app (header Site selector)
  readonly siteScope = inject(SiteScopeService);
  siteOpen = false;

  /** Opens/closes one header menu; opening it closes every other header menu so they never overlap. */
  toggleTopMenu(menu: 'site' | 'apps' | 'appearance'): void {
    const open = menu === 'site' ? !this.siteOpen : menu === 'apps' ? !this.appsOpen : !this.appearanceOpen;
    if (open) this.closeOtherTopMenus(menu);
    if (menu === 'site') this.siteOpen = open;
    else if (menu === 'apps') this.appsOpen = open;
    else this.appearanceOpen = open;
  }

  /** Closes every header menu except the one being opened. */
  closeOtherTopMenus(keep: 'site' | 'date' | 'apps' | 'appearance' | 'notifications' | 'profile'): void {
    if (keep !== 'site') this.siteOpen = false;
    if (keep !== 'date') this.dateOpen = false;
    if (keep !== 'apps') this.appsOpen = false;
    if (keep !== 'appearance') this.appearanceOpen = false;
    if (keep !== 'notifications') this.closeNotifications();
    if (keep !== 'profile') this.closeProfileMenu();
    this.searchOpen = false;
  }

  chooseSite(id: string): void {
    this.siteScope.select(id);
    this.siteOpen = false;
  }

  // ---- live data for the whole app (header Live pill)
  readonly liveData = inject(LiveDataService);

  // ---- date range for the whole app (header calendar selector)
  readonly dateScope = inject(DateScopeService);
  dateOpen = false;
  customOpen = false;
  customFrom = '';
  customTo = '';

  toggleDateMenu(): void {
    this.dateOpen = !this.dateOpen;
    if (!this.dateOpen) return;
    this.closeOtherTopMenus('date');
    // the custom range shows the dates already chosen
    const v = this.dateScope.value();
    this.customOpen = v.preset === 'custom';
    this.customFrom = v.preset === 'custom' ? v.from ?? '' : '';
    this.customTo = v.preset === 'custom' ? v.to ?? '' : '';
  }

  chooseDate(preset: Exclude<DatePreset, 'custom'>): void {
    this.dateScope.select({ preset });
    this.dateOpen = false;
  }

  /** Tooltip with the dates a preset covers today, e.g. "04 Nov 2026 – 03 Dec 2026" (shows how Last 30 Days and This Month differ). */
  presetDates(preset: Exclude<DatePreset, 'custom'>): string {
    const r = dateScopeRange({ preset });
    if (!r) return 'Every date';
    const fmt = (t: number) => new Date(t).toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
    const last = r[1] - 86_400_000;
    return r[0] === last ? fmt(r[0]) : `${fmt(r[0])} – ${fmt(last)}`;
  }

  applyCustomDate(): void {
    if (!this.customFrom && !this.customTo) return;
    this.dateScope.select({ preset: 'custom', from: this.customFrom, to: this.customTo });
    this.dateOpen = false;
  }

  // ---- page search (Ctrl+K): the pages of the sidebar menu
  private readonly navSearch = inject(NavSearchService);

  // ---- apps launcher: the modules of the sidebar menu as a tile grid
  readonly modules = this.navSearch.modules;
  appsOpen = false;
  readonly ico = { bell: Bell, moon: Moon, sun: Sun, palette: Palette, apps: LayoutGrid };

  openModule(path: string): void {
    this.appsOpen = false;
    void this.router.navigateByUrl(path);
  }
  searchQuery = '';
  searchOpen = false;
  searchIndex = 0;

  get searchResults(): NavPage[] {
    const q = this.searchQuery.trim().toLowerCase();
    if (!q) return [];
    const words = q.split(/\s+/);
    return this.navSearch
      .pages()
      .map((p) => ({ p, text: `${p.label} ${p.section}`.toLowerCase() }))
      .filter(({ text }) => words.every((w) => text.includes(w)))
      // Label matches first, then shorter labels
      .sort((a, b) => Number(!a.p.label.toLowerCase().includes(q)) - Number(!b.p.label.toLowerCase().includes(q)) || a.p.label.length - b.p.label.length)
      .slice(0, 8)
      .map(({ p }) => p);
  }

  onSearchInput(): void {
    this.searchOpen = true;
    this.searchIndex = 0;
  }

  onSearchKey(e: KeyboardEvent): void {
    const n = this.searchResults.length;
    if (e.key === 'ArrowDown' && n) {
      e.preventDefault();
      this.searchIndex = (this.searchIndex + 1) % n;
    } else if (e.key === 'ArrowUp' && n) {
      e.preventDefault();
      this.searchIndex = (this.searchIndex - 1 + n) % n;
    } else if (e.key === 'Enter' && n) {
      e.preventDefault();
      this.openPage(this.searchResults[this.searchIndex]);
    } else if (e.key === 'Escape') {
      this.closeSearch();
      (e.target as HTMLInputElement).blur();
    }
  }

  openPage(p: NavPage): void {
    this.closeSearch();
    void this.router.navigateByUrl(p.path);
  }

  closeSearch(): void {
    this.searchOpen = false;
    this.searchQuery = '';
    this.searchIndex = 0;
  }

  /** Ctrl+K / ⌘K focuses the search from anywhere. */
  @HostListener('document:keydown', ['$event'])
  onGlobalKey(e: KeyboardEvent): void {
    if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
      e.preventDefault();
      (this.elementRef.nativeElement.querySelector('.topbar-search input') as HTMLInputElement | null)?.focus();
      this.searchOpen = true;
    }
  }
  breadcrumbs: BreadcrumbItem[] = [];
  isDropdownOpen = false;
  flyoutPosition: { top: number; right: number } | null = null;

  readonly icons = { Check, ChevronRight, CircleQuestionMark, ExternalLink, Eye, EyeOff, FileText, Globe, Landmark, Lock, LogOut, Settings, Sparkles, User, Users, X };
  readonly sites = ['All Sites', 'Riverside Plant', 'Central Warehouse', 'Tech Park Office'];
  readonly languages = LANGUAGES;
  langForm: Lang = currentLang();
  get currentLanguage() {
    return LANGUAGES.find((l) => l.code === currentLang()) ?? LANGUAGES[0];
  }
  readonly landingPages = [
    { path: '/dashboard', label: 'Dashboard' },
    { path: '/assets/list', label: 'Asset List' },
    { path: '/tracking-iot/analytics-insights', label: 'IoT Analytics & Insights' },
    { path: '/tracking-iot/tag-management', label: 'Tag Management' },
    { path: '/wip-operations/job-orders', label: 'WIP Job Orders' },
  ];
  readonly docs = [
    { title: 'Assets', text: 'Register assets, follow their location, maintenance, health and documents.', path: '/assets/list' },
    { title: 'Tracking & IoT', text: 'Analytics, tag identifiers and real-time location of tagged assets.', path: '/tracking-iot/analytics-insights' },
    { title: 'WIP / Operations', text: 'Job templates and orders, routing, resources, SLAs and output.', path: '/wip-operations/job-orders' },
    { title: 'Administration', text: 'Administration settings.', path: '/administration' },
  ];
  readonly whatsNew = [
    { date: 'Oct 2026', title: 'Tag IDs in Tracking & IoT', text: 'Register, assign, reassign and bulk-import barcode, QR, RFID and BLE identifiers.' },
    { date: 'Oct 2026', title: 'IoT Analytics & Insights', text: 'Connectivity, movement heatmap, telemetry trends, alerts and site summary with saved views.' },
    { date: 'Oct 2026', title: 'Asset maintenance workspace', text: 'Overview, preventive plans, service requests, history, spare parts and costs for each asset.' },
    { date: 'Oct 2026', title: 'New look', text: 'Purple gradient sidebar and header, glass dashboard tabs and cards that fade in as you scroll.' },
  ];

  section: ProfileSection = '';
  dialog: ProfileDialog = '';
  private readonly access = inject(AccessService);
  // Saved per signed-in user, so one person's display name never shows for the next person on this browser
  private readonly profileKey = `${PROFILE_KEY}:${(inject(AuthService).getUserEmail() ?? '').toLowerCase()}`;
  profile: Profile = readJson<Profile>(this.profileKey, { displayName: '', phone: '' });
  profileForm: Profile = { ...this.profile };
  prefs: Preferences = readJson<Preferences>(PREFS_KEY, { landing: '/dashboard', timeFormat: '12h', notifySound: true });
  prefsForm: Preferences = { ...this.prefs };
  site = this.readSite();
  whatsNewSeen = this.readSeen();
  pw = { current: '', next: '', confirm: '', show: false };
  pwError = '';
  pwSaving = false;
  toast = '';
  private toastTimer?: ReturnType<typeof setTimeout>;

  isNotificationsOpen = false;
  notificationsFlyoutPosition: { top: number; right: number } | null = null;

  constructor(
    private router: Router,
    private elementRef: ElementRef,
    private auth: AuthService,
    private notificationService: NotificationService
  ) {
    this.router.events
      .pipe(filter(event => event instanceof NavigationEnd))
      .subscribe(() => this.updateBreadcrumbs());

    // Desktop notifications for IoT alerts: service worker + this browser's push subscription; live alerts go to the bell
    this.desktopAlerts.soundEnabled = this.prefs.notifySound;
    this.desktopAlerts.alerts$.subscribe((a) =>
      this.notificationService.push(`${a.title}${a.body ? ' — ' + a.body : ''}`, a.severity === 'Critical' || a.severity === 'High' ? 'error' : 'warning', '/tracking-iot/geofence-alerts')
    );
    void this.desktopAlerts.init();
  }

  readonly desktopAlerts = inject(DesktopAlertsService);

  enableDesktopAlerts(): void {
    void this.desktopAlerts.enable().then((ok) =>
      this.showToast(ok ? 'Desktop notifications are on for this browser.' : this.desktopAlerts.state === 'denied' ? 'Notifications are blocked for this site in the browser settings.' : 'Could not turn on desktop notifications.')
    );
  }

  get notifications(): AppNotification[] {
    return this.notificationService.getAll();
  }

  get unreadNotificationCount(): number {
    return this.notificationService.unreadCount();
  }

  toggleNotifications(triggerEl: EventTarget | null): void {
    this.isNotificationsOpen = !this.isNotificationsOpen;
    if (this.isNotificationsOpen) this.closeOtherTopMenus('notifications');
    if (this.isNotificationsOpen && triggerEl instanceof HTMLElement) {
      // The flyout is position: fixed, so it uses viewport coordinates (no scroll offset): it always opens right under
      // the bell, however far the page is scrolled. Its right edge lines up with the bell, kept on screen.
      this.notificationsFlyoutPosition = this.flyoutUnder(triggerEl);
    } else {
      this.notificationsFlyoutPosition = null;
    }
  }

  openNotification(notification: AppNotification): void {
    this.notificationService.markRead(notification.id);
    this.isNotificationsOpen = false;
    this.notificationsFlyoutPosition = null;
    // Inbox notifications without a link (Notifications service) only get marked read
    if (notification.link) this.router.navigateByUrl(notification.link);
  }

  markAllNotificationsRead(): void {
    this.notificationService.markAllRead();
  }

  /** Name shown in the header chip: the name you set in My Profile, else the name from User Management, else the login name. */
  get displayName(): string {
    const name = this.profile.displayName.trim() || this.access.access()?.displayName || this.auth.getUser()?.userName || '';
    return name ? name.charAt(0).toUpperCase() + name.slice(1) : this.displayEmail;
  }

  get displayEmail(): string {
    return this.access.access()?.email || this.auth.getUserEmail() || environment.supportEmail;
  }

  /** The user's primary role from User Management, else the sign-in role. */
  get roleName(): string {
    return this.access.access()?.roleName || this.auth.getUser()?.roleName || 'User';
  }

  /** Two letters for the avatar, from the signed-in user's name. */
  get initials(): string {
    const name = this.profile.displayName.trim() || this.access.access()?.displayName || this.auth.getUser()?.userName || this.displayEmail.split('@')[0];
    const parts = name.split(/[\s._-]+/).filter(Boolean);
    const letters = parts.length > 1 ? parts[0][0] + parts[1][0] : name.slice(0, 2);
    return letters.toUpperCase() || 'AD';
  }

  toggleMenu(): void {
    this.toggleSidebar.emit();
  }

  toggleAdminDropdown(triggerEl: EventTarget | null): void {
    this.isDropdownOpen = !this.isDropdownOpen;
    this.section = '';
    if (this.isDropdownOpen) this.closeOtherTopMenus('profile');
    if (this.isDropdownOpen && triggerEl instanceof HTMLElement) {
      // right edge lines up with the profile chip
      this.flyoutPosition = this.flyoutUnder(triggerEl);
    } else {
      this.flyoutPosition = null;
    }
  }

  /**
   * Fixed-position flyout right under the trigger, right edges aligned. Anchored with right so the flyout's own
   * width doesn't matter. The app runs at CSS zoom (--app-zoom, 0.94 on laptop widths): measured rects are in screen
   * px while top/right are applied in CSS px and scaled by the zoom, so divide by it.
   */
  private flyoutUnder(triggerEl: HTMLElement): { top: number; right: number } {
    const rect = triggerEl.getBoundingClientRect();
    const zoom = parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--app-zoom')) || 1;
    return {
      top: (rect.bottom + 8) / zoom,
      right: Math.max(8, window.innerWidth - rect.right) / zoom
    };
  }

  private closeProfileMenu(): void {
    this.isDropdownOpen = false;
    this.flyoutPosition = null;
    this.section = '';
  }

  private closeNotifications(): void {
    this.isNotificationsOpen = false;
    this.notificationsFlyoutPosition = null;
  }

  toggleSection(s: ProfileSection): void {
    this.section = this.section === s ? '' : s;
  }

  open(d: ProfileDialog): void {
    this.closeProfileMenu();
    this.dialog = d;
    this.pwError = '';
    if (d === 'profile') this.profileForm = { ...this.profile };
    if (d === 'preferences') this.prefsForm = { ...this.prefs };
    if (d === 'language') this.langForm = currentLang();
    if (d === 'password') this.pw = { current: '', next: '', confirm: '', show: false };
    if (d === 'whatsNew') {
      this.whatsNewSeen = true;
      writeValue(WHATS_NEW_KEY, WHATS_NEW_VERSION);
    }
  }

  closeDialog(): void {
    this.dialog = '';
  }

  saveProfile(): void {
    this.profile = { displayName: this.profileForm.displayName.trim(), phone: this.profileForm.phone.trim() };
    writeValue(this.profileKey, this.profile);
    this.dialog = '';
    this.showToast('Profile updated.');
  }

  savePrefs(): void {
    this.prefs = { ...this.prefsForm };
    writeValue(PREFS_KEY, this.prefs);
    this.desktopAlerts.soundEnabled = this.prefs.notifySound;
    this.dialog = '';
    this.showToast('Preferences saved.');
  }

  get landingLabel(): string {
    return this.landingPages.find((p) => p.path === this.prefs.landing)?.label ?? 'Dashboard';
  }

  /** Save in the language dialog. The page reloads so text, dates, times and numbers all switch together. */
  saveLanguage(): void {
    const code = this.langForm;
    this.dialog = '';
    if (code === currentLang()) return;
    try {
      localStorage.setItem(LANG_KEY, code);
    } catch {}
    location.reload();
  }

  setSite(site: string): void {
    this.site = site;
    writeValue(SITE_KEY, site);
    this.section = '';
    this.showToast(`Switched to ${site}.`);
  }

  private readSite(): string {
    try {
      return localStorage.getItem(SITE_KEY) || 'All Sites';
    } catch {
      return 'All Sites';
    }
  }

  private readSeen(): boolean {
    try {
      return localStorage.getItem(WHATS_NEW_KEY) === WHATS_NEW_VERSION;
    } catch {
      return false;
    }
  }

  goTo(path: string): void {
    this.closeProfileMenu();
    this.dialog = '';
    this.router.navigateByUrl(path);
  }

  get supportEmail(): string {
    return environment.supportEmail;
  }

  get supportMail(): string {
    return `mailto:${environment.supportEmail}?subject=${encodeURIComponent('Asset360 support request')}`;
  }

  get reportMail(): string {
    const body = `Page: ${this.router.url}\nUser: ${this.displayEmail}\n\nWhat happened:\n`;
    return `mailto:${environment.supportEmail}?subject=${encodeURIComponent('Asset360 problem report')}&body=${encodeURIComponent(body)}`;
  }

  get pwChecks(): { label: string; ok: boolean }[] {
    const v = this.pw.next;
    return [
      // Same rule as the server (UserAccount PasswordPolicy)
      { label: 'At least 8 characters', ok: v.length >= 8 },
      { label: 'At least one letter', ok: /\p{L}/u.test(v) },
      { label: 'At least one number', ok: /\d/.test(v) },
    ];
  }

  savePassword(): void {
    if (!this.pw.current) return void (this.pwError = 'Enter your current password.');
    if (this.pwChecks.some((c) => !c.ok)) return void (this.pwError = 'The new password does not meet the rules below.');
    if (this.pw.next === this.pw.current) return void (this.pwError = 'Choose a password different from the current one.');
    if (this.pw.next !== this.pw.confirm) return void (this.pwError = 'The new passwords do not match.');
    if (this.pwSaving) return;
    this.pwSaving = true;
    this.pwError = '';
    this.auth.changePassword(this.pw.current, this.pw.next).subscribe({
      next: (res) => {
        this.pwSaving = false;
        this.dialog = '';
        this.pw = { current: '', next: '', confirm: '', show: false };
        const others = res.otherSessionsEnded > 0 ? ` Signed out of ${res.otherSessionsEnded} other session${res.otherSessionsEnded === 1 ? '' : 's'}.` : '';
        this.showToast(`Password changed. Use it the next time you sign in.${others}`);
      },
      error: (err: unknown) => {
        this.pwSaving = false;
        this.pwError = this.auth.errorMessage(err, 'The password could not be changed. Please try again.');
      }
    });
  }

  private showToast(message: string): void {
    this.toast = message;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = ''), 3500);
  }

  logout(): void {
    this.closeProfileMenu();
    this.auth.logout();
  }

  private updateBreadcrumbs(): void {
    this.breadcrumbs = [];
  }

  @HostListener('document:click', ['$event'])
  onDocumentClick(event: MouseEvent): void {
    if (!event.target) {
      return;
    }
    const clickedInside = this.elementRef.nativeElement.contains(event.target);

    if (this.isDropdownOpen) {
      const clickedInsideFlyout = !!(event.target as HTMLElement).closest('.admin-flyout');
      if (!clickedInside && !clickedInsideFlyout) {
        this.isDropdownOpen = false;
        this.flyoutPosition = null;
      }
    }

    if (this.isNotificationsOpen) {
      const clickedInsideNotifications = !!(event.target as HTMLElement).closest('.notifications-flyout');
      if (!clickedInside && !clickedInsideNotifications) {
        this.isNotificationsOpen = false;
        this.notificationsFlyoutPosition = null;
      }
    }
  }

  @HostListener('window:resize')
  @HostListener('window:scroll')
  onViewportChange(): void {
    if (this.isDropdownOpen) {
      this.isDropdownOpen = false;
      this.flyoutPosition = null;
    }
    if (this.isNotificationsOpen) {
      this.isNotificationsOpen = false;
      this.notificationsFlyoutPosition = null;
    }
  }

  @HostListener('document:keydown.escape')
  onEscapeKey(): void {
    if (this.dialog) {
      this.dialog = '';
      return;
    }
    if (this.isDropdownOpen) {
      this.isDropdownOpen = false;
      this.flyoutPosition = null;
    }
    if (this.isNotificationsOpen) {
      this.isNotificationsOpen = false;
      this.notificationsFlyoutPosition = null;
    }
  }
}
