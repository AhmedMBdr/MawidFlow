import type { SupportedLocale } from '../i18n';

function resolveIntlLocale(locale: SupportedLocale): string {
  return locale === 'ar' ? 'ar' : 'en-GB';
}

export function formatBusinessDate(
  isoUtc: string,
  timeZoneId: string,
  locale: SupportedLocale,
): string {
  return new Intl.DateTimeFormat(resolveIntlLocale(locale), {
    timeZone: timeZoneId,
    year: 'numeric',
    month: 'short',
    day: 'numeric',
    numberingSystem: 'latn',
  }).format(new Date(isoUtc));
}

export function formatBusinessTime(
  isoUtc: string,
  timeZoneId: string,
  locale: SupportedLocale,
): string {
  return new Intl.DateTimeFormat(resolveIntlLocale(locale), {
    timeZone: timeZoneId,
    hour: '2-digit',
    minute: '2-digit',
    hour12: false,
    numberingSystem: 'latn',
  }).format(new Date(isoUtc));
}

export function formatBusinessDateTime(
  isoUtc: string,
  timeZoneId: string,
  locale: SupportedLocale,
): string {
  return new Intl.DateTimeFormat(resolveIntlLocale(locale), {
    timeZone: timeZoneId,
    year: 'numeric',
    month: 'short',
    day: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
    hour12: false,
    numberingSystem: 'latn',
  }).format(new Date(isoUtc));
}

export function formatBusinessIsoDate(date: Date, timeZoneId: string): string {
  const parts = new Intl.DateTimeFormat('en-CA', {
    timeZone: timeZoneId,
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
    numberingSystem: 'latn',
  }).formatToParts(date);

  const year = parts.find((part) => part.type === 'year')?.value;
  const month = parts.find((part) => part.type === 'month')?.value;
  const day = parts.find((part) => part.type === 'day')?.value;

  if (!year || !month || !day) {
    throw new Error(`Failed to format business ISO date for timezone "${timeZoneId}".`);
  }

  return `${year}-${month}-${day}`;
}

export function addBusinessDays(isoDate: string, days: number): string {
  const [yearStr, monthStr, dayStr] = isoDate.split('-');
  const year = Number(yearStr);
  const month = Number(monthStr);
  const day = Number(dayStr);

  if (!Number.isInteger(year) || !Number.isInteger(month) || !Number.isInteger(day)) {
    throw new Error(`Invalid ISO date "${isoDate}". Expected YYYY-MM-DD.`);
  }

  const utcDate = new Date(Date.UTC(year, month - 1, day + days));
  return utcDate.toISOString().slice(0, 10);
}

export function formatCurrency(
  amount: number | string,
  currency: string,
  locale: SupportedLocale,
): string {
  const numericAmount = typeof amount === 'number' ? amount : Number(amount);
  return new Intl.NumberFormat(resolveIntlLocale(locale), {
    style: 'currency',
    currency,
    numberingSystem: 'latn',
  }).format(numericAmount);
}
