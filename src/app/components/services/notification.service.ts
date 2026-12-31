import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { BehaviorSubject } from 'rxjs';
import { AuthService, isLiveData, isMockMode } from 'shared-ui';
import { environment } from '../../../environments/environment';

export type NotificationLevel = 'info' | 'warning' | 'success' | 'error';

export interface AppNotification {
  id: string;
  message: string;
  timestamp: string;
  read: boolean;
  level: NotificationLevel;
  link: string;
}

/** "YYYY-MM-DD HH:mm", `minutesAgo` before now (sample notifications stay recent whenever the demo runs). */
function stamp(minutesAgo: number): string {
  const d = new Date(Date.now() - minutesAgo * 60_000);
  const p = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())} ${p(d.getHours())}:${p(d.getMinutes())}`;
}

/** Sample notifications for the demo; each opens the page it is about. */
function sampleNotifications(): AppNotification[] {
  return [
    { id: 'ntf-s1', level: 'error', read: false, minutes: 4, link: '/tracking-iot/geofence-alerts', message: 'Geofence breach: Electric Forklift 2 Ton (AST-0031) left the Central Warehouse Zone A' },
    { id: 'ntf-s2', level: 'warning', read: false, minutes: 18, link: '/tracking-iot/device-health', message: 'Low battery: BLE tag on Electric Forklift 2 Ton (AST-0013) is at 12%' },
    { id: 'ntf-s3', level: 'warning', read: false, minutes: 42, link: '/assets/list', message: 'Maintenance overdue: Fire Pump (AST-0026) was due 2 days ago' },
    { id: 'ntf-s4', level: 'info', read: false, minutes: 75, link: '/movement-custody/asset-movement', message: 'Movement request MR-1042 is waiting for your approval' },
    { id: 'ntf-s5', level: 'success', read: false, minutes: 130, link: '/inspection/overview', message: 'Inspection INS-2026-0141 on UPS 100 kVA was completed' },
    { id: 'ntf-s6', level: 'warning', read: true, minutes: 60 * 5, link: '/contracts-warranty/expiry-renewal', message: 'AMC contract for HVAC Chiller 120 TR (AST-0004) expires in 15 days' },
    { id: 'ntf-s7', level: 'info', read: true, minutes: 60 * 26, link: '/assets/list', message: 'New asset registered: Business Laptop 14" (AST-0051)' },
  ].map(({ minutes, ...n }) => ({ ...n, timestamp: stamp(minutes) }) as AppNotification);
}

/** Alerts that keep arriving while the header is Live (one every 45–90 s), so the bell behaves like a live system. */
const LIVE_POOL: { level: NotificationLevel; link: string; message: string }[] = [
  { level: 'warning', link: '/tracking-iot/device-health', message: 'Signal weak: gateway GW-HO-03 RSSI dropped to -86 dBm' },
  { level: 'error', link: '/tracking-iot/geofence-alerts', message: 'Geofence breach: Electric Pallet Jack (AST-0034) entered a restricted zone' },
  { level: 'info', link: '/tracking-iot/real-time-location', message: 'Electric Forklift 2 Ton (AST-0031) moved to Central Warehouse Zone B' },
  { level: 'warning', link: '/tracking-iot/sensor-management', message: 'Temperature high: HVAC Chiller 120 TR (AST-0004) supply air at 18.4 °C' },
  { level: 'success', link: '/tracking-iot/device-health', message: 'Back online: BLE tag on CCTV Camera - Dome (AST-0028)' },
  { level: 'info', link: '/movement-custody/asset-movement', message: 'New movement request for Business Laptop 14" (AST-0049)' },
  { level: 'warning', link: '/tracking-iot/device-health', message: 'Low battery: tag on Transformer 500 kVA (AST-0010) is at 18%' },
  { level: 'error', link: '/tracking-iot/geofence-alerts', message: 'Asset left site: Diesel Generator 250 kVA (AST-0001) not seen for 15 min' },
  { level: 'success', link: '/inspection/overview', message: 'Inspection completed on Fire Alarm Panel (AST-0027)' },
  { level: 'info', link: '/assets/list', message: 'Status changed: Air Handling Unit (AST-0007) is back in service' },
];

/** One notification of GET {notifications}api/notifications/mine (NotificationResponse in the Notifications service). */
interface NotificationDto {
  id: string;
  eventType: string;
  sourceModule: string;
  title: string;
  message?: string | null;
  /** Info, Low, Medium, High or Critical */
  severity: string;
  assetId?: string | null;
  reference?: string | null;
  /** Front-end path to open, e.g. /movement-custody/exceptions/{id} */
  link?: string | null;
  recipientType: string;
  recipient: string;
  occurredAt: string;
  read: boolean;
}

/** How often the bell asks for the unread count in api mode. */
const POLL_MS = 30_000;

/** Critical / High = error, Medium = warning, Low / Info = info. */
function levelOf(severity: string | null | undefined): NotificationLevel {
  switch ((severity ?? '').toLowerCase()) {
    case 'critical':
    case 'high':
      return 'error';
    case 'medium':
      return 'warning';
    default:
      return 'info';
  }
}

/** ISO date-time -> local "YYYY-MM-DD HH:mm" (the format the bell shows). */
function localStamp(iso: string): string {
  const d = new Date(iso);
  if (isNaN(d.getTime())) return '';
  const p = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())} ${p(d.getHours())}:${p(d.getMinutes())}`;
}

function fromDto(n: NotificationDto): AppNotification {
  const message = n.message?.trim();
  return {
    id: n.id,
    message: message ? `${n.title} — ${message}` : n.title,
    timestamp: localStamp(n.occurredAt),
    read: !!n.read,
    level: levelOf(n.severity),
    link: n.link?.trim() || ''
  };
}

/**
 * Feeds the topbar bell (see Topbar).
 * - mock mode: sample notifications, plus a new one every 45–90 s while the header is Live.
 * - api mode: the signed-in user's inbox from the Notifications service (GET api/notifications/mine), its unread count
 *   polled every 30 s and on window focus; read / read-all are stored there. Alerts pushed by the app itself (Tracking
 *   desktop alerts) stay local and are listed first.
 */
@Injectable({ providedIn: 'root' })
export class NotificationService {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly api = isMockMode() ? null : `${environment.notificationsApiUrl}api/notifications`;
  private nextId = 1;

  private notificationsSubject = new BehaviorSubject<AppNotification[]>(this.api ? [] : sampleNotifications());

  /** api mode: notifications pushed by the app (not stored in the Notifications service) */
  private local: AppNotification[] = [];
  /** api mode: the inbox as last loaded */
  private server: AppNotification[] = [];
  /** api mode: unread count from GET mine/unread-count (may exceed the loaded list) */
  private serverUnread = 0;
  /** api mode: set after a 401, cleared when the window regains focus while signed in */
  private paused = false;
  private loading = false;

  constructor() {
    if (typeof window === 'undefined') return;
    if (this.api) {
      this.startInbox();
      return;
    }
    // While Live: a new alert every 45–90 s (paused: none arrive)
    const next = () =>
      setTimeout(() => {
        if (isLiveData()) {
          const n = LIVE_POOL[Math.floor(Math.random() * LIVE_POOL.length)];
          this.push(n.message, n.level, n.link);
        }
        next();
      }, 45_000 + Math.random() * 45_000);
    next();
  }

  watch() {
    return this.notificationsSubject.asObservable();
  }

  getAll(): AppNotification[] {
    return this.notificationsSubject.value;
  }

  unreadCount(): number {
    if (this.api) return this.local.filter((n) => !n.read).length + this.serverUnread;
    return this.notificationsSubject.value.filter((n) => !n.read).length;
  }

  push(message: string, level: NotificationLevel, link: string): void {
    const notification: AppNotification = {
      id: `ntf-${this.nextId++}`,
      message,
      timestamp: new Date().toISOString().slice(0, 16).replace('T', ' '),
      read: false,
      level,
      link
    };
    if (this.api) {
      this.local = [notification, ...this.local];
      this.emit();
      return;
    }
    this.notificationsSubject.next([notification, ...this.notificationsSubject.value]);
  }

  markAllRead(): void {
    if (!this.api) {
      this.notificationsSubject.next(this.notificationsSubject.value.map((n) => ({ ...n, read: true })));
      return;
    }
    this.local = this.local.map((n) => ({ ...n, read: true }));
    if (!this.serverUnread && this.server.every((n) => n.read)) {
      this.emit();
      return;
    }
    const before = { server: this.server, unread: this.serverUnread };
    this.server = this.server.map((n) => ({ ...n, read: true }));
    this.serverUnread = 0;
    this.emit();
    this.http.post(`${this.api}/mine/read-all`, {}).subscribe({
      error: (err: HttpErrorResponse) => {
        this.server = before.server;
        this.serverUnread = before.unread;
        this.emit();
        this.failed(err);
      }
    });
  }

  markRead(id: string): void {
    if (!this.api) {
      this.notificationsSubject.next(
        this.notificationsSubject.value.map((n) => (n.id === id ? { ...n, read: true } : n))
      );
      return;
    }
    if (this.local.some((n) => n.id === id)) {
      this.local = this.local.map((n) => (n.id === id ? { ...n, read: true } : n));
      this.emit();
      return;
    }
    const target = this.server.find((n) => n.id === id);
    if (!target || target.read) return;
    this.server = this.server.map((n) => (n.id === id ? { ...n, read: true } : n));
    this.serverUnread = Math.max(0, this.serverUnread - 1);
    this.emit();
    this.http.post(`${this.api}/${encodeURIComponent(id)}/read`, {}).subscribe({
      error: (err: HttpErrorResponse) => {
        this.server = this.server.map((n) => (n.id === id ? { ...n, read: false } : n));
        this.serverUnread++;
        this.emit();
        this.failed(err);
      }
    });
  }

  // ----- api mode -----

  private startInbox(): void {
    this.load();
    setInterval(() => this.poll(), POLL_MS);
    window.addEventListener('focus', () => {
      if (this.paused && this.auth.isLoggedIn()) this.paused = false;
      this.poll();
    });
  }

  private get canCall(): boolean {
    return !this.paused && this.auth.isLoggedIn();
  }

  /** GET mine/unread-count; reloads the list when the count changed. */
  private poll(): void {
    if (!this.canCall || this.loading) return;
    this.http.get<{ unread: number }>(`${this.api}/mine/unread-count`).subscribe({
      next: (r) => {
        const unread = Number(r?.unread ?? 0);
        if (unread !== this.serverUnread) this.load();
      },
      error: (err: HttpErrorResponse) => this.failed(err)
    });
  }

  /** GET mine?limit=50 and the unread count. */
  private load(): void {
    if (!this.canCall || this.loading) return;
    this.loading = true;
    this.http.get<NotificationDto[]>(`${this.api}/mine`, { params: { limit: 50 } }).subscribe({
      next: (rows) => {
        this.server = (rows ?? []).map(fromDto);
        this.http.get<{ unread: number }>(`${this.api}/mine/unread-count`).subscribe({
          next: (r) => {
            this.loading = false;
            this.serverUnread = Number(r?.unread ?? 0);
            this.emit();
          },
          error: (err: HttpErrorResponse) => {
            this.loading = false;
            this.serverUnread = this.server.filter((n) => !n.read).length;
            this.emit();
            this.failed(err);
          }
        });
      },
      error: (err: HttpErrorResponse) => {
        this.loading = false;
        this.failed(err);
      }
    });
  }

  /** A 401 stops polling until the window regains focus while signed in; other errors are only logged. */
  private failed(err: HttpErrorResponse): void {
    if (err?.status === 401) this.paused = true;
    else console.warn('[notifications] request failed', err?.status ?? err);
  }

  private emit(): void {
    this.notificationsSubject.next([...this.local, ...this.server]);
  }
}
