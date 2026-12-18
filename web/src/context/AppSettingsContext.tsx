import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useMemo,
  useState,
  type ReactNode,
} from 'react';
import { useQuery } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { apiGet } from '../api/client';
import {
  LOCALE_STORAGE_KEY,
  resolveInitialLocale,
  setAppLocale,
  syncDocumentLocale,
  type SupportedLocale,
} from '../i18n';
import {
  getTerminology,
  type TerminologyLabels,
  type TerminologyPreset,
} from '../i18n/terminology';
import {
  applyBusinessTheme,
  DEFAULT_PRIMARY_COLOR,
  type PublicSettingsResponse,
} from '../styles/theme';

export const DEFAULT_PUBLIC_SETTINGS: PublicSettingsResponse = {
  nameAr: 'موعد فلو',
  nameEn: 'MawidFlow',
  logoUrl: null,
  primaryColor: DEFAULT_PRIMARY_COLOR,
  timeZoneId: 'Africa/Cairo',
  defaultLocale: 'ar',
  currency: 'EGP',
  whatsAppNumber: '',
  cancellationCutoffHours: 12,
  terminologyPreset: 'DoctorPatient',
};

export interface AppSettingsContextValue {
  settings: PublicSettingsResponse;
  isLoading: boolean;
  locale: SupportedLocale;
  terminology: TerminologyLabels;
  toggleLocale: () => Promise<void>;
}

const AppSettingsContext = createContext<AppSettingsContextValue | null>(null);

function hasStoredLocale(): boolean {
  try {
    if (typeof window !== 'undefined' && window.localStorage) {
      const stored = window.localStorage.getItem(LOCALE_STORAGE_KEY);
      return stored === 'ar' || stored === 'en';
    }
  } catch {
    // Ignore storage access errors in restricted browsing contexts.
  }
  return false;
}

function resolveTerminologyPreset(preset: unknown): TerminologyPreset {
  if (preset === 'SpecialistClient' || preset === 'ConsultantGuest') {
    return preset;
  }
  return 'DoctorPatient';
}

export function AppSettingsProvider({ children }: { children: ReactNode }) {
  const { i18n } = useTranslation();
  const [locale, setLocale] = useState<SupportedLocale>(() => resolveInitialLocale());

  const { data, isLoading } = useQuery({
    queryKey: ['public', 'settings'],
    queryFn: () => apiGet('/api/public/settings', { skipAuthRefresh: true }),
    staleTime: 5 * 60_000,
  });

  const settings = data ?? DEFAULT_PUBLIC_SETTINGS;

  // Adopt business defaultLocale on first visit only when no user preference is stored.
  useEffect(() => {
    if (!data || hasStoredLocale()) {
      return;
    }

    const adopted = resolveInitialLocale(data.defaultLocale);
    if (adopted !== locale) {
      setLocale(adopted);
    }
  }, [data, locale]);

  // Keep <html lang/dir> and i18next synchronized with active locale.
  useEffect(() => {
    syncDocumentLocale(locale);
    if (i18n.language !== locale) {
      void i18n.changeLanguage(locale);
    }
  }, [i18n, locale]);

  // Apply white-label CSS primary color, theme-color meta, and localized document title.
  useEffect(() => {
    applyBusinessTheme(settings, locale);
  }, [settings, locale]);

  const toggleLocale = useCallback(async () => {
    const nextLocale: SupportedLocale = locale === 'ar' ? 'en' : 'ar';
    setLocale(nextLocale);
    await setAppLocale(nextLocale);
  }, [locale]);

  const terminology = useMemo(
    () => getTerminology(resolveTerminologyPreset(settings.terminologyPreset), locale),
    [settings.terminologyPreset, locale],
  );

  const value = useMemo<AppSettingsContextValue>(
    () => ({
      settings,
      isLoading,
      locale,
      terminology,
      toggleLocale,
    }),
    [settings, isLoading, locale, terminology, toggleLocale],
  );

  return <AppSettingsContext.Provider value={value}>{children}</AppSettingsContext.Provider>;
}

export function useAppSettings(): AppSettingsContextValue {
  const ctx = useContext(AppSettingsContext);
  if (!ctx) {
    throw new Error('useAppSettings must be used within an AppSettingsProvider');
  }
  return ctx;
}
