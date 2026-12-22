import { Injectable, signal } from '@angular/core';

export type Theme = 'light' | 'dark';

/** The user's own choice (topbar toggle), kept in this browser. */
const STORAGE_KEY = 'a360.theme';

/**
 * Light / dark theme for the whole app (shell and every module, as `data-theme` on <html>; the dark styles are in
 * src/styles.css). The default is always LIGHT: the browser / OS colour scheme is ignored. Dark is only on after the
 * user clicks the topbar toggle, and that choice is remembered (localStorage, wrapped in try/catch). src/index.html
 * applies the same choice before the app starts, so a page load never flashes the other theme.
 */
@Injectable({ providedIn: 'root' })
export class ThemeService {
  readonly theme = signal<Theme>(this.initial());

  constructor() {
    this.apply(this.theme());
  }

  toggle(): void {
    const next: Theme = this.theme() === 'dark' ? 'light' : 'dark';
    try {
      localStorage.setItem(STORAGE_KEY, next);
    } catch {
      /* storage blocked: the choice lasts for this page only */
    }
    this.theme.set(next);
    this.apply(next);
  }

  private initial(): Theme {
    try {
      return localStorage.getItem(STORAGE_KEY) === 'dark' ? 'dark' : 'light';
    } catch {
      return 'light';
    }
  }

  private apply(theme: Theme): void {
    if (typeof document !== 'undefined') document.documentElement.dataset['theme'] = theme;
  }
}
