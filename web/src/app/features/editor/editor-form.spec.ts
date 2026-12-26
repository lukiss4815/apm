import { PlaybookTask } from '../../api/generated/models/playbook-task';
import { PlaybookVersion } from '../../api/generated/models/playbook-version';
import {
  buildEditorForm,
  buildTaskForm,
  clearCondition,
  EditorForm,
  moveTask,
  saveBlockers,
  serializeEditor,
  snapshotOf,
} from './editor-form';
import { MODULES } from './testing/module-fixtures';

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

  describe('condition', () => {
    const CONDITION = { fact: 'os_family', operator: '==', value: 'Debian' };
    const open = (condition: PlaybookTask['condition']) => {
      const form = buildEditorForm(draft([{ ...TASKS[2], condition }]));
      const group = form.controls.tasks.at(0).controls.condition;
      return { form, group, sent: () => serializeEditor(form).tasks[0].condition };
    };

    it('only a fact: the value is sent as an empty string', () => {
      const { group, sent } = open(null);
      group.controls.fact.setValue('distribution');
      expect(sent()).toStrictEqual({ fact: 'distribution', operator: '==', value: '' });
    });

    it('only a value: the fact is sent as an empty string', () => {
      const { group, sent } = open(null);
      group.controls.value.setValue('Debian');
      expect(sent()).toStrictEqual({ fact: '', operator: '==', value: 'Debian' });
    });

    it('never sends null for a missing part', () => {
      const { group, sent } = open(null);
      group.controls.value.setValue('Debian');
      group.controls.fact.setValue(null as unknown as string);
      group.controls.operator.setValue(null as unknown as string);
      expect(sent()).toStrictEqual({ fact: '', operator: '', value: 'Debian' });
    });

    it('an operator alone is no condition and no change', () => {
      const { form, group, sent } = open(null);
      const snapshot = snapshotOf(form);
      group.controls.operator.setValue('!=');
      expect(sent()).toBeNull();
      expect(snapshotOf(form)).toBe(snapshot);
    });

    it('a half-filled condition does not block Save', () => {
      const { form, group } = open(null);
      group.controls.value.setValue('not valid!');
      expect(group.controls.value.invalid).toBe(true);
      expect(saveBlockers(form)).toEqual([]);
    });

    it('is kept while disabled and can be cleared then', () => {
      const { group, sent } = open(CONDITION as PlaybookTask['condition']);
      group.disable();
      expect(sent()).toStrictEqual(CONDITION);
      clearCondition(group);
      expect(sent()).toBeNull();
      expect(group.disabled).toBe(true);
    });
  });

  it('saveBlockers lists the tasks with values that cannot be sent', () => {
    const form = buildEditorForm(
      draft([
        TASKS[2],
        { ...TASKS[2], id: 't8', moduleFqcn: 'ansible.builtin.wait_for', params: { port: 80 } },
      ]),
    );
    expect(saveBlockers(form)).toEqual([]);
    const params = form.controls.tasks.at(1).controls.params;
    params.attach(MODULES['ansible.builtin.wait_for']);
    params.controls.fields.controls['port'].setValue('abc');
    expect(saveBlockers(form)).toEqual([1]);
    moveTask(form.controls.tasks, 1, 0);
    expect(saveBlockers(form)).toEqual([0]);
  });

  describe('a stored draft', () => {
    const stored = (n: number, module: string, params: PlaybookTask['params']): PlaybookTask => ({
      ...TASKS[2],
      id: `s${n}`,
      position: n,
      moduleFqcn: `ansible.builtin.${module}`,
      params,
    });
    // Keys in the order of jsonb (length, then bytes), like the API returns them.
    const STORED: PlaybookTask[] = [
      stored(1, 'copy', { dest: '/etc/a', mode: '0644', content: 'a {{ b }}\n  c\n' }),
      stored(2, 'apt', { name: ['nginx', 'curl'], state: 'present', update_cache: false }),
      stored(3, 'wait_for', { host: '127.0.0.1', port: 8080, state: 'started' }),
      stored(4, 'service', { name: 'nginx', state: 'restarted', enabled: true }),
      { ...stored(5, 'command', { cmd: 'nginx -t' }), changedWhen: false, become: true },
    ];
    const openAll = () => {
      const form = buildEditorForm(draft(STORED));
      const snapshot = snapshotOf(form);
      for (const task of form.controls.tasks.controls) {
        task.controls.params.attach(MODULES[task.controls.moduleFqcn.value]);
      }
      return { form, snapshot };
    };

    it('is unchanged after every task was opened', () => {
      const { form, snapshot } = openAll();
      expect(serializeEditor(form).tasks).toEqual(STORED);
      expect(snapshotOf(form)).toBe(snapshot);
      expect(form.controls.tasks.controls.flatMap((t) => t.controls.params.keptParams())).toEqual(
        [],
      );
    });

    it('is unchanged when the form has its params in another order', () => {
      // A kept option comes after the fields; in the stored order it is the first one.
      const params = { gone: 'x', msg: 'y', verbosity: 1 };
      const form = buildEditorForm(draft([stored(1, 'debug', params)]));
      const snapshot = snapshotOf(form);
      form.controls.tasks.at(0).controls.params.attach(MODULES['ansible.builtin.debug']);
      const sent = serializeEditor(form).tasks[0].params;
      expect(Object.keys(sent)).not.toEqual(Object.keys(params));
      expect(sent).toEqual(params);
      expect(snapshotOf(form)).toBe(snapshot);
    });

    it.each([
      [0, 'content', 'other'],
      [1, 'name', ['nginx']],
      [1, 'update_cache', null],
      [2, 'port', '81'],
      [2, 'port', 'abc'],
      [3, 'state', 'stopped'],
    ])('task %i %s = %j and back is no change', (index, name, value) => {
      const { form, snapshot } = openAll();
      const control = form.controls.tasks.at(index).controls.params.controls.fields.controls[name];
      const before = control.value;
      control.setValue(value);
      expect(snapshotOf(form)).not.toBe(snapshot);
      control.setValue(before);
      expect(snapshotOf(form)).toBe(snapshot);
    });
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
