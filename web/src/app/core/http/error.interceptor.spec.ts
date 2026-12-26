import {
  HttpClient,
  HttpContext,
  HttpErrorResponse,
  HttpHeaders,
  HttpInterceptorFn,
  provideHttpClient,
  withInterceptors,
} from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { OidcSecurityService } from 'angular-auth-oidc-client';
import { Observable, of, Subject } from 'rxjs';
import { ApiConfiguration } from '../../api/generated/api-configuration';
import { AuthService } from '../auth/auth.service';
import { OidcAuthService } from '../auth/oidc-auth.service';
import {
  errorInterceptor,
  SKIP_ERROR_NOTIFICATION,
  SKIP_NOT_FOUND_PAGE,
} from './error.interceptor';
import { NotificationService } from './notification.service';

const API = 'http://localhost:5080';
const ME = `${API}/api/v1/me`;

class FakeAuthService extends AuthService {
  refreshResult: () => Observable<boolean> = () => of(true);
  readonly forceRefresh = vi.fn(() => this.refreshResult());
  readonly login = vi.fn();
  readonly logout = vi.fn();
  isAuthenticated(): Observable<boolean> {
    return of(true);
  }
}

/** Stands in for the token interceptor: records the token attempt of every request it sees. */
let tokenGeneration = 0;
const fakeTokenInterceptor: HttpInterceptorFn = (req, next) =>
  req.url.startsWith(`${API}/`)
    ? next(req.clone({ setHeaders: { Authorization: `Bearer t${tokenGeneration}` } }))
    : next(req);

function problem(status: number, code: string, extra: Record<string, unknown> = {}) {
  return { status, code, title: 'x', traceId: '00-trace-01', ...extra };
}

describe('errorInterceptor', () => {
  let http: HttpClient;
  let backend: HttpTestingController;
  let auth: FakeAuthService;
  let notify: ReturnType<typeof vi.fn>;
  let navigate: ReturnType<typeof vi.fn>;

  beforeEach(() => {
    tokenGeneration = 0;
    auth = new FakeAuthService();
    notify = vi.fn();
    navigate = vi.fn(() => Promise.resolve(true));
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([errorInterceptor, fakeTokenInterceptor])),
        provideHttpClientTesting(),
        { provide: ApiConfiguration, useValue: { rootUrl: API } },
        { provide: AuthService, useValue: auth },
        { provide: NotificationService, useValue: { error: notify } },
        { provide: Router, useValue: { navigate } },
      ],
    });
    http = TestBed.inject(HttpClient);
    backend = TestBed.inject(HttpTestingController);
  });

  afterEach(() => backend.verify());

  function get(url: string) {
    const result = { value: undefined as unknown, error: undefined as unknown };
    http.get(url).subscribe({ next: (v) => (result.value = v), error: (e) => (result.error = e) });
    return result;
  }

  function fail401(url = ME) {
    backend.expectOne(url).flush(problem(401, 'unauthorized'), {
      status: 401,
      statusText: 'Unauthorized',
    });
  }

  describe('401', () => {
    it('refreshes once and retries once with the new token', () => {
      auth.refreshResult = () => {
        tokenGeneration = 1;
        return of(true);
      };
      const result = get(ME);

      const first = backend.expectOne(ME);
      expect(first.request.headers.get('Authorization')).toBe('Bearer t0');
      first.flush(problem(401, 'unauthorized'), { status: 401, statusText: 'Unauthorized' });

      const retry = backend.expectOne(ME);
      expect(retry.request.headers.get('Authorization')).toBe('Bearer t1');
      retry.flush({ id: '1' });

      expect(auth.forceRefresh).toHaveBeenCalledTimes(1);
      expect(auth.login).not.toHaveBeenCalled();
      expect(result.value).toEqual({ id: '1' });
    });

    it('calls login when the retry fails with 401 again (no second refresh)', () => {
      const result = get(ME);
      fail401();
      fail401();

      expect(auth.forceRefresh).toHaveBeenCalledTimes(1);
      expect(auth.login).toHaveBeenCalledTimes(1);
      expect((result.error as { status: number }).status).toBe(401);
      backend.expectNone(ME);
    });

    it('calls login without a retry when the refresh fails', () => {
      auth.refreshResult = () => of(false);
      const result = get(ME);
      fail401();

      backend.expectNone(ME);
      expect(auth.login).toHaveBeenCalledTimes(1);
      expect((result.error as { status: number }).status).toBe(401);
    });

    it('handles a 404 of the retry like a first-attempt 404 (not-found page)', () => {
      const result = get(ME);
      fail401();
      backend
        .expectOne(ME)
        .flush(problem(404, 'not_found'), { status: 404, statusText: 'Not Found' });

      expect(navigate).toHaveBeenCalledWith(['/not-found'], { skipLocationChange: true });
      expect(auth.login).not.toHaveBeenCalled();
      expect(auth.forceRefresh).toHaveBeenCalledTimes(1);
      expect((result.error as { status: number }).status).toBe(404);
    });

    it.each([
      [403, 'forbidden', 'You are not allowed to do this.'],
      [500, 'internal_error', 'Something went wrong. Trace ID: 00-trace-01'],
      [
        503,
        'ansible_service_unavailable',
        'The Ansible service is unavailable, try again in 10 s.',
      ],
    ])('handles a %i of the retry like a first-attempt error', (status, code, message) => {
      const result = get(ME);
      fail401();
      backend.expectOne(ME).flush(problem(status, code), { status, statusText: 'x' });

      expect(notify).toHaveBeenCalledTimes(1);
      expect(notify).toHaveBeenCalledWith(message);
      expect(auth.login).not.toHaveBeenCalled();
      expect((result.error as { status: number }).status).toBe(status);
      backend.expectNone(ME);
    });

    it.each([
      'http://localhost:8080/realms/apm/protocol/openid-connect/token',
      'http://localhost:50800/api/v1/me',
    ])('does not touch non-API URL %s', (url) => {
      const result = get(url);
      fail401(url);

      expect(auth.forceRefresh).not.toHaveBeenCalled();
      expect(auth.login).not.toHaveBeenCalled();
      expect(notify).not.toHaveBeenCalled();
      expect((result.error as { status: number }).status).toBe(401);
    });
  });

  it('403 shows "not allowed" with detail and rethrows', () => {
    const result = get(ME);
    backend.expectOne(ME).flush(problem(403, 'forbidden', { detail: 'Only the owner can edit.' }), {
      status: 403,
      statusText: 'Forbidden',
    });

    expect(notify).toHaveBeenCalledWith('You are not allowed to do this. Only the owner can edit.');
    expect((result.error as { status: number }).status).toBe(403);
    expect(auth.forceRefresh).not.toHaveBeenCalled();
  });

  it('404 opens the not-found page', () => {
    const result = get(ME);
    backend
      .expectOne(ME)
      .flush(problem(404, 'not_found'), { status: 404, statusText: 'Not Found' });

    expect(navigate).toHaveBeenCalledWith(['/not-found'], { skipLocationChange: true });
    expect((result.error as { status: number }).status).toBe(404);
  });

  describe('SKIP_NOT_FOUND_PAGE', () => {
    it('404 of an opted-out request is only rethrown (no not-found page, no message)', () => {
      const result = { error: undefined as unknown };
      http
        .get(ME, { context: new HttpContext().set(SKIP_NOT_FOUND_PAGE, true) })
        .subscribe({ error: (e) => (result.error = e) });
      backend
        .expectOne(ME)
        .flush(problem(404, 'not_found'), { status: 404, statusText: 'Not Found' });

      expect(navigate).not.toHaveBeenCalled();
      expect(notify).not.toHaveBeenCalled();
      expect((result.error as { status: number }).status).toBe(404);
    });

    it('does not change other errors of an opted-out request', () => {
      http
        .get(ME, { context: new HttpContext().set(SKIP_NOT_FOUND_PAGE, true) })
        .subscribe({ error: () => undefined });
      backend
        .expectOne(ME)
        .flush(problem(403, 'forbidden'), { status: 403, statusText: 'Forbidden' });

      expect(notify).toHaveBeenCalledWith('You are not allowed to do this.');
      expect(navigate).not.toHaveBeenCalled();
    });

    it('is off by default', () => {
      get(ME);
      backend
        .expectOne(ME)
        .flush(problem(404, 'not_found'), { status: 404, statusText: 'Not Found' });

      expect(navigate).toHaveBeenCalledTimes(1);
    });
  });

  describe('Blob error body (responseType blob)', () => {
    function getBlob(url: string) {
      return new Promise<HttpErrorResponse>((resolve, reject) =>
        http.get(url, { responseType: 'blob' }).subscribe({
          next: () => reject(new Error('expected an error')),
          error: (e: HttpErrorResponse) => resolve(e),
        }),
      );
    }

    it('parses ProblemDetails JSON before mapping (keeps traceId)', async () => {
      const pending = getBlob(ME);
      backend.expectOne(ME).flush(
        new Blob([JSON.stringify(problem(500, 'internal_error'))], {
          type: 'application/problem+json',
        }),
        { status: 500, statusText: 'Server Error' },
      );
      const error = await pending;

      expect(notify).toHaveBeenCalledWith('Something went wrong. Trace ID: 00-trace-01');
      expect(error.status).toBe(500);
      expect((error.error as { code: string }).code).toBe('internal_error');
    });

    it('keeps a non-JSON Blob body unchanged', async () => {
      const pending = getBlob(ME);
      backend
        .expectOne(ME)
        .flush(new Blob(['<html>'], { type: 'text/html' }), { status: 502, statusText: 'x' });
      const error = await pending;

      expect(notify).toHaveBeenCalledWith('Something went wrong. Please try again.');
      expect(error.error).toBeInstanceOf(Blob);
    });
  });

  it('409 shows detail', () => {
    get(ME);
    backend
      .expectOne(ME)
      .flush(problem(409, 'version_not_draft', { detail: 'The version is not a draft.' }), {
        status: 409,
        statusText: 'Conflict',
      });

    expect(notify).toHaveBeenCalledWith('The version is not a draft.');
  });

  it('409 concurrency_conflict is left to the editor', () => {
    const result = get(ME);
    backend
      .expectOne(ME)
      .flush(problem(409, 'concurrency_conflict'), { status: 409, statusText: 'Conflict' });

    expect(notify).not.toHaveBeenCalled();
    expect((result.error as { status: number }).status).toBe(409);
  });

  it('429 shows Retry-After', () => {
    get(ME);
    backend.expectOne(ME).flush(problem(429, 'rate_limited'), {
      status: 429,
      statusText: 'Too Many Requests',
      headers: new HttpHeaders({ 'Retry-After': '42' }),
    });

    expect(notify).toHaveBeenCalledWith('Too many requests, try again in 42 s.');
  });

  it('429 without Retry-After falls back to 60 s', () => {
    get(ME);
    backend
      .expectOne(ME)
      .flush(problem(429, 'rate_limited'), { status: 429, statusText: 'Too Many Requests' });

    expect(notify).toHaveBeenCalledWith('Too many requests, try again in 60 s.');
  });

  it('503 shows Retry-After', () => {
    get(ME);
    backend.expectOne(ME).flush(problem(503, 'ansible_service_timeout'), {
      status: 503,
      statusText: 'Service Unavailable',
      headers: new HttpHeaders({ 'Retry-After': '7' }),
    });

    expect(notify).toHaveBeenCalledWith('The Ansible service is unavailable, try again in 7 s.');
  });

  it('503 without Retry-After falls back to 10 s', () => {
    get(ME);
    backend.expectOne(ME).flush(problem(503, 'ansible_service_unavailable'), {
      status: 503,
      statusText: 'Service Unavailable',
    });

    expect(notify).toHaveBeenCalledWith('The Ansible service is unavailable, try again in 10 s.');
  });

  it('400 validation_failed is passed to the caller without a message', () => {
    const result = get(ME);
    backend
      .expectOne(ME)
      .flush(problem(400, 'validation_failed', { errors: { name: ['Required.'] } }), {
        status: 400,
        statusText: 'Bad Request',
      });

    expect(notify).not.toHaveBeenCalled();
    expect((result.error as { status: number }).status).toBe(400);
  });

  it('other errors show a generic message with traceId', () => {
    get(ME);
    backend
      .expectOne(ME)
      .flush(problem(500, 'internal_error'), { status: 500, statusText: 'Server Error' });

    expect(notify).toHaveBeenCalledWith('Something went wrong. Trace ID: 00-trace-01');
  });

  it('other errors without a ProblemDetails body show a generic message', () => {
    get(ME);
    backend.expectOne(ME).flush(null, { status: 502, statusText: 'Bad Gateway' });

    expect(notify).toHaveBeenCalledWith('Something went wrong. Please try again.');
  });

  it('status 0 (no response) says that the connection failed', () => {
    const result = get(ME);
    backend.expectOne(ME).error(new ProgressEvent('error'), { status: 0, statusText: '' });

    expect(notify).toHaveBeenCalledExactlyOnceWith('Connection failed. Please try again.');
    expect((result.error as { status: number }).status).toBe(0);
  });

  it('413 names the limit', () => {
    get(ME);
    backend
      .expectOne(ME)
      .flush(problem(413, 'payload_too_large'), { status: 413, statusText: 'Too Large' });

    expect(notify).toHaveBeenCalledExactlyOnceWith('The request is too large (limit 1 MB).');
  });

  describe('text error body (responseType text, e.g. the generated deleteDraft)', () => {
    function deleteText(body: string, status: number) {
      const result = { error: undefined as unknown };
      http
        .delete(ME, { responseType: 'text' })
        .subscribe({ error: (e: unknown) => (result.error = e) });
      backend.expectOne(ME).flush(body, { status, statusText: 'x' });
      return result.error as HttpErrorResponse;
    }

    it('shows the detail and passes the parsed body on', () => {
      const body = { ...problem(409, 'playbook_archived'), detail: 'The playbook is archived.' };
      const error = deleteText(JSON.stringify(body), 409);

      expect(notify).toHaveBeenCalledExactlyOnceWith('The playbook is archived.');
      expect(error.error).toEqual(body);
      expect(error.status).toBe(409);
    });

    it('keeps a body that is not JSON', () => {
      expect(deleteText('<html>', 502).error).toBe('<html>');
      expect(notify).toHaveBeenCalledWith('Something went wrong. Please try again.');
    });
  });

  describe('SKIP_ERROR_NOTIFICATION', () => {
    function getSilently() {
      const result = { value: undefined as unknown, error: undefined as unknown };
      http
        .get(ME, { context: new HttpContext().set(SKIP_ERROR_NOTIFICATION, true) })
        .subscribe({ next: (v) => (result.value = v), error: (e) => (result.error = e) });
      return result;
    }

    it.each([0, 400, 403, 409, 413, 429, 500, 503])('no message for %i, rethrown', (status) => {
      const result = getSilently();
      const request = backend.expectOne(ME);
      if (status === 0) {
        request.error(new ProgressEvent('error'), { status: 0, statusText: '' });
      } else {
        request.flush(problem(status, 'internal_error'), { status, statusText: 'x' });
      }

      expect(notify).not.toHaveBeenCalled();
      expect(navigate).not.toHaveBeenCalled();
      expect((result.error as { status: number }).status).toBe(status);
    });

    it('keeps the 401 refresh and retry', () => {
      const result = getSilently();
      fail401();
      backend.expectOne(ME).flush({ id: '1' });

      expect(auth.forceRefresh).toHaveBeenCalledTimes(1);
      expect(result.value).toEqual({ id: '1' });
    });

    it('keeps the login after a failed refresh', () => {
      auth.refreshResult = () => of(false);
      getSilently();
      fail401();

      expect(auth.login).toHaveBeenCalledTimes(1);
      expect(notify).not.toHaveBeenCalled();
    });

    it('does not decide about the not-found page', () => {
      getSilently();
      backend
        .expectOne(ME)
        .flush(problem(404, 'not_found'), { status: 404, statusText: 'Not Found' });

      expect(navigate).toHaveBeenCalledTimes(1);
      expect(notify).not.toHaveBeenCalled();
    });
  });

  it('passes successful responses through unchanged', () => {
    const result = get(ME);
    backend.expectOne(ME).flush({ ok: true });

    expect(result.value).toEqual({ ok: true });
    expect(notify).not.toHaveBeenCalled();
  });
});

describe('errorInterceptor with OidcAuthService – concurrent 401s', () => {
  it('two concurrent 401s → exactly one forceRefreshSession(), each request retried once, both succeed', () => {
    tokenGeneration = 0;
    const refresh = new Subject<{ isAuthenticated: boolean }>();
    const oidc = {
      forceRefreshSession: vi.fn(() => refresh),
      authorize: vi.fn(),
    };
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([errorInterceptor, fakeTokenInterceptor])),
        provideHttpClientTesting(),
        { provide: ApiConfiguration, useValue: { rootUrl: API } },
        { provide: OidcSecurityService, useValue: oidc },
        { provide: AuthService, useClass: OidcAuthService },
        { provide: NotificationService, useValue: { error: vi.fn() } },
        { provide: Router, useValue: { navigate: vi.fn() } },
      ],
    });
    const http = TestBed.inject(HttpClient);
    const backend = TestBed.inject(HttpTestingController);
    const results: unknown[] = [];
    const errors: unknown[] = [];
    const urls = [`${API}/api/v1/me`, `${API}/api/v1/modules`];
    for (const url of urls) {
      http.get(url).subscribe({ next: (v) => results.push(v), error: (e) => errors.push(e) });
    }

    for (const url of urls) {
      const first = backend.expectOne(url);
      expect(first.request.headers.get('Authorization')).toBe('Bearer t0');
      first.flush(problem(401, 'unauthorized'), { status: 401, statusText: 'Unauthorized' });
    }
    expect(oidc.forceRefreshSession).toHaveBeenCalledTimes(1);

    tokenGeneration = 1;
    refresh.next({ isAuthenticated: true });
    refresh.complete();

    for (const url of urls) {
      const retry = backend.expectOne(url);
      expect(retry.request.headers.get('Authorization')).toBe('Bearer t1');
      retry.flush({ url });
    }
    backend.verify();

    expect(oidc.forceRefreshSession).toHaveBeenCalledTimes(1);
    expect(oidc.authorize).not.toHaveBeenCalled();
    expect(errors).toEqual([]);
    expect(results).toEqual(urls.map((url) => ({ url })));
  });
});
