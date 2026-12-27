import { FormControl } from '@angular/forms';
import { codePoints, commentError, commentValidator, isBlank } from './review-comment';

/** The same cases as `ReviewRules` / `TextRules.CheckComment` of the backend (api.md §4). */
describe('review comment', () => {
  const error = (value: string) =>
    commentError(new FormControl(value, { nonNullable: true, validators: commentValidator }));

  it('counts code points, not UTF-16 units', () => {
    expect(codePoints('a😀b')).toBe(3);
    expect(error('😀'.repeat(2000))).toBeNull();
    expect(error('😀'.repeat(2001))).toBe('Use at most 2000 characters.');
    expect(error('x'.repeat(2001))).toBe('Use at most 2000 characters.');
  });

  it.each(['', 'text', 'a\nb\r\nc\td', '\u2028', '\u200b'])('accepts %j', (value) => {
    expect(error(value)).toBeNull();
  });

  it.each(['\0', 'a\u0007', '\u000b', '\u001b[1m', '\u007f', '\u0085', '\u009f'])(
    'rejects the control character in %j',
    (value) => expect(error(value)).toContain('control characters'),
  );

  it.each(['\ud83d', 'a\ude00', '\ude00\ud83d'])('rejects an unpaired surrogate (%#)', (value) => {
    expect(error(value)).toContain('invalid character');
  });

  it.each(['', ' ', ' \n\t\r ', '\u00a0', '\u2003\u3000', '\u2028'])('%j is blank', (value) => {
    expect(isBlank(value)).toBe(true);
  });

  // .NET does not count these as whitespace, although `trim()` removes U+FEFF.
  it.each(['.', ' a ', '\ufeff', '\u200b'])('%j is not blank', (value) => {
    expect(isBlank(value)).toBe(false);
  });
});
