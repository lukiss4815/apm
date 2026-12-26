import {
  afterNextRender,
  Component,
  computed,
  effect,
  ElementRef,
  inject,
  Injector,
  input,
  output,
  signal,
  untracked,
} from '@angular/core';
import { ReactiveFormsModule } from '@angular/forms';
import { MatButton } from '@angular/material/button';
import { MatError, MatFormField, MatLabel } from '@angular/material/form-field';
import { MatInput } from '@angular/material/input';
import { MatOption, MatSelect } from '@angular/material/select';
import { Subscription } from 'rxjs';
import { clearCondition, TaskForm } from '../editor-form';
import { KeptValue } from '../kept-value/kept-value';
import { ModuleDefinitions } from '../module-definitions';
import { OptionField } from '../option-field/option-field';
import { constraintHints } from '../option-hints';
import { FieldSpec } from '../params-form';
import { Problem } from '../server-errors';

const COMMAND_MODULES = ['ansible.builtin.command', 'ansible.builtin.shell'];

/**
 * Options, condition, `become` and `changed_when` of the selected task (frontend.md §6). The task
 * owns all values (`ParamsForm`); this component only shows them.
 */
@Component({
  selector: 'app-task-form',
  imports: [
    ReactiveFormsModule,
    MatButton,
    MatError,
    MatFormField,
    MatInput,
    MatLabel,
    MatOption,
    MatSelect,
    KeptValue,
    OptionField,
  ],
  templateUrl: './task-form.html',
  styleUrl: './task-form.scss',
})
export class TaskFormPanel {
  private readonly definitions = inject(ModuleDefinitions);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  readonly task = input.required<TaskForm>();
  readonly gatherFacts = input.required<boolean>();
  /** Messages of the server about this task. */
  readonly problems = input<Problem[]>([]);
  /** An option that must get the focus as soon as it is rendered. */
  readonly focusOption = input<string | null>(null);
  /** The request above is done; `false` = this task has no such option. */
  readonly optionFocused = output<boolean>();

  protected readonly loadFailed = signal(false);
  protected readonly advancedOpen = signal(false);
  /** Increased on every change of the task, so the views below follow it (zoneless). */
  private readonly revision = signal(0);

  protected readonly params = computed(() => this.task().controls.params);
  protected readonly definition = computed(() => {
    this.revision();
    return this.params().definition;
  });
  protected readonly basic = computed(() => (this.definition() ? this.params().basicFields() : []));
  protected readonly advanced = computed(() =>
    this.definition() ? this.params().advancedFields() : [],
  );
  protected readonly advancedSet = computed(() => {
    this.revision();
    return this.advanced().filter((spec) => this.params().isSet(spec.name)).length;
  });
  private readonly kept = computed(() => {
    this.revision();
    return new Map(
      this.params()
        .keptParams()
        .map((param) => [param.name, param]),
    );
  });
  /** Stored options that the module no longer has. */
  protected readonly unknown = computed(() =>
    [...this.kept().values()].filter((param) => param.reason === 'unknown'),
  );
  private readonly hints = computed(() => constraintHints(this.definition()?.constraints ?? {}));
  protected readonly isCommand = computed(() =>
    COMMAND_MODULES.includes(this.task().controls.moduleFqcn.value),
  );
  protected readonly conditionProblem = computed(() => {
    this.revision();
    const { fact, value } = this.task().controls.condition.getRawValue();
    if (!fact === !value) {
      return null;
    }
    return fact
      ? 'Enter a value, or clear the condition.'
      : 'Choose a fact, or clear the condition.';
  });

  private readonly paramProblems = computed(() =>
    this.problems().filter((problem) => problem.place === 'param'),
  );
  private readonly messages = computed(() => {
    const messages = new Map<string, string[]>();
    for (const { option, message } of this.paramProblems()) {
      messages.set(option ?? '', [...(messages.get(option ?? '') ?? []), message]);
    }
    return messages;
  });
  /** Problems of options without a control here: kept values, and all until the form is built. */
  protected readonly otherProblems = computed(() => {
    this.revision();
    const controls = this.params().controls.fields.controls;
    return this.paramProblems().filter(
      ({ option }) => !option || !Object.hasOwn(controls, option) || this.kept().has(option),
    );
  });
  protected readonly conditionProblems = computed(() =>
    this.problems().filter((problem) => problem.place === 'condition'),
  );
  /** Names of the advanced options with a problem, as one comparable value. */
  private readonly advancedProblems = computed(() =>
    this.advanced()
      .map((spec) => spec.name)
      .filter((name) => this.messages().has(name))
      .join(),
  );

  private request: Subscription | null = null;

  constructor() {
    effect((onCleanup) => {
      const task = this.task();
      const changes = task.valueChanges.subscribe(() => this.revision.update((n) => n + 1));
      untracked(() => this.load());
      onCleanup(() => {
        changes.unsubscribe();
        this.request?.unsubscribe();
      });
    });
    // A new problem must not stay hidden in the closed section.
    effect(() => {
      if (this.advancedProblems()) {
        this.advancedOpen.set(true);
      }
    });
    effect(() => {
      const name = this.focusOption();
      if (name === null) {
        return;
      }
      if (this.definition()) {
        if (this.advanced().some((spec) => spec.name === name)) {
          this.advancedOpen.set(true);
        }
        afterNextRender(() => this.optionFocused.emit(this.focus(name)), {
          injector: this.injector,
        });
      } else if (this.loadFailed()) {
        this.optionFocused.emit(false);
      }
    });
    // A disabled group keeps its values; the serializer reads them with getRawValue().
    effect(() => {
      const condition = this.task().controls.condition;
      if (this.gatherFacts()) {
        condition.enable({ emitEvent: false });
      } else {
        condition.disable({ emitEvent: false });
      }
    });
  }

  /** Focuses the control of an option, or its row when it has none (e.g. a kept value). */
  private focus(name: string): boolean {
    const rows = this.host.nativeElement.querySelectorAll<HTMLElement>(
      '[data-option], [data-kept]',
    );
    const row = [...rows].find((r) => r.dataset['option'] === name || r.dataset['kept'] === name);
    if (!row) {
      return false;
    }
    // A kept value only has a Remove button, which must not be one key press away.
    const isKept = row.matches('[data-kept]') || row.querySelector('[data-kept]') !== null;
    const control = isKept
      ? null
      : row.querySelector<HTMLElement>('input, textarea, mat-select, button');
    if (!control) {
      row.tabIndex = -1;
    }
    (control ?? row).focus();
    return true;
  }

  protected load(): void {
    const params = this.params();
    this.loadFailed.set(false);
    this.request?.unsubscribe();
    this.request = this.definitions.get(this.task().controls.moduleFqcn.value).subscribe({
      next: (definition) => {
        params.attach(definition);
        this.revision.update((n) => n + 1);
        this.advancedOpen.set(this.advancedSet() > 0 || this.advancedProblems() !== '');
      },
      error: () => this.loadFailed.set(true),
    });
  }

  protected controlOf(spec: FieldSpec) {
    return this.params().controls.fields.controls[spec.name];
  }

  protected keptOf(spec: FieldSpec) {
    return this.kept().get(spec.name);
  }

  protected hintsOf(spec: FieldSpec): string[] {
    return this.hints().get(spec.name) ?? [];
  }

  protected problemsOf(spec: FieldSpec): string[] {
    return this.messages().get(spec.name) ?? [];
  }

  protected helpId(name: string): string {
    return `${this.task().controls.key.value}-${name}-help`;
  }

  protected removeKept(name: string): void {
    this.params().removeKept(name);
  }

  protected toggleAdvanced(event: Event): void {
    this.advancedOpen.set((event.target as HTMLDetailsElement).open);
  }

  protected clearCondition(): void {
    clearCondition(this.task().controls.condition);
  }
}
