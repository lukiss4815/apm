import { HttpErrorResponse, HttpHeaders } from '@angular/common/http';
import { ansibleServiceFailure, isResultUnknown, statusOf } from './request-result';

function failure(status: number, code: string | null, retryAfter?: string) {
  return new HttpErrorResponse({
    status,
    error: code ? { status, code, title: 'x', traceId: 't' } : null,
    headers: new HttpHeaders(retryAfter ? { 'Retry-After': retryAfter } : {}),
  });
}

describe('request-result', () => {
  it.each([0, 200, 500, 502, 503, 504])('%i is not a definite answer', (status) => {
    expect(isResultUnknown(status)).toBe(true);
  });

  it.each([400, 401, 403, 404, 409, 413, 429])('%i is a definite answer', (status) => {
    expect(isResultUnknown(status)).toBe(false);
  });

  it('statusOf: -1 for an error that is no HTTP response', () => {
    expect(statusOf(new Error('x'))).toBe(-1);
    expect(statusOf(failure(409, null))).toBe(409);
  });

  it.each([
    ['ansible_service_unavailable', 'The Ansible service is unavailable.'],
    ['ansible_service_timeout', 'The Ansible service did not finish in time.'],
  ])('503 %s: reason and seconds', (code, reason) => {
    expect(ansibleServiceFailure(failure(503, code, '7'))).toEqual({ reason, seconds: 7 });
    expect(ansibleServiceFailure(failure(503, code))).toEqual({ reason, seconds: 10 });
  });

  it.each([
    [503, null],
    [503, 'internal_error'],
    [500, 'ansible_service_timeout'],
    [409, 'module_import_failed'],
  ])('%i with code %j is no answer of the tooling service', (status, code) => {
    expect(ansibleServiceFailure(failure(status, code))).toBeNull();
  });
});
