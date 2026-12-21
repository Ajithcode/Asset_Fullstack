/**
 * Locale formatting for the chosen language (dates, times, numbers).
 *
 * The app formats with toLocale*String('en-US' | 'en-GB' | default), Intl.* and Angular's date / number pipes. For a non-English
 * language this file (1) makes every English or default locale in toLocale*String / Intl.DateTimeFormat / Intl.NumberFormat
 * resolve to the app locale, and (2) loads Angular's locale data and provides LOCALE_ID for the pipes. Both are decided at
 * start-up, so choosing a language reloads the page (see TopbarComponent.saveLanguage) and all formats switch together.
 * Digits stay Western (latn) in every language, matching the dictionaries and forms. English is left completely untouched.
 */
import { registerLocaleData } from '@angular/common';
import { LANG_KEY } from './i18n';

const LOCALES: Record<string, string> = { ar: 'ar-AE', hi: 'hi-IN', ta: 'ta-IN', fr: 'fr-FR', es: 'es-ES', de: 'de-DE' };
const DATA: Record<string, () => Promise<{ default: unknown }>> = {
  ar: () => import('./locale-data/ar'),
  hi: () => import('./locale-data/hi'),
  ta: () => import('./locale-data/ta'),
  fr: () => import('./locale-data/fr'),
  es: () => import('./locale-data/es'),
  de: () => import('./locale-data/de'),
};

let registered = false;

/** Locale tag for the saved language ('en-US' for English / unknown). */
export function appLocale(): string {
  try {
    const l = LOCALES[localStorage.getItem(LANG_KEY) ?? ''];
    return l && registered ? l : 'en-US'; // never hand Angular a locale whose data did not load
  } catch {
    return 'en-US';
  }
}

/** Call once before bootstrapping Angular. No-op for English. */
export async function installLocale(): Promise<void> {
  const loc = LOCALES[(() => { try { return localStorage.getItem(LANG_KEY) ?? ''; } catch { return ''; } })()];
  if (!loc) return;
  const lang = loc.slice(0, 2);
  try {
    registerLocaleData((await DATA[lang]()).default as any);
    registered = true;
  } catch {
    return; // locale data failed to load: keep the English formats
  }
  const own = (l: unknown) => (l == null || (typeof l === 'string' && /^en\b/i.test(l)) ? `${loc}-u-nu-latn` : l);
  const proto = (cls: any, name: string) => {
    const orig = cls.prototype[name];
    cls.prototype[name] = function (l?: unknown, o?: unknown) {
      return orig.call(this, own(Array.isArray(l) ? l[0] : l), o);
    };
  };
  proto(Date, 'toLocaleDateString');
  proto(Date, 'toLocaleTimeString');
  proto(Date, 'toLocaleString');
  proto(Number, 'toLocaleString');
  for (const name of ['DateTimeFormat', 'NumberFormat'] as const) {
    const Orig: any = (Intl as any)[name];
    const Patched: any = function (this: unknown, l?: unknown, o?: unknown) {
      return new Orig(own(Array.isArray(l) ? l[0] : l), o);
    };
    Patched.prototype = Orig.prototype;
    Patched.supportedLocalesOf = Orig.supportedLocalesOf.bind(Orig);
    (Intl as any)[name] = Patched;
  }
}
