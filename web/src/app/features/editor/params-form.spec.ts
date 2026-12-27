import { ModuleDefinition } from '../../api/generated/models/module-definition';
import { ModuleOption } from '../../api/generated/models/module-option';
import {
  canonicalJson,
  convert,
  FieldKind,
  FieldValue,
  ParamsForm,
  TaskParams,
} from './params-form';
import { MODULES, moduleFixture, syntheticModule } from './testing/module-fixtures';

function attached(definition: ModuleDefinition, stored: TaskParams = {}): ParamsForm {
  const form = new ParamsForm(stored);
  form.attach(definition);
  return form;
}
const set = (form: ParamsForm, name: string, value: FieldValue) =>
  form.controls.fields.controls[name].setValue(value);
const errorOf = (form: ParamsForm, name: string) =>
  form.controls.fields.controls[name].getError('unconvertible') as string | null;

describe('form for the modules of the catalog', () => {
  it('has fixtures for all 21 modules', () => {
    expect(Object.keys(MODULES)).toHaveLength(21);
  });

  const expectedKind = (option: ModuleOption): FieldKind => {
    if (option.choices) {
      return 'choice';
    }
    return ['str', 'path', 'raw'].includes(option.type) ? 'text' : (option.type as FieldKind);
  };

  it.each(Object.values(MODULES).map((m) => [m.fqcn, m] as const))('%s', (_fqcn, module) => {
    const form = attached(module);
    const specs = [...form.basicFields(), ...form.advancedFields()];

    // Every option exactly once: basic in their order, the others alphabetically.
    expect(form.basicFields().map((s) => s.name)).toEqual(module.basicOptions);
    const others = Object.keys(module.options).filter((o) => !module.basicOptions.includes(o));
    expect(form.advancedFields().map((s) => s.name)).toEqual([...others].sort());

    for (const spec of specs) {
      const option = module.options[spec.name];
      expect([spec.name, spec.kind]).toEqual([spec.name, expectedKind(option)]);
      const control = form.controls.fields.controls[spec.name];
      expect([spec.name, control.hasError('required')]).toEqual([
        spec.name,
        option.required === true,
      ]);
      expect(form.isSet(spec.name)).toBe(false);
    }
    // Defaults are never pre-filled.
    expect(form.toParams()).toEqual({});
    expect(form.blocksSave()).toBe(false);
  });

  it('uses a textarea for the long texts only', () => {
    const multiline = Object.values(MODULES).flatMap((module) => {
      const form = attached(module);
      return [...form.basicFields(), ...form.advancedFields()]
        .filter((s) => s.multiline)
        .map((s) => `${module.fqcn}.${s.name}`);
    });
    expect(multiline.sort()).toEqual([
      'ansible.builtin.blockinfile.block',
      'ansible.builtin.copy.content',
      'ansible.builtin.debug.msg',
    ]);
  });
});

describe('conversion to params', () => {
  it.each<[FieldKind, FieldValue, unknown]>([
    ['bool', true, true],
    ['bool', false, false],
    ['choice', 'no', 'no'],
    ['choice', 0, 0],
    ['text', '0644', '0644'],
    ['text', ' as typed ', ' as typed '],
    ['text', 'a\nb\n', 'a\nb\n'],
    ['int', '8080', 8080],
    ['int', ' 42 ', 42],
    ['int', '+7', 7],
    ['int', '-1', -1],
    ['int', '0', 0],
    ['int', '-0', 0],
    ['int', '9007199254740991', 9007199254740991],
    ['int', '-9007199254740991', -9007199254740991],
    ['float', '1.5', 1.5],
    ['float', '-.5', -0.5],
    ['float', '1e3', 1000],
    ['float', '9007199254740991', 9007199254740991],
    ['float', '-0', 0],
    ['float', '1.', 1],
    ['list', ['a', 'a', ' b'], ['a', 'a', ' b']],
    ['dict', [{ key: 'a', value: '1' }], { a: '1' }],
    [
      'dict',
      [
        { key: 'a', value: '' },
        { key: '', value: '' },
      ],
      { a: '' },
    ],
  ])('%s %j → %j', (kind, raw, value) => {
    const converted = convert(kind, raw);
    expect(converted).toEqual({ value });
    expect(Object.is((converted as { value: unknown }).value, -0)).toBe(false);
  });

  it.each<[FieldKind, FieldValue]>([
    ['bool', null],
    ['choice', null],
    ['text', ''],
    ['int', ''],
    ['int', '   '],
    ['float', ''],
    ['list', []],
    ['dict', []],
    ['dict', [{ key: '', value: '' }]],
  ])('%s %j is unset', (kind, raw) => {
    expect(convert(kind, raw)).toBeNull();
  });

  it.each<[FieldKind, FieldValue]>([
    ['int', 'abc'],
    ['int', '1.5'],
    ['int', '1e3'],
    ['int', '0x10'],
    ['int', '1 000'],
    ['int', '-'],
    ['int', '9007199254740992'],
    ['int', '9007199254740993'],
    ['int', '-9007199254740993'],
    ['float', 'abc'],
    ['float', '1,5'],
    ['float', '0x10'],
    ['float', '9007199254740993'],
    ['float', '-9007199254740992.0'],
    ['float', '1e300'],
    ['float', '1e400'],
    ['float', 'Infinity'],
    ['float', 'NaN'],
    ['float', '.'],
    [
      'dict',
      [
        { key: 'a', value: '1' },
        { key: 'a', value: '2' },
      ],
    ],
  ])('%s %j cannot be converted', (kind, raw) => {
    expect(convert(kind, raw)).toEqual({ error: expect.any(String) });
  });

  it('a dict key like __proto__ is only data', () => {
    const form = attached(syntheticModule({ env: { type: 'dict' } }));
    set(form, 'env', [{ key: '__proto__', value: 'x' }]);
    expect(JSON.stringify(form.toParams())).toBe('{"env":{"__proto__":"x"}}');
    expect(({} as Record<string, unknown>)['x']).toBeUndefined();
  });
});

describe('ParamsForm', () => {
  it.each(['abc', '9007199254740993'])(
    '%s in an int option: error, omitted, blocks Save',
    (text) => {
      const form = attached(moduleFixture('wait_for'), { host: 'a' });
      set(form, 'port', text);
      expect(errorOf(form, 'port')).toEqual(expect.any(String));
      expect(form.toParams()).toEqual({ host: 'a' });
      expect(form.blocksSave()).toBe(true);
      expect(form.isSet('port')).toBe(true);

      set(form, 'port', '');
      expect(errorOf(form, 'port')).toBeNull();
      expect(form.toParams()).toEqual({ host: 'a' });
      expect(form.blocksSave()).toBe(false);
    },
  );

  it('a dict with a repeated key is typed text that is not sent', () => {
    const form = attached(syntheticModule({ env: { type: 'dict' } }));
    expect(form.hasUnsentText()).toBe(false);
    const rows = [
      { key: 'a', value: '1' },
      { key: 'a', value: '2' },
    ];
    set(form, 'env', rows);
    expect(form.toParams()).toEqual({});
    expect(form.hasUnsentText()).toBe(true);
  });

  it('a missing required option is an error but does not block Save', () => {
    const form = attached(moduleFixture('copy'));
    expect(form.controls.fields.controls['dest'].hasError('required')).toBe(true);
    expect(form.blocksSave()).toBe(false);
  });

  it('moves stored values into controls without changing params', () => {
    const stored = { name: ['nginx', 'curl'], state: 'present', update_cache: false };
    const form = attached(moduleFixture('apt'), stored);
    expect(form.controls.kept.value).toEqual({});
    expect(form.controls.fields.controls['name'].value).toEqual(['nginx', 'curl']);
    expect(form.controls.fields.controls['state'].value).toBe('present');
    expect(form.controls.fields.controls['update_cache'].value).toBe(false);
    expect(form.toParams()).toEqual(stored);

    form.attach(moduleFixture('apt'));
    expect(form.toParams()).toEqual(stored);
  });

  it('keeps everything until the definition is attached', () => {
    const stored = { msg: 'x', other: { a: [1, null] } };
    expect(new ParamsForm(stored).toParams()).toEqual(stored);
  });

  it('shows a stored text with a line break in a textarea', () => {
    const form = attached(moduleFixture('shell'), { cmd: 'a\nb', chdir: '/tmp' });
    expect(form.spec('cmd')?.multiline).toBe(true);
    expect(form.spec('chdir')?.multiline).toBe(false);
    expect(form.toParams()).toEqual({ cmd: 'a\nb', chdir: '/tmp' });
  });

  it('keeps an option that no longer exists until it is removed', () => {
    const form = attached(moduleFixture('debug'), { msg: 'x', gone: ['a'], constructor: 'y' });
    expect(form.keptParams()).toEqual([
      { name: 'gone', reason: 'unknown', text: '["a"]', inexact: false },
      { name: 'constructor', reason: 'unknown', text: '"y"', inexact: false },
    ]);
    expect(form.toParams()).toEqual({ msg: 'x', gone: ['a'], constructor: 'y' });
    expect(form.blocksSave()).toBe(false);

    form.removeKept('gone');
    form.removeKept('constructor');
    expect(form.toParams()).toEqual({ msg: 'x' });
  });

  const OPTIONS: Record<string, ModuleOption> = {
    flag: { type: 'bool' },
    count: { type: 'int' },
    ratio: { type: 'float' },
    text: { type: 'str' },
    pick: { type: 'str', choices: ['a', 'b'] },
    level: { type: 'int', choices: [1, 2] },
    items: { type: 'list', elements: 'str' },
    env: { type: 'dict' },
  };

  it.each<[string, unknown]>([
    ['flag', 'yes'],
    ['count', '5'],
    ['count', 5.5],
    ['ratio', '1.5'],
    ['text', 644],
    ['text', ''],
    ['pick', 'c'],
    ['level', '1'],
    ['items', 'nginx'],
    ['items', ['a', 1]],
    ['env', { a: 1 }],
    ['env', { a: 'x\ny' }],
    ['env', ['a']],
    ['flag', null],
  ])('%s = %j does not fit: kept, then an empty control', (name, value) => {
    const form = attached(syntheticModule(OPTIONS), { [name]: value });
    expect(form.keptParams()).toEqual([
      { name, reason: 'misfit', text: JSON.stringify(value), inexact: false },
    ]);
    expect(form.toParams()).toEqual({ [name]: value });
    expect(form.blocksSave()).toBe(false);

    form.removeKept(name);
    expect(form.keptParams()).toEqual([]);
    expect(form.toParams()).toEqual({});
  });

  it('values that fit go into their controls, with their JSON type', () => {
    const stored = {
      flag: false,
      count: -3,
      ratio: 0.1,
      text: 'x',
      pick: 'b',
      level: 2,
      items: ['', 'a'],
      env: { b: '', a: 'x' },
    };
    const form = attached(syntheticModule(OPTIONS), stored);
    expect(form.keptParams()).toEqual([]);
    expect(form.toParams()).toEqual(stored);
  });

  it('a stored integer that the browser rounded blocks Save, also before the task is opened', () => {
    const stored = JSON.parse('{"uid": 9007199254740993, "name": "a"}') as TaskParams;
    const form = new ParamsForm(stored);
    expect(form.blocksSave()).toBe(true);
    form.attach(moduleFixture('user'));
    expect(form.keptParams()).toEqual([
      { name: 'uid', reason: 'misfit', text: '9007199254740992', inexact: true },
    ]);
    expect(form.blocksSave()).toBe(true);
    expect(form.hasUnsentText()).toBe(false);
    form.removeKept('uid');
    expect(form.blocksSave()).toBe(false);
    expect(form.toParams()).toEqual({ name: 'a' });
  });

  it('the same in a float option', () => {
    const form = attached(
      moduleFixture('user'),
      JSON.parse('{"expires": 9007199254740993}') as TaskParams,
    );
    expect(form.spec('expires')?.kind).toBe('float');
    expect(form.keptParams()).toEqual([
      { name: 'expires', reason: 'misfit', text: '9007199254740992', inexact: true },
    ]);
    expect(form.blocksSave()).toBe(true);
  });

  it('has no control for unsupported options, but keeps their stored values', () => {
    const options: Record<string, ModuleOption> = {
      nested: { type: 'dict', suboptions: { a: { type: 'str' } } },
      json: { type: 'json' },
      numbers: { type: 'list', elements: 'int' },
      plain: { type: 'list' },
    };
    const form = attached(syntheticModule(options), { nested: { a: 'x' } });
    expect(form.basicFields().map((s) => s.kind)).toEqual([
      'unsupported',
      'unsupported',
      'unsupported',
      'list', // elements default to str, like level 1
    ]);
    expect(Object.keys(form.controls.fields.controls)).toEqual(['plain']);
    expect(form.keptParams()[0].reason).toBe('unsupported');
    expect(form.toParams()).toEqual({ nested: { a: 'x' } });
  });

  it('a required bool is a toggle and always has a value', () => {
    const form = attached(syntheticModule({ flag: { type: 'bool', required: true } }));
    expect(form.toParams()).toEqual({ flag: false });
  });
});

describe('canonicalJson', () => {
  it('ignores the order of keys, not of lists or types', () => {
    expect(canonicalJson({ b: 1, a: { d: 1, c: 2 } })).toBe(
      canonicalJson({ a: { c: 2, d: 1 }, b: 1 }),
    );
    expect(canonicalJson(['a', 'b'])).not.toBe(canonicalJson(['b', 'a']));
    expect(canonicalJson({ a: '1' })).not.toBe(canonicalJson({ a: 1 }));
    expect(canonicalJson({ a: null })).not.toBe(canonicalJson({}));
  });
});
