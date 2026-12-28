import { FormControl, ValidatorFn } from '@angular/forms';
import { descriptionValidators, nameValidators } from './playbook-form';

const errors = (validators: ValidatorFn[], value: string) =>
  new FormControl(value, { nonNullable: true, validators }).errors;

describe('playbook form validators', () => {
  it.each(['a', '😀'])('name: 1–200 code points (%s)', (character) => {
    expect(errors(nameValidators, character.repeat(200))).toBeNull();
    expect(errors(nameValidators, character.repeat(201))).toEqual({ maxlength: true });
  });

  it('name: spaces around it do not count, because it is sent trimmed', () => {
    expect(errors(nameValidators, `  ${'😀'.repeat(200)} `)).toBeNull();
    expect(errors(nameValidators, `  ${'😀'.repeat(201)} `)).toEqual({ maxlength: true });
  });

  it('name: required, not only spaces', () => {
    expect(errors(nameValidators, '')).toEqual({ required: true });
    expect(errors(nameValidators, '  ')).toEqual({ required: true });
  });

  it.each(['a', '😀'])('description: at most 2000 code points, may be empty (%s)', (character) => {
    expect(errors(descriptionValidators, '')).toBeNull();
    expect(errors(descriptionValidators, character.repeat(2000))).toBeNull();
    expect(errors(descriptionValidators, character.repeat(2001))).toEqual({ maxlength: true });
  });
});
