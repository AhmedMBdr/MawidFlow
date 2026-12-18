import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { getAccessToken, getAuthUser, setAuthSession } from '../authStore';
import { isApiError } from '../problemDetails';
import {
  apiDelete,
  apiGet,
  apiPost,
  COLD_START_THRESHOLD_MS,
  GET_RETRY_DELAYS_MS,
  resetClientStateForTests,
  subscribeColdStart,
} from '../client';
import type { components } from '../schema';

type AuthResponse = components['schemas']['AuthResponse'];
type PublicSettingsResponse = components['schemas']['PublicSettingsResponse'];

const sampleSettings: PublicSettingsResponse = {
  nameAr: 'عيادة النيل',
  nameEn: 'Nile Clinic',
  logoUrl: null,
  primaryColor: '#0F766E',
  timeZoneId: 'Africa/Cairo',
  defaultLocale: 'ar',
  currency: 'EGP',
  whatsAppNumber: '+201000000000',
  cancellationCutoffHours: 4,
  terminologyPreset: 'DoctorPatient',
};

function jsonResponse(body: unknown, status = 200, headers?: Record<string, string>): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: {
      'content-type': status >= 400 ? 'application/problem+json' : 'application/json',
      ...headers,
    },
  });
}

function getHeader(init: RequestInit | undefined, name: string): string | null {
  return new Headers(init?.headers).get(name);
}

describe('API client (auth refresh, cold start, retries, ProblemDetails)', () => {
  beforeEach(() => {
    resetClientStateForTests();
    localStorage.clear();
    sessionStorage.clear();
    vi.restoreAllMocks();
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
  });

  it('single-flight refreshes once when two concurrent authenticated requests receive 401', async () => {
    const expiredSession: AuthResponse = {
      accessToken: 'expired-jwt',
      expiresAtUtc: '2026-12-31T00:00:00Z',
      user: {
        id: 'user-1',
        fullName: 'Nadia Admin',
        role: 'Admin',
        providerId: null,
      },
    };
    const freshSession: AuthResponse = {
      ...expiredSession,
      accessToken: 'fresh-jwt',
      expiresAtUtc: '2026-12-31T01:00:00Z',
    };

    setAuthSession(expiredSession);

    let refreshCount = 0;
    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = String(input);
      if (url === '/api/auth/refresh') {
        refreshCount += 1;
        expect(init?.method).toBe('POST');
        expect(init?.credentials).toBe('include');
        expect(getHeader(init, 'X-Requested-With')).toBe('mawidflow');
        await Promise.resolve();
        return jsonResponse(freshSession, 200);
      }

      const authHeader = getHeader(init, 'Authorization');
      if (authHeader === 'Bearer expired-jwt') {
        return jsonResponse(
          { type: 'urn:mawidflow:problem:unauthenticated', status: 401, title: 'Unauthorized' },
          401,
        );
      }

      expect(authHeader).toBe('Bearer fresh-jwt');
      if (url === '/api/admin/dashboard/today') {
        return jsonResponse({
          date: '2026-12-20',
          timeZoneId: 'Africa/Cairo',
          queue: [],
          kpis: { totalToday: 0, pendingCount: 0, checkedInCount: 0, completedCount: 0 },
        });
      }
      if (url === '/api/auth/me') {
        return jsonResponse(freshSession.user);
      }

      throw new Error(`Unexpected fetch URL: ${url}`);
    });

    vi.stubGlobal('fetch', fetchMock);

    const [dashboard, me] = await Promise.all([
      apiGet('/api/admin/dashboard/today'),
      apiGet('/api/auth/me'),
    ]);

    expect(refreshCount).toBe(1);
    expect(dashboard.date).toBe('2026-12-20');
    expect(me.id).toBe('user-1');
    expect(getAccessToken()).toBe('fresh-jwt');
    expect(localStorage.length).toBe(0);
    expect(sessionStorage.length).toBe(0);
  });

  it('clears in-memory session when refresh fails with 401', async () => {
    setAuthSession({
      accessToken: 'expired-jwt',
      expiresAtUtc: '2026-12-31T00:00:00Z',
      user: { id: 'user-1', fullName: 'Nadia', role: 'Admin', providerId: null },
    });

    const fetchMock = vi.fn(async (input: RequestInfo | URL) => {
      const url = String(input);
      if (url === '/api/auth/me' || url === '/api/auth/refresh') {
        return jsonResponse(
          { type: 'urn:mawidflow:problem:unauthenticated', status: 401, title: 'Unauthorized' },
          401,
        );
      }
      if (url === '/api/auth/login') {
        return jsonResponse(
          { type: 'urn:mawidflow:problem:invalid-credentials', status: 401, title: 'Unauthorized' },
          401,
        );
      }
      throw new Error(`Unexpected fetch URL: ${url}`);
    });

    vi.stubGlobal('fetch', fetchMock);

    let capturedError: unknown;
    try {
      await apiGet('/api/auth/me');
    } catch (error) {
      capturedError = error;
    }

    expect(isApiError(capturedError)).toBe(true);
    if (isApiError(capturedError)) {
      expect(capturedError.status).toBe(401);
    }
    expect(getAccessToken()).toBeNull();
    expect(getAuthUser()).toBeNull();
    expect(fetchMock).toHaveBeenCalledTimes(2);

    // Second 401 after successful refresh clears session without looping
    resetClientStateForTests();
    setAuthSession({
      accessToken: 'stale-jwt',
      expiresAtUtc: '2026-12-31T00:00:00Z',
      user: { id: 'user-1', fullName: 'Nadia', role: 'Admin', providerId: null },
    });

    let refreshAttempts = 0;
    const second401Mock = vi.fn(async (input: RequestInfo | URL) => {
      const url = String(input);
      if (url === '/api/auth/refresh') {
        refreshAttempts += 1;
        return jsonResponse(
          {
            accessToken: 'fresh-but-revoked-jwt',
            expiresAtUtc: '2026-12-31T01:00:00Z',
            user: { id: 'user-1', fullName: 'Nadia', role: 'Admin', providerId: null },
          },
          200,
        );
      }
      return jsonResponse({ status: 401, title: 'Unauthorized' }, 401);
    });
    vi.stubGlobal('fetch', second401Mock);

    await expect(apiGet('/api/auth/me')).rejects.toMatchObject({ status: 401 });
    expect(refreshAttempts).toBe(1);
    expect(getAccessToken()).toBeNull();

    // /api/auth/login and skipAuthRefresh must never trigger /api/auth/refresh
    const loginMock = vi.fn(async () => jsonResponse({ status: 401, title: 'Unauthorized' }, 401));
    vi.stubGlobal('fetch', loginMock);
    await expect(
      apiPost('/api/auth/login', { body: { email: 'a@b.com', password: 'wrong' } }),
    ).rejects.toMatchObject({ status: 401 });
    await expect(apiGet('/api/auth/me', { skipAuthRefresh: true })).rejects.toMatchObject({
      status: 401,
    });
    expect(loginMock).toHaveBeenCalledTimes(2);
  });

  it('activates cold-start listener after 1500ms and clears on completion (no flicker for fast requests)', async () => {
    vi.useFakeTimers();
    expect(COLD_START_THRESHOLD_MS).toBe(1500);

    const listener = vi.fn();
    const unsubscribe = subscribeColdStart(listener);

    const fetchMock = vi.fn((input: RequestInfo | URL) => {
      const url = String(input);
      if (url === '/api/auth/logout') {
        return new Promise<Response>((resolve) => {
          setTimeout(() => resolve(new Response(null, { status: 204 })), 200);
        });
      }
      return new Promise<Response>((resolve) => {
        setTimeout(() => resolve(jsonResponse(sampleSettings)), 2200);
      });
    });

    vi.stubGlobal('fetch', fetchMock);

    // Fast 204 request resolving in 200 ms must never trigger cold-start
    const fastPromise = apiPost('/api/auth/logout');
    await vi.advanceTimersByTimeAsync(200);
    await fastPromise;
    expect(listener).not.toHaveBeenCalled();

    // Slow request pending past 1500 ms triggers true at 1500 ms, then false on completion
    const slowPromise = apiGet('/api/public/settings');
    await vi.advanceTimersByTimeAsync(1499);
    expect(listener).not.toHaveBeenCalled();

    await vi.advanceTimersByTimeAsync(1);
    expect(listener).toHaveBeenCalledTimes(1);
    expect(listener).toHaveBeenLastCalledWith(true);

    await vi.advanceTimersByTimeAsync(700);
    const result = await slowPromise;
    expect(result).toEqual(sampleSettings);
    expect(listener.mock.calls).toEqual([[true], [false]]);

    unsubscribe();
  });

  it('retries GET twice at 1000ms and 3000ms on 503/network error, but never retries POST', async () => {
    vi.useFakeTimers();
    expect(GET_RETRY_DELAYS_MS).toEqual([1000, 3000]);

    let getAttempt = 0;
    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = String(input);
      if (init?.method === 'GET' && url === '/api/public/settings') {
        getAttempt += 1;
        if (getAttempt === 1) {
          return jsonResponse({ status: 503, title: 'Service Unavailable' }, 503);
        }
        if (getAttempt === 2) {
          throw new TypeError('Failed to fetch');
        }
        return jsonResponse(sampleSettings, 200);
      }

      if (init?.method === 'DELETE' && url === '/api/admin/blocked-slots/slot%201') {
        return new Response(null, { status: 204 });
      }

      if (init?.method === 'POST' && url === '/api/public/bookings') {
        expect(getHeader(init, 'Idempotency-Key')).toBe('idem-123');
        return jsonResponse({ status: 503, title: 'Service Unavailable' }, 503);
      }

      throw new Error(`Unexpected request: ${init?.method} ${url}`);
    });

    vi.stubGlobal('fetch', fetchMock);

    const getPromise = apiGet('/api/public/settings');
    await vi.advanceTimersByTimeAsync(0);
    expect(fetchMock).toHaveBeenCalledTimes(1);

    await vi.advanceTimersByTimeAsync(999);
    expect(fetchMock).toHaveBeenCalledTimes(1);
    await vi.advanceTimersByTimeAsync(1);
    expect(fetchMock).toHaveBeenCalledTimes(2);

    await vi.advanceTimersByTimeAsync(2999);
    expect(fetchMock).toHaveBeenCalledTimes(2);
    await vi.advanceTimersByTimeAsync(1);
    expect(fetchMock).toHaveBeenCalledTimes(3);

    await expect(getPromise).resolves.toEqual(sampleSettings);

    // Path parameter encoding + 204 response handling
    await expect(
      apiDelete('/api/admin/blocked-slots/{id}', { pathParams: { id: 'slot 1' } }),
    ).resolves.toBeUndefined();

    const postCallsBefore = fetchMock.mock.calls.length;
    let postError: unknown;
    try {
      await apiPost('/api/public/bookings', {
        headers: { 'Idempotency-Key': 'idem-123' },
        body: {
          serviceId: 'svc-1',
          providerId: 'prov-1',
          startUtc: '2026-12-20T10:00:00Z',
          fullName: 'Layla Hassan',
          phoneCountryCode: '+20',
          phoneNational: '1001234567',
          email: null,
          preferredLocale: 'ar',
        },
      });
    } catch (error) {
      postError = error;
    }

    expect(isApiError(postError)).toBe(true);
    if (isApiError(postError)) {
      expect(postError.status).toBe(503);
    }
    expect(fetchMock.mock.calls.length - postCallsBefore).toBe(1);
  });

  it('parses 409 slot-conflict ProblemDetails with alternatives and 429 Retry-After header', async () => {
    const fetchMock = vi.fn(async (input: RequestInfo | URL) => {
      const url = String(input);
      if (url === '/api/public/bookings') {
        return jsonResponse(
          {
            type: 'urn:mawidflow:problem:slot-conflict',
            title: 'Slot Conflict',
            status: 409,
            detail: 'This time slot has already been booked.',
            alternatives: [
              {
                providerId: 'prov-1',
                providerNameAr: 'د. سارة',
                providerNameEn: 'Dr. Sara',
                startUtc: '2026-12-20T11:00:00Z',
                endUtc: '2026-12-20T11:30:00Z',
              },
            ],
          },
          409,
        );
      }

      if (url.startsWith('/api/public/slots?')) {
        return jsonResponse(
          {
            type: 'urn:mawidflow:problem:rate-limited',
            title: 'Too Many Requests',
            status: 429,
            detail: 'Rate limit exceeded.',
          },
          429,
          { 'Retry-After': '45' },
        );
      }

      throw new Error(`Unexpected URL: ${url}`);
    });

    vi.stubGlobal('fetch', fetchMock);

    let conflictError: unknown;
    try {
      await apiPost('/api/public/bookings', {
        body: {
          serviceId: 'svc-1',
          providerId: 'prov-1',
          startUtc: '2026-12-20T10:00:00Z',
          fullName: 'Omar Ali',
          phoneCountryCode: '+20',
          phoneNational: '1009999999',
          email: null,
          preferredLocale: 'en',
        },
      });
    } catch (error) {
      conflictError = error;
    }

    expect(isApiError(conflictError)).toBe(true);
    if (isApiError(conflictError)) {
      expect(conflictError.status).toBe(409);
      expect(conflictError.problem.code).toBe('slot-conflict');
      expect(conflictError.problem.alternatives).toHaveLength(1);
      expect(conflictError.problem.alternatives?.[0]?.providerId).toBe('prov-1');
    }

    let rateLimitError: unknown;
    try {
      await apiGet('/api/public/slots', {
        query: { serviceId: 'svc-1', providerId: 'prov-1', date: '2026-12-20' },
      });
    } catch (error) {
      rateLimitError = error;
    }

    expect(isApiError(rateLimitError)).toBe(true);
    if (isApiError(rateLimitError)) {
      expect(rateLimitError.status).toBe(429);
      expect(rateLimitError.retryAfterSeconds).toBe(45);
    }
  });
});
