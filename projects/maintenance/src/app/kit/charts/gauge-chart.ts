import { Component, Input, OnChanges } from '@angular/core';

/**
 * Semi-circle gauge. `value` sits between `min` and `max`; the arc is drawn in `color`,
 * or in a red / amber / green gradient when `bands` is set (health style gauges).
 */
@Component({
  selector: 'ra-gauge-chart',
  standalone: true,
  template: `
    <div class="gauge" [style.width.px]="size">
      <svg [attr.viewBox]="'0 0 200 ' + (bands ? 118 : 110)" role="img" [attr.aria-label]="label + ' ' + display">
        @if (bands) {
          <path [attr.d]="arc(0, 0.33)" fill="none" stroke="#ef4444" stroke-width="16" />
          <path [attr.d]="arc(0.33, 0.66)" fill="none" stroke="#f59e0b" stroke-width="16" />
          <path [attr.d]="arc(0.66, 1)" fill="none" stroke="#22c55e" stroke-width="16" />
          <line [attr.x1]="100" [attr.y1]="100" [attr.x2]="needle.x" [attr.y2]="needle.y" stroke="#1f1d2e" stroke-width="3" stroke-linecap="round" />
          <circle cx="100" cy="100" r="5" fill="#1f1d2e" />
        } @else {
          <path [attr.d]="arc(0, 1)" fill="none" [attr.stroke]="track" stroke-width="18" stroke-linecap="round" />
          @if (ratio > 0) {
            <path [attr.d]="arc(0, ratio)" fill="none" [attr.stroke]="color" stroke-width="18" stroke-linecap="round" />
          }
        }
      </svg>
      <div class="gauge__text" [class.gauge__text--low]="bands">
        <strong>{{ display }}</strong>
        @if (label) { <span>{{ label }}</span> }
      </div>
    </div>
  `,
  styles: [`
    :host { display: inline-block; }
    .gauge { position: relative; max-width: 100%; }
    svg { display: block; width: 100%; height: auto; }
    .gauge__text { position: absolute; left: 0; right: 0; bottom: 4px; display: flex; flex-direction: column; align-items: center; line-height: 1.15; }
    .gauge__text--low { bottom: -30px; }
    .gauge__text strong { font-size: 22px; font-weight: 800; color: #1c1442; }
    .gauge__text span { font-size: 12.5px; font-weight: 600; color: #1c1442; }
  `]
})
export class GaugeChart implements OnChanges {
  @Input({ required: true }) value = 0;
  @Input() min = 0;
  @Input() max = 100;
  /** Text in the middle; defaults to the value */
  @Input() text: string | null = null;
  @Input() label = '';
  @Input() color = '#22c55e';
  @Input() track = '#e6f7ec';
  @Input() size = 170;
  /** Red / amber / green bands with a needle instead of a filled arc */
  @Input() bands = false;

  ratio = 0;
  display = '';
  needle = { x: 100, y: 20 };

  ngOnChanges(): void {
    const span = this.max - this.min || 1;
    this.ratio = Math.max(0, Math.min(1, (this.value - this.min) / span));
    this.display = this.text ?? String(this.value);
    const a = Math.PI * (1 - this.ratio);
    this.needle = { x: 100 + 62 * Math.cos(a), y: 100 - 62 * Math.sin(a) };
  }

  /** Arc path along the top half of a circle (r 80 around 100,100) from one share of the sweep to another */
  arc(from: number, to: number): string {
    const p = (t: number) => {
      const a = Math.PI * (1 - t);
      return `${(100 + 80 * Math.cos(a)).toFixed(2)} ${(100 - 80 * Math.sin(a)).toFixed(2)}`;
    };
    return `M ${p(from)} A 80 80 0 0 1 ${p(to)}`;
  }
}
