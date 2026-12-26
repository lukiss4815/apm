import { Component, computed, input, output } from '@angular/core';
import { ReactiveFormsModule } from '@angular/forms';
import { ErrorStateMatcher } from '@angular/material/core';
import { MatError, MatFormField, MatLabel } from '@angular/material/form-field';
import { MatInput } from '@angular/material/input';
import { MatOption, MatSelect } from '@angular/material/select';
import { MatSlideToggle } from '@angular/material/slide-toggle';
import { AnsibleMarkup } from '../../../shared/ansible-markup/ansible-markup';
import { DictField } from '../dict-field/dict-field';
import { KeptValue } from '../kept-value/kept-value';
import { ListField } from '../list-field/list-field';
import { defaultText, displayValue } from '../option-hints';
import { FieldControl, FieldSpec, KeptParam } from '../params-form';

const MODE_OPTIONS = ['mode', 'directory_mode'];

/** One module option: its control, errors and help (frontend.md §6). */
@Component({
  selector: 'app-option-field',
  imports: [
    ReactiveFormsModule,
    MatError,
    MatFormField,
    MatInput,
    MatLabel,
    MatOption,
    MatSelect,
    MatSlideToggle,
    AnsibleMarkup,
    DictField,
    KeptValue,
    ListField,
  ],
  templateUrl: './option-field.html',
  styleUrl: './option-field.scss',
})
export class OptionField {
  readonly spec = input.required<FieldSpec>();
  /** `undefined` for an option that APM does not support. */
  readonly control = input.required<FieldControl | undefined>();
  /** A stored value that the control cannot show; it replaces the control until it is removed. */
  readonly kept = input<KeptParam | undefined>();
  readonly removed = output<string>();
  readonly hints = input<string[]>([]);
  /** Messages of the server about this option. */
  readonly problems = input<string[]>([]);
  /** Unique on the page (the same option exists in many tasks). */
  readonly helpId = input.required<string>();

  protected readonly required = computed(() => this.spec().option.required === true);
  protected readonly default = computed(() => defaultText(this.spec().option));
  protected readonly modeHint = computed(
    () => this.spec().option.type === 'raw' && MODE_OPTIONS.includes(this.spec().name),
  );
  /** Order of `choices`; `choiceDescriptions` has no usable order and is only looked up (#14). */
  protected readonly choices = computed(() => {
    const { choices, choiceDescriptions } = this.spec().option;
    return (choices ?? []).map((value: unknown) => ({
      value,
      label: displayValue(value),
      description: choiceDescriptions?.[String(value)] ?? null,
    }));
  });
  protected readonly describedChoices = computed(() => this.choices().filter((c) => c.description));
  protected readonly choiceLabels = computed(() =>
    this.choices()
      .map((c) => c.label)
      .join(', '),
  );
  protected readonly summary = computed(() => this.spec().option.description?.[0] ?? null);
  protected readonly details = computed(() => this.spec().option.description?.slice(1) ?? []);

  /** Text that cannot be sent is an error at once (it blocks Save), the others after a visit. */
  protected readonly errorMatcher: ErrorStateMatcher = {
    isErrorState: (control) =>
      this.problems().length > 0 ||
      (!!control?.invalid && (control.touched || control.hasError('unconvertible'))),
  };

  protected showsError(control: FieldControl): boolean {
    return this.errorMatcher.isErrorState(control, null) && this.error(control) !== null;
  }

  protected error(control: FieldControl): string | null {
    const unconvertible = control.getError('unconvertible') as string | null;
    return unconvertible ?? (control.hasError('required') ? 'This option is required.' : null);
  }
}
