import { Injectable } from '@angular/core';
import { BehaviorSubject } from 'rxjs';
import { isLiveData } from 'shared-ui';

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

// Feeds the topbar bell (see Topbar).
@Injectable({ providedIn: 'root' })
export class NotificationService {
  private nextId = 1;

  private notificationsSubject = new BehaviorSubject<AppNotification[]>(sampleNotifications());

  constructor() {
    // While Live: a new alert every 45–90 s (paused: none arrive)
    if (typeof window === 'undefined') return;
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
    this.notificationsSubject.next([notification, ...this.notificationsSubject.value]);
  }

  markAllRead(): void {
    this.notificationsSubject.next(this.notificationsSubject.value.map((n) => ({ ...n, read: true })));
  }

  markRead(id: string): void {
    this.notificationsSubject.next(
      this.notificationsSubject.value.map((n) => (n.id === id ? { ...n, read: true } : n))
    );
  }
}
