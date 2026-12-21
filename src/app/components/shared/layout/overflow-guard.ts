/**
 * Wide tables scroll inside their own container, never the page: when a <table> in the page is wider than its parent and no
 * ancestor scrolls it, the parent gets overflow-x: auto. Checked after navigation, DOM changes and window resizes (debounced).
 */
export class OverflowGuard {
  private mo?: MutationObserver;
  private frame = 0;
  private readonly onResize = () => this.schedule();

  constructor(private root: HTMLElement) {}

  start(): void {
    this.mo = new MutationObserver(() => this.schedule());
    this.mo.observe(this.root, { childList: true, subtree: true });
    addEventListener('resize', this.onResize);
    this.schedule();
  }

  stop(): void {
    this.mo?.disconnect();
    removeEventListener('resize', this.onResize);
    cancelAnimationFrame(this.frame);
  }

  schedule(): void {
    cancelAnimationFrame(this.frame);
    this.frame = requestAnimationFrame(() => setTimeout(() => this.check(), 60));
  }

  private check(): void {
    this.root.querySelectorAll('table').forEach((t) => {
      const p = t.parentElement;
      if (!p || p === this.root || p.dataset['piqScroll']) return;
      if (t.offsetWidth <= p.clientWidth + 1) return;
      for (let el: HTMLElement | null = p; el && el !== this.root; el = el.parentElement) {
        if (getComputedStyle(el).overflowX !== 'visible') return; // already scrolls or clips inside the page
      }
      p.style.overflowX = 'auto';
      p.style.maxWidth = '100%';
      p.dataset['piqScroll'] = '1';
    });
  }
}
