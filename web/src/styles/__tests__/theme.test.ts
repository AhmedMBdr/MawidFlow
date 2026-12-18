import { describe, expect, it, beforeEach } from 'vitest';
import { applyBusinessTheme, DEFAULT_PRIMARY_COLOR, getBusinessInitials } from '../theme';

describe('applyBusinessTheme', () => {
  beforeEach(() => {
    document.documentElement.style.removeProperty('--color-primary');
    document.title = 'MawidFlow';
  });

  it('sets --color-primary, theme-color meta, and localized document title', () => {
    const meta = document.createElement('meta');
    meta.name = 'theme-color';
    document.head.appendChild(meta);

    applyBusinessTheme(
      { primaryColor: '#1D4ED8', nameAr: 'عيادة النيل', nameEn: 'Nile Clinic' },
      'ar',
    );
    expect(document.documentElement.style.getPropertyValue('--color-primary')).toBe('#1D4ED8');
    expect(meta.getAttribute('content')).toBe('#1D4ED8');
    expect(document.title).toBe('عيادة النيل');

    applyBusinessTheme(
      { primaryColor: '#1D4ED8', nameAr: 'عيادة النيل', nameEn: 'Nile Clinic' },
      'en',
    );
    expect(document.title).toBe('Nile Clinic');
    meta.remove();
  });

  it('falls back to DEFAULT_PRIMARY_COLOR when primaryColor is malformed', () => {
    applyBusinessTheme(
      { primaryColor: 'javascript:alert(1)', nameAr: 'عيادة النيل', nameEn: 'Nile Clinic' },
      'en',
    );
    expect(document.documentElement.style.getPropertyValue('--color-primary')).toBe(
      DEFAULT_PRIMARY_COLOR,
    );
  });
});

describe('getBusinessInitials', () => {
  it('returns up to 2 uppercase initials for English and Arabic names', () => {
    expect(getBusinessInitials('Nile Specialty Clinic')).toBe('NS');
    expect(getBusinessInitials('عيادة النيل التخصصية')).toBe('عا');
    expect(getBusinessInitials('  MawidFlow  ')).toBe('MA');
    expect(getBusinessInitials('')).toBe('MF');
  });
});
