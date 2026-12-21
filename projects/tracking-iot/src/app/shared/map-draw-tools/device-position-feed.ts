import { Injectable } from '@angular/core';
import { Observable, Subject } from 'rxjs';

/** One location fix for a device, as reported by the location engine / backend. */
export interface DeviceFix {
  deviceId: string;
  lat: number;
  lng: number;
  /** Fix time, epoch ms. */
  at: number;
  /** Accuracy radius, metres. */
  accuracy?: number;
  /** Ground speed, m/s. */
  speed?: number;
}

/**
 * Live device positions for the map drawing tools. Fixes can be fed by calling `push()` (static demo: no backend feed;
 * `poll(url)` / the `feedUrl` input are no-ops). Devices that never get a real fix
 * are simulated by the drawing tools so the map stays alive in demo mode; a device switches to the live feed as soon
 * as its first real fix arrives.
 */
@Injectable({ providedIn: 'root' })
export class DevicePositionFeed {
  private readonly subject = new Subject<DeviceFix>();
  private readonly live = new Set<string>();
  readonly fixes$: Observable<DeviceFix> = this.subject.asObservable();

  push(fix: DeviceFix): void {
    if (!Number.isFinite(fix.lat) || !Number.isFinite(fix.lng)) return;
    this.live.add(fix.deviceId);
    this.subject.next(fix);
  }

  /** True once the backend has reported this device. */
  isLive(deviceId: string): boolean {
    return this.live.has(deviceId);
  }

  /**
   * Static demo: there is no backend feed, so nothing is polled (devices stay simulated by the drawing tools).
   * Kept so callers keep working; returns a function that stops (nothing).
   */
  poll(_url: string, _everyMs = 2000): () => void {
    return () => undefined;
  }
}
