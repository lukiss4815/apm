import { AbstractControl, ValidationErrors } from '@angular/forms';

/** Contract limits of `targetGroupIds` (openapi.yaml: `PlaybookCreate`, `VersionUpdate`). */
export const TARGET_GROUPS_MIN = 1;
export const TARGET_GROUPS_MAX = 10;
/** Contract limit of `PlaybookTask.name`. */
export const TASK_NAME_MAX_LENGTH = 200;

/** Required and not only whitespace. */
export function nonBlank(control: AbstractControl<string>): ValidationErrors | null {
  return control.value.trim().length > 0 ? null : { required: true };
}

/** Empty description → `null` (the contract allows `null`). */
export function descriptionOrNull(value: string): string | null {
  return value.trim().length > 0 ? value : null;
}

/** Lengths are counted in Unicode code points, like the backend (ansible-integration.md §4.3). */
function taskNameLength(control: AbstractControl<string>): ValidationErrors | null {
  return [...control.value].length <= TASK_NAME_MAX_LENGTH ? null : { maxlength: true };
}

/** No control characters and no Unicode line/paragraph separator (ansible-integration.md §4.3). */
function singleLine(control: AbstractControl<string>): ValidationErrors | null {
  return /[\p{Cc}\u2028\u2029]/u.test(control.value) ? { singleLine: true } : null;
}

/** Task name: 1–200 characters, not blank, single line. */
export const taskNameValidators = [nonBlank, taskNameLength, singleLine];

/** Message for the first error of `taskNameValidators`, `null` when the name is valid. */
export function taskNameError(control: AbstractControl<string>): string | null {
  if (control.hasError('required')) {
    return 'Name is required.';
  }
  if (control.hasError('maxlength')) {
    return `Use at most ${TASK_NAME_MAX_LENGTH} characters.`;
  }
  return control.hasError('singleLine')
    ? 'Use a single line without tabs or other control characters.'
    : null;
}
