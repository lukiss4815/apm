import { captureState, buildEditorForm, moveTask } from './editor-form';
import { mapServerErrors } from './server-errors';
import { draft, issue, run } from './testing/editor-harness';
import { groupIssues, validatedTasks, ValidationResults } from './validation-issues';

const TASKS = [
  { key: 'a', name: 'One' },
  { key: 'b', name: 'Two' },
  { key: 'c', name: 'Three' },
];

function results(
  positions: (number | null)[],
  overrides: Partial<ValidationResults> = {},
): ValidationResults {
  return {
    runs: [run({ issues: positions.map((taskPosition) => issue({ taskPosition })) })],
    checkedAt: null,
    tasks: TASKS,
    verified: true,
    ...overrides,
  };
}
const titles = (r: ValidationResults, current = TASKS) =>
  groupIssues(r, current).map((g) => [g.title, g.taskKey]);

describe('groupIssues', () => {
  it('taskPosition is 1-based, error keys are 0-based: 1 and tasks[0] are the same task', () => {
    const form = buildEditorForm(draft());
    const sent = captureState(form);
    const byError = mapServerErrors({ 'tasks[0].name': ['x'], 'tasks[2]': ['x'] }, sent.keys);
    const rows = form.controls.tasks.controls.map((t) => ({
      key: t.controls.key.value,
      name: t.controls.name.value,
    }));
    const byIssue = groupIssues(results([1, 3], { tasks: validatedTasks(sent) }), rows);
    expect(byIssue.map((g) => g.title)).toEqual(['Task 1 "One"', 'Task 3 "Three"']);
    expect(byIssue.map((g) => g.taskKey)).toEqual(byError.map((p) => p.taskKey));
  });

  it('follows a task that was moved, with its current number and name', () => {
    const form = buildEditorForm(draft());
    const tasks = validatedTasks(captureState(form));
    moveTask(form.controls.tasks, 0, 2);
    form.controls.tasks.at(2).controls.name.setValue('Renamed');
    const rows = form.controls.tasks.controls.map((t) => ({
      key: t.controls.key.value,
      name: t.controls.name.value,
    }));
    expect(groupIssues(results([1, 2], { tasks }), rows)).toMatchObject([
      { title: 'Task 1 "Two"', taskKey: tasks[1].key },
      { title: 'Task 3 "Renamed"', taskKey: tasks[0].key },
    ]);
  });

  it('keeps every issue: playbook, removed task, positions of no task', () => {
    const r = results([4, 0, 2, null, 1, -1, 2]);
    const groups = groupIssues(r, [TASKS[2], TASKS[0]]);
    expect(groups.map((g) => [g.title, g.taskKey, g.issues.length])).toEqual([
      ['Whole playbook', null, 1],
      ['Task 2 "One"', 'a', 1],
      ['Removed task "Two"', null, 2],
      ['Task -1', null, 1],
      ['Task 0', null, 1],
      ['Task 4', null, 1],
    ]);
  });

  it('links nothing while the results are not verified', () => {
    expect(titles(results([2, null], { verified: false }))).toEqual([
      ['Whole playbook', null],
      ['Task 2', null],
    ]);
  });

  it('joins the issues of all runs; errors come before warnings, unknown severities are errors', () => {
    const issues = [
      issue({ taskPosition: 1, message: 'w', severity: 'warning' }),
      issue({ taskPosition: 1, message: 'e' }),
      issue({ taskPosition: 1, message: 'u', severity: 'fatal' as 'error' }),
    ];
    const runs = [run({ issues }), run({ issues: [issue({ taskPosition: 1, message: 'x' })] })];
    const [group, ...rest] = groupIssues({ ...results([]), runs }, TASKS);
    expect(rest).toEqual([]);
    expect(group.issues.map((i) => i.message)).toEqual(['e', 'u', 'x', 'w']);
  });
});
