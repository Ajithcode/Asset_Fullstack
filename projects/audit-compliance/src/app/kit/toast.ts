import { Component, Injectable, inject, signal } from '@angular/core';

/** One toast at a time, shown bottom right. Pages put <mk-toast /> in their template and call Toast.show(). */
@Injectable({ providedIn: 'root' })
export class Toast {
  readonly message = signal<string | null>(null);
  private timer: ReturnType<typeof setTimeout> | null = null;

  show(message: string): void {
    this.message.set(message);
    if (this.timer) clearTimeout(this.timer);
    this.timer = setTimeout(() => this.message.set(null), 2600);
  }
}

@Component({
  selector: 'mk-toast',
  standalone: true,
  template: `@if (toast.message(); as m) { <div class="toast" role="status">{{ m }}</div> }`,
  styles: [`.toast { position: fixed; right: 24px; bottom: 24px; z-index: 3100; padding: 12px 16px; border-radius: 10px; background: #1f1b2e; color: #fff; font-size: 13.5px; box-shadow: 0 8px 24px rgba(0,0,0,.18); }`]
})
export class MkToast {
  readonly toast = inject(Toast);
}
