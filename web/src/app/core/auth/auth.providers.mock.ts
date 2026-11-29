import { HttpInterceptorFn } from '@angular/common/http';
import { EnvironmentProviders, inject, Injectable, Provider } from '@angular/core';
import { Observable, of } from 'rxjs';
import { environment } from '../../../environments/environment';
import { AuthService } from './auth.service';

// Mock configuration only (frontend.md §4): provided through fileReplacements instead of
// auth.providers.ts, so a production build contains none of this.
// The mock supplies only the token and the mock user name – never roles (they come from /me).

export const MOCK_USERS = ['author', 'admin'] as const;
export type MockUser = (typeof MOCK_USERS)[number];

const STORAGE_KEY = 'apm.mockUser';
const QUERY_PARAM = 'mockUser';

/** `?mockUser=admin` selects the user (kept in sessionStorage); anything unknown → `author`. */
export function resolveMockUser(search: string, storage: Storage): MockUser {
  const fromQuery = new URLSearchParams(search).get(QUERY_PARAM);
  if (fromQuery !== null) {
    const user = toMockUser(fromQuery);
    storage.setItem(STORAGE_KEY, user);
    return user;
  }
  return toMockUser(storage.getItem(STORAGE_KEY));
}

function toMockUser(value: string | null): MockUser {
  return (MOCK_USERS as readonly string[]).includes(value ?? '') ? (value as MockUser) : 'author';
}

@Injectable()
export class MockAuthService extends AuthService {
  readonly token = 'mock';
  readonly user: MockUser = resolveMockUser(window.location.search, sessionStorage);

  isAuthenticated(): Observable<boolean> {
    return of(true);
  }

  login(): void {
    // No identity provider in mock mode.
  }

  logout(): void {
    sessionStorage.removeItem(STORAGE_KEY);
    window.location.assign('/');
  }

  forceRefresh(): Observable<boolean> {
    return of(true);
  }
}

function isApiUrl(url: string): boolean {
  return url.startsWith(`${environment.apiBaseUrl}/`);
}

/** Prism only checks that the Authorization header exists. */
export const mockTokenInterceptor: HttpInterceptorFn = (req, next) => {
  if (!isApiUrl(req.url)) {
    return next(req);
  }
  const auth = inject(MockAuthService);
  return next(req.clone({ setHeaders: { Authorization: `Bearer ${auth.token}` } }));
};

/**
 * Selects the named example of GET /api/v1/me only. Prism answers 404 for an operation
 * without that named example, so no other request gets the header.
 */
export const mockPreferInterceptor: HttpInterceptorFn = (req, next) => {
  if (req.method !== 'GET' || req.url !== `${environment.apiBaseUrl}/api/v1/me`) {
    return next(req);
  }
  const auth = inject(MockAuthService);
  return next(req.clone({ setHeaders: { Prefer: `example=${auth.user}` } }));
};

export const authHttpInterceptors: HttpInterceptorFn[] = [
  mockTokenInterceptor,
  mockPreferInterceptor,
];

export function provideAppAuth(): (Provider | EnvironmentProviders)[] {
  return [MockAuthService, { provide: AuthService, useExisting: MockAuthService }];
}
