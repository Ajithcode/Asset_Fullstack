/**
 * Theme colours for every page of every module: the dark theme and the accent colour (Appearance panel).
 * The pages are light, violet designs with their own colours, so instead of a stylesheet per page this reads each
 * element's real colours and replaces only the ones the theme changes:
 *
 * Accent (any choice but Violet): every violet / purple colour (buttons, sidebar gradient, selected items, tints,
 * borders, focus rings, chart series) moves to the accent's hue, keeping its lightness, so tints stay tints and dark
 * shades stay dark. Other colours (green / red / amber / blue status colours, greys) are not touched.
 *
 * Dark theme:
 * - white / light-grey surfaces become near-black, pastel tints become dark tints of the same hue;
 * - dark text becomes light, coloured text is lifted so it stays readable on the dark surfaces;
 * - light borders and chart grid lines become subtle dark lines;
 * - vivid colours (buttons, status colours, badges, chart series) are kept as designed.
 * The header bar and the sidebar have their own dark design (they still take the accent).
 *
 * Photos, maps and canvases are never touched. Overrides are inline `!important` values, recorded so the pages' own
 * colours come back when the theme returns to light + Violet.
 */

type Rgba = [number, number, number, number];
type Saved = Map<string, [string, string]>;

export type Accent = 'violet' | 'indigo' | 'ocean' | 'teal' | 'emerald' | 'magenta' | 'graphite';

/** Accent colours of the Appearance panel; Violet is the app's own design. */
export const ACCENTS: { id: Accent; label: string; swatch: string }[] = [
  { id: 'violet', label: 'Violet', swatch: '#7c3aed' },
  { id: 'indigo', label: 'Indigo', swatch: '#4f46e5' },
  { id: 'ocean', label: 'Ocean', swatch: '#0b6bde' },
  { id: 'teal', label: 'Teal', swatch: '#0f8f8a' },
  { id: 'emerald', label: 'Emerald', swatch: '#0e8a4f' },
  { id: 'magenta', label: 'Magenta', swatch: '#b31fa3' },
  { id: 'graphite', label: 'Graphite', swatch: '#4b5563' },
];

/** How violet moves to each accent: target hue, saturation factor and how much mid tones darken (1 = unchanged). */
const SHIFTS: Record<Accent, { hue: number; sat: number; light: number } | null> = {
  violet: null,
  indigo: { hue: 240, sat: 1, light: 0.95 },
  ocean: { hue: 213, sat: 1, light: 0.92 },
  teal: { hue: 177, sat: 0.85, light: 0.72 },
  emerald: { hue: 152, sat: 0.8, light: 0.7 },
  magenta: { hue: 304, sat: 0.95, light: 0.92 },
  graphite: { hue: 218, sat: 0.22, light: 0.82 },
};

/** The violet design's base hue (#7c3aed); purples around it keep their offset (a little compressed). */
const BASE_HUE = 262;

/** Never touched: maps, media, and the accent swatches (they show their own colour). */
const NEVER = '.leaflet-container, img, video, canvas, iframe, .topbar-appearance__swatch';
/** Own dark design (header, sidebar): the dark rules skip them, the accent still applies. */
const CHROME = '.sidebar, .topbar-shell, app-alert-popups';
/** The page frame: one dark background behind the cards, as in the reference design. */
const FRAME = 'html, body, app-root, app-layout, .main-area, .layout-content, .topbar-bar, .layout-shell';
const FRAME_BG = 'rgb(11, 11, 15)';

const saved = new Map<Element, Saved>();
/** Elements recoloured only while hovered (their hover style differs). */
const hovered = new Set<Element>();
let observer: MutationObserver | null = null;
let dark = false;
let accent: Accent = 'violet';
let shift: { hue: number; sat: number; light: number } | null = null;

/** Dark theme only (kept for callers that don't set an accent). */
export function applyDarkColours(enable: boolean): void {
  applyColours(enable, accent);
}

/** Applies the dark theme and / or the accent colour to every page; light + Violet restores the pages' own colours. */
export function applyColours(enableDark: boolean, nextAccent: Accent): void {
  if (typeof document === 'undefined') return;
  if (enableDark === dark && nextAccent === accent && (observer || (!dark && accent === 'violet'))) return;
  // No transitions while the colours are swapped: restored styles would otherwise fade from the old override, and the
  // colours read during the fade would be the old ones (e.g. a card left white in the dark theme)
  const pause = document.createElement('style');
  pause.textContent = '*, *::before, *::after { transition: none !important; }';
  document.head.appendChild(pause);
  stop();
  dark = enableDark;
  accent = nextAccent;
  shift = SHIFTS[nextAccent] ?? null;
  document.documentElement.style.colorScheme = dark ? 'dark' : 'light';
  if (dark || shift) {
    recolour(document.documentElement);
    walk(document.body, true);
  }
  void document.body.offsetHeight;
  pause.remove();
  if (!dark && !shift) return;
  observer = new MutationObserver(onMutations);
  observer.observe(document.body, { childList: true, subtree: true, attributes: true, attributeOldValue: true, attributeFilter: ['class'] });
  document.addEventListener('mouseover', onOver, true);
  document.addEventListener('mouseout', onOut, true);
}

function stop(): void {
  observer?.disconnect();
  observer = null;
  document.removeEventListener('mouseover', onOver, true);
  document.removeEventListener('mouseout', onOut, true);
  for (const el of Array.from(hovered)) clearHover(el);
  hovered.clear();
  for (const el of Array.from(saved.keys())) restore(el);
}

// ===== tree walking =====

/** Layout / animation classes that never change colours: toggling them must not re-read the whole page. */
const LAYOUT_CLASSES = new Set(['animating', 'sidebar-collapsed', 'collapsed', 'piq-reveal-pending', 'piq-reveal-play']);

function onlyLayoutClasses(m: MutationRecord): boolean {
  const before = new Set((m.oldValue ?? '').split(/\s+/).filter(Boolean));
  const after = new Set(((m.target as Element).getAttribute('class') ?? '').split(/\s+/).filter(Boolean));
  const changed = [...before].filter((c) => !after.has(c)).concat([...after].filter((c) => !before.has(c)));
  return changed.every((c) => LAYOUT_CLASSES.has(c));
}

function onMutations(list: MutationRecord[]): void {
  for (const m of list) {
    if (m.type === 'childList') {
      m.addedNodes.forEach((n) => n instanceof Element && walk(n, true));
    } else if (m.target instanceof Element && !m.target.closest(NEVER) && !onlyLayoutClasses(m)) {
      // state change (selected row, active tab …): read its own colours again
      walk(m.target, false, true);
    }
  }
}

/** Recolours `root` and its descendants (parents first, so inherited text colours are already changed). */
function walk(root: Element, withAncestors: boolean, refresh = false): void {
  if (withAncestors && root.parentElement && !saved.has(root.parentElement)) recolour(root.parentElement);
  if (root.closest(NEVER)) return;
  const list = [root, ...Array.from(root.querySelectorAll('*'))];
  for (const el of list) {
    if (el.closest(NEVER)) continue;
    if (!refresh) {
      recolour(el);
      continue;
    }
    // Read the element's own colours again. Transitions are paused meanwhile: otherwise the computed value would be
    // the start of a fade from the override back to the page's colour, and that colour would be missed.
    const style = (el as HTMLElement).style;
    if (!style) continue;
    const t = [style.getPropertyValue('transition'), style.getPropertyPriority('transition')];
    style.setProperty('transition', 'none', 'important');
    restore(el);
    recolour(el);
    if (t[0]) style.setProperty('transition', t[0], t[1]);
    else style.removeProperty('transition');
  }
}

function recolour(el: Element): void {
  if (!(el instanceof HTMLElement || el instanceof SVGElement)) return;
  const s = getComputedStyle(el);
  const dk = dark && !el.closest(CHROME);
  if (dk && el.matches(FRAME)) {
    set(el, 'background-color', FRAME_BG);
    set(el, 'color', 'rgb(236, 236, 241)');
    return;
  }
  if (el instanceof SVGElement) {
    if (el instanceof SVGSVGElement) return;
    paint(el, s, 'fill', dk);
    paint(el, s, 'stroke', dk);
    return;
  }
  surface(el, s, dk);
  text(el, s, dk);
  border(el, s, dk);
  shadow(el, s);
}

// ===== colour rules =====

function surface(el: HTMLElement, s: CSSStyleDeclaration, dk: boolean): void {
  const image = s.backgroundImage;
  if (image && image !== 'none' && image.includes('gradient')) {
    const stops = (image.match(/rgba?\([^)]+\)/g) ?? []).map(parse).filter((c): c is Rgba => !!c);
    // dark theme: a light gradient (soft card / header wash) becomes a flat dark surface
    if (dk && stops.length && stops.every((c) => c[3] < 0.15 || isLightSurface(accented(c)))) {
      set(el, 'background-image', 'none');
      const first = stops.find((c) => c[3] >= 0.15) ?? stops[0];
      set(el, 'background-color', css(darkSurface(accented(first))));
      return;
    }
    // vivid gradients (sidebar, buttons, selected items) take the accent
    const next = accentedList(image);
    if (next !== image) set(el, 'background-image', next);
    return;
  }
  const bg = parse(s.backgroundColor);
  if (!bg || bg[3] === 0) return;
  let next = accented(bg);
  if (dk && next[3] >= 0.15 && isLightSurface(next)) next = darkSurface(next);
  if (!same(next, bg)) set(el, 'background-color', css(next));
}

function text(el: HTMLElement, s: CSSStyleDeclaration, dk: boolean): void {
  const c = parse(s.color);
  if (!c) return;
  // near-black navy body text is the ink colour, not the accent: it stays
  let next = hsl(c)[2] < 0.22 ? c : accented(c);
  if (dk) next = lightText(next) ?? next;
  if (!same(next, c)) set(el, 'color', css(next));
}

function border(el: HTMLElement, s: CSSStyleDeclaration, dk: boolean): void {
  for (const side of ['top', 'right', 'bottom', 'left']) {
    if (parseFloat(s.getPropertyValue(`border-${side}-width`)) <= 0) continue;
    const c = parse(s.getPropertyValue(`border-${side}-color`));
    if (!c) continue;
    let next = accented(c);
    if (dk && isLightSurface(next)) next = darkLine(next);
    if (!same(next, c)) set(el, `border-${side}-color`, css(next));
  }
  const o = parse(s.outlineColor);
  if (o && s.outlineStyle !== 'none') {
    let next = accented(o);
    if (dk && isLightSurface(next)) next = darkLine(next);
    if (!same(next, o)) set(el, 'outline-color', css(next));
  }
}

/** Focus rings, glows and inset outlines take the accent. */
function shadow(el: HTMLElement, s: CSSStyleDeclaration): void {
  if (!shift || !s.boxShadow || s.boxShadow === 'none') return;
  const next = accentedList(s.boxShadow);
  if (next !== s.boxShadow) set(el, 'box-shadow', next);
}

/** SVG icons and charts: accent first; dark theme: dark labels become light, light grid lines / tracks dark. */
function paint(el: SVGElement, s: CSSStyleDeclaration, prop: 'fill' | 'stroke', dk: boolean): void {
  const c = parse(s.getPropertyValue(prop));
  if (!c || c[3] === 0) return;
  let next = accented(c);
  if (dk) {
    if (isLightSurface(next)) next = prop === 'fill' && el.tagName.toLowerCase() !== 'text' ? darkSurface(next) : darkLine(next);
    else next = lightText(next) ?? next;
  }
  if (!same(next, c)) set(el, prop, css(next));
}

// ===== accent =====

/** A violet / purple colour moved to the accent's hue (other colours unchanged). */
function accented(c: Rgba): Rgba {
  if (!shift) return c;
  const [h, s, l] = hsl(c);
  if (s < 0.18 || h < 240 || h > 300) return c;
  const hue = (shift.hue + (h - BASE_HUE) * 0.4 + 360) % 360;
  // mid tones (buttons, icons) darken for light hues such as teal / emerald; pale tints and dark shades keep theirs
  const light = Math.max(0, Math.min(1, l + (shift.light - 1) * l * (1 - l) * 2));
  return rgb(hue, Math.min(1, s * shift.sat), light, c[3]);
}

/** Every colour inside a gradient / shadow value moved to the accent. */
function accentedList(value: string): string {
  if (!shift) return value;
  return value.replace(/rgba?\([^)]+\)/g, (m) => {
    const c = parse(m);
    return c ? css(accented(c)) : m;
  });
}

// ===== dark theme =====

/** White, light grey or a pastel tint (not a vivid colour). */
function isLightSurface(c: Rgba): boolean {
  const [, s, l] = hsl(c);
  return (s < 0.25 && l > 0.6) || l > 0.82;
}

function darkSurface(c: Rgba): Rgba {
  const [h, s, l] = hsl(c);
  // white → #141418-ish cards; pastel tints keep their hue as a dark tint
  const nl = 0.075 + (1 - l) * 0.8;
  const neutral = s < 0.12;
  return rgb(neutral ? 240 : h, neutral ? 0.1 : Math.min(0.55, s * 0.6), nl, c[3]);
}

function darkLine(c: Rgba): Rgba {
  const [h, s, l] = hsl(c);
  const neutral = s < 0.12;
  return rgb(neutral ? 240 : h, neutral ? 0.06 : Math.min(0.45, s * 0.5), 0.16 + (1 - l) * 0.45, c[3]);
}

/** Dark text → light; coloured text lifted so it reads on dark surfaces; light text unchanged. */
function lightText(c: Rgba): Rgba | null {
  const [h, s, l] = hsl(c);
  // grey and very dark (navy, near-black) text: near-white, with only a hint of its hue
  if (s < 0.25 || l < 0.34) return l < 0.62 ? rgb(h, Math.min(s, 0.3) * 0.4, 0.95 - l * 0.5, c[3]) : null;
  // coloured text (purple links, green / red values): same hue, light enough to read on dark surfaces
  return l < 0.66 ? rgb(h, Math.min(1, s), Math.max(0.72, l + 0.25), c[3]) : null;
}

// ===== hover (hover backgrounds on rows, menu items, buttons …) =====

function onOver(e: Event): void {
  let el = e.target instanceof Element ? e.target : null;
  for (let i = 0; el && el !== document.body && i < 6; i++, el = el.parentElement) {
    if (el.closest(NEVER) || hovered.has(el) || !(el instanceof HTMLElement)) continue;
    const bg = parse(getComputedStyle(el).backgroundColor);
    if (!bg || bg[3] === 0) continue;
    // its current (hover) background is one the theme changes: it wasn't when the page was recoloured
    let next = accented(bg);
    if (dark && !el.closest(CHROME) && next[3] >= 0.15 && isLightSurface(next)) next = darkSurface(next);
    if (!same(next, bg)) {
      hovered.add(el);
      setHover(el, 'background-color', css(next));
    }
  }
}

function onOut(e: Event): void {
  const to = (e as MouseEvent).relatedTarget as Node | null;
  for (const el of Array.from(hovered)) {
    if (to && el.contains(to)) continue;
    hovered.delete(el);
    clearHover(el);
  }
}

function setHover(el: HTMLElement, prop: string, value: string): void {
  if (saved.get(el)?.has(prop)) return;
  el.style.setProperty('--dk-hover', '1');
  el.style.setProperty(prop, value, 'important');
}

function clearHover(el: Element): void {
  const h = (el as HTMLElement).style;
  if (h?.getPropertyValue('--dk-hover')) {
    h.removeProperty('background-color');
    h.removeProperty('--dk-hover');
  }
}

// ===== inline overrides =====

function set(el: Element, prop: string, value: string): void {
  const style = (el as HTMLElement).style;
  let rec = saved.get(el);
  if (!rec) saved.set(el, (rec = new Map()));
  if (!rec.has(prop)) rec.set(prop, [style.getPropertyValue(prop), style.getPropertyPriority(prop)]);
  style.setProperty(prop, value, 'important');
}

function restore(el: Element): void {
  const rec = saved.get(el);
  if (!rec) return;
  const style = (el as HTMLElement).style;
  for (const [prop, [value, priority]] of rec) {
    if (value) style.setProperty(prop, value, priority);
    else style.removeProperty(prop);
  }
  saved.delete(el);
}

// ===== colour maths =====

function same(a: Rgba, b: Rgba): boolean {
  return Math.round(a[0]) === Math.round(b[0]) && Math.round(a[1]) === Math.round(b[1]) && Math.round(a[2]) === Math.round(b[2]) && Math.abs(a[3] - b[3]) < 0.01;
}

function parse(c: string): Rgba | null {
  if (!c) return null;
  let m = c.match(/rgba?\(\s*([\d.]+)[,\s]+([\d.]+)[,\s]+([\d.]+)(?:[,\s/]+([\d.]+%?))?\s*\)/);
  if (m) return [+m[1], +m[2], +m[3], alpha(m[4])];
  m = c.match(/color\(srgb\s+([\d.]+)\s+([\d.]+)\s+([\d.]+)(?:\s*\/\s*([\d.]+%?))?\s*\)/);
  if (m) return [+m[1] * 255, +m[2] * 255, +m[3] * 255, alpha(m[4])];
  return null;
}

function alpha(a: string | undefined): number {
  if (a === undefined) return 1;
  return a.endsWith('%') ? parseFloat(a) / 100 : parseFloat(a);
}

function css(c: Rgba): string {
  const [r, g, b] = [Math.round(c[0]), Math.round(c[1]), Math.round(c[2])];
  return c[3] >= 1 ? `rgb(${r}, ${g}, ${b})` : `rgba(${r}, ${g}, ${b}, ${c[3]})`;
}

function hsl([r, g, b]: Rgba): [number, number, number] {
  r /= 255;
  g /= 255;
  b /= 255;
  const max = Math.max(r, g, b);
  const min = Math.min(r, g, b);
  const l = (max + min) / 2;
  if (max === min) return [0, 0, l];
  const d = max - min;
  const s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
  const h = max === r ? (g - b) / d + (g < b ? 6 : 0) : max === g ? (b - r) / d + 2 : (r - g) / d + 4;
  return [h * 60, s, l];
}

function rgb(h: number, s: number, l: number, a: number): Rgba {
  const k = (n: number) => (n + h / 30) % 12;
  const f = (n: number) => l - s * Math.min(l, 1 - l) * Math.max(-1, Math.min(k(n) - 3, 9 - k(n), 1));
  return [Math.round(f(0) * 255), Math.round(f(8) * 255), Math.round(f(4) * 255), a];
}
