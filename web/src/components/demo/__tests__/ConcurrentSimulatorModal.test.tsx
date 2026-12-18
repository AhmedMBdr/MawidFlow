import { beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { I18nextProvider } from 'react-i18next';
import i18n, { initI18n } from '../../../i18n';
import { ApiError } from '../../../api/problemDetails';
import * as client from '../../../api/client';
import { DR_SARA_PROVIDER_ID } from '../demoApi';
import { ConcurrentSimulatorModal } from '../ConcurrentSimulatorModal';

describe('ConcurrentSimulatorModal', () => {
  beforeEach(() => {
    vi.restoreAllMocks();
    initI18n('en');
  });

  it('probes next business-local day when today has 0 slots and selects Dr. Sara + first service', async () => {
    const getSpy = vi.spyOn(client, 'apiGet').mockImplementation(async (path, options) => {
      if (path === '/api/public/services') {
        return [
          {
            id: 'svc-1',
            nameAr: 'كشف جلدية',
            nameEn: 'Dermatology Consultation',
            descriptionAr: null,
            descriptionEn: null,
            durationMinutes: 30,
            price: 500,
          },
        ];
      }

      if (path === '/api/public/services/{serviceId}/providers') {
        return [
          {
            id: '01900002-0000-7000-8000-000000000002',
            nameAr: 'د. عمر حسن',
            nameEn: 'Dr. Omar Hassan',
            specialtyAr: 'طب الأسنان',
            specialtyEn: 'Dentistry',
          },
          {
            id: DR_SARA_PROVIDER_ID,
            nameAr: 'د. سارة المنصور',
            nameEn: 'Dr. Sara Al-Mansour',
            specialtyAr: 'الأمراض الجلدية',
            specialtyEn: 'Dermatology',
          },
        ];
      }

      if (path === '/api/public/slots') {
        const query = (options as { query?: { providerId?: string; date?: string } })?.query;
        // First day returns empty, second day returns an open slot
        if (getSpy.mock.calls.filter(([p]) => p === '/api/public/slots').length === 1) {
          return {
            date: query?.date ?? '2026-12-17',
            timeZoneId: 'Africa/Cairo',
            slots: [],
          };
        }

        return {
          date: query?.date ?? '2026-12-18',
          timeZoneId: 'Africa/Cairo',
          slots: [
            {
              startUtc: '2026-12-18T08:00:00Z',
              endUtc: '2026-12-18T08:30:00Z',
            },
          ],
        };
      }

      throw new Error(`Unexpected GET ${String(path)}`);
    });

    render(
      <I18nextProvider i18n={i18n}>
        <ConcurrentSimulatorModal
          open
          onClose={() => {}}
          profile="Cairo"
          timeZoneId="Africa/Cairo"
        />
      </I18nextProvider>,
    );

    const dialog = screen.getByRole('dialog');
    await waitFor(() => {
      expect(dialog).toHaveTextContent('Dr. Sara Al-Mansour');
      expect(dialog).toHaveTextContent('Dermatology Consultation');
    });

    const slotCalls = getSpy.mock.calls.filter(([p]) => p === '/api/public/slots');
    expect(slotCalls.length).toBe(2);
    expect(slotCalls[0]?.[1]).toMatchObject({
      query: { serviceId: 'svc-1', providerId: DR_SARA_PROVIDER_ID },
    });
  });

  it('fires two parallel bookings with distinct Idempotency-Keys and renders 201 winner and 409 loser side by side', async () => {
    const user = userEvent.setup();

    vi.spyOn(client, 'apiGet').mockImplementation(async (path) => {
      if (path === '/api/public/services') {
        return [
          {
            id: 'svc-1',
            nameAr: 'كشف جلدية',
            nameEn: 'Dermatology Consultation',
            descriptionAr: null,
            descriptionEn: null,
            durationMinutes: 30,
            price: 500,
          },
        ];
      }

      if (path === '/api/public/services/{serviceId}/providers') {
        return [
          {
            id: DR_SARA_PROVIDER_ID,
            nameAr: 'د. سارة المنصور',
            nameEn: 'Dr. Sara Al-Mansour',
            specialtyAr: 'الأمراض الجلدية',
            specialtyEn: 'Dermatology',
          },
        ];
      }

      if (path === '/api/public/slots') {
        return {
          date: '2026-12-18',
          timeZoneId: 'Africa/Cairo',
          slots: [
            {
              startUtc: '2026-12-18T08:00:00Z',
              endUtc: '2026-12-18T08:30:00Z',
            },
          ],
        };
      }

      throw new Error(`Unexpected GET ${String(path)}`);
    });

    const idempotencyKeys: string[] = [];
    const postSpy = vi
      .spyOn(client, 'apiPost')
      .mockImplementationOnce(async (_path, options) => {
        const key = (options as { headers?: Record<string, string> })?.headers?.[
          'Idempotency-Key'
        ];
        if (key) idempotencyKeys.push(key);
        return {
          referenceCode: 'MWF-2026-4819',
          status: 'Confirmed',
          startUtc: '2026-12-18T08:00:00Z',
          endUtc: '2026-12-18T08:30:00Z',
          serviceNameAr: 'كشف جلدية',
          serviceNameEn: 'Dermatology Consultation',
          providerNameAr: 'د. سارة المنصور',
          providerNameEn: 'Dr. Sara Al-Mansour',
          price: 500,
          currency: 'EGP',
          timeZoneId: 'Africa/Cairo',
          whatsAppUrl: 'https://wa.me/201000000001',
        };
      })
      .mockImplementationOnce(async (_path, options) => {
        const key = (options as { headers?: Record<string, string> })?.headers?.[
          'Idempotency-Key'
        ];
        if (key) idempotencyKeys.push(key);
        throw new ApiError(409, {
          type: 'urn:mawidflow:problem:slot-conflict',
          title: 'Time slot conflict',
          status: 409,
          code: 'slot-conflict',
          detail: 'The selected slot was just booked.',
          alternatives: [
            {
              providerId: DR_SARA_PROVIDER_ID,
              providerNameAr: 'د. سارة المنصور',
              providerNameEn: 'Dr. Sara Al-Mansour',
              startUtc: '2026-12-18T09:00:00Z',
              endUtc: '2026-12-18T09:30:00Z',
            },
          ],
        });
      });

    render(
      <I18nextProvider i18n={i18n}>
        <ConcurrentSimulatorModal
          open
          onClose={() => {}}
          profile="Cairo"
          timeZoneId="Africa/Cairo"
        />
      </I18nextProvider>,
    );

    const runBtn = await screen.findByRole('button', {
      name: 'Send 2 parallel bookings',
    });
    await user.click(runBtn);

    await waitFor(() => {
      expect(postSpy).toHaveBeenCalledTimes(2);
    });

    expect(idempotencyKeys).toHaveLength(2);
    expect(idempotencyKeys[0]).not.toBe(idempotencyKeys[1]);

    // Winner card
    const refCode = await screen.findByText('MWF-2026-4819');
    expect(refCode).toHaveClass('font-mono');
    expect(screen.getByText(/201 Created/i)).toBeInTheDocument();

    // Loser card
    expect(screen.getByText(/409 Conflict/i)).toBeInTheDocument();
    const pre = document.querySelector('pre');
    expect(pre).not.toBeNull();
    expect(pre).toHaveClass('font-mono');
    expect(pre?.textContent).toContain('"type": "urn:mawidflow:problem:slot-conflict"');
    expect(pre?.textContent).toContain('"code": "slot-conflict"');
    expect(pre?.textContent).toContain('"alternatives"');
    expect(pre).toHaveAttribute('dir', 'ltr');
    expect(pre).toHaveAttribute('translate', 'no');
    expect(refCode).toHaveAttribute('translate', 'no');
  });

  it('shows loadFailed with a Retry button when probing slots throws, and recovers on retry', async () => {
    const user = userEvent.setup();
    let shouldFail = true;

    vi.spyOn(client, 'apiGet').mockImplementation(async (path) => {
      if (shouldFail) {
        throw new Error('Network down');
      }
      if (path === '/api/public/services') {
        return [
          {
            id: 'svc-1',
            nameAr: 'كشف جلدية',
            nameEn: 'Dermatology Consultation',
            descriptionAr: null,
            descriptionEn: null,
            durationMinutes: 30,
            price: 500,
          },
        ];
      }
      if (path === '/api/public/services/{serviceId}/providers') {
        return [
          {
            id: DR_SARA_PROVIDER_ID,
            nameAr: 'د. سارة المنصور',
            nameEn: 'Dr. Sara Al-Mansour',
            specialtyAr: 'الأمراض الجلدية',
            specialtyEn: 'Dermatology',
          },
        ];
      }
      if (path === '/api/public/slots') {
        return {
          date: '2026-12-18',
          timeZoneId: 'Africa/Cairo',
          slots: [{ startUtc: '2026-12-18T08:00:00Z', endUtc: '2026-12-18T08:30:00Z' }],
        };
      }
      throw new Error(`Unexpected GET ${String(path)}`);
    });

    render(
      <I18nextProvider i18n={i18n}>
        <ConcurrentSimulatorModal
          open
          onClose={() => {}}
          profile="Cairo"
          timeZoneId="Africa/Cairo"
        />
      </I18nextProvider>,
    );

    expect(await screen.findByText('Could not load available slots.')).toBeInTheDocument();
    const retryBtn = screen.getByRole('button', { name: 'Retry' });

    shouldFail = false;
    await user.click(retryBtn);

    expect(await screen.findByText('Dr. Sara Al-Mansour')).toBeInTheDocument();
  });
});
