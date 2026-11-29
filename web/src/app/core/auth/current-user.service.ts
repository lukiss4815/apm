import { HttpClient } from '@angular/common/http';
import { computed, inject, Injectable, signal } from '@angular/core';
import { map, Observable, shareReplay, tap } from 'rxjs';
import { ApiConfiguration } from '../../api/generated/api-configuration';
import { getMe } from '../../api/generated/fn/me/get-me';
import { Me } from '../../api/generated/models/me';
import { Role } from '../../api/generated/models/role';

/**
 * The signed-in user from `GET /api/v1/me`. Roles are used for navigation only
 * (e.g. the Admin menu); what a user may do comes from `allowedActions`.
 */
@Injectable({ providedIn: 'root' })
export class CurrentUserService {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ApiConfiguration);
  private me$: Observable<Me> | null = null;

  readonly me = signal<Me | null>(null);
  readonly isAdmin = computed(() => this.hasRole('Admin'));
  readonly isReviewer = computed(() => this.hasRole('Reviewer'));

  /** Loads `/me` once; later calls share the result. A failed load is retried on the next call. */
  load(): Observable<Me> {
    this.me$ ??= getMe(this.http, this.config.rootUrl).pipe(
      map((r) => r.body),
      tap({
        next: (me) => this.me.set(me),
        error: () => (this.me$ = null),
      }),
      shareReplay(1),
    );
    return this.me$;
  }

  hasRole(role: Role): boolean {
    return this.me()?.roles.includes(role) ?? false;
  }
}
