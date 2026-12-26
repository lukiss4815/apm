import { DOCUMENT } from '@angular/common';
import { inject, Injectable } from '@angular/core';
import { OidcSecurityService } from 'angular-auth-oidc-client';
import { catchError, finalize, map, Observable, of, share, take } from 'rxjs';
import { AuthService } from './auth.service';
import { saveReturnUrl } from './return-url';

/** How long a started login redirect blocks another one (see `redirecting`). */
const REDIRECT_TIMEOUT_MS = 5000;

/** Keycloak session through angular-auth-oidc-client (code flow + PKCE, refresh tokens). */
@Injectable()
export class OidcAuthService extends AuthService {
  private readonly oidc = inject(OidcSecurityService);
  private readonly window = inject(DOCUMENT).defaultView as Window;
  /** One refresh at a time: concurrent 401s share the same refresh-token request. */
  private refreshInFlight: Observable<boolean> | null = null;
  /**
   * Set by the first login(): every authorize() writes a new nonce and PKCE verifier (the stored
   * state is reused), so after a second call the callback of the first redirect no longer matches
   * them and the login fails. Reset when the page is still open after a while: the user cancelled
   * the redirect in the browser prompt of the editor (`beforeunload`), and a later 401 must be able
   * to start the login again.
   */
  private redirecting = false;

  isAuthenticated(): Observable<boolean> {
    return this.oidc.isAuthenticated$.pipe(
      take(1),
      map((r) => r.isAuthenticated),
    );
  }

  login(returnUrl?: string): void {
    if (this.redirecting) {
      return;
    }
    this.redirecting = true;
    const { pathname, search, hash } = this.window.location;
    // Validated again when it is read after the callback (return-url.ts).
    saveReturnUrl(returnUrl ?? `${pathname}${search}${hash}`, this.window.sessionStorage);
    this.oidc.authorize();
    setTimeout(() => (this.redirecting = false), REDIRECT_TIMEOUT_MS);
  }

  logout(): void {
    // RP-initiated logout: end_session_endpoint with id_token_hint.
    this.oidc.logoff().subscribe();
  }

  forceRefresh(): Observable<boolean> {
    this.refreshInFlight ??= this.oidc.forceRefreshSession().pipe(
      map((r) => !!r?.isAuthenticated),
      catchError(() => of(false)),
      finalize(() => (this.refreshInFlight = null)),
      share(),
    );
    return this.refreshInFlight;
  }
}
