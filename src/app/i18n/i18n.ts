/**
 * App-wide language switch (ported from the People360 demo, adapted for the Asset360 shell + federated remotes).
 *
 * The app's templates and mock data are English. When another language is chosen, this translator walks the DOM and
 * swaps every text node (and placeholder / title / aria-label) for its translation from /i18n/<lang>.json, and keeps
 * doing so for anything Angular renders or updates later (MutationObserver). Switching back to English restores the
 * original text. Arabic also sets dir="rtl".
 *
 * Dictionary keys are the English text with whitespace collapsed and numbers replaced by {0}, {1}, ... Text that is
 * not found whole is retried without leading symbols / trailing punctuation, then split on separators such as " · "
 * and ": " and translated piece by piece. Month / weekday names in dates are translated word by word.
 * Add `data-no-i18n` to an element to keep it untranslated.
 */
import { Injectable, NgZone, inject, signal } from '@angular/core';

export type Lang = 'en' | 'ar' | 'hi' | 'ta' | 'fr' | 'es' | 'de';
export const LANG_KEY = 'a360.lang';
export const LANGUAGES: { code: Lang; name: string; native: string }[] = [
  { code: 'en', name: 'English', native: 'English' },
  { code: 'ar', name: 'Arabic', native: 'العربية' },
  { code: 'hi', name: 'Hindi', native: 'हिन्दी' },
  { code: 'ta', name: 'Tamil', native: 'தமிழ்' },
  { code: 'fr', name: 'French', native: 'Français' },
  { code: 'es', name: 'Spanish', native: 'Español' },
  { code: 'de', name: 'German', native: 'Deutsch' },
];
/** Language in effect (read by the user menu). */
export const currentLang = signal<Lang>('en');
/** Bump when a public/i18n/<lang>.json changes (dictionaries are cached with force-cache). Keep in sync with index.html. */
export const DICT_VERSION = '20261208b';
const RTL: Lang[] = ['ar'];
const ATTRS = ['placeholder', 'title', 'aria-label'];
const SKIP = 'script, style, code, pre, [data-no-i18n], [contenteditable="true"]';

const NUM = /(?<![A-Za-z{\d])\d+(?:[.,:]\d+)*(?![}\d])/g;
const SEP = /( · | • | — | – | - | \| |: |, | \/ )/;
const PEEL = /^([^A-Za-z{]*)(.*?)([\s*:…?.!]*)$/s;

/** Month / weekday / AM-PM words for dates printed by DatePipe (always English in the templates). */
const DATE_WORDS: Record<Exclude<Lang, 'en'>, Record<string, string>> = {
  ar: {
    jan: 'يناير', feb: 'فبراير', mar: 'مارس', apr: 'أبريل', may: 'مايو', jun: 'يونيو', jul: 'يوليو', aug: 'أغسطس', sep: 'سبتمبر', sept: 'سبتمبر', oct: 'أكتوبر', nov: 'نوفمبر', dec: 'ديسمبر',
    january: 'يناير', february: 'فبراير', march: 'مارس', april: 'أبريل', june: 'يونيو', july: 'يوليو', august: 'أغسطس', september: 'سبتمبر', october: 'أكتوبر', november: 'نوفمبر', december: 'ديسمبر',
    mon: 'الإثنين', tue: 'الثلاثاء', wed: 'الأربعاء', thu: 'الخميس', fri: 'الجمعة', sat: 'السبت', sun: 'الأحد',
    monday: 'الإثنين', tuesday: 'الثلاثاء', wednesday: 'الأربعاء', thursday: 'الخميس', friday: 'الجمعة', saturday: 'السبت', sunday: 'الأحد',
    am: 'ص', pm: 'م',
  },
  hi: {
    jan: 'जन', feb: 'फ़र', mar: 'मार्च', apr: 'अप्रैल', may: 'मई', jun: 'जून', jul: 'जुल', aug: 'अग', sep: 'सित', sept: 'सित', oct: 'अक्टू', nov: 'नव', dec: 'दिस',
    january: 'जनवरी', february: 'फ़रवरी', march: 'मार्च', april: 'अप्रैल', june: 'जून', july: 'जुलाई', august: 'अगस्त', september: 'सितंबर', october: 'अक्टूबर', november: 'नवंबर', december: 'दिसंबर',
    mon: 'सोम', tue: 'मंगल', wed: 'बुध', thu: 'गुरु', fri: 'शुक्र', sat: 'शनि', sun: 'रवि',
    monday: 'सोमवार', tuesday: 'मंगलवार', wednesday: 'बुधवार', thursday: 'गुरुवार', friday: 'शुक्रवार', saturday: 'शनिवार', sunday: 'रविवार',
    am: 'पूर्वाह्न', pm: 'अपराह्न',
  },
  ta: {
    jan: 'ஜன.', feb: 'பிப்.', mar: 'மார்.', apr: 'ஏப்.', may: 'மே', jun: 'ஜூன்', jul: 'ஜூலை', aug: 'ஆக.', sep: 'செப்.', sept: 'செப்.', oct: 'அக்.', nov: 'நவ.', dec: 'டிச.',
    january: 'ஜனவரி', february: 'பிப்ரவரி', march: 'மார்ச்', april: 'ஏப்ரல்', june: 'ஜூன்', july: 'ஜூலை', august: 'ஆகஸ்ட்', september: 'செப்டம்பர்', october: 'அக்டோபர்', november: 'நவம்பர்', december: 'டிசம்பர்',
    mon: 'திங்.', tue: 'செவ்.', wed: 'புத.', thu: 'வியா.', fri: 'வெள்.', sat: 'சனி', sun: 'ஞாயி.',
    monday: 'திங்கள்', tuesday: 'செவ்வாய்', wednesday: 'புதன்', thursday: 'வியாழன்', friday: 'வெள்ளி', saturday: 'சனி', sunday: 'ஞாயிறு',
    am: 'முற்பகல்', pm: 'பிற்பகல்',
  },
  fr: {
    jan: 'janv.', feb: 'févr.', mar: 'mars', apr: 'avr.', may: 'mai', jun: 'juin', jul: 'juil.', aug: 'août', sep: 'sept.', sept: 'sept.', oct: 'oct.', nov: 'nov.', dec: 'déc.',
    january: 'janvier', february: 'février', march: 'mars', april: 'avril', june: 'juin', july: 'juillet', august: 'août', september: 'septembre', october: 'octobre', november: 'novembre', december: 'décembre',
    mon: 'lun.', tue: 'mar.', wed: 'mer.', thu: 'jeu.', fri: 'ven.', sat: 'sam.', sun: 'dim.',
    monday: 'lundi', tuesday: 'mardi', wednesday: 'mercredi', thursday: 'jeudi', friday: 'vendredi', saturday: 'samedi', sunday: 'dimanche',
    am: 'AM', pm: 'PM',
  },
  es: {
    jan: 'ene', feb: 'feb', mar: 'mar', apr: 'abr', may: 'may', jun: 'jun', jul: 'jul', aug: 'ago', sep: 'sept', sept: 'sept', oct: 'oct', nov: 'nov', dec: 'dic',
    january: 'enero', february: 'febrero', march: 'marzo', april: 'abril', june: 'junio', july: 'julio', august: 'agosto', september: 'septiembre', october: 'octubre', november: 'noviembre', december: 'diciembre',
    mon: 'lun', tue: 'mar', wed: 'mié', thu: 'jue', fri: 'vie', sat: 'sáb', sun: 'dom',
    monday: 'lunes', tuesday: 'martes', wednesday: 'miércoles', thursday: 'jueves', friday: 'viernes', saturday: 'sábado', sunday: 'domingo',
    am: 'a. m.', pm: 'p. m.',
  },
  de: {
    jan: 'Jan.', feb: 'Feb.', mar: 'März', apr: 'Apr.', may: 'Mai', jun: 'Juni', jul: 'Juli', aug: 'Aug.', sep: 'Sept.', sept: 'Sept.', oct: 'Okt.', nov: 'Nov.', dec: 'Dez.',
    january: 'Januar', february: 'Februar', march: 'März', april: 'April', june: 'Juni', july: 'Juli', august: 'August', september: 'September', october: 'Oktober', november: 'November', december: 'Dezember',
    mon: 'Mo.', tue: 'Di.', wed: 'Mi.', thu: 'Do.', fri: 'Fr.', sat: 'Sa.', sun: 'So.',
    monday: 'Montag', tuesday: 'Dienstag', wednesday: 'Mittwoch', thursday: 'Donnerstag', friday: 'Freitag', saturday: 'Samstag', sunday: 'Sonntag',
    am: 'AM', pm: 'PM',
  },
};

function savedLang(): Lang {
  try {
    const v = localStorage.getItem(LANG_KEY) as Lang | null;
    return v && ['en', 'ar', 'hi', 'ta', 'fr', 'es', 'de'].includes(v) ? v : 'en';
  } catch {
    return 'en';
  }
}

interface Pair {
  o: string; // original (English) text as rendered by the app
  t: string; // text we put in the DOM
}

@Injectable({ providedIn: 'root' })
export class I18n {
  /** Language in effect (dictionary loaded and applied). */
  readonly lang = currentLang;

  private dict: Map<string, string> | null = null;
  private words: Record<string, string> | null = null;
  private readonly cache = new Map<string, string | null>();
  private readonly texts = new WeakMap<Text, Pair>();
  private readonly attrs = new WeakMap<Element, Record<string, Pair>>();
  private observer: MutationObserver | null = null;
  private started = false;
  private readonly zone = inject(NgZone);

  start() {
    if (this.started) return;
    this.started = true;
    const l = savedLang();
    if (l === 'en') this.reveal();
    else void this.set(l);
  }

  /** Switch language (persisted in this browser). */
  async set(l: Lang) {
    try {
      localStorage.setItem(LANG_KEY, l);
    } catch {}
    const root = document.documentElement;
    if (l === 'en') {
      this.stop();
      this.dict = null;
      this.restoreAll();
      this.lang.set('en');
      root.lang = 'en';
      root.dir = 'ltr';
      this.reveal();
      return;
    }
    let dict: Map<string, string>;
    try {
      // index.html starts this download before the app bundles load (window.__a360i18n); reuse it when it is the same language
      const pre = (window as any).__a360i18n as { lang: string; p: Promise<Response> } | undefined;
      const res = await (pre && pre.lang === l ? pre.p : fetch(`/i18n/${l}.json?v=${DICT_VERSION}`, { cache: 'force-cache' }));
      if (!res.ok) throw new Error(String(res.status));
      dict = new Map(Object.entries(await res.clone().json()));
    } catch {
      this.reveal();
      return; // stay on the current language if the dictionary cannot be loaded
    }
    this.stop();
    this.restoreAll();
    this.dict = dict;
    this.words = DATE_WORDS[l];
    this.cache.clear();
    root.lang = l;
    root.dir = RTL.includes(l) ? 'rtl' : 'ltr';
    this.lang.set(l);
    // Outside the Angular zone: the observer fires on every DOM change and must not trigger app-wide change detection.
    this.zone.runOutsideAngular(() => {
      this.walk(document.body);
      this.observer = new MutationObserver((recs) => this.onMutations(recs));
      this.observer.observe(document.body, { subtree: true, childList: true, characterData: true, attributes: true, attributeFilter: ATTRS });
    });
    this.reveal();
  }

  /** Translate a string (for code that needs a translated value, e.g. window.confirm text). */
  t(s: string): string {
    if (!this.dict) return s;
    const core = s.trim();
    const r = core ? this.lookup(core.replace(/\s+/g, ' ')) : null;
    return r == null ? s : s.replace(core, () => r);
  }

  // ------------------------------------------------------------------ DOM

  private reveal() {
    document.documentElement.classList.remove('i18n-pending');
  }

  private stop() {
    this.observer?.disconnect();
    this.observer = null;
  }

  private onMutations(recs: MutationRecord[]) {
    // One pass per batch: each added subtree is walked once, and nodes that are already gone again are skipped.
    const seen = new Set<Node>();
    for (const r of recs) {
      if (r.type === 'characterData') this.text(r.target as Text);
      else if (r.type === 'attributes') this.attr(r.target as Element, r.attributeName!);
      else
        r.addedNodes.forEach((n) => {
          if (seen.has(n) || !n.isConnected) return;
          seen.add(n);
          if (n.nodeType === 3) this.text(n as Text);
          else if (n.nodeType === 1) this.walk(n as Element);
        });
    }
  }

  private walk(root: Element) {
    if (root.closest?.(SKIP)) return;
    const w = document.createTreeWalker(root, NodeFilter.SHOW_TEXT | NodeFilter.SHOW_ELEMENT, {
      acceptNode: (n) => (n.nodeType === 1 && (n as Element).matches(SKIP) ? NodeFilter.FILTER_REJECT : NodeFilter.FILTER_ACCEPT),
    });
    for (let n: Node | null = root; n; n = w.nextNode()) {
      if (n.nodeType === 3) this.text(n as Text);
      else for (const a of ATTRS) if ((n as Element).hasAttribute(a)) this.attr(n as Element, a);
    }
  }

  private text(n: Text) {
    if (!this.dict) return;
    const cur = n.data;
    const p = this.texts.get(n);
    if (p && cur === p.t) return; // our own write
    if (!/[A-Za-z]/.test(cur) || n.parentElement?.closest(SKIP) || n.parentElement?.tagName === 'TEXTAREA') {
      this.texts.delete(n);
      return;
    }
    const out = this.translate(cur);
    this.texts.set(n, { o: cur, t: out });
    if (out !== cur) n.data = out;
  }

  private attr(el: Element, a: string) {
    if (!this.dict) return;
    const cur = el.getAttribute(a);
    if (cur == null) return;
    const rec = this.attrs.get(el) ?? {};
    const p = rec[a];
    if (p && cur === p.t) return;
    if (!/[A-Za-z]/.test(cur) || el.closest(SKIP)) return;
    const out = this.translate(cur);
    rec[a] = { o: cur, t: out };
    this.attrs.set(el, rec);
    if (out !== cur) el.setAttribute(a, out);
  }

  /** Put the English text back everywhere (before switching language or back to English). */
  private restoreAll() {
    const w = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT | NodeFilter.SHOW_ELEMENT);
    for (let n: Node | null = document.body; n; n = w.nextNode()) {
      if (n.nodeType === 3) {
        const p = this.texts.get(n as Text);
        if (p && (n as Text).data === p.t) (n as Text).data = p.o;
        this.texts.delete(n as Text);
      } else {
        const rec = this.attrs.get(n as Element);
        if (!rec) continue;
        for (const a in rec) if ((n as Element).getAttribute(a) === rec[a].t) (n as Element).setAttribute(a, rec[a].o);
        this.attrs.delete(n as Element);
      }
    }
  }

  /** Translate keeping the original leading / trailing whitespace. */
  private translate(s: string): string {
    const core = s.trim();
    if (!core) return s;
    const r = this.lookup(core.replace(/\s+/g, ' '));
    if (r == null) return s;
    const i = s.indexOf(core);
    return s.slice(0, i) + r + s.slice(i + core.length);
  }

  // ------------------------------------------------------------------ lookup

  private lookup(k: string, depth = 0): string | null {
    const c = this.cache.get(k);
    if (c !== undefined) return c;
    const r = this.find(k, depth);
    if (this.cache.size > 50000) this.cache.clear();
    this.cache.set(k, r);
    return r;
  }

  private find(k: string, depth: number): string | null {
    const d = this.dict!;
    const exact = d.get(k);
    if (exact !== undefined) return exact;

    const vals: string[] = [];
    const kt = k.replace(NUM, (m) => `{${vals.push(m) - 1}}`);
    const fill = (s: string) => s.replace(/\{(\d+)\}/g, (m, i) => vals[+i] ?? m);
    if (vals.length) {
      const v = d.get(kt);
      if (v !== undefined) return fill(v);
    }
    const m = PEEL.exec(kt);
    if (m && m[2] && m[2] !== kt) {
      const v = d.get(m[2]);
      if (v !== undefined) return fill(m[1] + v + m[3]);
    }
    if (depth < 2) {
      const parts = k.split(SEP);
      if (parts.length > 1) {
        let any = false;
        const out = parts.map((p, i) => {
          if (i % 2 || !/[A-Za-z]/.test(p)) return p;
          const r = this.lookup(p.trim(), depth + 1);
          if (r == null) return p;
          any = true;
          return p.replace(p.trim(), () => r);
        });
        if (any) return out.join('');
      }
    }
    // dates: every word is a month / weekday / AM-PM
    const w = this.words!;
    const ws = k.match(/[A-Za-z]+/g);
    if (ws && ws.every((x) => w[x.toLowerCase()])) return k.replace(/[A-Za-z]+/g, (x) => w[x.toLowerCase()]);
    return null;
  }
}
