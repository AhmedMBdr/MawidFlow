import i18n from 'i18next';
import { initReactI18next } from 'react-i18next';
import ar from './ar.json';
import en from './en.json';

export type SupportedLocale = 'ar' | 'en';

export const LOCALE_STORAGE_KEY = 'mwf.locale';

function isSupportedLocale(value: string | null | undefined): value is SupportedLocale {
  return value === 'ar' || value === 'en';
}

export function resolveInitialLocale(businessDefaultLocale?: string): SupportedLocale {
  try {
    if (typeof window !== 'undefined' && window.localStorage) {
      const stored = window.localStorage.getItem(LOCALE_STORAGE_KEY);
      if (isSupportedLocale(stored)) {
        return stored;
      }
    }
  } catch {
    // Ignore storage access errors in restricted browsing contexts.
  }

  return isSupportedLocale(businessDefaultLocale) ? businessDefaultLocale : 'ar';
}

export function syncDocumentLocale(locale: SupportedLocale, doc: Document = document): void {
  doc.documentElement.lang = locale;
  doc.documentElement.dir = locale === 'ar' ? 'rtl' : 'ltr';
}

export async function setAppLocale(locale: SupportedLocale): Promise<void> {
  try {
    if (typeof window !== 'undefined' && window.localStorage) {
      window.localStorage.setItem(LOCALE_STORAGE_KEY, locale);
    }
  } catch {
    // Ignore storage access errors in restricted browsing contexts.
  }

  syncDocumentLocale(locale);
  await i18n.changeLanguage(locale);
}

export function initI18n(initialLocale?: SupportedLocale): typeof i18n {
  const locale = initialLocale ?? resolveInitialLocale();

  if (!i18n.isInitialized) {
    void i18n.use(initReactI18next).init({
      resources: {
        en: { translation: en },
        ar: { translation: ar },
      },
      lng: locale,
      fallbackLng: 'en',
      interpolation: {
        escapeValue: false,
      },
    });
  } else if (i18n.language !== locale) {
    void i18n.changeLanguage(locale);
  }

  if (typeof document !== 'undefined') {
    syncDocumentLocale(locale);
  }

  return i18n;
}

export default i18n;
