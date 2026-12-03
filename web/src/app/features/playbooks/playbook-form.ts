import { HttpErrorResponse } from '@angular/common/http';
import { AbstractControl, FormGroup, ValidationErrors, Validators } from '@angular/forms';
import { toProblemDetails } from '../../core/http/problem-details';

/** Contract limits of `PlaybookCreate` / `PlaybookUpdate` (openapi.yaml). */
export const NAME_MAX_LENGTH = 200;
export const DESCRIPTION_MAX_LENGTH = 2000;
export const TARGET_GROUPS_MIN = 1;
export const TARGET_GROUPS_MAX = 10;

/** Required and not only whitespace. */
export function nonBlank(control: AbstractControl<string>): ValidationErrors | null {
  return control.value.trim().length > 0 ? null : { required: true };
}

export const nameValidators = [nonBlank, Validators.maxLength(NAME_MAX_LENGTH)];
export const descriptionValidators = [Validators.maxLength(DESCRIPTION_MAX_LENGTH)];

/** Empty description → `null` (the contract allows `null`). */
export function descriptionOrNull(value: string): string | null {
  const trimmed = value.trim();
  return trimmed.length > 0 ? value : null;
}

/**
 * 400 `validation_failed`: puts each message on the control of the same key (error `server`)
 * and returns the messages that belong to no control. Returns `null` for any other error.
 */
export function applyServerErrors(form: FormGroup, err: unknown): string[] | null {
  if (!(err instanceof HttpErrorResponse) || err.status !== 400) {
    return null;
  }
  const problem = toProblemDetails(err);
  if (problem?.code !== 'validation_failed') {
    return null;
  }
  const other: string[] = [];
  for (const [key, messages] of Object.entries(problem.errors ?? {})) {
    const control = key ? form.get(key) : null;
    if (control) {
      control.setErrors({ server: messages.join(' ') });
      control.markAsTouched();
    } else {
      other.push(...messages);
    }
  }
  return other;
}
