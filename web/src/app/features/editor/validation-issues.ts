import { ValidationIssue } from '../../api/generated/models/validation-issue';
import { ValidationRun } from '../../api/generated/models/validation-run';
import { isWarning, taskIndex } from '../../shared/validation-run/issues';
import { SentState } from './editor-form';

/** A task of the validated content, in its stored order. */
export interface ValidatedTask {
  /** Client key: stays with the task when it is moved. */
  key: string;
  name: string;
}

/** Answer of the last validation in this editor, with the content it belongs to. */
export interface ValidationResults {
  runs: ValidationRun[];
  /** `checkedAt` of this validation. */
  checkedAt: string | null;
  tasks: ValidatedTask[];
  /**
   * The stored draft was still the one shown here when it was compared after the validation. Until
   * then the positions may belong to another content, so nothing links to a task.
   */
  verified: boolean;
}

export interface IssueGroup {
  title: string;
  /** The task that an issue of this group selects; `null` = nothing to select. */
  taskKey: string | null;
  issues: ValidationIssue[];
}

export function validatedTasks(sent: SentState): ValidatedTask[] {
  return sent.keys.map((key, index) => ({ key, name: sent.body.tasks[index].name }));
}

/**
 * Groups the issues of all runs: the whole playbook, the tasks in their current order, removed
 * tasks, positions of no known task. Every issue is in exactly one group, so none gets lost.
 */
export function groupIssues(
  results: ValidationResults,
  current: readonly { key: string; name: string }[],
): IssueGroup[] {
  const known = results.verified ? results.tasks : [];
  const groups = new Map<number, IssueGroup & { order: number }>();
  for (const issue of results.runs.flatMap((run) => run.issues)) {
    const position = issue.taskPosition;
    const id = position ?? 0.5; // never a position
    let group = groups.get(id);
    if (!group) {
      group = { ...target(position), issues: [] };
      groups.set(id, group);
    }
    group.issues.push(issue);
  }
  return [...groups.values()]
    .sort((a, b) => a.order - b.order)
    .map(({ title, taskKey, issues }) => ({
      title,
      taskKey,
      issues: [...issues.filter((i) => !isWarning(i)), ...issues.filter(isWarning)],
    }));

  function target(position: number | null): Omit<IssueGroup, 'issues'> & { order: number } {
    if (position === null) {
      return { title: 'Whole playbook', taskKey: null, order: -1 };
    }
    const task = known[taskIndex(position)];
    if (!task) {
      return { title: `Task ${position}`, taskKey: null, order: 2_000 + position };
    }
    const index = current.findIndex((t) => t.key === task.key);
    return index < 0
      ? { title: `Removed task "${task.name}"`, taskKey: null, order: 1_000 + position }
      : {
          title: `Task ${index + 1} "${current[index].name}"`,
          taskKey: task.key,
          order: index,
        };
  }
}
