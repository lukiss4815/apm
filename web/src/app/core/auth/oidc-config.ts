import { LogLevel, OpenIdConfiguration } from 'angular-auth-oidc-client';
import { Environment } from '../../../environments/environment.model';

/**
 * OIDC settings for client `apm-web` (authentication.md §2 and §5).
 * - scope: exactly `openid profile email` – never `offline_access` (Keycloak rejects it, D-13).
 * - secureRoutes: the API base URL WITH a trailing slash – the library matches by prefix.
 */
export function buildOidcConfig(env: Environment, origin: string): OpenIdConfiguration {
  if (!env.auth) {
    throw new Error(
      'environment.auth is missing – the OIDC configuration needs Keycloak settings.',
    );
  }
  return {
    authority: env.auth.authority,
    clientId: env.auth.clientId,
    redirectUrl: `${origin}/`,
    postLogoutRedirectUri: `${origin}/`,
    responseType: 'code',
    scope: 'openid profile email',
    useRefreshToken: true,
    silentRenew: true,
    renewTimeBeforeTokenExpiresInSeconds: 30,
    // Keycloak issues refresh tokens without offline_access; silence the library's warning.
    disableRefreshTokenOfflineAccessScopeWarning: true,
    // Keycloak repeats the nonce in ID tokens obtained with a refresh token.
    ignoreNonceAfterRefresh: true,
    // The library must not navigate after the callback: without this it calls
    // router.navigateByUrl(postLoginRoute = '/') inside checkAuth() and overrides the deep link
    // that restoreSessionAndReturnUrl() puts back (auth.providers.ts, login-deep-link.spec.ts).
    triggerAuthorizationResultEvent: true,
    secureRoutes: [`${env.apiBaseUrl}/`],
    logLevel: LogLevel.Warn,
  };
}
