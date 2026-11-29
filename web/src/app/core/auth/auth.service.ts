import { Observable } from 'rxjs';

/**
 * Authentication as seen by the rest of the app (guards, error interceptor, shell).
 * Implemented by `OidcAuthService` (Keycloak) and, only in the `mock` configuration, by the
 * mock service in `auth.providers.mock.ts`. Roles never come from here – only from `GET /api/v1/me`.
 */
export abstract class AuthService {
  /** Emits once whether the user currently has a session. */
  abstract isAuthenticated(): Observable<boolean>;
  /**
   * Starts the login (redirect to the identity provider) – at most once per page.
   * `returnUrl`: the in-app URL to open after login (default: the current one).
   */
  abstract login(returnUrl?: string): void;
  /** Ends the session (RP-initiated logout). */
  abstract logout(): void;
  /** Gets new tokens with the refresh token; emits `true` on success, `false` otherwise (never errors). */
  abstract forceRefresh(): Observable<boolean>;
}
