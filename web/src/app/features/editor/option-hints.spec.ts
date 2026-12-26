import { constraintHints, defaultText } from './option-hints';
import { moduleFixture } from './testing/module-fixtures';

const hints = (module: string, option: string) =>
  constraintHints(moduleFixture(module).constraints).get(option) ?? [];

describe('constraintHints', () => {
  it.each([
    ['copy', 'content', ['Set either content or src.']],
    ['copy', 'src', ['Set either content or src.']],
    ['copy', 'dest', []],
    [
      'apt',
      'deb',
      [
        'Set at most one of: deb, name, upgrade.',
        'Set at least one of: autoremove, deb, name, update_cache, upgrade.',
      ],
    ],
    ['shell', 'cmd', ['cmd is required.']],
    ['user', 'groups', ['If append is yes, set also: groups.']],
    ['git', 'archive', ['If archive_prefix is set, set also: archive.']],
  ])('%s.%s', (module, option, expected) => {
    expect(hints(module, option)).toEqual(expected);
  });

  it('requiredTogether', () => {
    expect(constraintHints({ requiredTogether: [['a', 'b']] }).get('b')).toEqual([
      'Set all of these or none: a, b.',
    ]);
  });
});

describe('defaultText', () => {
  it.each([
    [undefined, null],
    [null, null],
    ['', null],
    [[], null],
    [false, 'no'],
    ['no', 'no'],
    [true, 'yes'],
    [0, '0'],
    ['present', 'present'],
    [['/sbin', '/bin'], '/sbin, /bin'],
  ])('%j → %j', (value, expected) => {
    expect(defaultText({ type: 'str', default: value })).toBe(expected);
  });
});
