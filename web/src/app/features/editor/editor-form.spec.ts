import { PlaybookTask } from '../../api/generated/models/playbook-task';
import { PlaybookVersion } from '../../api/generated/models/playbook-version';
import {
  buildEditorForm,
  buildTaskForm,
  EditorForm,
  moveTask,
  serializeEditor,
  snapshotOf,
} from './editor-form';

const TASKS: PlaybookTask[] = [
  {
    id: 't1',
    position: 1,
    name: 'Install nginx',
    moduleFqcn: 'ansible.builtin.apt',
    params: { name: ['nginx'], state: 'present', update_cache: true },
    condition: { fact: 'os_family', operator: '==', value: 'Debian' },
    become: true,
    changedWhen: null,
  },
  {
    id: 't2',
    position: 2,
    name: 'Say {{ hi }}',
    moduleFqcn: 'ansible.builtin.debug',
    params: { msg: 'line 1\nline 2 ', unknown_option: { a: '1' } },
    condition: null,
    become: null,
    changedWhen: false,
  },
  {
    id: 't3',
    position: 3,
    name: 'Copy',
    moduleFqcn: 'ansible.builtin.copy',
    params: {},
    condition: null,
    become: null,
    changedWhen: null,
  },
];

function draft(tasks: PlaybookTask[] = TASKS): PlaybookVersion {
  return {
    id: 'v1',
    playbookId: 'p1',
    playbookName: 'Demo',
    versionNumber: 1,
    parentVersionId: null,
    status: 'Draft',
    targetGroups: [
      { id: 'g-web', name: 'web' },
      { id: 'g-db', name: 'database' },
    ],
    become: true,
    gatherFacts: false,
    tasks,
    createdBy: { id: 'a', displayName: 'Anna Author' },
    createdAt: '2026-12-01T10:00:00Z',
    updatedAt: '2026-12-01T10:00:00Z',
    submittedAt: null,
    review: null,
    validation: { status: 'NotRun', checkedAt: null },
    allowedActions: ['Edit'],
    rowVersion: 7,
  };
}

const keys = (form: EditorForm) => form.controls.tasks.controls.map((t) => t.controls.key.value);
const names = (form: EditorForm) => serializeEditor(form).tasks.map((t) => t.name);

describe('editor form', () => {
  it('serializes a loaded draft to the same body, without rowVersion and client keys', () => {
    expect(serializeEditor(buildEditorForm(draft()))).toEqual({
      targetGroupIds: ['g-web', 'g-db'],
      become: true,
      gatherFacts: false,
      tasks: TASKS,
    });
  });

  it('keeps params that look like the state of a form control', () => {
    const params = { value: 'x', disabled: true };
    const form = buildEditorForm(draft([{ ...TASKS[0], params }]));
    expect(serializeEditor(form).tasks[0].params).toEqual(params);
    expect(form.controls.tasks.at(0).controls.params.enabled).toBe(true);
  });

  it('keeps the condition of a disabled control', () => {
    const form = buildEditorForm(draft());
    form.controls.tasks.at(0).controls.condition.disable();
    expect(serializeEditor(form).tasks[0].condition).toEqual(TASKS[0].condition);
  });

  it('omits the id of a new task and numbers positions by index', () => {
    const form = buildEditorForm(draft());
    form.controls.tasks.push(buildTaskForm({ moduleFqcn: 'ansible.builtin.file', name: 'New' }));
    const added = serializeEditor(form).tasks[3];
    expect(added).toEqual({
      position: 4,
      name: 'New',
      moduleFqcn: 'ansible.builtin.file',
      params: {},
      condition: null,
      become: null,
      changedWhen: null,
    });
    expect('id' in added).toBe(false);
  });

  it('gives every task its own client key', () => {
    const all = [...keys(buildEditorForm(draft())), ...keys(buildEditorForm(draft()))];
    expect(new Set(all).size).toBe(6);
  });

  it('moves a task with its key and values, in both directions', () => {
    const form = buildEditorForm(draft());
    const [k1, k2, k3] = keys(form);

    moveTask(form.controls.tasks, 0, 2);
    expect(keys(form)).toEqual([k2, k3, k1]);
    const moved = serializeEditor(form).tasks[2];
    expect(moved).toEqual({ ...TASKS[0], position: 3 });

    moveTask(form.controls.tasks, 2, 1);
    expect(keys(form)).toEqual([k2, k1, k3]);
  });

  it('emits one change per move and ignores moves outside the list', () => {
    const form = buildEditorForm(draft());
    const changes = vi.fn();
    form.valueChanges.subscribe(changes);

    moveTask(form.controls.tasks, 0, 1);
    expect(changes).toHaveBeenCalledTimes(1);
    expect(names(form)).toEqual(['Say {{ hi }}', 'Install nginx', 'Copy']);

    moveTask(form.controls.tasks, 0, -1);
    moveTask(form.controls.tasks, 2, 3);
    moveTask(form.controls.tasks, 1, 1);
    expect(changes).toHaveBeenCalledTimes(1);
    expect(names(form)).toEqual(['Say {{ hi }}', 'Install nginx', 'Copy']);
  });

  it('snapshot: reorder and rename are changes, going back is not', () => {
    const form = buildEditorForm(draft());
    const snapshot = snapshotOf(form);

    moveTask(form.controls.tasks, 0, 2);
    expect(snapshotOf(form)).not.toBe(snapshot);
    moveTask(form.controls.tasks, 2, 0);
    expect(snapshotOf(form)).toBe(snapshot);

    form.controls.tasks.at(1).controls.name.setValue('Other');
    expect(snapshotOf(form)).not.toBe(snapshot);
    form.controls.tasks.at(1).controls.name.setValue(TASKS[1].name);
    expect(snapshotOf(form)).toBe(snapshot);
  });

  it('snapshot: add, remove, groups and play settings are changes', () => {
    const changes: ((form: EditorForm) => void)[] = [
      (f) => f.controls.tasks.push(buildTaskForm({ moduleFqcn: 'a.b.c', name: 'New' })),
      (f) => f.controls.tasks.removeAt(1),
      (f) => f.controls.targetGroupIds.setValue(['g-db', 'g-web']),
      (f) => f.controls.become.setValue(false),
      (f) => f.controls.gatherFacts.setValue(true),
    ];
    for (const change of changes) {
      const form = buildEditorForm(draft());
      const snapshot = snapshotOf(form);
      change(form);
      expect(snapshotOf(form)).not.toBe(snapshot);
    }
  });
});
