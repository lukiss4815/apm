import { AbstractControl, ValidationErrors } from '@angular/forms';
import { codePoints, maxCodePoints, nonBlank } from '../../shared/form-validators/form-validators';

export { descriptionOrNull } from '../../shared/form-validators/form-validators';
export { applyServerErrors } from '../../shared/form-validators/server-errors';

/** Contract limits of `PlaybookCreate` / `PlaybookUpdate` (openapi.yaml), in Unicode code points. */
export const NAME_MAX_LENGTH = 200;
export const DESCRIPTION_MAX_LENGTH = 2000;

/** Counts what is sent: both dialogs trim the name, so pasted spaces around it are no error. */
function nameLength(control: AbstractControl<string>): ValidationErrors | null {
  return codePoints(control.value.trim()) > NAME_MAX_LENGTH ? { maxlength: true } : null;
}

export const nameValidators = [nonBlank, nameLength];
export const descriptionValidators = [maxCodePoints(DESCRIPTION_MAX_LENGTH)];
