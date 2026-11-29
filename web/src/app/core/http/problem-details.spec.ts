import { HttpErrorResponse, HttpHeaders } from '@angular/common/http';
import { retryAfterSeconds, toProblemDetails } from './problem-details';

function error(body: unknown, headers?: Record<string, string>) {
  return new HttpErrorResponse({
    status: 503,
    error: body,
    headers: new HttpHeaders(headers ?? {}),
  });
}

describe('toProblemDetails', () => {
  it('returns the body when it has code and status', () => {
    const body = { code: 'forbidden', status: 403, title: 't', traceId: 'x' };
    expect(toProblemDetails(error(body))).toEqual(body);
  });

  it.each([null, 'text', { status: 403 }, { code: 'forbidden' }, { code: 1, status: 403 }])(
    'returns null for %j',
    (body) => {
      expect(toProblemDetails(error(body))).toBeNull();
    },
  );
});

describe('retryAfterSeconds', () => {
  it('reads delta-seconds', () => {
    expect(retryAfterSeconds(error(null, { 'Retry-After': '10' }), 1)).toBe(10);
  });

  it.each([undefined, '', 'soon', 'Wed, 21 Oct 2026 07:28:00 GMT', '-5'])(
    'falls back for %j',
    (value) => {
      const headers = value === undefined ? undefined : { 'Retry-After': value };
      expect(retryAfterSeconds(error(null, headers), 10)).toBe(10);
    },
  );
});
