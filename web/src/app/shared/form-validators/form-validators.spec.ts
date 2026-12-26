import { FormControl } from '@angular/forms';
import { taskNameError, taskNameValidators } from './form-validators';

const error = (value: string) =>
  taskNameError(new FormControl(value, { nonNullable: true, validators: taskNameValidators }));

describe('task name validators', () => {
  it('accepts 1–200 characters, counted in code points', () => {
    expect(error('a')).toBeNull();
    expect(error('Say {{ hi }}')).toBeNull();
    expect(error('a'.repeat(200))).toBeNull();
    expect(error('😀'.repeat(200))).toBeNull();
  });

  it('rejects a blank name', () => {
    expect(error('')).toBe('Name is required.');
    expect(error('   ')).toBe('Name is required.');
  });

  it('rejects more than 200 characters', () => {
    expect(error('a'.repeat(201))).toBe('Use at most 200 characters.');
    expect(error('😀'.repeat(201))).toBe('Use at most 200 characters.');
  });

  it.each(['a\nb', 'a\rb', 'a\tb', 'a\u0000b', 'a\u0085b', 'a\u2028b', 'a\u2029b'])(
    'rejects a control character or line separator (%j)',
    (value) => {
      expect(error(value)).toBe('Use a single line without tabs or other control characters.');
    },
  );
});
