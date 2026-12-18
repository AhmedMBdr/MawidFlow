import type { components } from './schema';

export interface SlotAlternative {
  providerId: string;
  providerNameAr: string;
  providerNameEn: string;
  startUtc: string;
  endUtc: string;
}

type ProblemDetailsSchema = components['schemas']['ProblemDetails'];

export interface MawidProblemDetails extends ProblemDetailsSchema {
  code?: string;
  traceId?: string;
  errors?: Record<string, string[]>;
  alternatives?: SlotAlternative[];
}

export class ApiError extends Error {
  readonly status: number;
  readonly problem: MawidProblemDetails;
  readonly retryAfterSeconds: number | null;
  readonly rawBody: unknown;

  constructor(
    status: number,
    problem: MawidProblemDetails,
    retryAfterSeconds: number | null = null,
    rawBody: unknown = problem,
  ) {
    super(problem.detail ?? problem.title ?? `Request failed with status ${status}`);
    this.name = 'ApiError';
    this.status = status;
    this.problem = problem;
    this.retryAfterSeconds = retryAfterSeconds;
    this.rawBody = rawBody;
  }
}

export function isApiError(error: unknown): error is ApiError {
  return error instanceof ApiError;
}

export function parseRetryAfter(header: string | null): number | null {
  if (!header) {
    return null;
  }

  const trimmed = header.trim();
  if (!trimmed) {
    return null;
  }

  if (/^\d+$/.test(trimmed)) {
    const seconds = Number(trimmed);
    return Number.isSafeInteger(seconds) ? seconds : null;
  }

  const timestampMs = Date.parse(trimmed);
  if (!Number.isNaN(timestampMs)) {
    return Math.max(0, Math.ceil((timestampMs - Date.now()) / 1000));
  }

  return null;
}

const PROBLEM_TYPE_PREFIX = 'urn:mawidflow:problem:';

function extractProblemCode(typeValue: unknown, codeValue: unknown): string | undefined {
  if (typeof codeValue === 'string' && codeValue.length > 0) {
    return codeValue;
  }

  if (typeof typeValue === 'string' && typeValue.startsWith(PROBLEM_TYPE_PREFIX)) {
    const derived = typeValue.slice(PROBLEM_TYPE_PREFIX.length);
    return derived.length > 0 ? derived : undefined;
  }

  return undefined;
}

function normalizeProblemDetails(
  rawBody: unknown,
  status: number,
  statusText?: string,
): MawidProblemDetails {
  if (rawBody !== null && typeof rawBody === 'object' && !Array.isArray(rawBody)) {
    const obj = rawBody as Record<string, unknown>;
    const code = extractProblemCode(obj.type, obj.code);

    return {
      ...(obj as MawidProblemDetails),
      status: typeof obj.status === 'number' ? obj.status : status,
      ...(code ? { code } : {}),
    };
  }

  const detail =
    typeof rawBody === 'string' && rawBody.trim().length > 0 ? rawBody.trim() : undefined;

  return {
    status,
    title: statusText || `HTTP ${status}`,
    ...(detail ? { detail } : {}),
  };
}

async function readRawBody(response: Response): Promise<unknown> {
  if (typeof response.text === 'function') {
    const text = await response.text();
    if (!text) {
      return null;
    }

    try {
      return JSON.parse(text) as unknown;
    } catch {
      return text;
    }
  }

  if (typeof response.json === 'function') {
    try {
      return (await response.json()) as unknown;
    } catch {
      return null;
    }
  }

  return null;
}

export async function parseProblemDetails(response: Response): Promise<MawidProblemDetails> {
  const rawBody = await readRawBody(response);
  return normalizeProblemDetails(rawBody, response.status, response.statusText);
}

export async function toApiError(response: Response): Promise<ApiError> {
  const rawBody = await readRawBody(response);
  const problem = normalizeProblemDetails(rawBody, response.status, response.statusText);
  const retryAfterSeconds = parseRetryAfter(response.headers?.get('Retry-After') ?? null);
  return new ApiError(response.status, problem, retryAfterSeconds, rawBody);
}
