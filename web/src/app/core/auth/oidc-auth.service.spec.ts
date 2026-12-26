import { DOCUMENT, Location } from '@angular/common';
import { TestBed } from '@angular/core/testing';
import { OidcSecurityService } from 'angular-auth-oidc-client';
import { Observable, of, throwError } from 'rxjs';
import { restoreSessionAndReturnUrl } from './auth.providers';
import { OidcAuthService } from './oidc-auth.service';
import { saveReturnUrl } from './return-url';

const RETURN_URL_KEY = 'apm.returnUrl';

describe('OidcAuthService', () => {
  let authorize: ReturnType<typeof vi.fn>;
  let service: OidcAuthService;

  beforeEach(() => {
    sessionStorage.clear();
    authorize = vi.fn();
    TestBed.configureTestingModule({
      providers: [OidcAuthService, { provide: OidcSecurityService, useValue: { authorize } }],
    });
    service = TestBed.inject(OidcAuthService);
  });

  afterEach(() => sessionStorage.clear());

  it('starts authorize() only once per page, keeping the first return URL', () => {
    service.login('/admin/audit');
    service.login('/reviews');
    service.login();

    expect(authorize).toHaveBeenCalledTimes(1);
    expect(sessionStorage.getItem(RETURN_URL_KEY)).toBe('/admin/audit');
  });

  it('allows a new login when the page is still open after 5 s (redirect cancelled)', () => {
    vi.useFakeTimers();
    try {
      service.login('/versions/a/edit');
      vi.advanceTimersByTime(4999);
      service.login('/reviews');
      expect(authorize).toHaveBeenCalledTimes(1);

      vi.advanceTimersByTime(1);
      service.login('/versions/b/edit');
      expect(authorize).toHaveBeenCalledTimes(2);
      expect(sessionStorage.getItem(RETURN_URL_KEY)).toBe('/versions/b/edit');

      // The new redirect blocks further calls again.
      service.login('/reviews');
      expect(authorize).toHaveBeenCalledTimes(2);
    } finally {
      vi.useRealTimers();
    }
  });

  it('saves the current in-app URL when no return URL is given', () => {
    const { pathname, search, hash } = TestBed.inject(DOCUMENT).defaultView!.location;
    service.login();

    expect(sessionStorage.getItem(RETURN_URL_KEY)).toBe(`${pathname}${search}${hash}`);
    expect(authorize).toHaveBeenCalledTimes(1);
  });
});

describe('restoreSessionAndReturnUrl (app initializer)', () => {
  let replaceState: ReturnType<typeof vi.fn>;

  function run(checkAuth: () => Observable<{ isAuthenticated: boolean }>) {
    replaceState = vi.fn();
    TestBed.configureTestingModule({
      providers: [
        { provide: OidcSecurityService, useValue: { checkAuth } },
        { provide: Location, useValue: { replaceState } },
      ],
    });
    return TestBed.runInInjectionContext(() => restoreSessionAndReturnUrl());
  }

  beforeEach(() => sessionStorage.clear());
  afterEach(() => sessionStorage.clear());

  it('restores the deep link after a successful callback', async () => {
    saveReturnUrl('/admin/audit?page=2', sessionStorage);
    await run(() => of({ isAuthenticated: true }));

    expect(replaceState).toHaveBeenCalledWith('/admin/audit?page=2');
    expect(sessionStorage.getItem(RETURN_URL_KEY)).toBeNull();
  });

  it.each(['https://evil.example', '//evil.example', '/\\evil.example', 'javascript:alert(1)'])(
    'falls back to /playbooks for a saved %s',
    async (url) => {
      saveReturnUrl(url, sessionStorage);
      await run(() => of({ isAuthenticated: true }));

      expect(replaceState).toHaveBeenCalledWith('/playbooks');
    },
  );

  it('leaves the address bar alone when nothing was saved', async () => {
    await run(() => of({ isAuthenticated: true }));
    expect(replaceState).not.toHaveBeenCalled();
  });

  it('keeps the saved URL while not authenticated (login still pending)', async () => {
    saveReturnUrl('/admin/audit', sessionStorage);
    await run(() => of({ isAuthenticated: false }));

    expect(replaceState).not.toHaveBeenCalled();
    expect(sessionStorage.getItem(RETURN_URL_KEY)).toBe('/admin/audit');
  });

  it('never fails the bootstrap', async () => {
    await expect(
      run(() => throwError(() => new Error('well-known down'))),
    ).resolves.toBeUndefined();
    expect(replaceState).not.toHaveBeenCalled();
  });
});
