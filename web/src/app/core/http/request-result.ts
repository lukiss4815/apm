import { HttpErrorResponse } from '@angular/common/http';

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
