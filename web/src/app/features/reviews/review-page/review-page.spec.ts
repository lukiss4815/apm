import { Location } from '@angular/common';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
  TestRequest,
} from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { MATERIAL_ANIMATIONS } from '@angular/material/core';
import { provideRouter, Router, withComponentInputBinding } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { of } from 'rxjs';
import { ApiConfiguration } from '../../../api/generated/api-configuration';
import { Me } from '../../../api/generated/models/me';
import { PlaybookVersion } from '../../../api/generated/models/playbook-version';
import { Review } from '../../../api/generated/models/review';
import { VersionAction } from '../../../api/generated/models/version-action';
import { AuthService } from '../../../core/auth/auth.service';
import { CurrentUserService } from '../../../core/auth/current-user.service';
import { errorInterceptor } from '../../../core/http/error.interceptor';
import { NotificationService } from '../../../core/http/notification.service';
import { DOUBLE_CLICK_MS } from '../../../shared/confirm-dialog/confirm-dialog';
import { ReviewPage } from './review-page';

@Component({ template: 'stub page' })
class StubPage {}

const API = 'http://localhost:5080/api/v1';
const URL = `${API}/versions/A`;
const REVIEWER: Me = { id: 'r', displayName: 'Rita', email: null, roles: ['Reviewer'] } as Me;
const UNKNOWN = 'It is not known whether your decision was saved.';

function version(overrides: Partial<PlaybookVersion> = {}): PlaybookVersion {
  return {
    id: 'A',
    playbookId: 'p1',
    playbookName: 'Demo',
    versionNumber: 2,
    parentVersionId: null,
    status: 'InReview',
    targetGroups: [{ id: 'g-web', name: 'web' }],
    become: true,
    gatherFacts: true,
    tasks: [
      {
        id: 't1',
        position: 1,
        name: 'Say {{ hi }}',
        moduleFqcn: 'ansible.builtin.debug',
        params: { msg: 'x' },
        condition: null,
        become: null,
        changedWhen: null,
      },
    ],
    createdBy: { id: 'a', displayName: 'Anna Author' },
    createdAt: '2026-12-01T10:00:00Z',
    updatedAt: '2026-12-01T10:00:00Z',
    submittedAt: '2026-12-01T11:00:00Z',
    review: null,
    validation: { status: 'Passed', checkedAt: '2026-12-01T10:30:00Z' },
    allowedActions: ['Review', 'Download'],
    rowVersion: 1,
    ...overrides,
  };
}

/** The version after a review; by another Reviewer unless said otherwise. */
function reviewed(
  decision: 'Approved' | 'Rejected',
  comment: string | null = null,
  reviewerId = 'other',
): Partial<PlaybookVersion> {
  const review: Review = {
    id: 'rev',
    versionId: 'A',
    decision,
    comment,
    reviewer: { id: reviewerId, displayName: 'Some Reviewer' },
    createdAt: '2026-12-01T12:00:00Z',
  };
  return { status: decision, review, allowedActions: ['Download'] };
}

describe('ReviewPage', () => {
  let backend: HttpTestingController;
  let harness: RouterTestingHarness;
  let router: Router;
  let info: ReturnType<typeof vi.fn>;
  let error: ReturnType<typeof vi.fn>;
  let login: ReturnType<typeof vi.fn>;

  beforeEach(async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    info = vi.fn();
    error = vi.fn();
    login = vi.fn();
    TestBed.configureTestingModule({
      providers: [
        provideRouter(
          [
            { path: 'reviews', component: StubPage, pathMatch: 'full' },
            { path: 'reviews/:versionId', component: ReviewPage },
            { path: 'other', component: StubPage },
            { path: 'not-found', component: StubPage },
          ],
          withComponentInputBinding(),
        ),
        provideHttpClient(withInterceptors([errorInterceptor])),
        provideHttpClientTesting(),
        { provide: ApiConfiguration, useValue: { rootUrl: 'http://localhost:5080' } },
        { provide: MATERIAL_ANIMATIONS, useValue: { animationsDisabled: true } },
        { provide: NotificationService, useValue: { info, error } },
        { provide: AuthService, useValue: { forceRefresh: () => of(false), login } },
      ],
    });
    TestBed.inject(CurrentUserService).me.set(REVIEWER);
    backend = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
    harness = await RouterTestingHarness.create();
  });
  afterEach(() => {
    try {
      backend.match((r) => r.url.endsWith('/validations')); // see validation-history.spec.ts
      backend.verify();
    } finally {
      vi.useRealTimers();
      TestBed.resetTestingModule();
    }
  });

  const settle = () => harness.fixture.whenStable();
  const byId = <T extends HTMLElement>(id: string) =>
    document.querySelector<T>(`[data-testid="${id}"]`);
  const text = (id: string) => byId(id)?.textContent?.replace(/\s+/g, ' ').trim() ?? null;
  const click = async (id: string) => {
    byId(id)?.click();
    await settle();
  };
  const dialog = () => document.querySelector('mat-dialog-container');
  const commentBox = () => byId<HTMLTextAreaElement>('review-comment') as HTMLTextAreaElement;
  const type = async (value: string) => {
    commentBox().value = value;
    commentBox().dispatchEvent(new Event('input'));
    await settle();
  };
  /** The dialog ignores the second click of a double click. */
  const afterDoubleClick = () => vi.setSystemTime(Date.now() + DOUBLE_CLICK_MS);
  const disabled = () =>
    ['approve', 'reject'].map((id) => byId<HTMLButtonElement>(id)?.disabled ?? null);
  const warns = () => {
    const event = new Event('beforeunload', { cancelable: true });
    window.dispatchEvent(event);
    return event.defaultPrevented;
  };

  const yamlRequests = () => backend.match(`${URL}/yaml`);
  const answerYaml = async () => {
    backend.expectOne(`${URL}/yaml`).flush(new Blob(['- hosts: web\n']));
    await new Promise((resolve) => setTimeout(resolve)); // Blob.text()
    await settle();
  };
  /** The answer of the `getVersion` that is waiting. */
  const latest = async (overrides: Partial<PlaybookVersion> = {}) => {
    backend.expectOne(URL).flush(version(overrides));
    await settle();
  };
  const open = async (overrides: Partial<PlaybookVersion> = {}) => {
    await harness.navigateByUrl('/reviews/A');
    await latest(overrides);
    if ((overrides.status ?? 'InReview') !== 'Approved') {
      await answerYaml();
    }
  };
  const reviewRequest = () => backend.expectOne(`${URL}/reviews`);
  const noReviewRequest = () => backend.expectNone(`${URL}/reviews`);
  const send = async (decision: 'approve' | 'reject', comment = '') => {
    if (comment) {
      await type(comment);
    }
    await click(decision);
    afterDoubleClick();
    await click('confirm-dialog-confirm');
    return reviewRequest();
  };
  const fail = async (request: TestRequest, status: number, problem: object = {}) => {
    if (status === 0) {
      request.error(new ProgressEvent('error'), { status: 0, statusText: '' });
    } else {
      request.flush(
        { status, code: 'internal_error', title: 'x', traceId: 't', ...problem },
        { status, statusText: 'x' },
      );
    }
    await settle();
  };
  const notInReview = (request: TestRequest) =>
    fail(request, 409, { code: 'version_not_in_review', detail: 'The version is not in review.' });

  it('shows YAML, tasks, validation runs and the form', async () => {
    await open();
    expect(text('yaml-text')).toContain('- hosts: web');
    expect(text('task')).toContain('Say {{ hi }}');
    expect(backend.match(`${URL}/validations`)).toHaveLength(1);
    expect(text('validation-status')).toContain('Passed');
    expect(byId('review-form')).not.toBeNull();
    expect(byId('no-review')).toBeNull();
    expect(byId('queue-link')?.getAttribute('href')).toBe('/reviews');
    expect(byId('version-link')?.getAttribute('href')).toBe('/versions/A');
  });

  it('an unknown version opens the not-found page; another error offers Retry', async () => {
    await harness.navigateByUrl('/reviews/A');
    await fail(backend.expectOne(URL), 500);
    expect(byId('load-failed')).not.toBeNull();
    await click('retry');
    const navigate = vi.spyOn(router, 'navigate').mockResolvedValue(true);
    await fail(backend.expectOne(URL), 404, { code: 'not_found' });
    expect(navigate).toHaveBeenCalledWith(['/not-found'], { skipLocationChange: true });
  });

  it('YAML that fails to load has a Retry; the decision stays possible', async () => {
    await harness.navigateByUrl('/reviews/A');
    await latest();
    backend.expectOne(`${URL}/yaml`).error(new ProgressEvent('error'), { status: 0 });
    await settle();
    expect(byId('yaml-failed')).not.toBeNull();
    expect(text('load-yaml')).toBe('Retry');
    expect(disabled()).toEqual([false, false]);
    await click('load-yaml');
    await answerYaml();
    expect(byId('yaml-failed')).toBeNull();
    expect(text('yaml-text')).toContain('hosts');
  });

  describe('decision', () => {
    it.each([
      ['approve', '', { decision: 'Approved', comment: null }, 'approved'],
      ['approve', ' \n ', { decision: 'Approved', comment: null }, 'approved'],
      ['approve', ' Good. ', { decision: 'Approved', comment: ' Good. ' }, 'approved'],
      ['reject', ' No\nhandler ', { decision: 'Rejected', comment: ' No\nhandler ' }, 'rejected'],
    ] as const)('%s with comment %j', async (action, comment, body, result) => {
      await harness.navigateByUrl('/other');
      await open();
      const request = await send(action, comment);
      expect(request.request.body).toEqual(body);
      expect(warns()).toBe(comment.trim() !== '');
      request.flush({});
      await settle();
      expect(info).toHaveBeenCalledExactlyOnceWith(`v2 of "Demo" was ${result}.`);
      expect(error).not.toHaveBeenCalled();
      expect(router.url).toBe('/reviews');
      expect(warns()).toBe(false);
      // The version is not read again, so its YAML is not either.
      backend.expectNone(URL);
      expect(yamlRequests()).toHaveLength(0);
      // The finished review is replaced in the history.
      const location = TestBed.inject(Location);
      expect(location.path()).toBe('/reviews');
      location.back();
      expect(location.path()).toBe('/other');
    });

    it('asks for confirmation; Cancel sends nothing and keeps the comment', async () => {
      await open();
      await type('Because');
      await click('reject');
      expect(dialog()?.textContent).toContain('Reject v2 of "Demo"?');
      expect(dialog()?.textContent).toContain('final');
      expect(disabled()).toEqual([true, true]);
      await click('confirm-dialog-cancel');
      noReviewRequest();
      expect(disabled()).toEqual([false, false]);
      expect(commentBox().value).toBe('Because');
    });

    it('double clicks: one dialog, one request', async () => {
      await open();
      const page = harness.routeDebugElement?.componentInstance as {
        decide(decision: string): void;
      };
      byId('approve')?.click();
      byId('approve')?.click();
      page.decide('Rejected');
      await settle();
      expect(document.querySelectorAll('mat-dialog-container')).toHaveLength(1);
      const confirm = byId('confirm-dialog-confirm');
      // The second click of a double click on Approve: neither Confirm nor the backdrop reacts.
      vi.setSystemTime(Date.now() + DOUBLE_CLICK_MS - 1);
      confirm?.click();
      document.querySelector<HTMLElement>('.cdk-overlay-backdrop')?.click();
      await settle();
      expect(dialog()).not.toBeNull();
      noReviewRequest();
      vi.setSystemTime(Date.now() + 1);
      confirm?.click();
      confirm?.click();
      await settle();
      const request = reviewRequest(); // exactly one
      expect(disabled()).toEqual([true, true]);
      page.decide('Approved');
      await settle();
      expect(dialog()).toBeNull();
      request.flush({});
      await settle();
      expect(info).toHaveBeenCalledTimes(1);
    });

    it('a decision stops a YAML request that still runs', async () => {
      await harness.navigateByUrl('/reviews/A');
      await latest();
      const yaml = backend.expectOne(`${URL}/yaml`);
      const request = await send('approve');
      expect(yaml.cancelled).toBe(true);
      await fail(request, 400, { code: 'validation_failed', errors: { comment: ['Bad.'] } });
      expect(yamlRequests()).toHaveLength(0);
      await click('load-yaml');
      await answerYaml();
      expect(text('yaml-text')).toContain('hosts');
    });

    it('leaving the page does not cancel it: the result is a message', async () => {
      await open();
      const ok = await send('approve');
      await router.navigateByUrl('/other');
      expect(ok.cancelled).toBe(false);
      ok.flush({});
      await settle();
      expect(info).toHaveBeenCalledExactlyOnceWith('v2 of "Demo" was approved.');
      expect(router.url).toBe('/other');
    });

    it.each([
      [409, 'v2 of "Demo": Someone else already reviewed this version.'],
      [0, `v2 of "Demo": ${UNKNOWN}`],
    ])('a failure (%i) after leaving the page is a message too', async (status, message) => {
      await open();
      const request = await send('approve');
      await router.navigateByUrl('/other');
      await fail(request, status, { code: 'version_not_in_review' });
      expect(error).toHaveBeenCalledExactlyOnceWith(message);
      backend.expectNone(URL);
    });
  });

  describe('comment', () => {
    it.each(['', '  \n\u00a0'])('reject with the blank comment %j is stopped', async (value) => {
      await open();
      await type(value);
      await click('reject');
      expect(dialog()).toBeNull();
      expect(text('comment-error')).toBe('A comment is required to reject a version.');
      expect(document.activeElement).toBe(commentBox());
      // The rule is only for Reject.
      await click('approve');
      expect(dialog()).not.toBeNull();
      await click('confirm-dialog-cancel');
    });

    it.each(['approve', 'reject'])('%s with an invalid comment is stopped', async (action) => {
      await open();
      await type('😀'.repeat(2001));
      expect(text('comment-length')).toBe('2001 / 2000');
      await click(action);
      expect(dialog()).toBeNull();
      expect(text('comment-error')).toBe('Use at most 2000 characters.');
      await type('a\u0007');
      await click(action);
      expect(dialog()).toBeNull();
      expect(text('comment-error')).toContain('control characters');
    });

    it('400: `comment` at the field, other keys above the form; can be sent again', async () => {
      await open();
      await fail(await send('reject', 'Because'), 400, {
        code: 'validation_failed',
        errors: { comment: ['Too rude.'], decision: ['Unknown decision.'], '': ['Bad body.'] },
      });
      expect(text('comment-error')).toBe('Too rude.');
      expect(text('review-notice')).toBe(
        'Your decision was not saved. Unknown decision. Bad body.',
      );
      expect(commentBox().value).toBe('Because');
      expect(disabled()).toEqual([false, false]);
      backend.expectNone(URL);
      (await send('reject')).flush({});
      await settle();
      expect(router.url).toBe('/reviews');
    });

    it.each([
      [401, 'Your session has expired.'],
      [404, 'This version no longer exists.'],
      [413, 'The request is too large'],
      [418, 'Your decision was not saved.'],
    ])('%i: says so, keeps the comment and the form', async (status, message) => {
      await open();
      await fail(await send('reject', 'Because'), status);
      expect(text('review-notice')).toContain(message);
      expect(text('review-notice')).toContain('Your decision was not saved.');
      expect(commentBox().value).toBe('Because');
      expect(disabled()).toEqual([false, false]);
      expect(error).not.toHaveBeenCalled(); // no snackbar in addition
      expect(login).toHaveBeenCalledTimes(status === 401 ? 1 : 0);
      expect(warns()).toBe(true); // the login would lose the comment
    });
  });

  describe('the state has changed', () => {
    it('409 version_not_in_review: message, reload, comment kept, no YAML of Approved', async () => {
      await open();
      await notInReview(await send('reject', 'Because'));
      expect(text('review-progress')).toBe('Loading the version again…');
      await latest(reviewed('Approved'));
      expect(text('review-notice')).toBe('Someone else already reviewed this version.');
      expect(byId('review-form')).toBeNull();
      expect(text('no-review')).toBe('This version has already been reviewed.');
      expect(text('review')).toContain('Some Reviewer');
      expect(text('unsaved-comment')).toContain('Because');
      expect(warns()).toBe(true);
      expect(error).not.toHaveBeenCalled();
      // The copy that was loaded InReview is gone, and nothing is loaded without a click.
      expect(yamlRequests()).toHaveLength(0);
      expect(byId('yaml-text')).toBeNull();
      expect(text('show-yaml')).toContain('recorded as a download');
      await click('show-yaml');
      await answerYaml();
      expect(byId('yaml-text')).not.toBeNull();
    });

    it('409, rejected by someone else: its YAML is loaded again', async () => {
      await open();
      await notInReview(await send('approve'));
      await latest(reviewed('Rejected', 'No'));
      await answerYaml();
      expect(byId('unsaved-comment')).toBeNull();
      expect(warns()).toBe(false);
    });

    it.each([
      [403, 'self_review_forbidden', 'You cannot review a version you authored.'],
      [409, 'playbook_archived', 'The playbook is archived.'],
    ])('%i %s: the reason, reload', async (status, code, detail) => {
      await open();
      await fail(await send('approve', 'Fine'), status, { code, detail });
      await latest({ allowedActions: ['Download'] });
      await answerYaml();
      expect(text('review-notice')).toBe(`Your decision was not saved. ${detail}`);
      expect(byId('review-form')).toBeNull();
      expect(text('unsaved-comment')).toContain('Fine');
    });

    it('the reload fails: no decision until "Check status" has worked', async () => {
      await open();
      await notInReview(await send('approve'));
      await fail(backend.expectOne(URL), 500);
      expect(text('review-notice')).toContain(
        'Someone else already reviewed this version. The version could not be loaded again.',
      );
      expect(disabled()).toEqual([true, true]);
      await click('check-status');
      await latest(reviewed('Approved'));
      expect(text('review-notice')).toBe('Someone else already reviewed this version.');
      expect(yamlRequests()).toHaveLength(0);
    });
  });

  describe('unknown result', () => {
    const unread = async (request: TestRequest) => {
      request.error(new ProgressEvent('error'), { status: 201, statusText: 'Created' });
      await settle();
    };

    it.each([0, 500, 503])('%i: reads the version; the own review is a success', async (status) => {
      await open();
      await fail(await send('reject', 'Because'), status);
      expect(text('review-notice')).toBe(UNKNOWN);
      expect(disabled()).toEqual([true, true]);
      await latest(reviewed('Rejected', 'Because', 'r'));
      expect(info).toHaveBeenCalledExactlyOnceWith('v2 of "Demo" was rejected.');
      expect(error).not.toHaveBeenCalled();
      expect(router.url).toBe('/reviews');
    });

    it('a success that cannot be read is unknown too; Approved loads no YAML', async () => {
      await open();
      await unread(await send('approve'));
      await latest(reviewed('Approved', null, 'r'));
      expect(info).toHaveBeenCalledExactlyOnceWith('v2 of "Demo" was approved.');
      expect(yamlRequests()).toHaveLength(0);
    });

    it('still in review: "not saved so far", the same decision can be sent again', async () => {
      await open();
      await fail(await send('reject', 'Because'), 0);
      await latest();
      await answerYaml();
      expect(text('review-notice')).toBe(
        'Your decision has not been saved so far. You can decide again.',
      );
      expect(commentBox().value).toBe('Because');
      expect(disabled()).toEqual([false, false]);

      // The first request was only slow: the 409 is about the own review.
      await notInReview(await send('reject'));
      await latest(reviewed('Rejected', 'Because', 'r'));
      expect(info).toHaveBeenCalledExactlyOnceWith('v2 of "Demo" was rejected.');
      expect(router.url).toBe('/reviews');
    });

    it.each([
      ['another user', reviewed('Approved')],
      ['another decision', reviewed('Rejected', 'x', 'r')],
      ['another comment', reviewed('Approved', 'x', 'r')],
    ])('reviewed otherwise (%s): says so', async (_name, state) => {
      await open();
      await fail(await send('approve', 'Mine'), 0);
      await latest(state);
      if (state.status === 'Rejected') {
        await answerYaml();
      }
      expect(yamlRequests()).toHaveLength(0);
      expect(text('review-notice')).toBe(
        `This version has already been reviewed (${state.review?.decision} by Some Reviewer).`,
      );
      expect(info).not.toHaveBeenCalled();
      expect(text('unsaved-comment')).toContain('Mine');
    });

    it('no answer again: "Check status" repeats only the reading', async () => {
      await open();
      await fail(await send('approve'), 0);
      await fail(backend.expectOne(URL), 0);
      expect(text('review-notice')).toContain(`${UNKNOWN} The version could not be loaded again.`);
      expect(disabled()).toEqual([true, true]);
      await click('check-status');
      noReviewRequest();
      await latest();
      await answerYaml();
      expect(byId('check-status')).toBeNull();
      expect(disabled()).toEqual([false, false]);
    });

    it('a slow Approve wins over a later Reject: stays, says which one, keeps the comment', async () => {
      await open();
      await fail(await send('approve'), 0);
      await latest();
      await answerYaml();
      await notInReview(await send('reject', 'Changed my mind'));
      await latest(reviewed('Approved', null, 'r'));
      expect(info).not.toHaveBeenCalled();
      expect(router.url).toBe('/reviews/A');
      expect(text('review-notice')).toBe(
        'Your earlier decision (Approved) was saved, not the last one.',
      );
      expect(text('unsaved-comment')).toContain('Changed my mind');
      expect(yamlRequests()).toHaveLength(0);
    });

    it.each<[string, Partial<PlaybookVersion> | number, string | null, string | null]>([
      ['saved', reviewed('Approved', null, 'r'), 'v2 of "Demo" was approved.', null],
      ['not saved', {}, null, 'has not been saved so far'],
      ['by someone else', reviewed('Rejected', 'x'), null, 'Rejected by Some Reviewer'],
      ['no answer', 500, null, 'The version could not be loaded again.'],
    ])('leaving during the check still reports the result: %s', async (_name, answer, ok, bad) => {
      await open();
      await fail(await send('approve'), 0);
      const check = backend.expectOne(URL);
      await router.navigateByUrl('/other');
      expect(check.cancelled).toBe(false);
      if (typeof answer === 'number') {
        await fail(check, answer);
      } else {
        check.flush(version(answer));
        await settle();
      }
      expect(info.mock.calls).toEqual(ok ? [[ok]] : []);
      expect(error.mock.calls).toEqual(bad ? [[expect.stringContaining(bad)]] : []);
      expect(router.url).toBe('/other');
      expect(yamlRequests()).toHaveLength(0);
    });

    it('a 409 after leaving the page can be about the own first decision', async () => {
      await open();
      await fail(await send('approve'), 0);
      await latest();
      await answerYaml();
      const second = await send('approve');
      await router.navigateByUrl('/other');
      await notInReview(second);
      expect(error).toHaveBeenCalledExactlyOnceWith(`v2 of "Demo": ${UNKNOWN}`);
    });

    it('opening another version during the check does not change that version', async () => {
      await open();
      await fail(await send('approve'), 0);
      const check = backend.expectOne(URL);
      await router.navigateByUrl('/reviews/B');
      await settle();
      backend
        .expectOne(`${API}/versions/B`)
        .flush(version({ id: 'B', versionNumber: 5, allowedActions: ['Review'] }));
      await settle();
      check.flush(version(reviewed('Approved')));
      await settle();
      expect(document.querySelector('h1')?.textContent).toContain('v5');
      expect(byId('review-notice')).toBeNull();
      expect(error).toHaveBeenCalledTimes(1);
    });

    it('YAML cannot be loaded while the result is unknown', async () => {
      await harness.navigateByUrl('/reviews/A');
      await latest();
      const yaml = backend.expectOne(`${URL}/yaml`);
      const request = await send('approve');
      expect(yaml.cancelled).toBe(true);
      const loadDisabled = () => byId<HTMLButtonElement>('load-yaml')?.disabled;
      expect(loadDisabled()).toBe(true);
      await fail(request, 0);
      await fail(backend.expectOne(URL), 0);
      expect(loadDisabled()).toBe(true);
      // Not only the button is disabled: the request itself is refused.
      byId<HTMLButtonElement>('load-yaml')?.removeAttribute('disabled');
      await click('load-yaml');
      expect(yamlRequests()).toHaveLength(0);
      await click('check-status');
      await latest();
      await answerYaml();
      expect(text('yaml-text')).toContain('hosts');
    });

    it('a 403 after an unresolved decision keeps its own reason', async () => {
      await open();
      await fail(await send('approve'), 0);
      await latest();
      await answerYaml();
      await fail(await send('approve'), 403, { code: 'forbidden', detail: 'No role.' });
      await latest({ allowedActions: ['Download'] });
      await answerYaml();
      expect(text('review-notice')).toBe('Your decision was not saved. No role.');
    });
  });

  describe('without Review in allowedActions', () => {
    const DOWNLOAD: VersionAction[] = ['Download'];

    it.each<[string, Partial<PlaybookVersion>, Me | null, string]>([
      ['reviewed', reviewed('Rejected'), REVIEWER, 'already been reviewed'],
      ['draft', { status: 'Draft' }, REVIEWER, 'still a draft'],
      ['own', { createdBy: { id: 'r', displayName: 'Rita' } }, REVIEWER, 'your own version'],
      ['no role', {}, { ...REVIEWER, roles: ['Author'] }, 'Reviewer role'],
      ['unknown user', {}, null, 'You cannot review this version.'],
      ['another reason', {}, REVIEWER, 'You cannot review this version.'],
    ])('%s: content and reason, no form', async (_name, state, me, reason) => {
      TestBed.inject(CurrentUserService).me.set(me);
      await open({ ...state, allowedActions: DOWNLOAD });
      expect(byId('review-form')).toBeNull();
      expect([byId('approve'), byId('reject')]).toEqual([null, null]);
      expect(text('no-review')).toContain(reason);
      expect(byId('yaml-text')).not.toBeNull();
      expect(byId('queue-link') !== null).toBe(me?.roles.includes('Reviewer') ?? false);
    });

    it('allowedActions alone decides: the form for the own version and without the role', async () => {
      TestBed.inject(CurrentUserService).me.set({ ...REVIEWER, id: 'a', roles: ['Author'] });
      await open();
      expect(byId('review-form')).not.toBeNull();
      expect(byId('no-review')).toBeNull();
    });

    it('already Approved when opened: no YAML request until "Show YAML", then one', async () => {
      await open(reviewed('Approved'));
      expect(yamlRequests()).toHaveLength(0);
      expect(byId('load-yaml')).toBeNull();
      await click('show-yaml');
      await answerYaml();
      expect(yamlRequests()).toHaveLength(0);
    });
  });

  it('another version in the same route starts from the beginning', async () => {
    await open();
    await type('For A');
    await router.navigateByUrl('/reviews/B');
    await settle();
    expect(byId('review-form')).toBeNull();
    backend.expectOne(`${API}/versions/B`).flush(version({ id: 'B', versionNumber: 5 }));
    await settle();
    backend.expectOne(`${API}/versions/B/yaml`).flush(new Blob(['x']));
    expect(commentBox().value).toBe('');
    expect(warns()).toBe(false);
  });
});
