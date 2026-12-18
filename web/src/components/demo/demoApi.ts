import { apiGet, apiPost } from '../../api/client';
import { authStore, type AuthResponse } from '../../api/authStore';
import { isApiError } from '../../api/problemDetails';
import type { components } from '../../api/schema';
import { addBusinessDays, formatBusinessIsoDate } from '../../utils/format';

export const DR_SARA_PROVIDER_ID = '01900002-0000-7000-8000-000000000001';

export type DemoPersona = components['schemas']['DemoPersona'];
export type DemoProfile = components['schemas']['DemoProfile'];
export type DemoStatusResponse = components['schemas']['DemoStatusResponse'];
export type DemoResetResponse = components['schemas']['DemoResetResponse'];
export type PublicServiceResponse = components['schemas']['PublicServiceResponse'];
export type PublicProviderResponse = components['schemas']['PublicProviderResponse'];
export type PublicSlotItem = components['schemas']['PublicSlotItem'];
export type CreatePublicBookingRequest = components['schemas']['CreatePublicBookingRequest'];
export type CreatePublicBookingResponse = components['schemas']['CreatePublicBookingResponse'];

export interface DemoCustomerInput {
  fullName: string;
  phoneCountryCode: string;
  phoneNational: string;
  email: string;
  preferredLocale: string;
}

export interface SimulatorTarget {
  service: PublicServiceResponse;
  provider: PublicProviderResponse;
  date: string;
  slot: PublicSlotItem;
}

export async function fetchDemoStatus(): Promise<DemoStatusResponse | null> {
  try {
    return await apiGet('/api/demo/status', { skipAuthRefresh: true });
  } catch (err) {
    if (isApiError(err) && err.status === 404) {
      return null;
    }
    throw err;
  }
}

export async function loginDemoPersona(persona: DemoPersona): Promise<AuthResponse> {
  const response = await apiPost('/api/demo/login', {
    body: { persona },
    skipAuthRefresh: true,
  });
  authStore.setAuthSession(response);
  return response;
}

export async function logoutDemoSession(): Promise<void> {
  const hasSession = Boolean(authStore.getAccessToken() || authStore.getAuthUser());
  try {
    if (hasSession) {
      await apiPost('/api/auth/logout', { skipAuthRefresh: true });
    }
  } finally {
    authStore.clearAuthSession();
  }
}

export async function resetDemoData(profile: DemoProfile): Promise<DemoResetResponse> {
  return apiPost('/api/demo/reset', {
    body: { profile },
    skipAuthRefresh: true,
  });
}

export function getDemoCustomerPair(profile: DemoProfile): [DemoCustomerInput, DemoCustomerInput] {
  const phoneCountryCode = profile === 'Cairo' ? '+20' : '+966';
  const nationalPrefix = profile === 'Cairo' ? '101' : '501';

  return [
    {
      fullName: 'أميرة محمود / Amira Mahmoud',
      phoneCountryCode,
      phoneNational: `${nationalPrefix}000001`,
      email: 'patient01@demo.mawidflow.test',
      preferredLocale: 'ar',
    },
    {
      fullName: 'يوسف إبراهيم / Youssef Ibrahim',
      phoneCountryCode,
      phoneNational: `${nationalPrefix}000002`,
      email: 'patient02@demo.mawidflow.test',
      preferredLocale: 'ar',
    },
  ];
}

export async function findNextOpenSimulatorTarget(
  timeZoneId: string,
  now: Date = new Date(),
): Promise<SimulatorTarget | null> {
  const services = await apiGet('/api/public/services', { skipAuthRefresh: true });
  if (services.length === 0) {
    return null;
  }

  const drSaraCandidates: Array<{
    service: PublicServiceResponse;
    provider: PublicProviderResponse;
  }> = [];
  const otherCandidates: Array<{
    service: PublicServiceResponse;
    provider: PublicProviderResponse;
  }> = [];

  for (const service of services) {
    const providers = await apiGet('/api/public/services/{serviceId}/providers', {
      pathParams: { serviceId: service.id },
      skipAuthRefresh: true,
    });

    for (const provider of providers) {
      if (provider.id === DR_SARA_PROVIDER_ID) {
        drSaraCandidates.push({ service, provider });
      } else {
        otherCandidates.push({ service, provider });
      }
    }
  }

  const orderedCandidates = [...drSaraCandidates, ...otherCandidates];
  if (orderedCandidates.length === 0) {
    return null;
  }

  const baseIsoDate = formatBusinessIsoDate(now, timeZoneId);

  for (const candidate of orderedCandidates) {
    for (let dayOffset = 0; dayOffset < 7; dayOffset += 1) {
      const date = addBusinessDays(baseIsoDate, dayOffset);
      const slotsRes = await apiGet('/api/public/slots', {
        query: {
          serviceId: candidate.service.id,
          providerId: candidate.provider.id,
          date,
        },
        skipAuthRefresh: true,
      });

      if (slotsRes.slots.length > 0) {
        return {
          service: candidate.service,
          provider: candidate.provider,
          date,
          slot: slotsRes.slots[0],
        };
      }
    }
  }

  return null;
}

export async function submitPublicBooking(
  body: CreatePublicBookingRequest,
  idempotencyKey: string,
): Promise<CreatePublicBookingResponse> {
  return apiPost('/api/public/bookings', {
    body,
    headers: {
      'Idempotency-Key': idempotencyKey,
    },
    skipAuthRefresh: true,
  });
}
