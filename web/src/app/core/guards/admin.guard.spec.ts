import { TestBed } from '@angular/core/testing';
import {
  PartialMatchRouteSnapshot,
  provideRouter,
  Route,
  Router,
  UrlSegment,
  UrlTree,
} from '@angular/router';
import { firstValueFrom, Observable, of, throwError } from 'rxjs';
import { Me } from '../../api/generated/models/me';
import { AuthService } from '../auth/auth.service';
import { CurrentUserService } from '../auth/current-user.service';
import { adminGuard } from './admin.guard';

describe('adminGuard', () => {
  let login: ReturnType<typeof vi.fn>;
  let load: ReturnType<typeof vi.fn>;

  function run(authenticated: boolean, loadMe: () => Observable<Me>) {
    login = vi.fn();
    load = vi.fn(loadMe);
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: CurrentUserService, useValue: { load } },
        {
          provide: AuthService,
          useValue: {
            isAuthenticated: () => of(authenticated),
            login,
            logout: vi.fn(),
            forceRefresh: vi.fn(),
          },
        },
      ],
    });
    const segments = [new UrlSegment('admin', {}), new UrlSegment('audit', {})];
    const result = TestBed.runInInjectionContext(() =>
      adminGuard({} as Route, segments, {} as PartialMatchRouteSnapshot),
    ) as Observable<boolean | UrlTree>;
    return firstValueFrom(result);
  }

  function me(roles: Me['roles']): Me {
    return { id: '1', displayName: 'x', email: null, roles };
  }

  const url = (tree: unknown) => TestBed.inject(Router).serializeUrl(tree as UrlTree);

  it('allows a user with Admin', async () => {
    expect(await run(true, () => of(me(['Author', 'Reviewer', 'Admin'])))).toBe(true);
    expect(login).not.toHaveBeenCalled();
  });

  it.each([[['Author']], [['Reviewer']], [[]]] as Me['roles'][][])(
    'sends %j to /forbidden',
    async (roles) => {
      expect(url(await run(true, () => of(me(roles))))).toBe('/forbidden');
    },
  );

  it('without a session: starts the login with the admin URL and never calls /me', async () => {
    expect(await run(false, () => of(me(['Admin'])))).toBe(false);
    expect(load).not.toHaveBeenCalled();
    expect(login).toHaveBeenCalledTimes(1);
    expect(login).toHaveBeenCalledWith('/admin/audit');
  });

  it('when /me fails: stays on the current URL instead of /forbidden (the interceptor reports)', async () => {
    const result = await run(true, () => throwError(() => new Error('500')));
    expect(url(result)).toBe('/');
    expect(login).not.toHaveBeenCalled();
  });
});
