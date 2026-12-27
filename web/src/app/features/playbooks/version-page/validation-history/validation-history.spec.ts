import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ApiConfiguration } from '../../../../api/generated/api-configuration';
import { PlaybookVersion } from '../../../../api/generated/models/playbook-version';
import { ValidationRun } from '../../../../api/generated/models/validation-run';
import { ValidationState } from '../../../../api/generated/models/validation-state';
import { SKIP_NOT_FOUND_PAGE } from '../../../../core/http/error.interceptor';
import { ValidationHistory } from './validation-history';

const T1 = '2026-12-01T10:00:00Z';
const T2 = '2026-12-01T11:00:00Z';
const ISSUE = {
  taskPosition: 1,
  field: null,
  rule: 'rule',
  message: 'Message',
  severity: 'error' as const,
};

function version(validation: ValidationState, id = 'A'): PlaybookVersion {
  return { id, validation, tasks: [{ name: 'One' }] } as unknown as PlaybookVersion;
}
function run(tool: string, createdAt: string, overrides: Partial<ValidationRun> = {}) {
  return {
    id: tool + createdAt,
    tool,
    toolVersion: '1',
    success: true,
    issues: [],
    output: null,
    yamlSha256: createdAt,
    durationMs: null,
    createdAt,
    ...overrides,
  } as ValidationRun;
}

describe('ValidationHistory', () => {
  let backend: HttpTestingController;
  let fixture: ComponentFixture<ValidationHistory>;
  let el: HTMLElement;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ApiConfiguration, useValue: { rootUrl: 'http://localhost:5080' } },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
  });
  afterEach(() => backend.verify());

  const clean = (e: Element) => e.textContent?.replace(/\s+/g, ' ').trim();
  const texts = (id: string, within: Element = el) =>
    [...within.querySelectorAll(`[data-testid="${id}"]`)].map(clean);
  const entries = () => [...el.querySelectorAll('[data-testid="history-entry"]')];
  const request = (id = 'A') =>
    backend.expectOne(`http://localhost:5080/api/v1/versions/${id}/validations`);

  async function show(v: PlaybookVersion) {
    fixture = TestBed.createComponent(ValidationHistory);
    fixture.componentRef.setInput('version', v);
    el = fixture.nativeElement as HTMLElement;
    await fixture.whenStable();
  }
  async function answer(runs: ValidationRun[], id?: string) {
    request(id).flush(runs);
    await fixture.whenStable();
  }

  it('one entry for each validation, newest first, syntax-check before ansible-lint', async () => {
    await show(version({ status: 'Passed', checkedAt: T2 }));
    expect(texts('history-loading')).toHaveLength(1);
    await answer([
      run('ansible-lint', T2),
      run('syntax-check', T2),
      run('ansible-lint', T1),
      run('syntax-check', T1),
    ]);
    expect(entries().map((e) => texts('run-summary', e))).toEqual([
      ['syntax-check 1 – passed', 'ansible-lint 1 – passed'],
      ['syntax-check 1 – passed', 'ansible-lint 1 – passed'],
    ]);
    expect(entries().map((e) => texts('history-current', e).length)).toEqual([1, 0]);
    expect(texts('lint-skipped')).toEqual([]);
  });

  it('task names only for the current content; the same content is current again', async () => {
    const issues = [ISSUE];
    await show(version({ status: 'Failed', checkedAt: T2 }));
    await answer([
      run('ansible-lint', T2, { issues, success: false, yamlSha256: 'now' }),
      run('ansible-lint', T1, { issues, success: false, yamlSha256: 'old' }),
      run('ansible-lint', '2026-12-01T09:00:00Z', { issues, success: false, yamlSha256: 'now' }),
    ]);
    expect(texts('run-issue')).toEqual([
      'Error – Task 1 "One": Message (rule)',
      'Error – Task 1: Message (rule)',
      'Error – Task 1 "One": Message (rule)',
    ]);
  });

  it('Outdated: no run is about the current content', async () => {
    await show(version({ status: 'Outdated', checkedAt: T1 }));
    await answer([run('ansible-lint', T1, { issues: [ISSUE] })]);
    expect(texts('history-current')).toEqual([]);
    expect(texts('run-issue')).toEqual(['Error – Task 1: Message (rule)']);
  });

  it('a failed syntax check: ansible-lint was not run', async () => {
    await show(version({ status: 'Failed', checkedAt: T1 }));
    await answer([run('syntax-check', T1, { success: false })]);
    expect(texts('lint-skipped')).toHaveLength(1);
  });

  it('NotRun needs no request', async () => {
    await show(version({ status: 'NotRun', checkedAt: null }));
    expect(texts('history-empty')).toEqual(['No validation runs.']);
  });

  it.each([404, 500])('%i: stays in this section, Retry loads again', async (status) => {
    await show(version({ status: 'Passed', checkedAt: T1 }));
    const failed = request();
    expect(failed.request.context.get(SKIP_NOT_FOUND_PAGE)).toBe(true);
    failed.flush(null, { status, statusText: 'x' });
    await fixture.whenStable();
    expect(texts('history-failed')).toHaveLength(1);
    el.querySelector<HTMLButtonElement>('[data-testid="history-retry"]')?.click();
    await answer([run('ansible-lint', T1)]);
    expect(texts('history-failed')).toEqual([]);
    expect(entries()).toHaveLength(1);
  });

  it('another version cancels the request and drops the old runs', async () => {
    await show(version({ status: 'Passed', checkedAt: T1 }));
    const first = request();
    fixture.componentRef.setInput('version', version({ status: 'Passed', checkedAt: T2 }, 'B'));
    await fixture.whenStable();
    expect(first.cancelled).toBe(true);
    await answer([run('ansible-lint', T2)], 'B');
    fixture.componentRef.setInput('version', version({ status: 'NotRun', checkedAt: null }, 'C'));
    await fixture.whenStable();
    expect(entries()).toHaveLength(0);
  });

  it('leaving cancels the request', async () => {
    await show(version({ status: 'Passed', checkedAt: T1 }));
    const running = request();
    fixture.destroy();
    expect(running.cancelled).toBe(true);
  });
});
