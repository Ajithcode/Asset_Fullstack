import { Injectable, WritableSignal, computed, signal } from '@angular/core';

/**
 * Live data for the whole app: the "Live" pill in the header. On (the default), the real-time pages keep updating:
 * Real-Time Location markers and timers, Tracking Telemetry readings, simulated IoT events and the IoT utilization
 * auto refresh. Paused, they hold the data on screen as it is until Live is turned on again.
 */

const STORAGE_KEY = 'a360.live';
const GLOBAL_KEY = '__a360LiveData';

function readStored(): boolean {
  try {
    return localStorage.getItem(STORAGE_KEY) !== 'paused';
  } catch {
    return true;
  }
}

/** One switch for the shell and every remote module, even if a remote has its own copy of this library. */
function sharedSwitch(): WritableSignal<boolean> {
  const g = globalThis as unknown as Record<string, WritableSignal<boolean> | undefined>;
  return (g[GLOBAL_KEY] ??= signal(readStored()));
}

/** True while live updates run (plain read for timers and animation loops). */
export function isLiveData(): boolean {
  return sharedSwitch()();
}

// ===== Live tick and drifting values (dashboard numbers move a little while Live, like real readings) =====

const TICK_KEY = '__a360LiveTick';
const TICK_MS = 5000;

/** A counter that goes up every 5 s while Live (one shared timer). Reading it in a template / getter re-renders on each tick. */
export function liveTick(): WritableSignal<number> {
  const g = globalThis as unknown as Record<string, WritableSignal<number> | undefined>;
  let tick = g[TICK_KEY];
  if (!tick) {
    tick = g[TICK_KEY] = signal(0);
    const t = tick;
    if (typeof setInterval !== 'undefined') setInterval(() => isLiveData() && t.update((n) => n + 1), TICK_MS);
  }
  return tick;
}

export interface DriftOptions {
  /** Largest step per tick (e.g. 1 for a count, 0.4 for a percentage). */
  step: number;
  /** Furthest the value may wander from its real value, either way. */
  spread: number;
  min?: number;
  max?: number;
  /** Whole numbers (counts). */
  int?: boolean;
}

const drifts = new Map<string, { tick: number; offset: number }>();

/**
 * `value` plus a small random walk that changes on every live tick and stays within `spread` of the real value, so a
 * KPI looks like a live reading. With Live paused the tick stops and the number holds still. Each `key` drifts on its own.
 */
export function drift(key: string, value: number, o: DriftOptions): number {
  const tick = liveTick()();
  let d = drifts.get(key);
  if (!d) drifts.set(key, (d = { tick, offset: 0 }));
  while (d.tick < tick) {
    d.tick++;
    d.offset = Math.max(-o.spread, Math.min(o.spread, d.offset + (Math.random() * 2 - 1) * o.step));
  }
  let v = value + d.offset;
  if (o.min !== undefined) v = Math.max(o.min, v);
  if (o.max !== undefined) v = Math.min(o.max, v);
  return o.int ? Math.round(v) : Math.round(v * 10) / 10;
}

@Injectable({ providedIn: 'root' })
export class LiveDataService {
  private readonly on = sharedSwitch();

  /** True while live updates run. */
  readonly live = this.on.asReadonly();
  readonly label = computed(() => (this.on() ? 'Live' : 'Paused'));

  set(live: boolean): void {
    this.on.set(live);
    try {
      localStorage.setItem(STORAGE_KEY, live ? 'live' : 'paused');
    } catch {}
  }

  toggle(): void {
    this.set(!this.on());
  }
}
