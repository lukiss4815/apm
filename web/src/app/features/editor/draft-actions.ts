import { HttpErrorResponse } from '@angular/common/http';
import { HostGroup } from '../../api/generated/models/host-group';
import { PlaybookVersion } from '../../api/generated/models/playbook-version';
import { RATE_LIMIT_RETRY_AFTER_FALLBACK } from '../../core/http/error.interceptor';
import { retryAfterSeconds, toProblemDetails } from '../../core/http/problem-details';
import { EditorState } from './editor-form';

/** -1 for an error that is no HTTP response. */
export function statusOf(err: unknown): number {
  return err instanceof HttpErrorResponse ? err.status : -1;
}

/**
 * No definite answer: no response at all, a success that could not be read, or a 5xx – the API
 * commits first and builds the response afterwards. Never reported as "not done".
 */
export function isResultUnknown(status: number): boolean {
  return status < 400 || status >= 500;
}

export const SAVED_ELSEWHERE =
  'This draft was saved somewhere else after you opened it, for example in another tab.';

export function conflictReason(status: number, code?: string, detail?: string): string {
  if (code === 'concurrency_conflict') {
    return SAVED_ELSEWHERE;
  }
  return (
    detail ??
    (status === 403
      ? 'You are not allowed to do this.'
      : 'The request conflicts with the current state.')
  );
}

/**
 * Is the stored draft still the one in the editor? Validate and submit send no `rowVersion`, so the
 * editor compares it itself. A validation does not change it.
 */
export type DraftCheck = 'same' | 'changed' | 'closed';

export function compareDraft(
  shown: Pick<PlaybookVersion, 'rowVersion'>,
  latest: Pick<PlaybookVersion, 'rowVersion' | 'allowedActions'>,
): DraftCheck {
  if (!latest.allowedActions.includes('Edit')) {
    return 'closed';
  }
  return latest.rowVersion === shown.rowVersion ? 'same' : 'changed';
}

export function closedReason(latest: Pick<PlaybookVersion, 'status'>): string {
  return latest.status === 'Draft'
    ? 'You can no longer edit this draft.'
    : 'This version has already been submitted and can no longer be changed.';
}

/**
 * Why a draft that passed the validation cannot be submitted (api.md §5); `null` when it can, or
 * when it has not passed. Only an explanation: `allowedActions` alone decides about the button.
 * `stored` is the saved content, not the form: an unsaved change does not lift the obstacle.
 */
export function missingSubmitReason(
  version: Pick<PlaybookVersion, 'allowedActions' | 'validation'>,
  stored: EditorState,
  hostGroups: readonly HostGroup[] | null,
): string | null {
  if (version.validation.status !== 'Passed' || version.allowedActions.includes('Submit')) {
    return null;
  }
  const archived = (hostGroups ?? [])
    .filter((group) => group.isArchived && stored.targetGroupIds.includes(group.id))
    .map((group) => `"${group.name}"`);
  const reasons = [];
  if (archived.length === 1) {
    reasons.push(
      `The target group ${archived[0]} is archived. Remove it, save and validate again.`,
    );
  } else if (archived.length) {
    reasons.push(
      `The target groups ${archived.join(', ')} are archived. Remove them, save and validate again.`,
    );
  }
  if (!stored.tasks.length) {
    reasons.push('At least one task is needed. Add a task, save and validate again.');
  }
  return reasons.length
    ? reasons.join(' ')
    : 'This draft passed the validation but cannot be submitted now. Reload the latest version or validate again.';
}

export type DraftAction = 'validate' | 'submit';

export const NOT_DONE: Record<DraftAction, string> = {
  validate: 'The draft was not validated.',
  submit: 'The draft was not submitted.',
};

export const DRAFT_GONE = 'This draft no longer exists.';

/** What the editor does after a failed validate or submit, and what it says. */
export interface ActionFailure {
  kind:
    | 'invalid' // level-1 errors: shown at their fields
    | 'expired' // the session has expired
    | 'check' // the state has changed: load it again
    | 'unknown' // the user can check the result
    | 'final'; // nothing more to do
  text: string;
}

export function describeFailure(action: DraftAction, err: unknown): ActionFailure {
  const status = statusOf(err);
  const response = err instanceof HttpErrorResponse ? err : null;
  const problem = response && toProblemDetails(response);
  const notDone = NOT_DONE[action];

  // A 503 of validate comes from the tooling service and means that nothing was stored.
  if (action === 'validate' && status === 503 && problem?.code.startsWith('ansible_service_')) {
    const seconds = retryAfterSeconds(response as HttpErrorResponse, 10);
    const reason =
      problem.code === 'ansible_service_timeout'
        ? 'The Ansible service did not finish in time.'
        : 'The Ansible service is unavailable.';
    return {
      kind: 'final',
      text: `${notDone} ${reason} Nothing was stored; try again in ${seconds} s.`,
    };
  }
  if (isResultUnknown(status)) {
    return {
      kind: 'unknown',
      text:
        action === 'validate'
          ? 'It is not known whether the validation finished.'
          : 'It is not known whether the draft was submitted.',
    };
  }
  switch (status) {
    case 400:
      return Object.keys(problem?.errors ?? {}).length
        ? {
            kind: 'invalid',
            text:
              action === 'validate'
                ? `${notDone} Correct the marked values, save and validate again.`
                : `${notDone} Correct the marked values, save, validate and submit again.`,
          }
        : { kind: 'final', text: notDone };
    case 401:
      return {
        kind: 'expired',
        text: `Your session has expired. ${notDone} Unsaved changes cannot be saved until you log in again. The login reloads this page and they are lost, so copy them first.`,
      };
    case 403:
      return {
        kind: 'check',
        text: `${notDone} ${conflictReason(status, undefined, problem?.detail)}`,
      };
    case 404:
      return { kind: 'final', text: `${notDone} ${DRAFT_GONE}` };
    case 409:
      switch (problem?.code) {
        case 'host_group_archived':
          return { kind: 'check', text: notDone };
        case 'validation_required':
          return {
            kind: 'check',
            text: `${notDone} The content changed after the last validation, for example because the playbook was renamed. Validate again.`,
          };
        default:
          return {
            kind: 'check',
            text: `${notDone} ${conflictReason(status, problem?.code, problem?.detail)}`,
          };
      }
    case 429: {
      const seconds = retryAfterSeconds(
        response as HttpErrorResponse,
        RATE_LIMIT_RETRY_AFTER_FALLBACK,
      );
      return {
        kind: 'final',
        text: `${notDone} Too many requests; try again in ${seconds} s.`,
      };
    }
  }
  return { kind: 'final', text: notDone };
}
