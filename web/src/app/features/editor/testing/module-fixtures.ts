import { ModuleDefinition } from '../../../api/generated/models/module-definition';
import { ModuleOption } from '../../../api/generated/models/module-option';
import recorded from './modules.fixture.json';

/** Recorded responses of the backend, by FQCN (README.md). */
export const MODULES = recorded as unknown as Record<string, ModuleDefinition>;

export function moduleFixture(name: string): ModuleDefinition {
  const definition = MODULES[`ansible.builtin.${name}`];
  if (!definition) {
    throw new Error(`No fixture for ${name}`);
  }
  return definition;
}

/** A definition with options that no real module of the catalog has. */
export function syntheticModule(
  options: Record<string, ModuleOption>,
  overrides: Partial<ModuleDefinition> = {},
): ModuleDefinition {
  return {
    fqcn: 'test.unit.module',
    shortDescription: 'Synthetic',
    ansibleVersion: '2.22.0',
    isEnabled: true,
    basicOptions: Object.keys(options),
    deniedOptions: [],
    constraints: {},
    options,
    ...overrides,
  };
}
