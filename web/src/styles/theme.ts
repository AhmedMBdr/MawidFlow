import type { components } from '../api/schema';

export type PublicSettingsResponse = components['schemas']['PublicSettingsResponse'];
export type SupportedLocale = 'ar' | 'en';

export const DEFAULT_PRIMARY_COLOR = '#0F766E';

const HEX_COLOR_RE = /^#[0-9A-Fa-f]{6}$/;

/**
 * Hydrates runtime white-label theme variables, theme-color meta, and localized document title.
 * Falls back to DEFAULT_PRIMARY_COLOR if primaryColor is not a valid 6-digit hex color.
 */
export function applyBusinessTheme(
  settings: Pick<PublicSettingsResponse, 'primaryColor' | 'nameAr' | 'nameEn'>,
  locale: SupportedLocale,
  doc: Document = document,
): void {
  const color = HEX_COLOR_RE.test(settings.primaryColor)
    ? settings.primaryColor
    : DEFAULT_PRIMARY_COLOR;

  doc.documentElement.style.setProperty('--color-primary', color);

  const themeMeta = doc.querySelector('meta[name="theme-color"]');
  if (themeMeta) {
    themeMeta.setAttribute('content', color);
  }

  const localizedTitle = (locale === 'ar' ? settings.nameAr : settings.nameEn).trim();
  if (localizedTitle.length > 0) {
    doc.title = localizedTitle;
  }
}

/**
 * Derives up to two uppercase initials for business avatar fallbacks (Arabic and Latin).
 */
export function getBusinessInitials(name: string): string {
  const trimmed = name.trim();
  if (!trimmed) {
    return 'MF';
  }

  const words = trimmed.split(/\s+/);
  if (words.length >= 2) {
    const first = Array.from(words[0])[0] ?? '';
    const second = Array.from(words[1])[0] ?? '';
    return `${first}${second}`.toUpperCase();
  }

  return Array.from(trimmed).slice(0, 2).join('').toUpperCase();
}
