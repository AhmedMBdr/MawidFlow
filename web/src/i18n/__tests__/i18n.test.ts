import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import en from '../en.json';
import ar from '../ar.json';
import { getTerminology } from '../terminology';
import {
  LOCALE_STORAGE_KEY,
  initI18n,
  resolveInitialLocale,
  setAppLocale,
  syncDocumentLocale,
} from '../index';

function collectKeys(obj: Record<string, unknown>, prefix = ''): string[] {
  const keys: string[] = [];
  for (const key of Object.keys(obj).sort()) {
    const path = prefix ? `${prefix}.${key}` : key;
    const value = obj[key];
    if (value !== null && typeof value === 'object' && !Array.isArray(value)) {
      keys.push(...collectKeys(value as Record<string, unknown>, path));
    } else {
      keys.push(path);
    }
  }
  return keys;
}

function collectLeaves(obj: Record<string, unknown>, prefix = ''): Array<[string, unknown]> {
  const entries: Array<[string, unknown]> = [];
  for (const key of Object.keys(obj).sort()) {
    const path = prefix ? `${prefix}.${key}` : key;
    const value = obj[key];
    if (value !== null && typeof value === 'object' && !Array.isArray(value)) {
      entries.push(...collectLeaves(value as Record<string, unknown>, path));
    } else {
      entries.push([path, value]);
    }
  }
  return entries;
}

function extractPlaceholders(text: string): string[] {
  const matches = text.match(/\{\{[^}]+\}\}/g) ?? [];
  return [...matches].sort();
}

describe('getTerminology', () => {
  it('returns exact singular and plural pairs matching backend TemplateRenderer', () => {
    expect(getTerminology('DoctorPatient', 'en')).toEqual({
      provider: 'Doctor',
      providers: 'Doctors',
      customer: 'Patient',
      customers: 'Patients',
    });
    expect(getTerminology('DoctorPatient', 'ar')).toEqual({
      provider: 'طبيب',
      providers: 'أطباء',
      customer: 'مريض',
      customers: 'مرضى',
    });

    expect(getTerminology('SpecialistClient', 'en')).toEqual({
      provider: 'Specialist',
      providers: 'Specialists',
      customer: 'Client',
      customers: 'Clients',
    });
    expect(getTerminology('SpecialistClient', 'ar')).toEqual({
      provider: 'أخصائي',
      providers: 'أخصائيون',
      customer: 'عميل',
      customers: 'عملاء',
    });

    expect(getTerminology('ConsultantGuest', 'en')).toEqual({
      provider: 'Consultant',
      providers: 'Consultants',
      customer: 'Guest',
      customers: 'Guests',
    });
    expect(getTerminology('ConsultantGuest', 'ar')).toEqual({
      provider: 'مستشار',
      providers: 'مستشارون',
      customer: 'ضيف',
      customers: 'ضيوف',
    });
  });
});

describe('resolveInitialLocale', () => {
  beforeEach(() => {
    localStorage.clear();
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  it('uses businessDefaultLocale when localStorage is empty, falling back to ar', () => {
    expect(resolveInitialLocale()).toBe('ar');
    expect(resolveInitialLocale('ar')).toBe('ar');
    expect(resolveInitialLocale('en')).toBe('en');
    expect(resolveInitialLocale('fr')).toBe('ar');
  });

  it('prefers stored user override in mwf.locale over businessDefaultLocale', () => {
    localStorage.setItem(LOCALE_STORAGE_KEY, 'en');
    expect(resolveInitialLocale('ar')).toBe('en');

    localStorage.setItem(LOCALE_STORAGE_KEY, 'ar');
    expect(resolveInitialLocale('en')).toBe('ar');
  });

  it('falls back safely when localStorage contains invalid value or throws', () => {
    localStorage.setItem(LOCALE_STORAGE_KEY, 'de');
    expect(resolveInitialLocale('en')).toBe('en');

    vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
      throw new Error('storage blocked');
    });
    expect(resolveInitialLocale('en')).toBe('en');
  });
});

describe('syncDocumentLocale, initI18n, and setAppLocale', () => {
  beforeEach(() => {
    localStorage.clear();
    document.documentElement.lang = '';
    document.documentElement.dir = '';
  });

  it('syncs html lang and dir attributes for ar and en', () => {
    syncDocumentLocale('ar');
    expect(document.documentElement.lang).toBe('ar');
    expect(document.documentElement.dir).toBe('rtl');

    syncDocumentLocale('en');
    expect(document.documentElement.lang).toBe('en');
    expect(document.documentElement.dir).toBe('ltr');
  });

  it('initializes i18next and switches locale with storage persistence', async () => {
    const instance = initI18n('en');
    expect(instance.language).toBe('en');
    expect(document.documentElement.lang).toBe('en');
    expect(document.documentElement.dir).toBe('ltr');
    expect(instance.t('status.appointment.Confirmed')).toBe('Confirmed');

    await setAppLocale('ar');
    expect(instance.language).toBe('ar');
    expect(localStorage.getItem(LOCALE_STORAGE_KEY)).toBe('ar');
    expect(document.documentElement.lang).toBe('ar');
    expect(document.documentElement.dir).toBe('rtl');
    expect(instance.t('status.appointment.Confirmed')).toBe('مؤكد');
    expect(instance.t('demo.lastReset', { time: '10:00' })).toBe('آخر إعادة ضبط: 10:00');
  });
});

describe('i18n resource parity and content constraints', () => {
  it('en.json and ar.json have identical key trees, placeholders, non-empty strings, and zero em-dashes', () => {
    const enKeys = collectKeys(en as Record<string, unknown>);
    const arKeys = collectKeys(ar as Record<string, unknown>);
    expect(arKeys).toEqual(enKeys);

    const enLeaves = collectLeaves(en as Record<string, unknown>);
    const arMap = new Map(collectLeaves(ar as Record<string, unknown>));

    for (const [key, enVal] of enLeaves) {
      const arVal = arMap.get(key);
      expect(typeof enVal, `Expected string at en.${key}`).toBe('string');
      expect(typeof arVal, `Expected string at ar.${key}`).toBe('string');

      const enStr = enVal as string;
      const arStr = arVal as string;
      expect(enStr.trim().length, `Empty string at en.${key}`).toBeGreaterThan(0);
      expect(arStr.trim().length, `Empty string at ar.${key}`).toBeGreaterThan(0);

      expect(enStr.includes('—'), `Em-dash forbidden at en.${key}`).toBe(false);
      expect(arStr.includes('—'), `Em-dash forbidden at ar.${key}`).toBe(false);

      expect(extractPlaceholders(arStr), `Placeholder mismatch at ${key}`).toEqual(
        extractPlaceholders(enStr),
      );
    }
  });

  it('includes all required status keys matching OpenAPI enums', () => {
    expect(Object.keys(en.status.appointment).sort()).toEqual([
      'Cancelled',
      'CheckedIn',
      'Completed',
      'Confirmed',
      'NoShow',
      'Pending',
    ]);
    expect(Object.keys(en.status.payment).sort()).toEqual([
      'DepositPaid',
      'PaidAtDesk',
      'Unpaid',
    ]);
    expect(Object.keys(en.status.notification).sort()).toEqual([
      'Failed',
      'Generated',
      'Opened',
      'Pending',
      'Sent',
      'Suppressed',
    ]);
  });
});
