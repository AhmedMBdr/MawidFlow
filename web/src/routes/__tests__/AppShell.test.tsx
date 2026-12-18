import { beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { I18nextProvider } from 'react-i18next';
import { MemoryRouter } from 'react-router-dom';
import i18n, { initI18n, LOCALE_STORAGE_KEY } from '../../i18n';
import * as client from '../../api/client';
import type { PublicSettingsResponse } from '../../styles/theme';
import { AppRoutes } from '../../App';

const MOCK_SETTINGS: PublicSettingsResponse = {
  nameAr: 'عيادة النيل التخصصية',
  nameEn: 'Nile Specialty Clinic',
  logoUrl: null,
  primaryColor: '#1D4ED8',
  timeZoneId: 'Africa/Cairo',
  defaultLocale: 'ar',
  currency: 'EGP',
  whatsAppNumber: '+201000000001',
  cancellationCutoffHours: 12,
  terminologyPreset: 'DoctorPatient',
};

function mockApiEndpoints(
  settingsOverride: Partial<PublicSettingsResponse> = {},
  demoEnabled = true,
) {
  const settings: PublicSettingsResponse = { ...MOCK_SETTINGS, ...settingsOverride };
  return vi.spyOn(client, 'apiGet').mockImplementation(async (path) => {
    if (path === '/api/public/settings') {
      return settings as never;
    }
    if (path === '/api/demo/status') {
      return {
        enabled: demoEnabled,
        profile: 'Cairo',
        lastResetAtUtc: null,
      } as never;
    }
    throw new Error(`Unexpected apiGet path in AppShell test: ${String(path)}`);
  });
}

function renderAppAt(initialRoute = '/') {
  const queryClient = new QueryClient({
    defaultOptions: {
      queries: { retry: false },
      mutations: { retry: false },
    },
  });

  const view = render(
    <QueryClientProvider client={queryClient}>
      <I18nextProvider i18n={i18n}>
        <MemoryRouter initialEntries={[initialRoute]}>
          <AppRoutes />
        </MemoryRouter>
      </I18nextProvider>
    </QueryClientProvider>,
  );

  return { ...view, queryClient };
}

describe('AppShell, AppSettingsContext & TopNav', () => {
  beforeEach(() => {
    vi.restoreAllMocks();
    localStorage.clear();
    sessionStorage.clear();
    document.documentElement.style.removeProperty('--color-primary');
    document.documentElement.lang = 'ar';
    document.documentElement.dir = 'rtl';
    document.title = 'MawidFlow';
    initI18n();
  });

  it('hydrates GET /api/public/settings, applies theme & Arabic defaultLocale, and renders initials fallback when logoUrl is null', async () => {
    mockApiEndpoints({ logoUrl: null, primaryColor: '#1D4ED8', defaultLocale: 'ar' });

    const { container } = renderAppAt('/');

    await waitFor(() => {
      expect(document.documentElement.style.getPropertyValue('--color-primary')).toBe('#1D4ED8');
    });

    expect(document.documentElement.lang).toBe('ar');
    expect(document.documentElement.dir).toBe('rtl');
    expect(document.title).toBe('عيادة النيل التخصصية');

    const topNav = container.querySelector('.top-nav');
    expect(topNav).not.toBeNull();
    expect(topNav?.querySelector('img')).toBeNull();
    expect(topNav).toHaveTextContent('عا');

    // Semantic landmarks & skip link
    expect(container.querySelector('header')).not.toBeNull();
    expect(container.querySelector('nav')).not.toBeNull();
    expect(container.querySelector('main#main-content')).not.toBeNull();
  });

  it('renders NS initials fallback when logoUrl is null in English locale', async () => {
    mockApiEndpoints({ logoUrl: null, defaultLocale: 'en' });

    const { container } = renderAppAt('/');

    await waitFor(() => {
      expect(document.title).toBe('Nile Specialty Clinic');
    });

    const topNav = container.querySelector('.top-nav');
    expect(topNav?.querySelector('img')).toBeNull();
    expect(topNav).toHaveTextContent('NS');
  });

  it('falls back to NS initials when logoUrl fails to load via img onError', async () => {
    localStorage.setItem(LOCALE_STORAGE_KEY, 'en');
    initI18n('en');
    mockApiEndpoints({
      logoUrl: 'https://example.invalid/broken-logo.png',
      defaultLocale: 'ar',
    });

    const { container } = renderAppAt('/');

    const logoImg = await screen.findByRole('img', { name: 'Nile Specialty Clinic' });
    expect(logoImg).toHaveAttribute('width', '36');
    expect(logoImg).toHaveAttribute('height', '36');

    fireEvent.error(logoImg);

    await waitFor(() => {
      expect(container.querySelector('.top-nav img')).toBeNull();
    });
    expect(container.querySelector('.top-nav')).toHaveTextContent('NS');
  });

  it('toggles language to English, persists mwf.locale, and honors stored preference over DefaultLocale on remount', async () => {
    const user = userEvent.setup();
    mockApiEndpoints({ defaultLocale: 'ar' });

    const firstRender = renderAppAt('/');

    await waitFor(() => {
      expect(document.title).toBe('عيادة النيل التخصصية');
    });

    const toggleButton = screen.getByRole('button', { name: 'English' });
    expect(toggleButton).toHaveClass('min-h-[44px]', 'min-w-[44px]');
    expect(toggleButton).toHaveAttribute('lang', 'en');

    await user.click(toggleButton);

    await waitFor(() => {
      expect(document.documentElement.lang).toBe('en');
      expect(document.documentElement.dir).toBe('ltr');
    });
    expect(localStorage.getItem(LOCALE_STORAGE_KEY)).toBe('en');
    expect(document.title).toBe('Nile Specialty Clinic');
    expect(firstRender.container.querySelector('.top-nav')).toHaveTextContent('NS');

    firstRender.unmount();

    // Remount with mwf.locale='en' already persisted while server still sends defaultLocale='ar'
    initI18n();
    renderAppAt('/');

    await waitFor(() => {
      expect(document.title).toBe('Nile Specialty Clinic');
    });
    expect(document.documentElement.lang).toBe('en');
    expect(document.documentElement.dir).toBe('ltr');
  });

  it.each([
    { path: '/', expectedHeading: 'Public Booking Flow' },
    { path: '/manage', expectedHeading: 'Manage Booking' },
    { path: '/manage/MWF-2026-1001', expectedHeading: 'Manage Booking' },
    { path: '/admin/login', expectedHeading: 'Staff Sign In' },
    { path: '/admin', expectedHeading: 'Front-Desk Dashboard' },
    { path: '/admin/calendar', expectedHeading: 'Schedule Calendar' },
    { path: '/admin/catalog', expectedHeading: 'Catalog & Schedules' },
    { path: '/admin/customers', expectedHeading: 'Customer Directory' },
    { path: '/admin/settings', expectedHeading: 'Business Settings' },
  ])(
    'renders persistent DemoBar and resolves $path cleanly inside Suspense',
    async ({ path, expectedHeading }) => {
      localStorage.setItem(LOCALE_STORAGE_KEY, 'en');
      initI18n('en');
      mockApiEndpoints({ defaultLocale: 'ar' }, true);

      const { container } = renderAppAt(path);

      const heading = await screen.findByRole('heading', { level: 1, name: expectedHeading });
      expect(heading).toBeInTheDocument();

      const demoBar = await waitFor(() => {
        const el = container.querySelector('.demo-bar');
        expect(el).not.toBeNull();
        return el as HTMLElement;
      });
      const topNav = container.querySelector('.top-nav') as HTMLElement;
      const main = container.querySelector('main#main-content') as HTMLElement;

      expect(
        demoBar.compareDocumentPosition(topNav) & Node.DOCUMENT_POSITION_FOLLOWING,
      ).toBeTruthy();
      expect(
        topNav.compareDocumentPosition(main) & Node.DOCUMENT_POSITION_FOLLOWING,
      ).toBeTruthy();
    },
  );
});
