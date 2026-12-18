import type { components } from './schema';

export type AuthResponse = components['schemas']['AuthResponse'];
export type AuthUserResponse = components['schemas']['AuthUserResponse'];

let accessToken: string | null = null;
let currentUser: AuthUserResponse | null = null;
const listeners = new Set<() => void>();

function notifyListeners(): void {
  for (const listener of [...listeners]) {
    listener();
  }
}

export function getAccessToken(): string | null {
  return accessToken;
}

export function getAuthUser(): AuthUserResponse | null {
  return currentUser;
}

export function setAuthSession(response: AuthResponse): void {
  accessToken = response.accessToken;
  currentUser = response.user;
  notifyListeners();
}

export function clearAuthSession(): void {
  if (accessToken === null && currentUser === null) {
    return;
  }

  accessToken = null;
  currentUser = null;
  notifyListeners();
}

export function subscribeAuth(listener: () => void): () => void {
  listeners.add(listener);
  return () => {
    listeners.delete(listener);
  };
}

export const authStore = {
  getAccessToken,
  getAuthUser,
  setAuthSession,
  clearAuthSession,
  subscribeAuth,
} as const;
