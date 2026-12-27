import { HttpErrorResponse } from '@angular/common/http';
import { Me } from '../../api/generated/models/me';
import { PlaybookVersion } from '../../api/generated/models/playbook-version';
import { Review } from '../../api/generated/models/review';
import { ReviewDecision } from '../../api/generated/models/review-decision';
import { toProblemDetails } from '../../core/http/problem-details';
import { isResultUnknown, statusOf } from '../../core/http/request-result';

/** A decision as it was sent. */
export interface SentReview {
  decision: ReviewDecision;
  comment: string | null;
}

export const NOT_SAVED = 'Your decision was not saved.';
export const RESULT_UNKNOWN = 'It is not known whether your decision was saved.';
export const ALREADY_REVIEWED = 'Someone else already reviewed this version.';

export interface ReviewFailure {
  kind:
    | 'invalid' // 400: the messages belong to the form
    | 'changed' // the state or the permissions have changed: read the version again
    | 'unknown' // the decision may have been saved: read the version again
    | 'final'; // nothing more to do
  text: string;
}

/** What a failed `createReview` means (frontend.md §5). */
export function describeReviewFailure(err: unknown): ReviewFailure {
  const status = statusOf(err);
  const problem = err instanceof HttpErrorResponse ? toProblemDetails(err) : null;
  if (isResultUnknown(status)) {
    return { kind: 'unknown', text: RESULT_UNKNOWN };
  }
  switch (status) {
    case 400:
      return { kind: 'invalid', text: NOT_SAVED };
    case 401:
      return {
        kind: 'final',
        text: `Your session has expired. ${NOT_SAVED} The login reloads this page, so copy your comment first.`,
      };
    case 403:
      return {
        kind: 'changed',
        text: `${NOT_SAVED} ${problem?.detail ?? 'You are not allowed to do this.'}`,
      };
    case 404:
      return { kind: 'final', text: `${NOT_SAVED} This version no longer exists.` };
    case 409:
      return {
        kind: 'changed',
        text:
          problem?.code === 'version_not_in_review'
            ? ALREADY_REVIEWED
            : `${NOT_SAVED} ${problem?.detail ?? 'The request conflicts with the current state.'}`,
      };
    case 413:
      return { kind: 'final', text: `${NOT_SAVED} The request is too large (limit 1 MB).` };
  }
  return { kind: 'final', text: NOT_SAVED };
}

/** Is the stored review the one that was sent? The API stores the comment exactly as sent. */
export function isOwnReview(review: Review | null, sent: SentReview, me: Me | null): boolean {
  return (
    review !== null &&
    review.reviewer.id === me?.id &&
    review.decision === sent.decision &&
    review.comment === sent.comment
  );
}

/**
 * Why there is no decision form. Only an explanation: `Review` in `allowedActions` alone decides
 * about the form (frontend.md §1).
 */
export function noReviewReason(version: PlaybookVersion, me: Me | null): string {
  if (version.review) {
    return 'This version has already been reviewed.';
  }
  if (version.status === 'Draft') {
    return 'This version is still a draft. It has not been submitted for review.';
  }
  if (version.createdBy.id === me?.id) {
    return 'You cannot review your own version. Another Reviewer has to decide.';
  }
  if (me && !me.roles.includes('Reviewer')) {
    return 'Only users with the Reviewer role can approve or reject a version.';
  }
  return 'You cannot review this version.';
}
