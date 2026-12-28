import { HttpErrorResponse, HttpHeaders, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ApiConfiguration } from '../../../api/generated/api-configuration';
import { SKIP_ERROR_NOTIFICATION, SKIP_NOT_FOUND_PAGE } from '../../../core/http/error.interceptor';
import { NotificationService } from '../../../core/http/notification.service';
import { describeImportFailure, ModuleImport } from './module-import';

const URL = 'http://localhost:5080/api/v1/modules/import';

function failure(status: number, code?: string, detail?: string, retryAfter?: string) {
  return new HttpErrorResponse({
    status,
    error: code ? { status, code, detail, title: 'x', traceId: 't' } : null,
    headers: new HttpHeaders(retryAfter ? { 'Retry-After': retryAfter } : {}),
  });
}

describe('describeImportFailure', () => {
  it('409: nothing was changed, with the detail', () => {
    expect(
      describeImportFailure(failure(409, 'module_import_failed', 'Option x is missing.')),
    ).toEqual({
      kind: 'failed',
      text: 'The modules were not imported. Nothing was changed. Option x is missing.',
    });
  });

  it.each([
    ['ansible_service_unavailable', 'The Ansible service is unavailable.'],
    ['ansible_service_timeout', 'The Ansible service did not finish in time.'],
  ])('503 %s: not imported, with Retry-After', (code, reason) => {
    expect(describeImportFailure(failure(503, code, 'x', '12'))).toEqual({
      kind: 'failed',
      text: `The modules were not imported. Nothing was changed. ${reason} Try again in 12 s.`,
    });
  });

  it.each([
    failure(0),
    failure(500, 'internal_error'),
    failure(502),
    failure(503), // from a proxy: the API may have finished
    failure(504),
    failure(200), // the answer could not be read
    new Error('x'),
  ])('no definite answer: never "not imported" (%#)', (err) => {
    const outcome = describeImportFailure(err);
    expect(outcome.kind).toBe('unknown');
    expect(outcome.text).toContain('It is not known whether the import finished.');
    expect(outcome.text).not.toMatch(/not imported|nothing was changed/i);
  });

  it.each([
    [401, 'Your session has expired.'],
    [403, 'You are not allowed to do this.'],
  ])('%i: not imported', (status, reason) => {
    const outcome = describeImportFailure(failure(status));
    expect(outcome.kind).toBe('failed');
    expect(outcome.text).toContain('The modules were not imported.');
    expect(outcome.text).toContain(reason);
  });
});

describe('ModuleImport', () => {
  let backend: HttpTestingController;
  let service: ModuleImport;
  const info = vi.fn();
  const error = vi.fn();

  beforeEach(() => {
    info.mockClear();
    error.mockClear();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ApiConfiguration, useValue: { rootUrl: 'http://localhost:5080' } },
        { provide: NotificationService, useValue: { info, error } },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
    service = TestBed.inject(ModuleImport);
  });
  afterEach(() => backend.verify());

  it('one request until the result is known; its messages are its own', () => {
    service.start();
    service.start();
    const request = backend.expectOne({ url: URL, method: 'POST' });
    expect(request.request.context.get(SKIP_ERROR_NOTIFICATION)).toBe(true);
    expect(request.request.context.get(SKIP_NOT_FOUND_PAGE)).toBe(true);
    expect(service.running()).toBe(true);
    request.flush({ imported: 21, ansibleCore: '2.22.0' });
    expect(service.running()).toBe(false);
    expect(service.outcome()).toEqual({
      kind: 'done',
      text: 'Imported 21 modules (ansible-core 2.22.0).',
    });
    service.start();
    expect(service.outcome()).toBeNull();
    backend.expectOne(URL).flush({ imported: 21, ansibleCore: '2.22.0' });
  });

  it('without the page: a snackbar, and the outcome stays for the next visit', () => {
    service.start();
    backend.expectOne(URL).flush({ imported: 21, ansibleCore: '2.22.0' });
    expect(info).toHaveBeenCalledExactlyOnceWith('Imported 21 modules (ansible-core 2.22.0).');
    service.start();
    backend.expectOne(URL).error(new ProgressEvent('error'));
    expect(error).toHaveBeenCalledExactlyOnceWith(expect.stringContaining('not known'));
    expect(service.outcome()?.kind).toBe('unknown');
  });

  it('with the page: no snackbar', () => {
    const finished = vi.fn();
    service.finished.subscribe(finished);
    service.start();
    backend.expectOne(URL).error(new ProgressEvent('error'));
    expect(finished).toHaveBeenCalledTimes(1);
    expect(error).not.toHaveBeenCalled();
  });
});
