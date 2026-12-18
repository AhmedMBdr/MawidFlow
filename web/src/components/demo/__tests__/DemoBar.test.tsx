import { beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { I18nextProvider } from 'react-i18next';
import { MemoryRouter, useLocation } from 'react-router-dom';
import i18n, { initI18n } from '../../../i18n';
import { authStore } from '../../../api/authStore';
import { ApiError } from '../../../api/problemDetails';
import * as client from '../../../api/client';
import { ToastProvider } from '../../ui/Toast';
import { DemoBar } from '../DemoBar';

function LocationProbe() {
  const location = useLocation();
  return <div data-testid="location-path">{location.pathname}</div>;
}

function renderDemoBar(initialRoute = '/', onDemoReset?: () => void) {
  const queryClient = new QueryClient({
    defaultOptions: {
      queries: { retry: false },
      mutations: { retry: false },
    },
  });

  const view = render(
    <QueryClientProvider client={queryClient}>
      <I18nextProvider i18n={i18n}>
        <ToastProvider>
          <MemoryRouter initialEntries={[initialRoute]}>
            <DemoBar
              settings={{
                nameAr: 'عيادة النيل التخصصية',
                nameEn: 'Nile Specialty Clinic',
                logoUrl: null,
                primaryColor: '#0F766E',
                timeZoneId: 'Africa/Cairo',
                defaultLocale: 'ar',
                currency: 'EGP',
                whatsAppNumber: '+201000000001',
                cancellationCutoffHours: 12,
                terminologyPreset: 'DoctorPatient',
              }}
              onDemoReset={onDemoReset}
            />
            <LocationProbe />
          </MemoryRouter>
        </ToastProvider>
      </I18nextProvider>
    </QueryClientProvider>,
  );

  return { ...view, queryClient };
}

describe('DemoBar', () => {
  beforeEach(() => {
    vi.restoreAllMocks();
    authStore.clearAuthSession();
    sessionStorage.clear();
    initI18n('en');
  });

  it('renders nothing when GET /api/demo/status returns 404', async () => {
    vi.spyOn(client, 'apiGet').mockRejectedValueOnce(
      new ApiError(404, { status: 404, title: 'Not Found' }),
    );

    const { container } = renderDemoBar();

    await waitFor(() => {
      expect(client.apiGet).toHaveBeenCalledWith('/api/demo/status', {
        skipAuthRefresh: true,
      });
    });

    expect(container.querySelector('.demo-bar')).toBeNull();
  });

  it('renders #101010 surface-dark bar with all 6 controls and formatted last reset timestamp', async () => {
    vi.spyOn(client, 'apiGet').mockResolvedValueOnce({
      enabled: true,
      profile: 'Cairo',
      lastResetAtUtc: '2026-12-17T08:00:00Z',
    });

    const { container } = renderDemoBar();

    const bar = await waitFor(() => {
      const el = container.querySelector('.demo-bar');
      expect(el).not.toBeNull();
      return el as HTMLElement;
    });

    expect(bar).toHaveClass('bg-surface-dark', 'text-on-dark');

    const controls = [
      screen.getByRole('button', { name: 'Public Booking' }),
      screen.getByRole('button', { name: 'Admin' }),
      screen.getByRole('button', { name: 'Receptionist' }),
      screen.getByRole('button', { name: 'Dr. Sara' }),
      screen.getByRole('button', { name: 'Reset Data' }),
      screen.getByRole('button', { name: 'Simulate Double-Booking' }),
    ];

    for (const control of controls) {
      expect(control).toHaveClass('min-h-[44px]', 'min-w-[44px]');
    }

    expect(bar).toHaveTextContent(/Last reset:/i);
  });

  it('logs in as Dr. Sara, stores session in memory, and navigates to /admin', async () => {
    const user = userEvent.setup();
    vi.spyOn(client, 'apiGet').mockResolvedValueOnce({
      enabled: true,
      profile: 'Cairo',
      lastResetAtUtc: '2026-12-17T08:00:00Z',
    });

    const postSpy = vi.spyOn(client, 'apiPost').mockResolvedValueOnce({
      accessToken: 'jwt-dr-sara',
      expiresAtUtc: '2026-12-17T09:00:00Z',
      user: {
        id: '01900001-0000-7000-8000-000000000003',
        fullName: 'Dr. Sara Al-Mansour',
        role: 'Provider',
        providerId: '01900002-0000-7000-8000-000000000001',
      },
    });

    renderDemoBar('/');

    const drSaraBtn = await screen.findByRole('button', { name: 'Dr. Sara' });
    await user.click(drSaraBtn);

    await waitFor(() => {
      expect(postSpy).toHaveBeenCalledWith('/api/demo/login', {
        body: { persona: 'DrSara' },
        skipAuthRefresh: true,
      });
    });

    expect(authStore.getAccessToken()).toBe('jwt-dr-sara');
    expect(authStore.getAuthUser()?.role).toBe('Provider');
    expect(screen.getByTestId('location-path')).toHaveTextContent('/admin');
  });

  it('logs out on Public Booking click when authenticated, clears authStore, and navigates to /', async () => {
    const user = userEvent.setup();
    authStore.setAuthSession({
      accessToken: 'existing-token',
      expiresAtUtc: '2026-12-17T09:00:00Z',
      user: {
        id: 'u1',
        fullName: 'Nadia',
        role: 'Admin',
        providerId: null,
      },
    });

    vi.spyOn(client, 'apiGet').mockResolvedValueOnce({
      enabled: true,
      profile: 'Cairo',
      lastResetAtUtc: '2026-12-17T08:00:00Z',
    });
    const postSpy = vi.spyOn(client, 'apiPost').mockResolvedValueOnce(undefined);

    renderDemoBar('/admin');

    const publicBtn = await screen.findByRole('button', { name: 'Public Booking' });
    await user.click(publicBtn);

    await waitFor(() => {
      expect(postSpy).toHaveBeenCalledWith('/api/auth/logout', {
        skipAuthRefresh: true,
      });
    });

    expect(authStore.getAccessToken()).toBeNull();
    expect(authStore.getAuthUser()).toBeNull();
    expect(screen.getByTestId('location-path')).toHaveTextContent('/');
  });

  it('opens reset confirmation dialog, posts selected profile, and shows 429 cooldown with retryAfterSeconds', async () => {
    const user = userEvent.setup();
    vi.spyOn(client, 'apiGet').mockResolvedValueOnce({
      enabled: true,
      profile: 'Cairo',
      lastResetAtUtc: '2026-12-17T08:00:00Z',
    });

    const postSpy = vi.spyOn(client, 'apiPost').mockRejectedValueOnce(
      new ApiError(
        429,
        {
          type: 'urn:mawidflow:problem:rate-limited',
          title: 'Too Many Requests',
          status: 429,
          code: 'rate-limited',
        },
        42,
      ),
    );

    renderDemoBar('/');

    const resetBtn = await screen.findByRole('button', { name: 'Reset Data' });
    await user.click(resetBtn);

    const dialog = screen.getByRole('dialog');
    expect(dialog).toHaveTextContent(
      'This clears bookings created during this session and restores the selected demo profile.',
    );

    const profileSelect = within(dialog).getByLabelText('Demo profile');
    await user.selectOptions(profileSelect, 'Riyadh');

    const confirmBtn = within(dialog).getByRole('button', { name: 'Reset workspace' });
    await user.click(confirmBtn);

    await waitFor(() => {
      expect(postSpy).toHaveBeenCalledWith('/api/demo/reset', {
        body: { profile: 'Riyadh' },
        skipAuthRefresh: true,
      });
    });

    await waitFor(() => {
      const alert = within(dialog).getByRole('alert');
      expect(alert).toHaveTextContent(/42/);
    });
  });

  it('persists dismiss state in sessionStorage and allows reopening', async () => {
    const user = userEvent.setup();
    vi.spyOn(client, 'apiGet').mockResolvedValueOnce({
      enabled: true,
      profile: 'Cairo',
      lastResetAtUtc: null,
    });

    const { container } = renderDemoBar('/');

    const dismissBtn = await screen.findByRole('button', { name: 'Hide demo bar' });
    await user.click(dismissBtn);

    expect(sessionStorage.getItem('mwf.demoBar.dismissed')).toBe('1');
    expect(container.querySelector('.demo-bar')).toBeNull();

    const showBtn = screen.getByRole('button', { name: 'Show demo bar' });
    expect(showBtn).toHaveClass('min-h-[44px]', 'min-w-[44px]');
    await user.click(showBtn);

    expect(sessionStorage.getItem('mwf.demoBar.dismissed')).toBeNull();
    expect(container.querySelector('.demo-bar')).not.toBeNull();
  });
});
