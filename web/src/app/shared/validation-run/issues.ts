import { ValidationIssue } from '../../api/generated/models/validation-issue';

/** Only `warning` does not block the submission; any other value counts as an error. */
export function isWarning(issue: ValidationIssue): boolean {
  return issue.severity === 'warning';
}

/** "2 errors, 1 warning"; empty when there are no issues. */
export function countText(issues: readonly ValidationIssue[]): string {
  const warnings = issues.filter(isWarning).length;
  const errors = issues.length - warnings;
  return [
    errors ? `${errors} ${errors === 1 ? 'error' : 'errors'}` : '',
    warnings ? `${warnings} ${warnings === 1 ? 'warning' : 'warnings'}` : '',
  ]
    .filter((part) => part)
    .join(', ');
}

/**
 * Index of a task in the content that was validated. `taskPosition` is 1-based, while the error keys
 * of the API (`tasks[i]`) are 0-based (api.md §6).
 */
export function taskIndex(taskPosition: number): number {
  return taskPosition - 1;
}
