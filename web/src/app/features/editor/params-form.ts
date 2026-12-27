import { FormControl, FormGroup, FormRecord, ValidatorFn, Validators } from '@angular/forms';
import { ModuleDefinition } from '../../api/generated/models/module-definition';
import { ModuleOption } from '../../api/generated/models/module-option';
import { PlaybookTask } from '../../api/generated/models/playbook-task';

export type TaskParams = PlaybookTask['params'];

export interface DictRow {
  key: string;
  value: string;
}

/** What a control holds: numbers as typed text, everything unset as `null`, `''` or `[]`. */
export type FieldValue = string | number | boolean | null | string[] | DictRow[];
export type FieldControl = FormControl<FieldValue>;

export type FieldKind =
  'bool' | 'choice' | 'text' | 'int' | 'float' | 'list' | 'dict' | 'unsupported';

/** One module option and the control it gets (ansible-integration.md §4.1). */
export interface FieldSpec {
  name: string;
  option: ModuleOption;
  kind: FieldKind;
  /** Textarea instead of an input. */
  multiline: boolean;
}

/** A stored param without a control: shown read-only and sent unchanged until it is removed. */
export interface KeptParam {
  name: string;
  reason: 'unknown' | 'unsupported' | 'misfit';
  text: string;
  /** Holds an integer that the browser has already rounded: must not be sent. */
  inexact: boolean;
}

/** `null` = unset (omitted from `params`, no error). */
type Converted = { value: unknown } | { error: string } | null;

/** Options with long text (frontend.md §6). */
const LONG_TEXT: Record<string, string> = {
  'ansible.builtin.copy': 'content',
  'ansible.builtin.blockinfile': 'block',
  'ansible.builtin.debug': 'msg',
};
const TEXT_TYPES = ['str', 'path', 'raw'];
const INTEGER = /^[+-]?\d+$/;
const DECIMAL = /^[+-]?(\d+\.?\d*|\.\d+)(e[+-]?\d+)?$/i;

export function fieldKind(option: ModuleOption): FieldKind {
  if (option.suboptions) {
    return 'unsupported';
  }
  switch (option.type) {
    case 'bool':
    case 'dict':
      return option.type;
    case 'list':
      return TEXT_TYPES.includes(option.elements ?? 'str') ? 'list' : 'unsupported';
    case 'int':
    case 'float':
      return option.choices?.length ? 'choice' : option.type;
    case 'str':
    case 'path':
    case 'raw':
      return option.choices?.length ? 'choice' : 'text';
    default:
      return 'unsupported';
  }
}

/** The only conversion from a control to JSON: used by the validator and by the serializer. */
export function convert(kind: FieldKind, raw: FieldValue): Converted {
  switch (kind) {
    case 'int':
      return convertInt(String(raw ?? '').trim());
    case 'float':
      return convertFloat(String(raw ?? '').trim());
    case 'dict':
      return convertDict((raw ?? []) as DictRow[]);
    case 'unsupported':
      return null;
    default: // bool, choice, text, list
      return raw === null || raw === '' || (Array.isArray(raw) && raw.length === 0)
        ? null
        : { value: raw };
  }
}

function convertInt(text: string): Converted {
  if (!text) {
    return null;
  }
  if (!INTEGER.test(text)) {
    return { error: 'Enter a whole number.' };
  }
  return exactNumber(Number(text));
}

/** Never rounded: a larger integer would reach the API as another number. */
function exactNumber(value: number): Converted {
  return hasInexactInteger(value)
    ? { error: `A whole number must be between -${MAX_INT} and ${MAX_INT}.` }
    : { value: value + 0 }; // no -0
}
const MAX_INT = Number.MAX_SAFE_INTEGER;

function convertFloat(text: string): Converted {
  if (!text) {
    return null;
  }
  const value = DECIMAL.test(text) ? Number(text) : NaN;
  return Number.isFinite(value)
    ? exactNumber(value)
    : { error: 'Enter a decimal number, for example 1.5.' };
}

function convertDict(rows: DictRow[]): Converted {
  const filled = rows.filter((row) => row.key || row.value);
  if (new Set(filled.map((row) => row.key)).size < filled.length) {
    return { error: 'Each key can be used only once.' };
  }
  return filled.length
    ? { value: Object.fromEntries(filled.map((row) => [row.key, row.value])) }
    : null;
}

/** The control value for a stored value, `undefined` when the control cannot hold this type. */
function fromStored(spec: FieldSpec, value: unknown): FieldValue | undefined {
  switch (spec.kind) {
    case 'bool':
      return typeof value === 'boolean' ? value : undefined;
    case 'choice':
      return spec.option.choices?.includes(value) ? (value as FieldValue) : undefined;
    case 'text':
      return typeof value === 'string' ? value : undefined;
    case 'int':
    case 'float':
      return typeof value === 'number' ? String(value) : undefined;
    case 'list':
      return Array.isArray(value) && value.every((v) => typeof v === 'string') ? value : undefined;
    case 'dict':
      return isObject(value) &&
        // The rows have single-line inputs, which would drop a line break.
        Object.values(value).every((v) => typeof v === 'string' && !v.includes('\n'))
        ? Object.entries(value).map(([key, v]) => ({ key, value: v as string }))
        : undefined;
    default:
      return undefined;
  }
}

function isObject(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

/** JSON text with sorted object keys: equal for equal values, whatever the order of the keys. */
export function canonicalJson(value: unknown): string {
  return JSON.stringify(value, (_key, v: unknown) =>
    isObject(v)
      ? Object.fromEntries(Object.entries(v).sort(([a], [b]) => (a < b ? -1 : a > b ? 1 : 0)))
      : v,
  );
}

function hasInexactInteger(value: unknown): boolean {
  if (typeof value === 'number') {
    return Number.isInteger(value) && !Number.isSafeInteger(value);
  }
  return (
    typeof value === 'object' && value !== null && Object.values(value).some(hasInexactInteger)
  );
}

function buildControl(spec: FieldSpec, value: FieldValue): FieldControl {
  const convertible: ValidatorFn = (control) => {
    const converted = convert(spec.kind, control.value as FieldValue);
    return converted && 'error' in converted ? { unconvertible: converted.error } : null;
  };
  return new FormControl<FieldValue>(
    { value, disabled: false },
    {
      nonNullable: true,
      validators: spec.option.required ? [Validators.required, convertible] : [convertible],
    },
  );
}

function emptyValue(spec: FieldSpec): FieldValue {
  switch (spec.kind) {
    case 'bool':
      return spec.option.required ? false : null; // required = a toggle, which is never unset
    case 'choice':
      return null;
    case 'list':
    case 'dict':
      return [];
    default:
      return '';
  }
}

/**
 * The params of one task. It belongs to the task, not to a component, so text such as `abc` in a
 * number field survives the selection of another task and keeps blocking Save.
 *
 * `kept` holds the stored params without a control. Until the module definition is attached these
 * are all of them, so nothing gets lost for tasks that were never opened.
 */
export class ParamsForm extends FormGroup<{
  kept: FormControl<TaskParams>;
  fields: FormRecord<FieldControl>;
}> {
  private readonly specs = new Map<string, FieldSpec>();
  private attached: ModuleDefinition | null = null;

  constructor(stored: TaskParams) {
    super({
      // Boxed: a bare object with exactly the keys `value` and `disabled` would be read as the
      // state of the control instead of its value.
      kept: new FormControl({ value: stored, disabled: false }, { nonNullable: true }),
      fields: new FormRecord<FieldControl>({}),
    });
  }

  get definition(): ModuleDefinition | null {
    return this.attached;
  }

  /**
   * Builds the controls. A stored value moves into its control only if the control gives back
   * exactly the same JSON value; every other value stays in `kept`. `toParams()` does not change
   * (except for a required toggle, which always has a value).
   */
  attach(definition: ModuleDefinition): void {
    if (this.attached) {
      return;
    }
    this.attached = definition;
    const kept = new Map(Object.entries(this.controls.kept.value));
    const controls: Record<string, FieldControl> = {};
    for (const [name, option] of Object.entries(definition.options)) {
      const stored = kept.get(name);
      const spec: FieldSpec = {
        name,
        option,
        kind: fieldKind(option),
        multiline:
          LONG_TEXT[definition.fqcn] === name ||
          // An <input> would drop the line breaks of a stored value.
          (typeof stored === 'string' && stored.includes('\n')),
      };
      this.specs.set(name, spec);
      if (spec.kind === 'unsupported') {
        continue;
      }
      const value = fromStored(spec, stored);
      const converted = value === undefined ? null : convert(spec.kind, value);
      const fits =
        value !== undefined &&
        converted !== null &&
        'value' in converted &&
        canonicalJson(converted.value) === canonicalJson(stored);
      controls[name] = buildControl(spec, fits ? value : emptyValue(spec));
      if (fits) {
        kept.delete(name);
      }
    }
    this.controls.kept.setValue(Object.fromEntries(kept), { emitEvent: false });
    this.setControl('fields', new FormRecord<FieldControl>(controls));
  }

  spec(name: string): FieldSpec | undefined {
    return this.specs.get(name);
  }

  /** `basicOptions` in their order. */
  basicFields(): FieldSpec[] {
    return (this.attached?.basicOptions ?? []).flatMap((name) => this.specs.get(name) ?? []);
  }

  /** All other options, alphabetically (ordinal, like the generated YAML). */
  advancedFields(): FieldSpec[] {
    const basic = this.attached?.basicOptions ?? [];
    return [...this.specs.values()]
      .filter((spec) => !basic.includes(spec.name))
      .sort((a, b) => (a.name < b.name ? -1 : 1));
  }

  /** Stored params without a control; before `attach` their reason is not known yet. */
  keptParams(): KeptParam[] {
    return Object.entries(this.controls.kept.value).map(([name, value]) => {
      const kind = this.specs.get(name)?.kind;
      return {
        name,
        reason: !kind ? 'unknown' : kind === 'unsupported' ? 'unsupported' : 'misfit',
        text: JSON.stringify(value),
        inexact: hasInexactInteger(value),
      };
    });
  }

  removeKept(name: string): void {
    this.controls.kept.setValue(
      Object.fromEntries(Object.entries(this.controls.kept.value).filter(([key]) => key !== name)),
    );
  }

  isSet(name: string): boolean {
    return Object.hasOwn(this.toParams(), name) || this.isUnconvertible(name);
  }

  /**
   * The `params` of the request: unset and unconvertible options are omitted. `exactOnly` (preview)
   * also omits stored values with an integer that the browser has already rounded.
   */
  toParams(exactOnly = false): TaskParams {
    const entries: [string, unknown][] = [];
    for (const [name, control] of Object.entries(this.controls.fields.controls)) {
      const converted = convert(this.specs.get(name)?.kind ?? 'unsupported', control.value);
      if (converted && 'value' in converted) {
        entries.push([name, converted.value]);
      }
    }
    // A kept value wins over the (hidden) control of the same option.
    const kept = Object.entries(this.controls.kept.value).filter(
      ([, value]) => !exactOnly || !hasInexactInteger(value),
    );
    return Object.fromEntries([...entries, ...kept]);
  }

  /** A value that cannot be sent as its JSON type (frontend.md §6). Other errors do not block. */
  blocksSave(): boolean {
    return this.hasUnsentText() || hasInexactInteger(this.controls.kept.value);
  }

  /** Typed text that is left out of `toParams()`; unlike a stored value it exists only here. */
  hasUnsentText(): boolean {
    return Object.keys(this.controls.fields.controls).some((name) => this.isUnconvertible(name));
  }

  private isUnconvertible(name: string): boolean {
    return this.controls.fields.controls[name]?.hasError('unconvertible') ?? false;
  }
}
