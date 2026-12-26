import { FormArray, FormControl, FormGroup, Validators } from '@angular/forms';
import { PlaybookTask } from '../../api/generated/models/playbook-task';
import { PlaybookVersion } from '../../api/generated/models/playbook-version';
import { TaskCondition } from '../../api/generated/models/task-condition';
import { VersionUpdate } from '../../api/generated/models/version-update';
import {
  TARGET_GROUPS_MAX,
  taskNameValidators,
} from '../../shared/form-validators/form-validators';

export type TaskParams = PlaybookTask['params'];

/**
 * One task. `params` and `condition` hold the loaded value as a whole until F3b builds real
 * controls for them. `key` is the client key (frontend.md §6): it identifies the task while it is
 * edited, stays the same through reordering and is never sent. `id` is `null` for a new task.
 */
export type TaskForm = FormGroup<{
  key: FormControl<string>;
  id: FormControl<string | null>;
  moduleFqcn: FormControl<string>;
  name: FormControl<string>;
  params: FormControl<TaskParams>;
  condition: FormControl<TaskCondition | null>;
  become: FormControl<boolean | null>;
  changedWhen: FormControl<boolean | null>;
}>;

export type EditorForm = FormGroup<{
  targetGroupIds: FormControl<string[]>;
  become: FormControl<boolean>;
  gatherFacts: FormControl<boolean>;
  tasks: FormArray<TaskForm>;
}>;

/** The body that save sends, without `rowVersion`. */
export type EditorState = Omit<VersionUpdate, 'rowVersion'>;

let lastKey = 0;

export function buildEditorForm(version: PlaybookVersion): EditorForm {
  return new FormGroup({
    targetGroupIds: new FormControl(
      version.targetGroups.map((g) => g.id),
      {
        nonNullable: true,
        validators: [Validators.required, Validators.maxLength(TARGET_GROUPS_MAX)],
      },
    ),
    become: new FormControl(version.become, { nonNullable: true }),
    gatherFacts: new FormControl(version.gatherFacts, { nonNullable: true }),
    tasks: new FormArray(version.tasks.map((task) => buildTaskForm(task))),
  });
}

export function buildTaskForm(
  task: Pick<PlaybookTask, 'moduleFqcn' | 'name'> & Partial<PlaybookTask>,
): TaskForm {
  return new FormGroup({
    key: new FormControl(`task-${++lastKey}`, { nonNullable: true }),
    id: new FormControl(task.id ?? null),
    moduleFqcn: new FormControl(task.moduleFqcn, { nonNullable: true }),
    name: new FormControl(task.name, { nonNullable: true, validators: taskNameValidators }),
    // Boxed: a bare object with exactly the keys `value` and `disabled` would be read as the
    // state of the control instead of its value.
    params: new FormControl({ value: task.params ?? {}, disabled: false }, { nonNullable: true }),
    condition: new FormControl<TaskCondition | null>(task.condition ?? null),
    become: new FormControl(task.become ?? null),
    changedWhen: new FormControl(task.changedWhen ?? null),
  });
}

/** Moves the same `FormGroup` instance, so the client key and all values stay with the task. */
export function moveTask(tasks: FormArray<TaskForm>, from: number, to: number): void {
  if (from === to || !tasks.controls[from] || !tasks.controls[to]) {
    return;
  }
  const task = tasks.at(from);
  tasks.removeAt(from, { emitEvent: false });
  tasks.insert(to, task);
}

/** `getRawValue()`: a disabled control must not disappear from the body (frontend.md §6). */
export function serializeEditor(form: EditorForm): EditorState {
  const value = form.getRawValue();
  return {
    targetGroupIds: value.targetGroupIds,
    become: value.become,
    gatherFacts: value.gatherFacts,
    tasks: value.tasks.map((task, index) => ({
      ...(task.id === null ? {} : { id: task.id }),
      position: index + 1,
      name: task.name,
      moduleFqcn: task.moduleFqcn,
      params: task.params,
      condition: task.condition,
      become: task.become,
      changedWhen: task.changedWhen,
    })),
  };
}

/** Comparable form of the serialized state: dirty = snapshot now ≠ snapshot after loading. */
export function snapshotOf(form: EditorForm): string {
  return JSON.stringify(serializeEditor(form));
}
