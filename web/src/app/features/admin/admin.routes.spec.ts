import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { OidcSecurityService } from 'angular-auth-oidc-client';
import { of } from 'rxjs';
import { environment } from '../../../environments/environment';
import { Role } from '../../api/generated/models/role';
import { appConfig } from '../../app.config';

/** The providers and routes of the real application; only HTTP and the Keycloak session are replaced. */
describe('admin routes', () => {
  async function open(url: string, roles: Role[]) {
    TestBed.configureTestingModule({
      providers: [
        ...appConfig.providers,
        provideHttpClientTesting(),
        {
          provide: OidcSecurityService,
          useValue: {
            checkAuth: () => of({ isAuthenticated: true }),
            isAuthenticated$: of({ isAuthenticated: true }),
          },
        },
      ],
    });
    const backend = TestBed.inject(HttpTestingController);
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl(url);
    const me = await vi.waitFor(() => backend.expectOne(`${environment.apiBaseUrl}/api/v1/me`));
    me.flush({ id: 'u', displayName: 'U', email: null, roles });
    await navigation;
    const admin = backend.match((r) => /host-groups|modules|audit-events/.test(r.url));
    return { url: TestBed.inject(Router).url, requests: admin.length };
  }

  const ADDRESSES = ['/admin/host-groups', '/admin/modules', '/admin/audit', '/admin'];

  it.each(ADDRESSES)(
    '%s: an Author or Reviewer is redirected, nothing is requested',
    async (url) => {
      expect(await open(url, ['Author', 'Reviewer'])).toEqual({ url: '/forbidden', requests: 0 });
    },
  );

  // Loads the real lazy pages: can take more than the default 5 s on a busy machine.
  it.each([
    ...ADDRESSES.slice(0, 3).map((url) => [url, url]),
    ['/admin', '/admin/host-groups'],
    ['/admin/audit?action=module.imported', '/admin/audit?action=module.imported'],
  ])('%s: an Admin sees the page', { timeout: 20_000 }, async (url, expected) => {
    expect(await open(url, ['Admin'])).toEqual({ url: expected, requests: 1 });
  });
});
