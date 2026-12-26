import { FormArray, FormControl, FormGroup, Validators } from '@angular/forms';
import { PlaybookTask } from '../../api/generated/models/playbook-task';
import { PlaybookVersion } from '../../api/generated/models/playbook-version';
import { TaskCondition } from '../../api/generated/models/task-condition';
import { VersionUpdate } from '../../api/generated/models/version-update';
import {
  TARGET_GROUPS_MAX,
  taskNameValidators,
} from '../../shared/form-validators/form-validators';
import { canonicalJson, ParamsForm } from './params-form';

export const CONDITION_VALUE = /^[A-Za-z0-9._-]{1,64}$/;

/** Empty fact and value = no condition. */
export type ConditionForm = FormGroup<{
  fact: FormControl<string>;
  operator: FormControl<string>;
  value: FormControl<string>;
}>;

/**
 * One task. `key` is the client key (frontend.md §6): it identifies the task while it is
 * edited, stays the same through reordering and is never sent. `id` is `null` for a new task.
 */
export type TaskForm = FormGroup<{
  key: FormControl<string>;
  id: FormControl<string | null>;
  moduleFqcn: FormControl<string>;
  name: FormControl<string>;
  params: ParamsForm;
  condition: ConditionForm;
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
    params: new ParamsForm(task.params ?? {}),
    condition: buildConditionForm(task.condition ?? null),
    become: new FormControl(task.become ?? null),
    changedWhen: new FormControl(task.changedWhen ?? null),
  });
}

function buildConditionForm(condition: TaskCondition | null): ConditionForm {
  return new FormGroup({
    fact: new FormControl<string>(condition?.fact ?? '', { nonNullable: true }),
    operator: new FormControl<string>(condition?.operator ?? '==', { nonNullable: true }),
    value: new FormControl(condition?.value ?? '', {
      nonNullable: true,
      validators: [Validators.pattern(CONDITION_VALUE)],
    }),
  });
}

/** "Clear condition": also works while the group is disabled (it stays disabled). */
export function clearCondition(form: ConditionForm): void {
  form.setValue({ fact: '', operator: '==', value: '' });
}

/**
 * A half-filled condition is sent with every missing part as `''`, never `null`: `''` reaches
 * level 1, which reports `tasks[i].condition` (frontend.md §6). An operator alone is no condition.
 * `getRawValue()`: the group is disabled while gather_facts is off, and the condition is kept.
 */
function toCondition(form: ConditionForm): TaskCondition | null {
  const { fact, operator, value } = form.getRawValue();
  return fact || value
    ? ({ fact: fact ?? '', operator: operator ?? '', value: value ?? '' } as TaskCondition)
    : null;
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
export function serializeEditor(form: EditorForm, exactOnly = false): EditorState {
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
      params: form.controls.tasks.at(index).controls.params.toParams(exactOnly),
      condition: toCondition(form.controls.tasks.at(index).controls.condition),
      become: task.become,
      changedWhen: task.changedWhen,
    })),
  };
}

/**
 * Comparable form of the serialized state: dirty = snapshot now ≠ snapshot after loading. Keys are
 * sorted: the API returns `params` in the key order of the database, the form in its own.
 */
export function snapshotOf(form: EditorForm): string {
  return canonicalJson(serializeEditor(form));
}

/**
 * A request body together with the client keys of its tasks. Answers (error keys, new ids) are
 * mapped through it, because the form can change while the request runs (frontend.md §6).
 */
export interface SentState {
  body: EditorState;
  /** Client key of `body.tasks[i]`. */
  keys: string[];
  /** Comparable form of `body`, see `snapshotOf`. */
  json: string;
  /** Increases with every capture: tells which of two states is newer. */
  order: number;
}

let lastOrder = 0;

export function captureState(form: EditorForm, exactOnly = false): SentState {
  const body = serializeEditor(form, exactOnly);
  return {
    body,
    keys: form.controls.tasks.controls.map((task) => task.controls.key.value),
    json: canonicalJson(body),
    order: ++lastOrder,
  };
}

/**
 * Applies the ids of a successful save: sent index → client key → task, if it still exists. Returns
 * the new snapshot: the sent state (not the response, which the server normalizes) with these ids,
 * otherwise a draft with a new task would stay dirty.
 */
export function applySaved(form: EditorForm, sent: SentState, saved: PlaybookTask[]): string {
  const ids = new Map(saved.map((task) => [task.position, task.id]));
  const tasks = sent.body.tasks.map((task, index) => {
    const id = ids.get(task.position) ?? task.id;
    const current = form.controls.tasks.controls.find(
      (t) => t.controls.key.value === sent.keys[index],
    );
    if (id !== undefined) {
      current?.controls.id.setValue(id, { emitEvent: false });
    }
    return id === undefined ? task : { ...task, id };
  });
  return canonicalJson({ ...sent.body, tasks });
}

/**
 * Indexes of the tasks with a value that cannot be sent as its JSON type. They block Save; every
 * other client validator only shows its error (frontend.md §6).
 */
export function saveBlockers(form: EditorForm): number[] {
  return form.controls.tasks.controls.flatMap((task, index) =>
    task.controls.params.blocksSave() ? [index] : [],
  );
}
