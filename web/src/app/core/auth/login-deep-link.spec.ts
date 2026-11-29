import { provideHttpClient, withInterceptors } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
  TestRequest,
} from '@angular/common/http/testing';
import { ApplicationInitStatus } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { OidcSecurityService } from 'angular-auth-oidc-client';
import { environment } from '../../../environments/environment';
import { provideApiConfiguration } from '../../api/generated/api-configuration';
import { routes } from '../../app.routes';
import { errorInterceptor } from '../http/error.interceptor';
import { authHttpInterceptors, provideAppAuth } from './auth.providers';

/**
 * Full deep-link sequence with the REAL library (no mocks of angular-auth-oidc-client):
 * page 1 (no session) → /admin/audit → adminGuard → login() saves the URL → authorize();
 * page 2 = callback `/?code=…&state=…` → code exchange (token endpoint, JWKS, userinfo served
 * here, ID token signed with a key generated in the test) → initializer restores the URL →
 * initial navigation lands on /admin/audit.
 */
const API = environment.apiBaseUrl;
const AUTHORITY = environment.auth!.authority;
const CLIENT_ID = environment.auth!.clientId;
const ENDPOINTS = {
  issuer: AUTHORITY,
  authorization_endpoint: `${AUTHORITY}/protocol/openid-connect/auth`,
  token_endpoint: `${AUTHORITY}/protocol/openid-connect/token`,
  userinfo_endpoint: `${AUTHORITY}/protocol/openid-connect/userinfo`,
  end_session_endpoint: `${AUTHORITY}/protocol/openid-connect/logout`,
  jwks_uri: `${AUTHORITY}/protocol/openid-connect/certs`,
};
const SUB = 'kc-admin-sub';
const ADMIN = {
  id: '00000000-0000-0000-0000-0000000000ad',
  displayName: 'Adam Admin',
  email: 'admin@apm.local',
  roles: ['Author', 'Reviewer', 'Admin'],
};

function base64Url(data: ArrayBuffer | string): string {
  const bytes = typeof data === 'string' ? new TextEncoder().encode(data) : new Uint8Array(data);
  let binary = '';
  bytes.forEach((b) => (binary += String.fromCharCode(b)));
  return btoa(binary).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}

async function createSigner() {
  const subtle = window.crypto.subtle;
  const keys = await subtle.generateKey(
    {
      name: 'RSASSA-PKCS1-v1_5',
      modulusLength: 2048,
      publicExponent: new Uint8Array([1, 0, 1]),
      hash: 'SHA-256',
    },
    true,
    ['sign', 'verify'],
  );
  const jwk = {
    ...(await subtle.exportKey('jwk', keys.publicKey)),
    kid: 'k1',
    alg: 'RS256',
    use: 'sig',
  };
  const sign = async (payload: object) => {
    const input = `${base64Url(JSON.stringify({ alg: 'RS256', kid: 'k1', typ: 'JWT' }))}.${base64Url(JSON.stringify(payload))}`;
    const signature = await subtle.sign(
      'RSASSA-PKCS1-v1_5',
      keys.privateKey,
      new TextEncoder().encode(input),
    );
    return `${input}.${base64Url(signature)}`;
  };
  return { jwks: { keys: [jwk] }, sign };
}

function configure() {
  TestBed.configureTestingModule({
    providers: [
      provideRouter(routes),
      provideHttpClient(withInterceptors([errorInterceptor, ...authHttpInterceptors])),
      provideHttpClientTesting(),
      provideApiConfiguration(API),
      ...provideAppAuth(),
    ],
  });
}

const tick = () => new Promise((resolve) => setTimeout(resolve, 0));

describe('login deep link (real angular-auth-oidc-client)', () => {
  beforeEach(() => {
    sessionStorage.clear();
    window.history.replaceState({}, '', '/');
  });

  afterEach(() => {
    TestBed.resetTestingModule();
    sessionStorage.clear();
    window.history.replaceState({}, '', '/');
  });

  it('no session → /admin/audit → Keycloak login → callback → lands on /admin/audit', async () => {
    const signer = await createSigner();
    let idToken = '';
    const answered: string[] = [];

    /** Answers every pending request the way Keycloak / the API would, until nothing is left. */
    async function serve(backend: HttpTestingController) {
      for (let round = 0; round < 50; round++) {
        await tick();
        const pending = backend.match(() => true);
        if (pending.length === 0 && round > 5) {
          return;
        }
        for (const req of pending) {
          answered.push(`${req.request.method} ${req.request.url}`);
          answer(req);
        }
      }
    }

    function answer(req: TestRequest) {
      const url = req.request.url;
      if (url.endsWith('/.well-known/openid-configuration')) req.flush(ENDPOINTS);
      else if (url === ENDPOINTS.jwks_uri) req.flush(signer.jwks);
      else if (url === ENDPOINTS.token_endpoint)
        req.flush({
          access_token: 'access-1',
          refresh_token: 'refresh-1',
          id_token: idToken,
          token_type: 'Bearer',
          expires_in: 300,
        });
      else if (url === ENDPOINTS.userinfo_endpoint) req.flush({ sub: SUB });
      else if (url === `${API}/api/v1/me`) req.flush(ADMIN);
      else req.flush({}, { status: 404, statusText: 'unexpected in test' });
    }

    // ---- Page 1: no session, deep link -------------------------------------------------
    configure();
    let backend = TestBed.inject(HttpTestingController);
    const serving1 = serve(backend);
    await TestBed.inject(ApplicationInitStatus).donePromise;
    await serving1;

    const oidc1 = TestBed.inject(OidcSecurityService);
    const authorize = oidc1.authorize.bind(oidc1);
    let authorizeUrl = '';
    vi.spyOn(oidc1, 'authorize').mockImplementation((configId, options) =>
      // Real authorize() (state, nonce, PKCE verifier are stored) – only the redirect is captured.
      authorize(configId, { ...options, urlHandler: (url) => (authorizeUrl = url) }),
    );

    const navigated = await TestBed.inject(Router).navigateByUrl('/admin/audit');
    await serve(backend);

    expect(navigated).toBe(false);
    expect(oidc1.authorize).toHaveBeenCalledTimes(1);
    expect(sessionStorage.getItem('apm.returnUrl')).toBe('/admin/audit');
    expect(answered).not.toContain(`GET ${API}/api/v1/me`); // no /me without a session
    const params = new URL(authorizeUrl).searchParams;
    expect(params.get('scope')).toBe('openid profile email');
    const state = params.get('state')!;
    const nonce = params.get('nonce')!;

    // ---- Keycloak redirects back: page 2 = callback --------------------------------------
    TestBed.resetTestingModule();
    const now = Math.floor(Date.now() / 1000);
    idToken = await signer.sign({
      iss: AUTHORITY,
      aud: CLIENT_ID,
      azp: CLIENT_ID,
      sub: SUB,
      nonce,
      iat: now,
      exp: now + 300,
    });
    window.history.replaceState(
      {},
      '',
      `/?code=test-code&state=${encodeURIComponent(state)}&session_state=s`,
    );

    configure();
    backend = TestBed.inject(HttpTestingController);
    const serving2 = serve(backend);
    await TestBed.inject(ApplicationInitStatus).donePromise;
    await serving2;
    const router = TestBed.inject(Router);
    router.initialNavigation();
    await serve(backend);

    expect(answered).toContain(`POST ${ENDPOINTS.token_endpoint}`);
    expect(TestBed.inject(OidcSecurityService).authenticated().isAuthenticated).toBe(true);
    expect(router.url).toBe('/admin/audit');
    expect(sessionStorage.getItem('apm.returnUrl')).toBeNull();
  });
});
