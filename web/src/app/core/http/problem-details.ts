import { HttpErrorResponse } from '@angular/common/http';
import { ProblemDetails } from '../../api/generated/models/problem-details';

/** The API's ProblemDetails body (api.md §6), or null if the body has another shape. */
export function toProblemDetails(err: HttpErrorResponse): ProblemDetails | null {
  const body: unknown = err.error;
  if (typeof body !== 'object' || body === null) {
    return null;
  }
  const candidate = body as Partial<ProblemDetails>;
  return typeof candidate.code === 'string' && typeof candidate.status === 'number'
    ? (body as ProblemDetails)
    : null;
}

/** `Retry-After` in seconds (delta-seconds form); `fallback` when missing or not a number. */
export function retryAfterSeconds(err: HttpErrorResponse, fallback: number): number {
  const value = err.headers?.get('Retry-After');
  if (value === null || value === undefined || !/^\d+$/.test(value.trim())) {
    return fallback;
  }
  return Number(value.trim());
}
