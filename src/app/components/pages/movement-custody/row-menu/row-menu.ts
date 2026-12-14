import { signal } from '@angular/core';

/**
 * Row actions menu (the ⋯ button in list tables). The popup is position:fixed so it is not
 * clipped by the scrolling table wrapper; it opens upward when the row is near the bottom.
 */
export class RowMenu {
  /** Key of the row whose menu is open. */
  readonly open = signal<string | null>(null);
  readonly pos = signal({ top: 0, left: 0, up: false });

  toggle(key: string, ev: Event): void {
    ev.stopPropagation();
    if (this.open() === key) {
      this.close();
      return;
    }
    const el = ev.currentTarget as HTMLElement | null;
    if (el) {
      const r = el.getBoundingClientRect();
      const up = r.bottom + 230 > window.innerHeight;
      // A transformed/filtered ancestor becomes the containing block of position:fixed,
      // so convert the viewport coordinates into that ancestor's coordinates.
      const cb = RowMenu.fixedContainingBlock(el);
      const off = cb ? cb.getBoundingClientRect() : { left: 0, top: 0 };
      const bl = cb ? cb.clientLeft : 0;
      const bt = cb ? cb.clientTop : 0;
      // The app runs at CSS zoom (--app-zoom, 0.94 on laptop widths): measured rects are in screen px,
      // but top/left are applied in CSS px and scaled by the zoom, so divide by it.
      const zoom = parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--app-zoom')) || 1;
      const top = (up ? r.top - 4 : r.bottom + 4) - off.top - bt;
      const left = r.right - off.left - bl;
      this.pos.set({ top: top / zoom, left: left / zoom, up });
    }
    this.open.set(key);
  }

  /** Nearest ancestor that establishes a containing block for position:fixed descendants. */
  private static fixedContainingBlock(el: HTMLElement): HTMLElement | null {
    for (let p = el.parentElement; p && p !== document.body && p !== document.documentElement; p = p.parentElement) {
      const cs = getComputedStyle(p);
      if (
        cs.transform !== 'none' || cs.perspective !== 'none' || cs.filter !== 'none' ||
        (cs.backdropFilter && cs.backdropFilter !== 'none') ||
        /transform|perspective|filter/.test(cs.willChange) ||
        /paint|layout|strict|content/.test(cs.contain) ||
        (cs.containerType && cs.containerType !== 'normal')
      ) {
        return p;
      }
    }
    return null;
  }

  close(): void {
    this.open.set(null);
  }
}
