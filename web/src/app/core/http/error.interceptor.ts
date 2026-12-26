import {
  HttpContextToken,
  HttpErrorResponse,
  HttpEvent,
  HttpHandlerFn,
  HttpInterceptorFn,
  HttpRequest,
} from '@angular/common/http';
import { inject } from '@angular/core';
import { Router } from '@angular/router';
import { catchError, from, Observable, of, switchMap, throwError } from 'rxjs';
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
export const RATE_LIMIT_RETRY_AFTER_FALLBACK = 60;

/**
 * Opt-out of the not-found page (frontend.md §7, D-15). Set it on secondary requests of a view
 * (a sub-list, a download, the YAML of a version): their 404 is only rethrown and handled by the
 * caller. Only the main resource of a route opens the not-found page.
 */
export const SKIP_NOT_FOUND_PAGE = new HttpContextToken<boolean>(() => false);

/**
 * Opt-out of the message (frontend.md §7): no snackbar for any status, the caller shows the error
 * itself. The 401 refresh-and-retry still runs; the not-found page follows only the token above.
 */
export const SKIP_ERROR_NOTIFICATION = new HttpContextToken<boolean>(() => false);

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
  const handle = (err: HttpErrorResponse) =>
    withParsedBody(err).pipe(
      switchMap((parsed) => {
        handleError(req, parsed, notifications, router);
        return throwError(() => parsed);
      }),
    );

  return next(req).pipe(
    catchError((err: unknown) => {
      if (!(err instanceof HttpErrorResponse)) {
        return throwError(() => err);
      }
      if (err.status === 401) {
        return refreshAndRetryOnce(req, next, auth, err, handle);
      }
      return handle(err);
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
  handle: (err: HttpErrorResponse) => Observable<never>,
): Observable<HttpEvent<unknown>> {
  return auth.forceRefresh().pipe(
    switchMap((refreshed) => {
      if (!refreshed) {
        auth.login();
        return throwError(() => original);
      }
      return next(req).pipe(
        catchError((retryErr: unknown) => {
          if (!(retryErr instanceof HttpErrorResponse)) {
            return throwError(() => retryErr);
          }
          if (retryErr.status === 401) {
            auth.login();
            return throwError(() => retryErr);
          }
          return handle(retryErr);
        }),
      );
    }),
  );
}

/**
 * Requests with `responseType: 'blob'` (the YAML download) receive their error body as a `Blob`
 * (frontend.md §5, §7). Parse it as JSON, so `code`, `detail` and `traceId` are not lost;
 * a body that is not JSON leaves the error unchanged.
 */
function withParsedBody(err: HttpErrorResponse): Observable<HttpErrorResponse> {
  const body: unknown = err.error;
  if (typeof body === 'string') {
    return of(withJsonBody(err, body));
  }
  if (!(body instanceof Blob)) {
    return of(err);
  }
  return from(
    body.text().then(
      (text) => withJsonBody(err, text),
      () => err,
    ),
  );
}

/** The same error with the parsed `text` as body; unchanged if it is not JSON. */
function withJsonBody(err: HttpErrorResponse, text: string): HttpErrorResponse {
  try {
    return new HttpErrorResponse({
      error: JSON.parse(text) as unknown,
      headers: err.headers,
      status: err.status,
      statusText: err.statusText,
      url: err.url ?? undefined,
    });
  } catch {
    return err;
  }
}

function handleError(
  req: HttpRequest<unknown>,
  err: HttpErrorResponse,
  notifications: NotificationService,
  router: Router,
): void {
  const problem = toProblemDetails(err);
  const notify = (message: string) => {
    if (!req.context.get(SKIP_ERROR_NOTIFICATION)) {
      notifications.error(message);
    }
  };
  switch (err.status) {
    case 0:
      // No response: network error, or the server closed the connection on a too large body.
      notify('Connection failed. Please try again.');
      return;
    case 400:
      // validation_failed: the caller maps `errors` onto its form fields (frontend.md §6).
      if (problem?.code === 'validation_failed') {
        return;
      }
      break;
    case 403:
      notify(withDetail('You are not allowed to do this.', problem?.detail));
      return;
    case 404:
      // Secondary requests handle their 404 themselves (SKIP_NOT_FOUND_PAGE).
      if (!req.context.get(SKIP_NOT_FOUND_PAGE)) {
        void router.navigate(['/not-found'], { skipLocationChange: true });
      }
      return;
    case 409:
      // concurrency_conflict: the editor shows its own dialog (frontend.md §6).
      if (problem?.code !== 'concurrency_conflict') {
        notify(problem?.detail ?? 'The request conflicts with the current state.');
      }
      return;
    case 413:
      notify('The request is too large (limit 1 MB).');
      return;
    case 429:
      notify(
        `Too many requests, try again in ${retryAfterSeconds(err, RATE_LIMIT_RETRY_AFTER_FALLBACK)} s.`,
      );
      return;
    case 503:
      notify(
        `The Ansible service is unavailable, try again in ${retryAfterSeconds(err, ANSIBLE_RETRY_AFTER_FALLBACK)} s.`,
      );
      return;
  }
  notify(
    problem?.traceId
      ? `Something went wrong. Trace ID: ${problem.traceId}`
      : 'Something went wrong. Please try again.',
  );
}

function withDetail(message: string, detail: string | undefined): string {
  return detail ? `${message} ${detail}` : message;
}
