import { HttpErrorResponse } from '@angular/common/http';
import { FormGroup } from '@angular/forms';
import { toProblemDetails } from '../../core/http/problem-details';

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
