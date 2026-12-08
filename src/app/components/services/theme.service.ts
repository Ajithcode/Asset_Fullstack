import { Injectable, NgZone, inject, signal } from '@angular/core';
import { ACCENTS, Accent, applyColours } from './dark-contrast';

export type AppTheme = 'light' | 'dark';

/** The user's own choice (moon / sun button). Absent: the app follows the browser / OS theme. */
const CHOICE_KEY = 'a360.theme.choice';
/** Accent colour (Appearance panel); Violet when absent. */
const ACCENT_KEY = 'a360.theme.accent';

/**
 * Light / dark theme for the whole app (header, sidebar and every page), applied as `data-theme` on <html>
 * (styles: src/styles.css and the header / sidebar stylesheets).
 *
 * It follows the browser's theme (prefers-color-scheme) and switches live when that changes. The moon / sun
 * button overrides it for this browser until the browser theme changes again: the latest change wins.
 */
@Injectable({ providedIn: 'root' })
export class ThemeService {
  private readonly zone = inject(NgZone);
  private readonly media = typeof window !== 'undefined' && window.matchMedia ? window.matchMedia('(prefers-color-scheme: dark)') : null;
  private readonly state = signal<AppTheme>(this.readChoice() ?? this.systemTheme());
  readonly theme = this.state.asReadonly();
  /** The Appearance choice: Light, Dark, or System (follow the browser / OS theme). */
  private readonly mode = signal<AppTheme | 'system'>(this.readChoice() ?? 'system');
  readonly appearance = this.mode.asReadonly();
  /** Accent colour for the sidebar, buttons, selections and every other violet colour (Violet = the design). */
  private readonly accentState = signal<Accent>(this.readAccent());
  readonly accent = this.accentState.asReadonly();
  readonly accents = ACCENTS;

  setAccent(accent: Accent): void {
    this.accentState.set(accent);
    try {
      if (accent === 'violet') localStorage.removeItem(ACCENT_KEY);
      else localStorage.setItem(ACCENT_KEY, accent);
    } catch {}
    this.apply(this.state());
  }

  private readAccent(): Accent {
    try {
      const v = localStorage.getItem(ACCENT_KEY);
      return ACCENTS.some((a) => a.id === v) ? (v as Accent) : 'violet';
    } catch {
      return 'violet';
    }
  }

  constructor() {
    this.apply(this.state());
    // Browser / OS theme changed: follow it (and drop the user's earlier choice)
    this.media?.addEventListener('change', (e) => {
      this.clearChoice();
      this.mode.set('system');
      this.state.set(e.matches ? 'dark' : 'light');
      this.apply(this.state());
    });
  }

  get isDark(): boolean {
    return this.state() === 'dark';
  }

  toggle(): void {
    this.set(this.isDark ? 'light' : 'dark');
  }

  /** The user's choice: kept for this browser until the browser theme changes. */
  set(theme: AppTheme): void {
    this.mode.set(theme);
    this.state.set(theme);
    this.apply(theme);
    try {
      localStorage.setItem(CHOICE_KEY, theme);
    } catch {}
  }

  /** Appearance panel: Light / Dark keep that theme; System follows the browser / OS theme. */
  setAppearance(choice: AppTheme | 'system'): void {
    if (choice !== 'system') {
      this.set(choice);
      return;
    }
    this.clearChoice();
    this.mode.set('system');
    this.state.set(this.systemTheme());
    this.apply(this.state());
  }

  private apply(theme: AppTheme): void {
    if (typeof document === 'undefined') return;
    document.documentElement.setAttribute('data-theme', theme);
    document.documentElement.setAttribute('data-accent', this.accentState());
    // Every page gets the dark colours / accent (its observer and listeners must not trigger change detection)
    this.zone.runOutsideAngular(() => applyColours(theme === 'dark', this.accentState()));
  }

  private systemTheme(): AppTheme {
    return this.media?.matches ? 'dark' : 'light';
  }

  private readChoice(): AppTheme | null {
    try {
      const v = localStorage.getItem(CHOICE_KEY);
      return v === 'dark' || v === 'light' ? v : null;
    } catch {
      return null;
    }
  }

  private clearChoice(): void {
    try {
      localStorage.removeItem(CHOICE_KEY);
    } catch {}
  }
}
