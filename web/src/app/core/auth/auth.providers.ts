import { DOCUMENT, Location } from '@angular/common';
import { HttpInterceptorFn } from '@angular/common/http';
import { EnvironmentProviders, inject, provideAppInitializer, Provider } from '@angular/core';
import { authInterceptor, OidcSecurityService, provideAuth } from 'angular-auth-oidc-client';
import { catchError, firstValueFrom, map, of } from 'rxjs';
import { environment } from '../../../environments/environment';
import { AuthService } from './auth.service';
import { buildOidcConfig } from './oidc-config';
import { OidcAuthService } from './oidc-auth.service';
import { takeReturnUrl } from './return-url';

// Replaced by auth.providers.mock.ts in the `mock` configuration (angular.json fileReplacements).
// Both files export the same names.

/** Attaches the access token – only to the API base URL (secureRoutes). */
export const authHttpInterceptors: HttpInterceptorFn[] = [authInterceptor()];

/**
 * Before the first navigation: process the login callback (`checkAuth`, which also removes
 * `?code=…` from the address bar) and, once authenticated, put the saved deep link back into the
 * address bar, so the router starts there instead of at "/". Never fails the bootstrap.
 */
export function restoreSessionAndReturnUrl(): Promise<void> {
  const oidc = inject(OidcSecurityService);
  const location = inject(Location);
  const window = inject(DOCUMENT).defaultView as Window;
  return firstValueFrom(
    oidc.checkAuth().pipe(
      map(({ isAuthenticated }) => {
        if (!isAuthenticated) {
          return;
        }
        const returnUrl = takeReturnUrl(window.sessionStorage, window.location.origin);
        if (returnUrl !== null) {
          location.replaceState(returnUrl);
        }
      }),
      catchError(() => of(undefined)),
    ),
  );
}

export function provideAppAuth(): (Provider | EnvironmentProviders)[] {
  return [
    provideAuth({ config: buildOidcConfig(environment, window.location.origin) }),
    provideAppInitializer(restoreSessionAndReturnUrl),
    { provide: AuthService, useClass: OidcAuthService },
  ];
}
