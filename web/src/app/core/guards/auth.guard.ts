import { inject } from '@angular/core';
import { CanActivateFn } from '@angular/router';
import { map } from 'rxjs';
import { AuthService } from '../auth/auth.service';

/** Requires a session; otherwise starts the login and returns to the requested URL afterwards. */
export const authGuard: CanActivateFn = (_route, state) => {
  const auth = inject(AuthService);
  return auth.isAuthenticated().pipe(
    map((authenticated) => {
      if (!authenticated) {
        auth.login(state.url);
      }
      return authenticated;
    }),
  );
};
