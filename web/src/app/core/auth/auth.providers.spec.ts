import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { OidcSecurityService } from 'angular-auth-oidc-client';
import { firstValueFrom } from 'rxjs';
import { environment } from '../../../environments/environment';
import { authHttpInterceptors, provideAppAuth } from './auth.providers';

// The real wiring (provideAppAuth + the library's authInterceptor with secureRoutes) –
// the token must reach the API base URL and nothing else.
const API = environment.apiBaseUrl; // http://localhost:5080
const STORAGE_KEY = '0-apm-web'; // library default configId: `${index}-${clientId}`, in sessionStorage
const TOKEN = 'test-access-token';

describe('auth providers – Authorization header only for the API', () => {
  let http: HttpClient;
  let backend: HttpTestingController;

  beforeEach(async () => {
    sessionStorage.clear();
    // The library reads the access token from `authzData` of its sessionStorage entry and attaches
    // it only while it counts as authenticated (access token AND `authnResult.id_token` present).
    sessionStorage.setItem(
      STORAGE_KEY,
      JSON.stringify({ authzData: TOKEN, authnResult: { id_token: 'test-id-token' } }),
    );
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors(authHttpInterceptors)),
        provideHttpClientTesting(),
        ...provideAppAuth(),
      ],
    });
    http = TestBed.inject(HttpClient);
    backend = TestBed.inject(HttpTestingController);
    // Load the configuration (as the app initializer does) without a Keycloak round trip.
    await firstValueFrom(TestBed.inject(OidcSecurityService).getConfiguration());
  });

  afterEach(() => {
    backend.match(() => true).forEach((r) => r.flush({}));
    sessionStorage.clear();
  });

  function headerFor(url: string): string | null {
    http.get(url).subscribe({ error: () => undefined });
    const req = backend.expectOne((r) => r.url === url);
    const value = req.request.headers.get('Authorization');
    req.flush({});
    return value;
  }

  it('adds the token to the API base URL (positive control)', () => {
    expect(headerFor(`${API}/api/v1/me`)).toBe(`Bearer ${TOKEN}`);
    expect(headerFor(`${API}/api/v1/playbooks?page=1`)).toBe(`Bearer ${TOKEN}`);
  });

  it.each([
    'http://localhost:8080/realms/apm/.well-known/openid-configuration',
    'http://localhost:8080/realms/apm/protocol/openid-connect/token',
    'http://localhost:8080/realms/apm/protocol/openid-connect/userinfo',
    'http://localhost:50800/api/v1/me', // prefix of the API origin without the trailing slash
    'http://localhost:5080.evil.example/api/v1/me',
    'http://localhost:5080', // the origin itself, no path – not under `${API}/`
    'https://localhost:5080/api/v1/me', // other scheme = other origin
    'http://127.0.0.1:5080/api/v1/me',
    'http://localhost:4010/api/v1/me',
    'https://example.com/api/v1/me',
  ])('adds no Authorization header to %s', (url) => {
    expect(headerFor(url)).toBeNull();
  });
});
