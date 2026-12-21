/**
 * Add / Create / New buttons on every page (shell and federated remotes render in the same document):
 * after the click, the form that opens is brought into view and its first field gets focus.
 *  - Modal / drawer: stays where it is (it is fixed to the viewport); only the focus is set.
 *  - Inline form / new page: scrolled smoothly into view below the fixed header (scroll-margin-top), then focused.
 * Nothing happens when the click opens no new input (e.g. it only adds a row that is already visible, or runs an action).
 */
const TRIGGER = /^\s*(\+\s*)?(add|create|new|register|raise|schedule|upload|import)\b|^\s*\+\s*$/i;
const FIELD = 'input:not([type="hidden"]):not([type="checkbox"]):not([type="radio"]):not([disabled]), textarea:not([disabled]), select:not([disabled])';
/** Containers that hold a form, innermost first. */
const FORM_BOX = 'form, [role="dialog"], .modal, .dialog, .drawer, .form-card, .panel, .card, section';
const WATCH_MS = 1500;
const SETTLE_MS = 90;

export class FormReveal {
  private mo?: MutationObserver;
  private before = new WeakSet<Element>();
  private timers: number[] = [];
  private armed = false;
  private readonly onClick = (ev: MouseEvent) => this.handle(ev);

  start(): void {
    document.addEventListener('click', this.onClick, true);
  }

  stop(): void {
    document.removeEventListener('click', this.onClick, true);
    this.disarm();
  }

  private handle(ev: MouseEvent): void {
    const target = (ev.target as Element | null)?.closest?.('button, a, [role="button"], .btn') as HTMLElement | null;
    if (!target || target.closest('[role="dialog"], .modal, .dialog, .drawer') || (target as HTMLButtonElement).disabled) return;
    const label = (target.innerText || target.getAttribute('aria-label') || target.title || '').trim().replace(/\s+/g, ' ');
    if (!label || label.length > 40 || !TRIGGER.test(label)) return;
    this.disarm();
    this.visibleFields().forEach((f) => this.before.add(f));
    this.armed = true;
    let debounce = 0;
    const check = () => {
      if (!this.armed) return;
      const f = this.newField();
      if (f) { this.disarm(); this.reveal(f); }
    };
    this.mo = new MutationObserver(() => {
      clearTimeout(debounce);
      debounce = window.setTimeout(check, SETTLE_MS);
    });
    this.mo.observe(document.body, { childList: true, subtree: true, attributes: true, attributeFilter: ['class', 'style', 'hidden', 'open'] });
    this.timers.push(window.setTimeout(check, 250), window.setTimeout(check, 700), window.setTimeout(() => this.disarm(), WATCH_MS));
  }

  private disarm(): void {
    this.armed = false;
    this.mo?.disconnect();
    this.mo = undefined;
    this.timers.forEach((t) => clearTimeout(t));
    this.timers = [];
  }

  private visibleFields(): HTMLElement[] {
    return Array.from(document.querySelectorAll<HTMLElement>(FIELD)).filter((e) => {
      const r = e.getBoundingClientRect();
      return r.width > 0 && r.height > 0 && getComputedStyle(e).visibility !== 'hidden';
    });
  }

  /** First visible field that was not visible when the button was clicked (overlays first). */
  private newField(): HTMLElement | null {
    const fresh = this.visibleFields().filter((f) => !this.before.has(f));
    return fresh.find((f) => f.closest('[role="dialog"], .modal, .dialog, .drawer')) ?? fresh[0] ?? null;
  }

  private reveal(field: HTMLElement): void {
    const reduce = matchMedia('(prefers-reduced-motion: reduce)').matches;
    const header = document.querySelector('.topbar-bar')?.getBoundingClientRect().height ?? 64;
    let overlay = false;
    for (let el: HTMLElement | null = field; el && el !== document.body; el = el.parentElement) {
      if (getComputedStyle(el).position === 'fixed') { overlay = true; break; }
    }
    if (!overlay) {
      const box = (field.closest(FORM_BOX) as HTMLElement | null) ?? field;
      const r = box.getBoundingClientRect();
      const fr = field.getBoundingClientRect();
      const fits = r.top >= header && r.bottom <= innerHeight;
      const fieldVisible = fr.top >= header + 8 && fr.bottom <= innerHeight - 8;
      if (!fits && !(r.height > innerHeight - header && fieldVisible)) {
        box.style.scrollMarginTop = `${header + 16}px`;
        box.scrollIntoView({ behavior: reduce ? 'auto' : 'smooth', block: r.height > (innerHeight - header) * 0.85 ? 'start' : 'center' });
      }
    }
    if (!field.contains(document.activeElement) && document.activeElement !== field) field.focus({ preventScroll: true });
  }
}
