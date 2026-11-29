import {
  HttpErrorResponse,
  HttpEvent,
  HttpHandlerFn,
  HttpInterceptorFn,
  HttpRequest,
} from '@angular/common/http';
import { inject } from '@angular/core';
import { Router } from '@angular/router';
import { catchError, Observable, switchMap, throwError } from 'rxjs';
import { ApiConfiguration } from '../../api/generated/api-configuration';
import { AuthService } from '../auth/auth.service';
import { NotificationService } from './notification.service';
import { retryAfterSeconds, toProblemDetails } from './problem-details';

/** Default for 503 when `Retry-After` is missing (api.md §9). */
const ANSIBLE_RETRY_AFTER_FALLBACK = 10;
/**
 * Default for 429 when `Retry-After` is missing. Our own choice: api.md fixes no value (the API
 * always sends the header); 60 s = the length of both rate-limit windows (api.md §9).
 */
const RATE_LIMIT_RETRY_AFTER_FALLBACK = 60;

/**
 * Error handling for API requests (frontend.md §7). Must be the first (outermost) interceptor,
 * so the 401 retry passes the token interceptor again and carries the new token.
 * Requests to other URLs (e.g. Keycloak) are not touched. Every error is rethrown to the caller.
 */
export const errorInterceptor: HttpInterceptorFn = (req, next) => {
  const apiPrefix = `${inject(ApiConfiguration).rootUrl}/`;
  if (!req.url.startsWith(apiPrefix)) {
    return next(req);
  }
  const auth = inject(AuthService);
  const notifications = inject(NotificationService);
  const router = inject(Router);

  return next(req).pipe(
    catchError((err: unknown) => {
      if (!(err instanceof HttpErrorResponse)) {
        return throwError(() => err);
      }
      if (err.status === 401) {
        return refreshAndRetryOnce(req, next, auth, err, notifications, router);
      }
      handleError(err, notifications, router);
      return throwError(() => err);
    }),
  );
};

/**
 * 401: refresh once, retry once; a failed refresh or a second 401 → login.
 * Any other error of the retry is handled like a first-attempt error.
 */
function refreshAndRetryOnce(
  req: HttpRequest<unknown>,
  next: HttpHandlerFn,
  auth: AuthService,
  original: HttpErrorResponse,
  notifications: NotificationService,
  router: Router,
): Observable<HttpEvent<unknown>> {
  return auth.forceRefresh().pipe(
    switchMap((refreshed) => {
      if (!refreshed) {
        auth.login();
        return throwError(() => original);
      }
      return next(req).pipe(
        catchError((retryErr: unknown) => {
          if (retryErr instanceof HttpErrorResponse) {
            if (retryErr.status === 401) {
              auth.login();
            } else {
              handleError(retryErr, notifications, router);
            }
          }
          return throwError(() => retryErr);
        }),
      );
    }),
  );
}

function handleError(
  err: HttpErrorResponse,
  notifications: NotificationService,
  router: Router,
): void {
  const problem = toProblemDetails(err);
  switch (err.status) {
    case 400:
      // validation_failed: the caller maps `errors` onto its form fields (frontend.md §6).
      if (problem?.code === 'validation_failed') {
        return;
      }
      break;
    case 403:
      notifications.error(withDetail('You are not allowed to do this.', problem?.detail));
      return;
    case 404:
      void router.navigate(['/not-found'], { skipLocationChange: true });
      return;
    case 409:
      // concurrency_conflict: the editor shows its own dialog (F3).
      if (problem?.code !== 'concurrency_conflict') {
        notifications.error(problem?.detail ?? 'The request conflicts with the current state.');
      }
      return;
    case 429:
      notifications.error(
        `Too many requests, try again in ${retryAfterSeconds(err, RATE_LIMIT_RETRY_AFTER_FALLBACK)} s.`,
      );
      return;
    case 503:
      notifications.error(
        `The Ansible service is unavailable, try again in ${retryAfterSeconds(err, ANSIBLE_RETRY_AFTER_FALLBACK)} s.`,
      );
      return;
  }
  notifications.error(
    problem?.traceId
      ? `Something went wrong. Trace ID: ${problem.traceId}`
      : 'Something went wrong. Please try again.',
  );
}

function withDetail(message: string, detail: string | undefined): string {
  return detail ? `${message} ${detail}` : message;
}
