/** One message of the server and the place in the editor it belongs to (frontend.md §6). */
export interface Problem {
  /** Client key of the task, `null` when it belongs to no task. */
  taskKey: string | null;
  place: 'general' | 'groups' | 'task' | 'name' | 'condition' | 'param';
  /** Option name, only for `param`. */
  option: string | null;
  message: string;
}

const TASK_KEY = /^tasks\[(\d+)\](?:\.(.+))?$/;
/** `params.<opt>`, optionally followed by a path inside the value (`.<key>`, `[n].<key>`). */
const PARAM_KEY = /^params\.([^.[\]]+)(.*)$/;

/**
 * Maps the `errors` of a save (400) or a preview (200) to their places. `keys` are the client keys
 * of the tasks in the order they were **sent**, not the current one. A key that is not known goes to
 * the summary with its name, so no message gets lost.
 */
export function mapServerErrors(
  errors: Record<string, string[]>,
  keys: readonly string[],
): Problem[] {
  return Object.entries(errors).flatMap(([key, messages]) => {
    const { prefix, ...target } = targetOf(key, keys);
    return messages.map((message) => ({
      ...target,
      message: prefix ? `${prefix}: ${message}` : message,
    }));
  });
}

type Target = Omit<Problem, 'message'> & { prefix?: string };

function targetOf(key: string, keys: readonly string[]): Target {
  const general: Target = { taskKey: null, place: 'general', option: null };
  if (key === '' || key === 'tasks') {
    return general;
  }
  if (key === 'targetGroupIds') {
    return { ...general, place: 'groups' };
  }
  const match = TASK_KEY.exec(key);
  const taskKey = match ? keys[Number(match[1])] : undefined;
  if (!match || taskKey === undefined) {
    return { ...general, prefix: key };
  }
  const task: Target = { taskKey, place: 'task', option: null };
  const rest = match[2] ?? '';
  switch (rest) {
    case '':
    case 'id':
    case 'position':
    case 'moduleFqcn':
      return task;
    case 'name':
      return { ...task, place: 'name' };
    case 'condition':
      return { ...task, place: 'condition' };
  }
  const param = PARAM_KEY.exec(rest);
  return param
    ? { ...task, place: 'param', option: param[1], prefix: param[2].replace(/^\./, '') }
    : { ...task, prefix: rest };
}
