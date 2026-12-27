import { HttpErrorResponse, HttpHeaders } from '@angular/common/http';
import {
  ActionFailure,
  closedReason,
  compareDraft,
  describeFailure,
  DraftAction,
  missingSubmitReason,
} from './draft-actions';
import { EditorState } from './editor-form';
import { group, NO_SUBMIT, PASSED, task, WITH_SUBMIT } from './testing/editor-harness';

describe('compareDraft', () => {
  it.each([
    [1, NO_SUBMIT, 'same'],
    [2, NO_SUBMIT, 'changed'],
    [0, NO_SUBMIT, 'changed'],
    [1, ['Download' as const], 'closed'],
    [2, [], 'closed'],
  ])('rowVersion 1 -> %i with %j: %s', (rowVersion, allowedActions, expected) => {
    expect(compareDraft({ rowVersion: 1 }, { rowVersion, allowedActions })).toBe(expected);
  });

  it('says why a draft is closed', () => {
    expect(closedReason({ status: 'Draft' })).toBe('You can no longer edit this draft.');
    expect(closedReason({ status: 'InReview' })).toContain('already been submitted');
  });
});

describe('missingSubmitReason', () => {
  const stored = (targetGroupIds: string[], tasks = [task(1, 'One')]): EditorState => ({
    targetGroupIds,
    tasks,
    become: false,
    gatherFacts: true,
  });
  const passed = { validation: PASSED, allowedActions: NO_SUBMIT };
  const GROUPS = [group('w', 'web', true), group('d', 'db', true), group('c', 'cache')];
  const NO_TASK = 'At least one task is needed. Add a task, save and validate again.';

  it.each([
    ['one', ['w', 'c'], 'The target group "web" is archived. Remove it, save and validate again.'],
    [
      'several',
      ['w', 'd'],
      'The target groups "web", "db" are archived. Remove them, save and validate again.',
    ],
  ])('names the archived groups of the draft: %s', (_, ids, text) => {
    expect(missingSubmitReason(passed, stored(ids), GROUPS)).toBe(text);
  });

  it('no task; both reasons together', () => {
    expect(missingSubmitReason(passed, stored(['c'], []), GROUPS)).toBe(NO_TASK);
    expect(missingSubmitReason(passed, stored(['w'], []), GROUPS)).toBe(
      `The target group "web" is archived. Remove it, save and validate again. ${NO_TASK}`,
    );
  });

  it('a general text when the reason is not known', () => {
    for (const groups of [GROUPS, [], null]) {
      expect(missingSubmitReason(passed, stored(['c']), groups)).toContain(
        'passed the validation but cannot be submitted now',
      );
    }
  });

  it('nothing while Submit is allowed or the draft has not passed', () => {
    const allowed = { ...passed, allowedActions: WITH_SUBMIT };
    expect(missingSubmitReason(allowed, stored(['w'], []), GROUPS)).toBeNull();
    for (const status of ['NotRun', 'Failed', 'Outdated'] as const) {
      const other = { ...passed, validation: { status, checkedAt: null } };
      expect(missingSubmitReason(other, stored(['w'], []), GROUPS)).toBeNull();
    }
  });
});

describe('describeFailure', () => {
  const NOT_V = 'The draft was not validated.';
  const NOT_S = 'The draft was not submitted.';
  const error = (status: number, problem: object | null = {}, retryAfter?: string) =>
    new HttpErrorResponse({
      status,
      headers: new HttpHeaders(retryAfter ? { 'Retry-After': retryAfter } : {}),
      error: problem && { status, code: 'internal_error', title: 'x', traceId: 't', ...problem },
    });
  const UNKNOWN_V = 'It is not known whether the validation finished.';
  const UNKNOWN_S = 'It is not known whether the draft was submitted.';
  const errors = { tasks: ['x'] };

  it.each<[DraftAction, HttpErrorResponse, ActionFailure['kind'], string]>([
    ['validate', error(400, { errors }), 'invalid', `${NOT_V} Correct the marked values`],
    ['submit', error(400, { errors }), 'invalid', `${NOT_S} Correct the marked values`],
    ['validate', error(400), 'final', NOT_V],
    ['submit', error(400), 'final', NOT_S],
    ['validate', error(401), 'expired', `Your session has expired. ${NOT_V}`],
    ['submit', error(401), 'expired', `Your session has expired. ${NOT_S}`],
    ['validate', error(403, { detail: 'Only the author.' }), 'check', `${NOT_V} Only the author.`],
    ['submit', error(403), 'check', `${NOT_S} You are not allowed to do this.`],
    ['validate', error(404), 'final', `${NOT_V} This draft no longer exists.`],
    ['submit', error(404), 'final', `${NOT_S} This draft no longer exists.`],
    [
      'validate',
      error(409, { code: 'version_not_draft', detail: 'Not a Draft.' }),
      'check',
      `${NOT_V} Not a Draft.`,
    ],
    [
      'submit',
      error(409, { code: 'playbook_archived', detail: 'Archived.' }),
      'check',
      `${NOT_S} Archived.`,
    ],
    [
      'submit',
      error(409, { code: 'concurrency_conflict' }),
      'check',
      `${NOT_S} This draft was saved`,
    ],
    [
      'submit',
      error(409, { code: 'validation_required' }),
      'check',
      `${NOT_S} The content changed`,
    ],
    ['submit', error(409), 'check', `${NOT_S} The request conflicts`],
    ['validate', error(429, {}, '7'), 'final', `${NOT_V} Too many requests; try again in 7 s.`],
    ['validate', error(429), 'final', `${NOT_V} Too many requests; try again in 60 s.`],
    ['submit', error(429, {}, '7'), 'final', `${NOT_S} Too many requests; try again in 7 s.`],
    [
      'validate',
      error(503, { code: 'ansible_service_unavailable' }, '12'),
      'final',
      `${NOT_V} The Ansible service is unavailable. Nothing was stored; try again in 12 s.`,
    ],
    [
      'validate',
      error(503, { code: 'ansible_service_timeout' }),
      'final',
      `${NOT_V} The Ansible service did not finish in time. Nothing was stored; try again in 10 s.`,
    ],
    ['validate', error(503, null), 'unknown', UNKNOWN_V],
    ['submit', error(503, { code: 'ansible_service_unavailable' }), 'unknown', UNKNOWN_S],
    ['validate', error(500), 'unknown', UNKNOWN_V],
    ['submit', error(500), 'unknown', UNKNOWN_S],
    ['validate', error(0, null), 'unknown', UNKNOWN_V],
    ['submit', error(0, null), 'unknown', UNKNOWN_S],
    ['submit', error(200, null), 'unknown', UNKNOWN_S],
    ['submit', error(415), 'final', NOT_S],
  ])('%s: %o', (action, err, kind, text) => {
    const failure = describeFailure(action, err);
    expect(failure.kind).toBe(kind);
    expect(failure.text.startsWith(text)).toBe(true);
  });

  it('host_group_archived: the page adds the names of the groups', () => {
    expect(describeFailure('submit', error(409, { code: 'host_group_archived' }))).toEqual({
      kind: 'check',
      text: NOT_S,
    });
  });
});
