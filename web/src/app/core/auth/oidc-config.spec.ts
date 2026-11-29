import { environment } from '../../../environments/environment';
import { buildOidcConfig } from './oidc-config';

describe('buildOidcConfig', () => {
  const config = buildOidcConfig(environment, 'http://localhost:4200');

  it('requests exactly openid profile email (never offline_access)', () => {
    expect(config.scope).toBe('openid profile email');
    expect(config.scope).not.toContain('offline_access');
  });

  it('sends the token only to the API base URL with a trailing slash', () => {
    expect(config.secureRoutes).toEqual(['http://localhost:5080/']);
  });

  it('uses the code flow with refresh tokens for client apm-web', () => {
    expect(config.responseType).toBe('code');
    expect(config.useRefreshToken).toBe(true);
    expect(config.silentRenew).toBe(true);
    expect(config.clientId).toBe('apm-web');
    expect(config.authority).toBe('http://localhost:8080/realms/apm');
  });

  it('redirects back to the app origin (realm: http://localhost:4200/*)', () => {
    expect(config.redirectUrl).toBe('http://localhost:4200/');
    expect(config.postLogoutRedirectUri).toBe('http://localhost:4200/');
  });

  it('does not let the library navigate after the callback (deep link is restored by the app)', () => {
    expect(config.triggerAuthorizationResultEvent).toBe(true);
  });

  it('rejects an environment without auth settings', () => {
    expect(() => buildOidcConfig({ ...environment, auth: null }, 'http://x')).toThrow();
  });
});
