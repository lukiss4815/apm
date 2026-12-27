import { HttpErrorResponse } from '@angular/common/http';
import { retryAfterSeconds, toProblemDetails } from './problem-details';

/** -1 for an error that is no HTTP response. */
export function statusOf(err: unknown): number {
  return err instanceof HttpErrorResponse ? err.status : -1;
}

/**
 * No definite answer: no response at all, a success that could not be read, or a 5xx – the API
 * commits first and builds the response afterwards. Never reported as "not done".
 */
export function isResultUnknown(status: number): boolean {
  return status < 400 || status >= 500;
}

/**
 * A 503 of the tooling service (validation, module import): a definite answer, nothing was stored.
 * `null` for every other error, also for a 503 without the code of the API (e.g. from a proxy).
 */
export function ansibleServiceFailure(err: unknown): { reason: string; seconds: number } | null {
  if (!(err instanceof HttpErrorResponse) || err.status !== 503) {
    return null;
  }
  const code = toProblemDetails(err)?.code;
  if (!code?.startsWith('ansible_service_')) {
    return null;
  }
  return {
    reason:
      code === 'ansible_service_timeout'
        ? 'The Ansible service did not finish in time.'
        : 'The Ansible service is unavailable.',
    seconds: retryAfterSeconds(err, 10),
  };
}
