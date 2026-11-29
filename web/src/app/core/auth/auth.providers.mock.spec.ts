import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import {
  authHttpInterceptors,
  MockAuthService,
  provideAppAuth,
  resolveMockUser,
} from './auth.providers.mock';

// Unit tests run with environment.ts; the interceptors read the API base URL from it.
const API = environment.apiBaseUrl;

describe('mock auth', () => {
  describe('resolveMockUser', () => {
    beforeEach(() => sessionStorage.clear());

    it('defaults to author', () => {
      expect(resolveMockUser('', sessionStorage)).toBe('author');
    });

    it('selects admin with ?mockUser=admin and keeps it', () => {
      expect(resolveMockUser('?mockUser=admin', sessionStorage)).toBe('admin');
      expect(resolveMockUser('', sessionStorage)).toBe('admin');
    });

    it('falls back to author for unknown users', () => {
      expect(resolveMockUser('?mockUser=root', sessionStorage)).toBe('author');
    });
  });

  describe('interceptors', () => {
    let http: HttpClient;
    let backend: HttpTestingController;

    beforeEach(() => {
      sessionStorage.setItem('apm.mockUser', 'admin');
      TestBed.configureTestingModule({
        providers: [
          provideHttpClient(withInterceptors(authHttpInterceptors)),
          provideHttpClientTesting(),
          ...provideAppAuth(),
        ],
      });
      http = TestBed.inject(HttpClient);
      backend = TestBed.inject(HttpTestingController);
    });

    afterEach(() => {
      backend.verify();
      sessionStorage.clear();
    });

    it('adds Prefer: example=<user> and the mock token to GET /api/v1/me', () => {
      http.get(`${API}/api/v1/me`).subscribe();
      const req = backend.expectOne(`${API}/api/v1/me`);
      expect(TestBed.inject(MockAuthService).user).toBe('admin');
      expect(req.request.headers.get('Prefer')).toBe('example=admin');
      expect(req.request.headers.get('Authorization')).toBe('Bearer mock');
      req.flush({});
    });

    it('adds no Prefer header to other operations', () => {
      http.get(`${API}/api/v1/modules`).subscribe();
      http.post(`${API}/api/v1/me`, {}).subscribe();
      http.get(`${API}/api/v1/me/x`).subscribe();
      for (const req of backend.match(() => true)) {
        expect(req.request.headers.has('Prefer')).toBe(false);
        expect(req.request.headers.get('Authorization')).toBe('Bearer mock');
        req.flush({});
      }
    });

    it('adds no token to non-API URLs', () => {
      http.get('http://localhost:8080/realms/apm').subscribe();
      http.get(`${API}0/api/v1/me`).subscribe();
      for (const req of backend.match(() => true)) {
        expect(req.request.headers.has('Authorization')).toBe(false);
        expect(req.request.headers.has('Prefer')).toBe(false);
        req.flush({});
      }
    });
  });
});
