import { Component, Input, OnChanges } from '@angular/core';
import { ArrowDown, ArrowUp, Check, ChevronRight, LucideAngularModule, MapPin, X } from 'lucide-angular';
import { DonutChart } from '../kit/charts/donut-chart';
import { CartesianChart } from '../kit/charts/cartesian-chart';
import { ChartSeries, ChartSlice, ValueFormat, compactNumber } from '../kit/charts/chart-utils';
import {
  ActionsWidget, AlertsWidget, BadgeWidget, Cell, ChartWidget, ChecklistWidget, DonutWidget, GaugeWidget, HBarsWidget, LeadWidget,
  MapWidget, StackBarsWidget, StatsWidget, TableWidget, TONE_COLOR, TilesWidget, Tone, Widget,
} from './board.model';

const FORMATS: Record<string, ValueFormat> = {
  num: compactNumber,
  pct: (v) => `${Number(v.toFixed(1))}%`,
  inrM: (v) => `${Number(v.toFixed(2))}`,
  k: (v) => (v >= 1000 ? `${Number((v / 1000).toFixed(1))}K` : `${v}`),
};

type CellObj = Exclude<Cell, string>;

/** Draws one widget of an overview panel (donut, chart, bars, gauge, table, alerts, tiles, ...) */
@Component({
  selector: 'ov-widget',
  standalone: true,
  imports: [LucideAngularModule, DonutChart, CartesianChart],
  styleUrls: ['./ov-widget.css'],
  template: `
    @if (donut; as d) {
      <div class="w-donut">
        <ra-donut-chart [slices]="slices" [centerValue]="d.center" [centerLabel]="d.centerLabel ?? ''" [size]="150" [thickness]="26"
          legend="none" [showPercent]="false" [ariaLabel]="d.centerLabel ?? d.center" />
        <ul class="legend">
          @for (s of d.slices; track s.name; let i = $index) {
            <li>
              <i [style.background]="color(s.tone)"></i><span class="name" [title]="s.name">{{ wrapName(s.name) }}</span>
              @if (!d.noValues || s.text) { <b>{{ s.text ?? fmt(s.value) }}</b> }
              @if (s.pct !== '') { <em>{{ s.pct ?? '(' + share(i) + ')' }}</em> }
            </li>
          }
        </ul>
      </div>
    }

    @if (chart; as c) {
      <div class="w-chart">
        <ra-cartesian-chart [labels]="c.labels" [series]="series" [kind]="c.mark" [height]="c.height ?? 190" [min]="c.min ?? 0" [max]="c.max ?? null"
          [rightMin]="c.rightMin ?? 0" [rightMax]="c.rightMax ?? null" [format]="format(c.format)" [rightFormat]="format(c.rightFormat)"
          [yTitle]="c.yTitle ?? ''" [showValues]="!!c.showValues" [stacked]="!!c.stacked || perBar" [legend]="perBar ? false : (c.legend ?? series.length > 1)" />
        @if (c.badge) { <span class="badge" [style.top.px]="badgeTop">{{ c.badge }}</span> }
      </div>
    }

    @if (hbars; as h) {
      <div class="w-hbars" [class.big]="h.big" [class.icons]="hasIcons(h)">
        @for (r of h.rows; track r.label; let i = $index) {
          <div class="hrow">
            @if (r.icon) { <lucide-icon class="ricon" [img]="r.icon" [size]="16" /> }
            <span class="hlabel">{{ r.label }}</span>
            <span class="track"><span [style.width.%]="r.pct" [style.background]="barColor(h, i, r.tone)"></span></span>
            <span class="hval">{{ r.value }}</span>
          </div>
        }
      </div>
    }

    @if (stack; as s) {
      <div class="w-stack">
        <div class="rows">
          @for (r of s.rows; track r.label) {
            <div class="srow">
              <span class="hlabel">{{ r.label }}</span>
              <span class="strack">
                @for (p of r.parts; track $index) { <span [style.flex-grow]="p" [style.background]="color(s.tones[$index])"></span> }
                <span [style.flex-grow]="stackRest(s, r.parts)"></span>
              </span>
              <b>{{ r.total }}</b>
            </div>
          }
        </div>
        <ul class="legend legend--side">
          @for (n of s.names; track n; let i = $index) { <li><i [style.background]="color(s.tones[i])"></i><span class="name">{{ n }}</span></li> }
        </ul>
      </div>
    }

    @if (gauge; as g) {
      <div class="w-gauge">
        <div class="gauge">
          <svg viewBox="0 0 200 112" role="img" [attr.aria-label]="g.label + ' ' + g.text">
            <path [attr.d]="arc(0, 1)" fill="none" stroke="#e5e7eb" stroke-width="20" />
            @for (seg of gaugeSegs; track $index) {
              <path [attr.d]="arc(seg.from, seg.to)" fill="none" [attr.stroke]="seg.color" stroke-width="20" />
            }
          </svg>
          <div class="gtext"><strong>{{ g.text }}</strong><span>{{ g.label }}</span></div>
        </div>
        @if (g.stats?.length) {
          <ul class="stats boxed">
            @for (r of g.stats; track r.label) {
              <li>@if (r.icon) { <lucide-icon [img]="r.icon" [size]="18" [style.color]="color(r.tone ?? 'green')" /> }
                <span class="name">{{ r.label }}</span><b [style.color]="r.valueTone ? color(r.valueTone) : null">{{ r.value }}</b></li>
            }
          </ul>
        }
      </div>
    }

    @if (stats; as s) {
      <ul class="stats boxed">
        @for (r of s.rows; track r.label) {
          <li>@if (r.icon) { <lucide-icon [img]="r.icon" [size]="18" [style.color]="color(r.tone ?? 'green')" /> }
            <span class="name">{{ r.label }}</span><b [style.color]="r.valueTone ? color(r.valueTone) : null">{{ r.value }}</b></li>
        }
      </ul>
    }

    @if (table; as t) {
      <div class="w-table">
        @if (t.tabs?.length) {
          <div class="tabs" role="tablist">
            @for (tab of t.tabs; track tab.label; let i = $index) {
              <button type="button" role="tab" [class.on]="tabIndex === i" [attr.aria-selected]="tabIndex === i" (click)="tabIndex = i">{{ tab.label }}</button>
            }
          </div>
        }
        <div class="scroll">
          <table>
            <thead><tr>@for (col of t.columns; track col.label) { <th [style.text-align]="col.align ?? 'left'">{{ col.label }}</th> }</tr></thead>
            <tbody>
              @for (row of visibleRows(t); track $index) {
                <tr>
                  @for (cell of row; track $index; let ci = $index) {
                    <td [style.text-align]="t.columns[ci]?.align ?? 'left'">
                      @if (obj(cell); as o) {
                        @if (o.checkbox) { <input type="checkbox" [attr.aria-label]="'Select ' + o.text" /> }
                        @if (o.rank) { <span class="rank" [class]="'rank rank--' + o.rank">{{ o.rank }}</span> }
                        @if (o.avatar) { <span class="avatar">{{ o.avatar }}</span> }
                        @if (o.thumb) { <span class="thumb"><lucide-icon [img]="o.thumb" [size]="16" /></span> }
                        @if (o.icon && !o.status) { <lucide-icon class="cicon" [img]="o.icon" [size]="16" [style.color]="o.iconTone ? color(o.iconTone) : null" /> }
                        @if (o.health !== undefined) { <span class="health" [style.border-color]="color(o.healthTone ?? 'green')"></span> }
                        @if (o.actions) {
                          <span class="acts"><button type="button" class="ok" aria-label="Approve" [disabled]="live && !o.onApprove" (click)="o.onApprove?.()"><lucide-icon [img]="Check" [size]="16" /></button>
                            <button type="button" class="no" aria-label="Reject" [disabled]="live && !o.onReject" (click)="o.onReject?.()"><lucide-icon [img]="X" [size]="16" /></button></span>
                        } @else if (o.check) {
                          <span class="tick"><lucide-icon [img]="Check" [size]="14" /></span>
                        } @else if (o.progress !== undefined) {
                          <span class="prog"><span class="track"><span [style.width.%]="o.progress" [style.background]="color(o.progressTone ?? 'purple')"></span></span>{{ o.text }}</span>
                        } @else if (o.pill) {
                          <span class="pill" [class]="'pill pill--' + o.pill">{{ o.text }}</span>
                        } @else if (o.status) {
                          <span class="status" [class]="'status status--' + o.status">@if (o.icon) { <lucide-icon [img]="o.icon" [size]="13" /> }{{ o.text }}</span>
                        } @else if (o.text) {
                          <span [class.b]="o.bold" [style.color]="o.tone ? color(o.tone) : null">{{ o.text }}</span>
                        }
                      } @else { {{ cell }} }
                    </td>
                  }
                </tr>
              }
            </tbody>
          </table>
        </div>
        @if (t.button) {
          <div class="tbl-foot"><button type="button" class="outline">@if (t.button.icon) { <lucide-icon [img]="t.button.icon" [size]="16" /> }{{ t.button.label }}</button></div>
        }
      </div>
    }

    @if (alerts; as a) {
      <ul class="w-alerts" [class.plain]="a.plain">
        @for (it of a.items; track it.text) {
          <li [class.soft]="it.soft" [class.link]="!!it.onClick" [style.--tone]="color(it.tone)" [attr.role]="it.onClick ? 'button' : null"
            [attr.tabindex]="it.onClick ? 0 : null" (click)="it.onClick?.()" (keydown.enter)="it.onClick?.()">
            @if (it.num) { <span class="num" [style.background]="color(it.tone)">{{ it.num }}</span> }
            @else { <lucide-icon class="aicon" [img]="it.icon" [size]="20" [style.color]="color(it.tone)" /> }
            <span class="atext">@if (it.strong) { <b>{{ it.strong }}</b> }{{ it.text }}</span>
            @if (it.chevron) { <lucide-icon class="chev" [img]="ChevronRight" [size]="16" /> }
          </li>
        }
      </ul>
    }

    @if (tiles; as t) {
      <div class="w-tiles" [style.--cols]="t.cols ?? t.items.length" [class.inline]="t.inline">
        @for (x of t.items; track x.label) {
          <div class="tile">
            <lucide-icon class="ticon" [img]="x.icon" [size]="t.inline ? 34 : 30" [style.color]="color(x.tone ?? 'purple')" />
            <div class="ttext">
              <span class="tlabel">{{ x.label }}</span>
              <strong [style.color]="x.valueTone ? color(x.valueTone) : null">{{ x.value }}</strong>
              @if (x.sub) { <span class="tsub">{{ x.sub }}</span> }
              @if (x.delta) {
                <span class="delta" [class.good]="x.good !== false" [class.bad]="x.good === false">
                  <lucide-icon [img]="x.delta.trim().startsWith('-') ? ArrowDown : ArrowUp" [size]="14" />{{ x.delta }}</span>
              }
              @if (x.note) { <span class="tsub">{{ x.note }}</span> }
            </div>
          </div>
        }
      </div>
    }

    @if (lead; as l) {
      <div class="w-lead">
        @if (l.icon) { <lucide-icon [img]="l.icon" [size]="44" [style.color]="color(l.tone ?? 'purple')" /> }
        <strong>{{ l.value }}</strong>
        @if (l.label) { <span class="llabel">{{ l.label }}</span> }
        @if (l.delta) {
          <span class="delta" [class.good]="l.good !== false" [class.bad]="l.good === false">
            <lucide-icon [img]="l.delta.trim().startsWith('-') ? ArrowDown : ArrowUp" [size]="15" />{{ l.delta }}</span>
        }
        @if (l.note) { <span class="lnote">{{ l.note }}</span> }
      </div>
    }

    @if (badge; as b) {
      <div class="w-badge" [style.--tone]="color(b.tone)">
        @if (b.icon) { <lucide-icon [img]="b.icon" [size]="28" /> }
        <strong>{{ b.value }}</strong><span>{{ b.label }}</span>
      </div>
    }

    @if (map; as m) {
      <div class="w-map" role="img" aria-label="Site map">
        <svg viewBox="0 0 100 80" preserveAspectRatio="none" aria-hidden="true">
          <path d="M0 0 H100 V80 H0 Z" fill="#dbeafe" />
          <path d="M8 80 L14 62 L30 56 L44 46 L58 40 L66 28 L74 18 L82 6 L90 4 L94 14 L92 30 L96 44 L100 50 V80 Z" fill="#f1f5f9" stroke="#cbd5e1" stroke-width="0.6" />
        </svg>
        @for (p of m.pins; track $index) {
          <lucide-icon class="pin" [img]="MapPin" [size]="24" [style.left.%]="p.x" [style.top.%]="p.y" />
        }
      </div>
    }

    @if (checklist; as c) {
      <ul class="w-check">
        @for (it of checkItems; track it.text) {
          <li><label><input type="checkbox" [checked]="it.done" (change)="it.done = !it.done" /><span>{{ it.text }}</span></label></li>
        }
      </ul>
    }

    @if (actions; as a) {
      <div class="w-actions">
        @for (it of a.items; track it.label) {
          <button type="button"><lucide-icon [img]="it.icon" [size]="26" /><span>{{ it.label }}</span></button>
        }
      </div>
    }
  `,
})
export class OvWidget implements OnChanges {
  @Input({ required: true }) w!: Widget;
  /** Board fed by the API: buttons without a handler are disabled instead of doing nothing */
  @Input() live = false;

  protected readonly ArrowUp = ArrowUp;
  protected readonly ArrowDown = ArrowDown;
  protected readonly ChevronRight = ChevronRight;
  protected readonly Check = Check;
  protected readonly X = X;
  protected readonly MapPin = MapPin;

  donut: DonutWidget | null = null;

  /** Lets long legend names like "Equipment/Asset" wrap after the slash instead of running into the value column. */
  wrapName(name: string): string {
    return name.split('/').join('/' + String.fromCharCode(8203)); // zero-width space = line-break opportunity
  }
  chart: ChartWidget | null = null;
  hbars: HBarsWidget | null = null;
  stack: StackBarsWidget | null = null;
  gauge: GaugeWidget | null = null;
  stats: StatsWidget | null = null;
  table: TableWidget | null = null;
  alerts: AlertsWidget | null = null;
  tiles: TilesWidget | null = null;
  lead: LeadWidget | null = null;
  badge: BadgeWidget | null = null;
  map: MapWidget | null = null;
  checklist: ChecklistWidget | null = null;
  actions: ActionsWidget | null = null;

  slices: ChartSlice[] = [];
  series: ChartSeries[] = [];
  gaugeSegs: { from: number; to: number; color: string }[] = [];
  checkItems: { text: string; done: boolean }[] = [];
  badgeTop = 0;
  /** Single bar series drawn with one colour per bar */
  perBar = false;
  tabIndex = 0;

  ngOnChanges(): void {
    const w = this.w;
    this.donut = w.kind === 'donut' ? w : null;
    this.chart = w.kind === 'chart' ? w : null;
    this.hbars = w.kind === 'hbars' ? w : null;
    this.stack = w.kind === 'stack-bars' ? w : null;
    this.gauge = w.kind === 'gauge' ? w : null;
    this.stats = w.kind === 'stats' ? w : null;
    this.table = w.kind === 'table' ? w : null;
    this.alerts = w.kind === 'alerts' ? w : null;
    this.tiles = w.kind === 'tiles' ? w : null;
    this.lead = w.kind === 'lead' ? w : null;
    this.badge = w.kind === 'badge' ? w : null;
    this.map = w.kind === 'map' ? w : null;
    this.checklist = w.kind === 'checklist' ? w : null;
    this.actions = w.kind === 'actions' ? w : null;

    if (w.kind === 'donut') this.slices = w.slices.map((s) => ({ name: s.name, value: s.value, color: TONE_COLOR[s.tone] }));
    if (w.kind === 'chart') {
      this.series = w.series.map((s, i) => ({ ...s, color: s.color ?? TONE_COLOR[s.tone ?? (['purple', 'blue', 'green', 'orange'] as Tone[])[i % 4]] }));
      // One colour per bar: split the single series into one stacked series per bar
      const one = w.series[0];
      this.perBar = !!w.barTones?.length && w.series.length === 1;
      if (this.perBar && one) {
        this.series = w.labels.map((label, i) => ({
          name: label.replace(/\n/g, ' '), type: 'bar' as const, color: TONE_COLOR[w.barTones![i % w.barTones!.length]],
          values: w.labels.map((_, j) => (j === i ? one.values[j] ?? 0 : 0)),
        }));
      }
      this.badgeTop = this.computeBadgeTop(w);
    }
    if (w.kind === 'gauge') this.gaugeSegs = this.segments(w);
    if (w.kind === 'checklist') this.checkItems = w.items.map((i) => ({ text: i.text, done: !!i.done }));
  }

  color(t: Tone): string {
    return TONE_COLOR[t];
  }

  fmt(v: number): string {
    return v.toLocaleString('en-US');
  }

  format(f?: string): ValueFormat {
    return FORMATS[f ?? 'num'] ?? compactNumber;
  }

  share(i: number): string {
    const d = this.donut;
    if (!d) return '';
    const total = d.slices.reduce((a, s) => a + s.value, 0) || 1;
    return `${((d.slices[i].value / total) * 100).toFixed(1)}%`;
  }

  barColor(h: HBarsWidget, i: number, tone?: Tone): string {
    if (tone) return TONE_COLOR[tone];
    if (!h.ramp) return '#7c3aed';
    // purple ramp: strong for the first row, lighter down the list
    const alpha = Math.max(0.28, 1 - i * 0.14);
    return `rgba(124, 58, 237, ${alpha})`;
  }

  hasIcons(h: HBarsWidget): boolean {
    return h.rows.some((r) => !!r.icon);
  }

  stackRest(s: StackBarsWidget, parts: number[]): number {
    const max = Math.max(...s.rows.map((r) => r.parts.reduce((a, b) => a + b, 0)));
    return Math.max(0, max - parts.reduce((a, b) => a + b, 0));
  }

  obj(c: Cell): CellObj | null {
    return typeof c === 'string' ? null : c;
  }

  visibleRows(t: TableWidget): Cell[][] {
    const tab = t.tabs?.[this.tabIndex];
    if (!tab?.match || t.tabColumn === undefined) return t.rows;
    const col = t.tabColumn;
    return t.rows.filter((r) => {
      const c = r[col];
      return (typeof c === 'string' ? c : c?.text ?? '') === tab.match;
    });
  }

  /** Arc on the gauge's half circle from `a` to `b` (0..1, left to right) */
  arc(a: number, b: number): string {
    const pt = (t: number) => {
      const ang = Math.PI * (1 - t);
      return `${(100 + 80 * Math.cos(ang)).toFixed(2)} ${(100 - 80 * Math.sin(ang)).toFixed(2)}`;
    };
    return `M ${pt(a)} A 80 80 0 0 1 ${pt(b)}`;
  }

  private segments(g: GaugeWidget): { from: number; to: number; color: string }[] {
    const r = Math.min(1, Math.max(0, g.value / 100));
    if (g.style === 'health') {
      // green up to the value, then the amber / red warning tail
      return [
        { from: 0, to: Math.min(r, 0.8), color: '#22a33a' },
        { from: 0.8, to: 0.92, color: '#facc15' },
        { from: 0.92, to: 1, color: '#ef4444' },
      ];
    }
    return [
      { from: 0, to: Math.max(0, r - 0.03), color: '#3cb043' },
      { from: Math.max(0, r - 0.03), to: r, color: '#facc15' },
    ];
  }

  /** Puts the value badge level with the last point of the first line */
  private computeBadgeTop(c: ChartWidget): number {
    const s = c.series[0];
    if (!c.badge || !s || c.max === undefined) return 8;
    const last = s.values[s.values.length - 1] ?? 0;
    const min = c.min ?? 0;
    const h = c.height ?? 190;
    const plotH = h - 16 - 29;
    const y = 16 + plotH - ((last - min) / (c.max - min || 1)) * plotH;
    return Math.max(0, y - 34);
  }
}
