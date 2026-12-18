import { describe, expect, it } from 'vitest';
import {
  addBusinessDays,
  formatBusinessDate,
  formatBusinessDateTime,
  formatBusinessIsoDate,
  formatBusinessTime,
  formatCurrency,
} from '../format';

const ARABIC_INDIC_DIGITS_RE = /[\u0660-\u0669]/;

describe('business timezone date and time formatters', () => {
  it('formats Cairo winter time (UTC+2) in English and Arabic using Western digits', () => {
    const enTime = formatBusinessTime('2026-12-17T08:00:00Z', 'Africa/Cairo', 'en');
    const arTime = formatBusinessTime('2026-12-17T08:00:00Z', 'Africa/Cairo', 'ar');

    expect(enTime).toContain('10:00');
    expect(arTime).toContain('10:00');
    expect(ARABIC_INDIC_DIGITS_RE.test(enTime)).toBe(false);
    expect(ARABIC_INDIC_DIGITS_RE.test(arTime)).toBe(false);
  });

  it('handles Cairo DST (UTC+3 in July) and Riyadh year-round UTC+3', () => {
    const cairoSummer = formatBusinessTime('2026-07-15T07:00:00Z', 'Africa/Cairo', 'en');
    const riyadhSummer = formatBusinessTime('2026-07-15T07:00:00Z', 'Asia/Riyadh', 'en');

    expect(cairoSummer).toContain('10:00');
    expect(riyadhSummer).toContain('10:00');
  });

  it('formats date and datetime in the business timezone with Western digits', () => {
    const enDate = formatBusinessDate('2026-12-17T22:30:00Z', 'Africa/Cairo', 'en');
    const arDate = formatBusinessDate('2026-12-17T22:30:00Z', 'Africa/Cairo', 'ar');
    const arDateTime = formatBusinessDateTime('2026-12-17T08:00:00Z', 'Africa/Cairo', 'ar');

    expect(enDate).toContain('18');
    expect(arDate).toContain('18');
    expect(arDateTime).toContain('10:00');
    expect(ARABIC_INDIC_DIGITS_RE.test(enDate)).toBe(false);
    expect(ARABIC_INDIC_DIGITS_RE.test(arDate)).toBe(false);
    expect(ARABIC_INDIC_DIGITS_RE.test(arDateTime)).toBe(false);
  });

  it('formatBusinessIsoDate returns YYYY-MM-DD in the target business timezone', () => {
    expect(formatBusinessIsoDate(new Date('2026-12-17T22:30:00Z'), 'Africa/Cairo')).toBe(
      '2026-12-18',
    );
    expect(formatBusinessIsoDate(new Date('2026-01-01T00:30:00Z'), 'America/New_York')).toBe(
      '2025-12-31',
    );
  });

  it('addBusinessDays adds calendar days without host timezone drift', () => {
    expect(addBusinessDays('2026-12-30', 3)).toBe('2027-01-02');
    expect(addBusinessDays('2026-03-01', -1)).toBe('2026-02-28');
  });
});

describe('formatCurrency', () => {
  it('formats numeric and string amounts with Western digits and currency label', () => {
    const enFormatted = formatCurrency(500, 'EGP', 'en');
    const arFormatted = formatCurrency('500', 'EGP', 'ar');

    expect(enFormatted).toContain('500.00');
    expect(enFormatted).toMatch(/EGP|£/);
    expect(ARABIC_INDIC_DIGITS_RE.test(enFormatted)).toBe(false);

    expect(arFormatted).toContain('500.00');
    expect(arFormatted).toMatch(/EGP|ج\.م/);
    expect(ARABIC_INDIC_DIGITS_RE.test(arFormatted)).toBe(false);
  });
});
