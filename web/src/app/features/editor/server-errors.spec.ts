import { mapServerErrors, Problem } from './server-errors';

const KEYS = ['a', 'b', 'c'];
const one = (key: string): Problem => mapServerErrors({ [key]: ['Message.'] }, KEYS)[0];
const problem = (
  taskKey: string | null,
  place: Problem['place'],
  option: string | null = null,
  message = 'Message.',
): Problem => ({ taskKey, place, option, message });

describe('mapServerErrors', () => {
  it.each<[string, Problem]>([
    ['', problem(null, 'general')],
    ['tasks', problem(null, 'general')],
    ['targetGroupIds', problem(null, 'groups')],
    ['tasks[1]', problem('b', 'task')],
    ['tasks[1].id', problem('b', 'task')],
    ['tasks[1].position', problem('b', 'task')],
    ['tasks[1].moduleFqcn', problem('b', 'task')],
    ['tasks[1].name', problem('b', 'name')],
    ['tasks[1].condition', problem('b', 'condition')],
    ['tasks[0].params.x', problem('a', 'param', 'x')],
    ['tasks[0].params.x.y', problem('a', 'param', 'x', 'y: Message.')],
    ['tasks[0].params.x[1].y', problem('a', 'param', 'x', '[1].y: Message.')],
  ])('%s', (key, expected) => {
    expect(one(key)).toEqual(expected);
  });

  it('keeps messages with an unknown key, with its name', () => {
    expect(one('rowVersion')).toEqual(problem(null, 'general', null, 'rowVersion: Message.'));
    expect(one('tasks[2].params')).toEqual(problem('c', 'task', null, 'params: Message.'));
    expect(one('tasks[2].other')).toEqual(problem('c', 'task', null, 'other: Message.'));
  });

  it('an index that was not sent goes to the summary', () => {
    expect(one('tasks[3].name')).toEqual(problem(null, 'general', null, 'tasks[3].name: Message.'));
  });

  it('keeps every message of a key and an index of several digits', () => {
    const keys = Array.from({ length: 12 }, (_, i) => `k${i}`);
    expect(mapServerErrors({ 'tasks[11].name': ['One.', 'Two.'] }, keys)).toEqual([
      problem('k11', 'name', null, 'One.'),
      problem('k11', 'name', null, 'Two.'),
    ]);
  });
});
