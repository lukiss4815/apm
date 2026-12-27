import { HttpClient, HttpContext } from '@angular/common/http';
import {
  Component,
  computed,
  DestroyRef,
  effect,
  ElementRef,
  inject,
  input,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { MatButton } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatError, MatFormField, MatHint, MatLabel } from '@angular/material/form-field';
import { MatInput } from '@angular/material/input';
import { Router, RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';
import { ApiConfiguration } from '../../../api/generated/api-configuration';
import { createReview } from '../../../api/generated/fn/reviews/create-review';
import { getVersion } from '../../../api/generated/fn/versions/get-version';
import { PlaybookVersion } from '../../../api/generated/models/playbook-version';
import { ReviewDecision } from '../../../api/generated/models/review-decision';
import { CurrentUserService } from '../../../core/auth/current-user.service';
import { SKIP_ERROR_NOTIFICATION, SKIP_NOT_FOUND_PAGE } from '../../../core/http/error.interceptor';
import { NotificationService } from '../../../core/http/notification.service';
import { statusOf } from '../../../core/http/request-result';
import { ConfirmDialog, ConfirmDialogData } from '../../../shared/confirm-dialog/confirm-dialog';
import { applyServerErrors } from '../../../shared/form-validators/server-errors';
import { StatusChip } from '../../../shared/status-chip/status-chip';
import { VersionDetails } from '../../../shared/version-details/version-details';
import { VersionYamlState } from '../../../shared/version-yaml/version-yaml-state';
import {
  codePoints,
  COMMENT_MAX_LENGTH,
  commentError,
  commentValidator,
  isBlank,
} from '../review-comment';
import {
  ALREADY_REVIEWED,
  describeReviewFailure,
  isOwnReview,
  noReviewReason,
  RESULT_UNKNOWN,
  SentReview,
} from '../review-result';

/** The decisions sent while one version is shown; a request that outlives the page keeps its own. */
interface ReviewAttempts {
  /** Without a definite answer: the stored review may be one of them. */
  unresolved: SentReview[];
  last: SentReview | null;
  /** Why the last one failed; the notice adds what the version says now. */
  reason: string;
}

/** `/reviews/:versionId` (frontend.md §5): the content of a version and the decision about it. */
@Component({
  selector: 'app-review-page',
  imports: [
    RouterLink,
    ReactiveFormsModule,
    MatButton,
    MatFormField,
    MatLabel,
    MatHint,
    MatError,
    MatInput,
    StatusChip,
    VersionDetails,
  ],
  providers: [VersionYamlState],
  templateUrl: './review-page.html',
  styleUrl: './review-page.scss',
  host: { '(window:beforeunload)': 'onBeforeUnload($event)' },
})
export class ReviewPage {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ApiConfiguration);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly dialog = inject(MatDialog);
  private readonly notifications = inject(NotificationService);
  private readonly yaml = inject(VersionYamlState);
  protected readonly currentUser = inject(CurrentUserService);
  private readonly commentInput = viewChild<ElementRef<HTMLTextAreaElement>>('commentInput');

  /** Route parameter `:versionId`. */
  readonly versionId = input.required<string>();

  protected readonly version = signal<PlaybookVersion | null>(null);
  protected readonly loadFailed = signal(false);
  /** From the click on a decision until its result is known: a second decision is not possible. */
  protected readonly busy = signal<'confirming' | 'sending' | 'checking' | null>(null);
  protected readonly notice = signal<string | null>(null);
  /** The version could not be read again after a failed decision, so the shown state may be old. */
  protected readonly mustCheck = signal(false);
  protected readonly blocked = computed(() => this.busy() !== null || this.mustCheck());

  protected readonly form = new FormGroup({
    comment: new FormControl('', { nonNullable: true, validators: commentValidator }),
  });
  protected readonly commentMax = COMMENT_MAX_LENGTH;
  protected readonly commentError = commentError;
  protected readonly comment = toSignal(this.form.controls.comment.valueChanges, {
    initialValue: '',
  });
  protected readonly commentLength = computed(() => codePoints(this.comment()));
  /** A typed comment that is not stored with the review. */
  protected readonly hasUnsavedComment = computed(
    () =>
      !this.saved() &&
      !isBlank(this.comment()) &&
      this.version()?.review?.comment !== this.comment(),
  );
  protected readonly noReviewReason = computed(() => {
    const version = this.version();
    return version && noReviewReason(version, this.currentUser.me());
  });

  /** The decision is stored; the page is being left. */
  private readonly saved = signal(false);
  private attempts: ReviewAttempts = { unresolved: [], last: null, reason: '' };
  private versionRequest: Subscription | null = null;

  constructor() {
    effect(() => {
      const id = this.versionId();
      untracked(() => this.load(id));
    });
    this.destroyRef.onDestroy(() => this.versionRequest?.unsubscribe());
  }

  /** The form depends on this alone (frontend.md §1). */
  protected canReview(): boolean {
    return this.version()?.allowedActions.includes('Review') ?? false;
  }

  protected retry(): void {
    this.load(this.versionId());
  }

  /** The login after an expired session reloads the page, and the comment would be lost. */
  protected onBeforeUnload(event: BeforeUnloadEvent): void {
    if (this.hasUnsavedComment()) {
      event.preventDefault();
    }
  }

  protected decide(decision: ReviewDecision): void {
    const version = this.version();
    if (!version || this.blocked() || !this.canReview()) {
      return;
    }
    const control = this.form.controls.comment;
    // Removes the errors of the last attempt: the rules differ between the decisions.
    control.updateValueAndValidity();
    const blank = isBlank(control.value);
    if (decision === 'Rejected' && blank && control.valid) {
      control.setErrors({ required: true });
    }
    if (control.invalid) {
      control.markAsTouched();
      this.commentInput()?.nativeElement.focus();
      return;
    }
    const sent: SentReview = { decision, comment: blank ? null : control.value };
    const attempts = this.attempts;
    const verb = decision === 'Approved' ? 'Approve' : 'Reject';
    this.busy.set('confirming');
    this.dialog
      .open<ConfirmDialog, ConfirmDialogData, boolean>(ConfirmDialog, {
        data: {
          title: `${verb} version`,
          message: `${verb} ${nameOf(version)}? The decision is final: it cannot be changed or withdrawn.`,
          confirmLabel: verb,
          guardDoubleClick: true,
        },
      })
      .afterClosed()
      .subscribe((confirmed) => {
        if (!this.isShown(attempts)) {
          return;
        }
        if (confirmed) {
          this.send(version, attempts, sent);
        } else {
          this.busy.set(null);
        }
      });
  }

  /** Reads the version again after a check that failed. */
  protected checkAgain(): void {
    const version = this.version();
    if (version && !this.busy()) {
      this.readAgain(version, this.attempts);
    }
  }

  /** Never cancelled: leaving the page must not hide the result of a confirmed decision. */
  private send(version: PlaybookVersion, attempts: ReviewAttempts, sent: SentReview): void {
    attempts.last = sent;
    this.busy.set('sending');
    this.notice.set(null);
    // Once the version is Approved, a YAML request would be recorded as a download.
    this.yaml.pause();
    createReview(
      this.http,
      this.config.rootUrl,
      { versionId: version.id, body: sent },
      new HttpContext().set(SKIP_NOT_FOUND_PAGE, true).set(SKIP_ERROR_NOTIFICATION, true),
    ).subscribe({
      next: () => this.decided(version, attempts, sent),
      error: (err: unknown) => this.failed(version, attempts, sent, err),
    });
  }

  private decided(version: PlaybookVersion, attempts: ReviewAttempts, sent: SentReview): void {
    this.notifications.info(
      `${nameOf(version)} was ${sent.decision === 'Approved' ? 'approved' : 'rejected'}.`,
    );
    if (this.isShown(attempts)) {
      this.saved.set(true);
      // The queue is loaded when it opens. Back must not return to the finished review.
      void this.router.navigate(['/reviews'], { replaceUrl: true });
    }
  }

  private failed(
    version: PlaybookVersion,
    attempts: ReviewAttempts,
    sent: SentReview,
    err: unknown,
  ): void {
    const failure = describeReviewFailure(err);
    // After an unknown result the review in the way may be the user's own.
    const text =
      failure.text === ALREADY_REVIEWED && attempts.unresolved.length
        ? RESULT_UNKNOWN
        : failure.text;
    if (!this.isShown(attempts)) {
      this.notifications.error(`${nameOf(version)}: ${text}`);
      return;
    }
    this.notice.set(text);
    switch (failure.kind) {
      case 'invalid':
        this.busy.set(null);
        this.yaml.resume();
        this.notice.set([text, ...(applyServerErrors(this.form, err) ?? [])].join(' '));
        return;
      case 'final':
        this.busy.set(null);
        this.yaml.resume();
        return;
      case 'unknown':
        attempts.unresolved.push(sent);
        break;
    }
    attempts.reason = text;
    this.readAgain(version, attempts);
  }

  /** Never cancelled either: after the page was left, a snackbar tells what the version says. */
  private readAgain(version: PlaybookVersion, attempts: ReviewAttempts): void {
    this.busy.set('checking');
    getVersion(
      this.http,
      this.config.rootUrl,
      { versionId: version.id },
      new HttpContext().set(SKIP_NOT_FOUND_PAGE, true).set(SKIP_ERROR_NOTIFICATION, true),
    ).subscribe({
      next: ({ body: latest }) => {
        const me = this.currentUser.me();
        const own = attempts.unresolved.find((sent) => isOwnReview(latest.review, sent, me));
        // An earlier decision that was only slow is not what the user wants now: stay and say so.
        if (own && isOwnReview(latest.review, attempts.last ?? own, me)) {
          this.decided(latest, attempts, own);
          return;
        }
        const text = outcomeText(latest, attempts, own);
        if (!this.isShown(attempts)) {
          this.notifications.error(`${nameOf(version)}: ${text}`);
          return;
        }
        this.busy.set(null);
        this.mustCheck.set(false);
        this.show(latest);
        this.notice.set(text);
      },
      error: (err: unknown) => {
        const problem =
          statusOf(err) === 404
            ? 'This version no longer exists.'
            : 'The version could not be loaded again.';
        const text = `${attempts.reason} ${problem}`;
        if (!this.isShown(attempts)) {
          this.notifications.error(`${nameOf(version)}: ${text}`);
          return;
        }
        this.busy.set(null);
        this.mustCheck.set(true);
        this.notice.set(text);
      },
    });
  }

  private show(version: PlaybookVersion): void {
    this.version.set(version);
    this.yaml.open(version);
  }

  /** `false` after the page was left or another version was opened. */
  private isShown(attempts: ReviewAttempts): boolean {
    return !this.destroyRef.destroyed && this.attempts === attempts;
  }

  private load(id: string): void {
    // A late response of an earlier id must not overwrite this one.
    this.versionRequest?.unsubscribe();
    this.version.set(null);
    this.yaml.close();
    this.form.reset();
    this.attempts = { unresolved: [], last: null, reason: '' };
    this.busy.set(null);
    this.notice.set(null);
    this.mustCheck.set(false);
    this.saved.set(false);
    this.loadFailed.set(false);
    // Main resource of the route: a 404 opens the not-found page (error interceptor);
    // any other error is shown here with a Retry (the interceptor shows the message).
    this.versionRequest = getVersion(this.http, this.config.rootUrl, { versionId: id }).subscribe({
      next: (r) => this.show(r.body),
      error: () => this.loadFailed.set(true),
    });
  }
}

function nameOf(version: PlaybookVersion): string {
  return `v${version.versionNumber} of "${version.playbookName}"`;
}

/** `own`: the stored review is this earlier decision of the user, not the last one. */
function outcomeText(
  latest: PlaybookVersion,
  { reason }: ReviewAttempts,
  own: SentReview | undefined,
): string {
  if (own) {
    return `Your earlier decision (${own.decision}) was saved, not the last one.`;
  }
  if (reason !== RESULT_UNKNOWN) {
    return reason;
  }
  if (latest.review) {
    const { decision, reviewer } = latest.review;
    return `This version has already been reviewed (${decision} by ${reviewer.displayName}).`;
  }
  const notYet = 'Your decision has not been saved so far.';
  return latest.allowedActions.includes('Review') ? `${notYet} You can decide again.` : notYet;
}
