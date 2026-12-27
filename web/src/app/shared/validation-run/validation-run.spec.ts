import { TestBed } from '@angular/core/testing';
import { ValidationIssue } from '../../api/generated/models/validation-issue';
import { ValidationRun } from '../../api/generated/models/validation-run';
import { ValidationBadge } from '../validation-badge/validation-badge';
import { countText, isWarning, taskIndex } from './issues';
import { ValidationRunView } from './validation-run';

const issue = (overrides: Partial<ValidationIssue> = {}): ValidationIssue => ({
  taskPosition: null,
  field: null,
  rule: 'rule',
  message: 'Message',
  severity: 'error',
  ...overrides,
});

describe('issues', () => {
  it('counts, singular and plural; only `warning` is a warning', () => {
    const error = issue();
    const warning = issue({ severity: 'warning' });
    const other = issue({ severity: 'fatal' as 'error' });
    expect([error, warning, other].map(isWarning)).toEqual([false, true, false]);
    expect(countText([])).toBe('');
    expect(countText([warning])).toBe('1 warning');
    expect(countText([error, warning, other, warning])).toBe('2 errors, 2 warnings');
  });

  it('taskPosition is 1-based', () => {
    expect(taskIndex(1)).toBe(0);
  });
});

describe('ValidationBadge', () => {
  it.each([
    ['NotRun', 'Not run'],
    ['Passed', 'Passed'],
    ['Failed', 'Failed'],
    ['Outdated', 'Outdated'],
    ['Other', 'Other'],
  ])('%s: %s', async (status, label) => {
    const fixture = TestBed.createComponent(ValidationBadge);
    fixture.componentRef.setInput('status', status);
    await fixture.whenStable();
    expect((fixture.nativeElement as HTMLElement).textContent?.trim()).toBe(label);
  });
});

describe('ValidationRunView', () => {
  let el: HTMLElement;
  const texts = (id: string) =>
    [...el.querySelectorAll(`[data-testid="${id}"]`)].map((e) =>
      e.textContent?.replace(/\s+/g, ' ').trim(),
    );

  async function show(run: Partial<ValidationRun>, inputs: Record<string, unknown> = {}) {
    const fixture = TestBed.createComponent(ValidationRunView);
    fixture.componentRef.setInput('run', {
      id: 'r',
      tool: 'ansible-lint',
      toolVersion: '26.1.0',
      success: true,
      issues: [],
      output: 'raw',
      yamlSha256: 'sha',
      durationMs: 1830,
      createdAt: '2026-12-01T10:00:00Z',
      ...run,
    });
    for (const [name, value] of Object.entries(inputs)) {
      fixture.componentRef.setInput(name, value);
    }
    await fixture.whenStable();
    el = fixture.nativeElement as HTMLElement;
    return fixture;
  }

  it('tool, version, result, counts, duration', async () => {
    await show({});
    expect(texts('run-summary')).toEqual(['ansible-lint 26.1.0 – passed (1.8 s)']);
    expect(texts('run-no-issues')).toEqual([]);
    await show({ success: false, issues: [issue()], toolVersion: null, durationMs: null });
    expect(texts('run-summary')).toEqual(['ansible-lint – failed, 1 error']);
    expect(texts('run-issue')).toEqual([]);
  });

  it('a failure without issues points to the raw output', async () => {
    await show({ success: false });
    expect(texts('run-no-issues')).toHaveLength(1);
  });

  it('issues with their place; names only when they are known', async () => {
    const issues = [
      issue(),
      issue({ taskPosition: 2, field: 'mode', severity: 'warning' }),
      issue({ taskPosition: 7 }),
    ];
    await show({ issues }, { showIssues: true, taskNames: ['One', 'Two'] });
    expect(texts('run-issue')).toEqual([
      'Error – Whole playbook: Message (rule)',
      'Warning – Task 2 "Two", mode: Message (rule)',
      'Error – Task 7: Message (rule)',
    ]);
    await show({ issues }, { showIssues: true });
    expect(texts('run-issue')[1]).toBe('Warning – Task 2, mode: Message (rule)');
  });

  it('the raw output is rendered when it is opened, as text', async () => {
    const output = '<img src=x onerror=alert(1)>\n  <b>bold</b>';
    const fixture = await show({ output });
    expect(texts('run-output-text')).toEqual([]);
    const details = el.querySelector('details') as HTMLDetailsElement;
    details.open = true;
    details.dispatchEvent(new Event('toggle'));
    await fixture.whenStable();
    expect(el.querySelector('pre')?.textContent).toBe(output);
    expect(el.querySelector('img, b')).toBeNull();
  });

  it('no output, nothing to open', async () => {
    await show({ output: undefined });
    expect(el.querySelector('details')).toBeNull();
  });
});
