import { AbstractControl, ValidationErrors } from '@angular/forms';
import { codePoints } from '../../shared/form-validators/form-validators';

export { codePoints } from '../../shared/form-validators/form-validators';

/** Contract limit of `ReviewCreate.comment`, in Unicode code points (api.md §4). */
export const COMMENT_MAX_LENGTH = 2000;

/** Empty or only Unicode whitespace; `trim()` would also remove U+FEFF, which the backend keeps. */
export function isBlank(text: string): boolean {
  return /^\p{White_Space}*$/u.test(text);
}

/** The comment rules of api.md §4 that hold for both decisions. */
export function commentValidator(control: AbstractControl<string>): ValidationErrors | null {
  const text = control.value;
  if (/\p{Surrogate}/u.test(text)) {
    return { unicode: true };
  }
  if (/[^\P{Cc}\n\r\t]/u.test(text)) {
    return { controlCharacters: true };
  }
  return codePoints(text) > COMMENT_MAX_LENGTH ? { maxlength: true } : null;
}

/** Message for the error of the comment, `null` when it has none. */
export function commentError(control: AbstractControl<string>): string | null {
  if (control.hasError('required')) {
    return 'A comment is required to reject a version.';
  }
  if (control.hasError('unicode')) {
    return 'The comment contains an invalid character (half of an emoji or symbol). Remove it.';
  }
  if (control.hasError('controlCharacters')) {
    return 'The comment must not contain control characters (only line breaks and tabs are allowed).';
  }
  if (control.hasError('maxlength')) {
    return `Use at most ${COMMENT_MAX_LENGTH} characters.`;
  }
  return control.getError('server') as string | null;
}
