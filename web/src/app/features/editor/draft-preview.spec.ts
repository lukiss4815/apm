import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ApiConfiguration } from '../../api/generated/api-configuration';
import { PlaybookVersion } from '../../api/generated/models/playbook-version';
import { SKIP_ERROR_NOTIFICATION, SKIP_NOT_FOUND_PAGE } from '../../core/http/error.interceptor';
import { DraftPreview, PreviewAnswer } from './draft-preview';
import { buildEditorForm, EditorForm } from './editor-form';
import { moduleFixture } from './testing/module-fixtures';

const URL = 'http://localhost:5080/api/v1/versions/v1/preview';
const BIG = 2 ** 53;

function draft(params: Record<string, unknown> = { port: 80 }) {
  return {
    targetGroups: [{ id: 'g', name: 'web' }],
    become: false,
    gatherFacts: true,
    tasks: [{ id: 't', position: 1, name: 'One', moduleFqcn: 'ansible.builtin.wait_for', params }],
  } as unknown as PlaybookVersion;
}

describe('DraftPreview', () => {
  let backend: HttpTestingController;
  let preview: DraftPreview;
  let form: EditorForm;
  let answers: PreviewAnswer[];

  beforeEach(() => {
    vi.useFakeTimers();
    TestBed.configureTestingModule({
      providers: [
        DraftPreview,
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ApiConfiguration, useValue: { rootUrl: 'http://localhost:5080' } },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
    preview = TestBed.inject(DraftPreview);
    answers = [];
    preview.answers.subscribe((answer) => answers.push(answer));
  });

  afterEach(() => {
    try {
      backend.verify();
    } finally {
      TestBed.resetTestingModule();
      vi.useRealTimers();
    }
  });

  const rename = (name: string) => form.controls.tasks.at(0).controls.name.setValue(name);
  const request = () => backend.expectOne(URL);
  const answer = (yaml: string, errors = {}) => request().flush({ yaml, errors });
  const fail = (status: number, headers: Record<string, string> = {}) =>
    status === 0
      ? request().error(new ProgressEvent('error'), { status: 0, statusText: '' })
      : request().flush(null, { status, statusText: 'x', headers });

  function open(params?: Record<string, unknown>) {
    form = buildEditorForm(draft(params));
    preview.open('v1', form);
  }
  /** Opened, with a first YAML. */
  function started() {
    open();
    vi.advanceTimersByTime(300);
    answer('first');
  }

  it('shows the opened draft, without snackbar and not-found page', () => {
    open();
    vi.advanceTimersByTime(300);
    const first = request();
    expect(first.request.context.get(SKIP_ERROR_NOTIFICATION)).toBe(true);
    expect(first.request.context.get(SKIP_NOT_FOUND_PAGE)).toBe(true);
    expect(first.request.body.tasks[0].params).toEqual({ port: 80 });
    expect('rowVersion' in first.request.body).toBe(false);
    first.flush({ yaml: 'first', errors: { tasks: ['x'] } });
    expect(preview.yaml()).toBe('first');
    expect(answers.map((a) => a.errors)).toEqual([{ tasks: ['x'] }]);
  });

  it('waits 300 ms after the last change', () => {
    started();
    rename('T');
    vi.advanceTimersByTime(299);
    rename('Tw');
    vi.advanceTimersByTime(299);
    backend.expectNone(URL);
    vi.advanceTimersByTime(1);
    const second = request();
    expect(second.request.body.tasks[0].name).toBe('Tw');
    second.flush({ yaml: 'second', errors: {} });
    expect(preview.yaml()).toBe('second');
  });

  it('cancels the running request when a newer one is sent', () => {
    started();
    rename('Two');
    vi.advanceTimersByTime(300);
    const old = request();
    rename('Three');
    vi.advanceTimersByTime(300);
    expect(old.cancelled).toBe(true);
    answer('third');
    expect(preview.yaml()).toBe('third');
  });

  it('sends nothing when an event did not change the state', () => {
    started();
    form.controls.tasks.at(0).controls.params.attach(moduleFixture('wait_for'));
    rename('Two');
    rename('One');
    vi.advanceTimersByTime(1000);
    backend.expectNone(URL);
  });

  it.each([0, 400, 403, 404, 500, 503])('%i: unavailable, keeps the last YAML', (status) => {
    started();
    rename('Two');
    vi.advanceTimersByTime(300);
    fail(status);
    expect(preview.unavailable()).toBe(true);
    expect(preview.yaml()).toBe('first');
    vi.advanceTimersByTime(120_000);
    backend.expectNone(URL);

    // The next change asks again.
    rename('Three');
    vi.advanceTimersByTime(300);
    answer('third');
    expect(preview.unavailable()).toBe(false);
    expect(preview.yaml()).toBe('third');
  });

  it('after an error the same state can be requested again', () => {
    started();
    rename('Two');
    vi.advanceTimersByTime(300);
    fail(500);
    rename('Two');
    vi.advanceTimersByTime(300);
    answer('second');
    expect(preview.yaml()).toBe('second');
  });

  describe('429', () => {
    const limited = (headers: Record<string, string> = { 'Retry-After': '7' }) => {
      started();
      rename('Two');
      vi.advanceTimersByTime(300);
      fail(429, headers);
      expect(preview.unavailable()).toBe(true);
      expect(preview.yaml()).toBe('first');
    };

    it('retries once after Retry-After', () => {
      limited();
      vi.advanceTimersByTime(6999);
      backend.expectNone(URL);
      vi.advanceTimersByTime(1);
      answer('second');
      expect(preview.unavailable()).toBe(false);
      expect(preview.yaml()).toBe('second');
    });

    it('gives up after the second 429', () => {
      limited();
      vi.advanceTimersByTime(7000);
      fail(429, { 'Retry-After': '7' });
      vi.advanceTimersByTime(120_000);
      backend.expectNone(URL);
      expect(preview.unavailable()).toBe(true);
    });

    it('waits 60 s without the header', () => {
      limited({});
      vi.advanceTimersByTime(59_999);
      backend.expectNone(URL);
      vi.advanceTimersByTime(1);
      answer('second');
    });

    it('a newer change cancels the retry at once', () => {
      limited();
      vi.advanceTimersByTime(6900);
      rename('Three'); // the retry would run 100 ms later, before this change is sent
      vi.advanceTimersByTime(299);
      backend.expectNone(URL);
      vi.advanceTimersByTime(1);
      expect(request().request.body.tasks[0].name).toBe('Three');
      vi.advanceTimersByTime(120_000);
      backend.expectNone(URL);
    });
  });

  it('stops after a 401 until resume()', () => {
    started();
    rename('Two');
    vi.advanceTimersByTime(300);
    fail(401);
    expect(preview.unavailable()).toBe(true);
    rename('Three');
    vi.advanceTimersByTime(10_000);
    backend.expectNone(URL);

    preview.resume();
    vi.advanceTimersByTime(300);
    expect(request().request.body.tasks[0].name).toBe('Three');
  });

  it('leaves out what cannot be sent exactly', () => {
    open({ port: BIG, host: 'a' });
    vi.advanceTimersByTime(300);
    expect(request().request.body.tasks[0].params).toEqual({ host: 'a' });
    form.controls.tasks.at(0).controls.params.attach(moduleFixture('wait_for'));
    form.controls.tasks.at(0).controls.params.removeKept('port');
    form.controls.tasks.at(0).controls.params.controls.fields.controls['port'].setValue('abc');
    form.controls.tasks.at(0).controls.params.controls.fields.controls['host'].setValue('b');
    vi.advanceTimersByTime(300);
    expect(request().request.body.tasks[0].params).toEqual({ host: 'b' });
  });

  it('refresh() requests the same state again, once', () => {
    started();
    vi.advanceTimersByTime(1000);
    backend.expectNone(URL);
    preview.refresh();
    vi.advanceTimersByTime(300);
    answer('renamed');
    expect(preview.yaml()).toBe('renamed');
    vi.advanceTimersByTime(1000);
    backend.expectNone(URL);
  });

  it('close() cancels the request and the retry; open() starts again', () => {
    started();
    rename('Two');
    vi.advanceTimersByTime(300);
    const running = request();
    preview.close();
    expect(running.cancelled).toBe(true);
    expect(preview.yaml()).toBeNull();
    rename('Three');
    vi.advanceTimersByTime(1000);
    backend.expectNone(URL);

    preview.open('v1', form);
    vi.advanceTimersByTime(300);
    answer('again');
    expect(preview.yaml()).toBe('again');
  });
});
