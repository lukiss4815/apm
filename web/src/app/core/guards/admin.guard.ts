import { inject } from '@angular/core';
import { CanMatchFn, Router, UrlSegment, UrlTree } from '@angular/router';
import { catchError, map, Observable, of, switchMap } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { CurrentUserService } from '../auth/current-user.service';

/**
 * Admin routes: only when `/me` contains the Admin role (navigation only – the API enforces).
 * `canMatch` runs during route recognition, i.e. BEFORE the parent's `authGuard`, so the session
 * is checked here first: without it, `/me` would go out without a token and the login would start
 * twice (interceptor + authGuard).
 */
export const adminGuard: CanMatchFn = (_route, segments) => {
  const auth = inject(AuthService);
  const currentUser = inject(CurrentUserService);
  const router = inject(Router);
  return auth.isAuthenticated().pipe(
    switchMap((authenticated): Observable<boolean | UrlTree> => {
      if (!authenticated) {
        auth.login(targetUrl(router, segments));
        return of(false);
      }
      return currentUser.load().pipe(
        map((me) => (me.roles.includes('Admin') ? true : router.createUrlTree(['/forbidden']))),
        // /me failed (network, 500, 401 → login): the interceptor reports it. Neither "not allowed"
        // nor (with `false`, which falls through to `**`) "not found" would be true – stay put.
        catchError(() => of(router.parseUrl(router.url))),
      );
    }),
  );
};

/** The URL being navigated to (incl. query); falls back to the matched segments. */
function targetUrl(router: Router, segments: UrlSegment[]): string {
  const navigation = router.currentNavigation();
  return navigation
    ? router.serializeUrl(navigation.extractedUrl)
    : `/${segments.map((s) => s.path).join('/')}`;
}
