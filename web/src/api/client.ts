import {
  clearAuthSession,
  getAccessToken,
  setAuthSession,
  type AuthResponse,
} from './authStore';
import { toApiError } from './problemDetails';
import type { paths } from './schema';

export const COLD_START_THRESHOLD_MS = 1500;
export const GET_RETRY_DELAYS_MS = [1000, 3000] as const;

const RETRYABLE_STATUS_CODES = new Set([502, 503, 504]);
const SKIP_REFRESH_PATHS = new Set([
  '/api/auth/login',
  '/api/auth/refresh',
  '/api/auth/logout',
  '/api/demo/login',
]);

export type HttpMethod = 'get' | 'post' | 'put' | 'patch' | 'delete';

export type PathsForMethod<M extends HttpMethod> = {
  [P in keyof paths]: [NonNullable<paths[P][M]>] extends [never] ? never : P;
}[keyof paths];

export type GetPaths = PathsForMethod<'get'>;
export type PostPaths = PathsForMethod<'post'>;
export type PutPaths = PathsForMethod<'put'>;
export type PatchPaths = PathsForMethod<'patch'>;
export type DeletePaths = PathsForMethod<'delete'>;

type OperationOf<P extends keyof paths, M extends HttpMethod> = NonNullable<paths[P][M]>;

type OperationParameters<Op> = Op extends { parameters: infer Params } ? Params : never;

type PathParamsOf<P extends PathsForMethod<M>, M extends HttpMethod> =
  OperationParameters<OperationOf<P, M>> extends { path?: infer Path }
    ? [NonNullable<Path>] extends [never]
      ? never
      : NonNullable<Path>
    : never;

type QueryParamsOf<P extends PathsForMethod<M>, M extends HttpMethod> =
  OperationParameters<OperationOf<P, M>> extends { query?: infer Query }
    ? [NonNullable<Query>] extends [never]
      ? never
      : NonNullable<Query>
    : never;

type RequestBodyOf<P extends PathsForMethod<M>, M extends HttpMethod> =
  OperationOf<P, M> extends { requestBody?: infer RB }
    ? [NonNullable<RB>] extends [never]
      ? never
      : NonNullable<RB> extends { content: { 'application/json': infer Body } }
        ? Body
        : never
    : never;

type OperationResponses<Op> = Op extends { responses: infer R } ? R : never;

type SuccessResponse<R> =
  R extends { 200: infer Res }
    ? Res
    : R extends { 201: infer Res }
      ? Res
      : R extends { 204: unknown }
        ? { content?: never }
        : never;

export type JsonResponse<P extends PathsForMethod<M>, M extends HttpMethod> =
  SuccessResponse<OperationResponses<OperationOf<P, M>>> extends {
    content: { 'application/json': infer Body };
  }
    ? Body
    : void;

export interface ApiRequestBaseOptions {
  headers?: Record<string, string>;
  signal?: AbortSignal;
  skipAuthRefresh?: boolean;
}

export type ApiRequestOptions<
  P extends PathsForMethod<M>,
  M extends HttpMethod,
> = ApiRequestBaseOptions &
  ([PathParamsOf<P, M>] extends [never]
    ? { pathParams?: never }
    : { pathParams?: PathParamsOf<P, M> }) &
  ([QueryParamsOf<P, M>] extends [never]
    ? { query?: never }
    : { query?: QueryParamsOf<P, M> }) &
  ([RequestBodyOf<P, M>] extends [never]
    ? { body?: never }
    : { body?: RequestBodyOf<P, M> });

interface ColdStartTracker {
  timerId: ReturnType<typeof setTimeout>;
  slow: boolean;
}

const coldStartListeners = new Set<(isColdStarting: boolean) => void>();
const activeColdStartTrackers = new Set<ColdStartTracker>();
let slowRequestCount = 0;
let inFlightRefresh: Promise<boolean> | null = null;

function notifyColdStart(isColdStarting: boolean): void {
  for (const listener of [...coldStartListeners]) {
    listener(isColdStarting);
  }
}

function startColdStartTracker(): () => void {
  const tracker: ColdStartTracker = {
    timerId: setTimeout(() => {
      if (!activeColdStartTrackers.has(tracker)) {
        return;
      }

      tracker.slow = true;
      slowRequestCount += 1;
      if (slowRequestCount === 1) {
        notifyColdStart(true);
      }
    }, COLD_START_THRESHOLD_MS),
    slow: false,
  };

  activeColdStartTrackers.add(tracker);

  return () => {
    clearTimeout(tracker.timerId);
    if (!activeColdStartTrackers.delete(tracker)) {
      return;
    }

    if (tracker.slow) {
      slowRequestCount = Math.max(0, slowRequestCount - 1);
      if (slowRequestCount === 0) {
        notifyColdStart(false);
      }
    }
  };
}

export function subscribeColdStart(listener: (isColdStarting: boolean) => void): () => void {
  coldStartListeners.add(listener);
  if (slowRequestCount > 0) {
    listener(true);
  }

  return () => {
    coldStartListeners.delete(listener);
  };
}

export function resetClientStateForTests(): void {
  for (const tracker of activeColdStartTrackers) {
    clearTimeout(tracker.timerId);
  }
  activeColdStartTrackers.clear();
  slowRequestCount = 0;
  coldStartListeners.clear();
  inFlightRefresh = null;
  clearAuthSession();
}

async function executeRefresh(): Promise<boolean> {
  try {
    const response = await fetch('/api/auth/refresh', {
      method: 'POST',
      credentials: 'include',
      headers: {
        'X-Requested-With': 'mawidflow',
      },
    });

    if (!response.ok) {
      clearAuthSession();
      return false;
    }

    const data = (await response.json()) as AuthResponse;
    if (!data?.accessToken) {
      clearAuthSession();
      return false;
    }

    setAuthSession(data);
    return true;
  } catch {
    clearAuthSession();
    return false;
  }
}

export function refreshSession(): Promise<boolean> {
  if (inFlightRefresh) {
    return inFlightRefresh;
  }

  const refreshPromise = executeRefresh().finally(() => {
    if (inFlightRefresh === refreshPromise) {
      inFlightRefresh = null;
    }
  });

  inFlightRefresh = refreshPromise;
  return refreshPromise;
}

function buildUrl(
  path: string,
  pathParams?: Record<string, unknown>,
  query?: Record<string, unknown>,
): string {
  const resolvedPath = path.replace(/\{([^}]+)\}/g, (_match, key: string) => {
    const value = pathParams?.[key];
    if (value === undefined || value === null) {
      throw new Error(`Missing required path parameter "${key}" for "${path}".`);
    }

    return encodeURIComponent(String(value));
  });

  if (!query) {
    return resolvedPath;
  }

  const searchParams = new URLSearchParams();
  for (const [key, value] of Object.entries(query)) {
    if (value === undefined || value === null) {
      continue;
    }

    searchParams.set(key, String(value));
  }

  const queryString = searchParams.toString();
  return queryString ? `${resolvedPath}?${queryString}` : resolvedPath;
}

function isAbortError(error: unknown, signal?: AbortSignal): boolean {
  if (signal?.aborted) {
    return true;
  }

  return (
    typeof error === 'object' &&
    error !== null &&
    'name' in error &&
    (error as { name: unknown }).name === 'AbortError'
  );
}

function sleepWithSignal(delayMs: number, signal?: AbortSignal): Promise<void> {
  if (signal?.aborted) {
    return Promise.reject(new DOMException('The operation was aborted.', 'AbortError'));
  }

  return new Promise((resolve, reject) => {
    const onAbort = () => {
      clearTimeout(timerId);
      reject(new DOMException('The operation was aborted.', 'AbortError'));
    };

    const timerId = setTimeout(() => {
      signal?.removeEventListener('abort', onAbort);
      resolve();
    }, delayMs);

    signal?.addEventListener('abort', onAbort, { once: true });
  });
}

function buildRequestInit(
  method: HttpMethod,
  body: unknown,
  customHeaders?: Record<string, string>,
  signal?: AbortSignal,
): RequestInit {
  const headers: Record<string, string> = {
    Accept: 'application/json, application/problem+json',
  };

  if (body !== undefined) {
    headers['Content-Type'] = 'application/json';
  }

  if (customHeaders) {
    for (const [key, value] of Object.entries(customHeaders)) {
      const existingKey = Object.keys(headers).find(
        (existing) => existing.toLowerCase() === key.toLowerCase(),
      );
      if (existingKey && existingKey !== key) {
        delete headers[existingKey];
      }
      headers[key] = value;
    }
  }

  const token = getAccessToken();
  if (token) {
    headers.Authorization = `Bearer ${token}`;
  }

  return {
    method: method.toUpperCase(),
    credentials: 'include',
    headers,
    ...(body !== undefined ? { body: JSON.stringify(body) } : {}),
    ...(signal ? { signal } : {}),
  };
}

async function sendWithGetRetry(
  url: string,
  method: HttpMethod,
  body: unknown,
  customHeaders?: Record<string, string>,
  signal?: AbortSignal,
): Promise<Response> {
  const retryDelays = method === 'get' ? GET_RETRY_DELAYS_MS : [];

  for (let attempt = 0; ; attempt += 1) {
    try {
      const response = await fetch(url, buildRequestInit(method, body, customHeaders, signal));

      if (RETRYABLE_STATUS_CODES.has(response.status) && attempt < retryDelays.length) {
        await sleepWithSignal(retryDelays[attempt], signal);
        continue;
      }

      return response;
    } catch (error) {
      if (isAbortError(error, signal) || attempt >= retryDelays.length) {
        throw error;
      }

      await sleepWithSignal(retryDelays[attempt], signal);
    }
  }
}

async function parseSuccessResponse<T>(response: Response): Promise<T> {
  if (response.status === 204) {
    return undefined as T;
  }

  if (typeof response.text === 'function') {
    const text = await response.text();
    return (text ? JSON.parse(text) : undefined) as T;
  }

  if (typeof response.json === 'function') {
    return (await response.json()) as T;
  }

  return undefined as T;
}

export async function apiRequest<M extends HttpMethod, P extends PathsForMethod<M>>(
  method: M,
  path: P,
  options?: ApiRequestOptions<P, M>,
): Promise<JsonResponse<P, M>> {
  const stopColdStart = startColdStartTracker();

  try {
    const opts = options as
      | (ApiRequestBaseOptions & {
          pathParams?: Record<string, unknown>;
          query?: Record<string, unknown>;
          body?: unknown;
        })
      | undefined;

    const url = buildUrl(String(path), opts?.pathParams, opts?.query);
    let response = await sendWithGetRetry(url, method, opts?.body, opts?.headers, opts?.signal);

    const canRefresh =
      response.status === 401 &&
      !opts?.skipAuthRefresh &&
      !SKIP_REFRESH_PATHS.has(String(path));

    if (canRefresh) {
      const refreshed = await refreshSession();
      if (!refreshed) {
        throw await toApiError(response);
      }

      response = await sendWithGetRetry(url, method, opts?.body, opts?.headers, opts?.signal);
      if (response.status === 401) {
        clearAuthSession();
        throw await toApiError(response);
      }
    }

    if (!response.ok) {
      throw await toApiError(response);
    }

    return await parseSuccessResponse<JsonResponse<P, M>>(response);
  } finally {
    stopColdStart();
  }
}

export function apiGet<P extends GetPaths>(
  path: P,
  options?: ApiRequestOptions<P, 'get'>,
): Promise<JsonResponse<P, 'get'>> {
  return apiRequest('get', path, options);
}

export function apiPost<P extends PostPaths>(
  path: P,
  options?: ApiRequestOptions<P, 'post'>,
): Promise<JsonResponse<P, 'post'>> {
  return apiRequest('post', path, options);
}

export function apiPut<P extends PutPaths>(
  path: P,
  options?: ApiRequestOptions<P, 'put'>,
): Promise<JsonResponse<P, 'put'>> {
  return apiRequest('put', path, options);
}

export function apiPatch<P extends PatchPaths>(
  path: P,
  options?: ApiRequestOptions<P, 'patch'>,
): Promise<JsonResponse<P, 'patch'>> {
  return apiRequest('patch', path, options);
}

export function apiDelete<P extends DeletePaths>(
  path: P,
  options?: ApiRequestOptions<P, 'delete'>,
): Promise<JsonResponse<P, 'delete'>> {
  return apiRequest('delete', path, options);
}
