import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, RouterStateSnapshot } from '@angular/router';
import { firstValueFrom, Observable, of } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { authGuard } from './auth.guard';

describe('authGuard', () => {
  function run(authenticated: boolean) {
    const auth = {
      isAuthenticated: () => of(authenticated),
      login: vi.fn(),
      logout: vi.fn(),
      forceRefresh: () => of(true),
    };
    TestBed.configureTestingModule({ providers: [{ provide: AuthService, useValue: auth }] });
    const result = TestBed.runInInjectionContext(() =>
      authGuard({} as ActivatedRouteSnapshot, { url: '/reviews?x=1' } as RouterStateSnapshot),
    ) as Observable<boolean>;
    return { auth, result: firstValueFrom(result) };
  }

  it('allows an authenticated user', async () => {
    const { auth, result } = run(true);
    expect(await result).toBe(true);
    expect(auth.login).not.toHaveBeenCalled();
  });

  it('starts the login with the requested URL otherwise', async () => {
    const { auth, result } = run(false);
    expect(await result).toBe(false);
    expect(auth.login).toHaveBeenCalledTimes(1);
    expect(auth.login).toHaveBeenCalledWith('/reviews?x=1');
  });
});
