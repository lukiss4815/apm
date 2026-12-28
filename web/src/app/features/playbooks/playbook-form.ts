import { Validators } from '@angular/forms';
import { nonBlank } from '../../shared/form-validators/form-validators';

export { descriptionOrNull } from '../../shared/form-validators/form-validators';
export { applyServerErrors } from '../../shared/form-validators/server-errors';

/** Contract limits of `PlaybookCreate` / `PlaybookUpdate` (openapi.yaml). */
export const NAME_MAX_LENGTH = 200;
export const DESCRIPTION_MAX_LENGTH = 2000;

export const nameValidators = [nonBlank, Validators.maxLength(NAME_MAX_LENGTH)];
export const descriptionValidators = [Validators.maxLength(DESCRIPTION_MAX_LENGTH)];
