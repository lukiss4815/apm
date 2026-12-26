import { ModuleConstraints } from '../../api/generated/models/module-constraints';
import { ModuleOption } from '../../api/generated/models/module-option';

/** Texts of the rules between options, per involved option. Hints only: level 1 enforces them. */
export function constraintHints(constraints: ModuleConstraints): Map<string, string[]> {
  const hints = new Map<string, string[]>();
  const add = (options: string[], hint: string) => {
    for (const option of new Set(options)) {
      hints.set(option, [...(hints.get(option) ?? []), hint]);
    }
  };
  const exclusive = constraints.mutuallyExclusive ?? [];
  const oneOf = constraints.requiredOneOf ?? [];
  const same = (a: string[], b: string[]) =>
    a.length === b.length && a.every((option) => b.includes(option));

  for (const group of exclusive) {
    add(
      group,
      oneOf.some((other) => same(group, other))
        ? `Set either ${group.join(' or ')}.`
        : `Set at most one of: ${group.join(', ')}.`,
    );
  }
  for (const group of oneOf.filter((other) => !exclusive.some((e) => same(e, other)))) {
    add(
      group,
      group.length === 1 ? `${group[0]} is required.` : `Set at least one of: ${group.join(', ')}.`,
    );
  }
  for (const group of constraints.requiredTogether ?? []) {
    add(group, `Set all of these or none: ${group.join(', ')}.`);
  }
  for (const rule of constraints.requiredIf ?? []) {
    add(
      [rule.option, ...rule.requires],
      `If ${rule.option} is ${displayValue(rule.value)}, set also: ${rule.requires.join(', ')}.`,
    );
  }
  for (const [option, required] of Object.entries(constraints.requiredBy ?? {})) {
    add([option, ...required], `If ${option} is set, set also: ${required.join(', ')}.`);
  }
  return hints;
}

/** The module default as text; `null` when there is none worth showing (none, null or empty). */
export function defaultText(option: ModuleOption): string | null {
  const value: unknown = option.default;
  if (value === undefined || value === null || value === '') {
    return null;
  }
  if (Array.isArray(value)) {
    return value.length ? value.map(displayValue).join(', ') : null;
  }
  return displayValue(value);
}

/** Booleans like the labels of the form; ansible-doc itself mixes `false` and `"no"`. */
export function displayValue(value: unknown): string {
  if (typeof value === 'boolean') {
    return value ? 'yes' : 'no';
  }
  return typeof value === 'string' ? value : JSON.stringify(value);
}
