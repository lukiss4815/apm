import { HttpClient, HttpContext, HttpErrorResponse } from '@angular/common/http';
import { DestroyRef, inject, Injectable, signal } from '@angular/core';
import {
  catchError,
  debounceTime,
  EMPTY,
  filter,
  map,
  merge,
  Observable,
  startWith,
  Subject,
  Subscription,
  switchMap,
  takeUntil,
  throwError,
  timer,
} from 'rxjs';
import { ApiConfiguration } from '../../api/generated/api-configuration';
import { previewVersionYaml } from '../../api/generated/fn/versions/preview-version-yaml';
import { YamlPreview } from '../../api/generated/models/yaml-preview';
import {
  RATE_LIMIT_RETRY_AFTER_FALLBACK,
  SKIP_ERROR_NOTIFICATION,
  SKIP_NOT_FOUND_PAGE,
} from '../../core/http/error.interceptor';
import { retryAfterSeconds } from '../../core/http/problem-details';
import { captureState, EditorForm, SentState } from './editor-form';

export const PREVIEW_DEBOUNCE_MS = 300;

export interface PreviewAnswer {
  sent: SentState;
  errors: YamlPreview['errors'];
}

/**
 * Live preview of the open draft (frontend.md §6): 300 ms after a change, only the newest request
 * counts. Errors are shown in the panel only and keep the last YAML. Provided by the editor page.
 */
@Injectable()
export class DraftPreview {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ApiConfiguration);

  readonly yaml = signal<string | null>(null);
  readonly unavailable = signal(false);
  /** Level-1 errors of the answered state (empty = none). */
  readonly answers = new Subject<PreviewAnswer>();

  private readonly resumed = new Subject<void>();
  private subscription: Subscription | null = null;
  /** The state that was requested last; `null` after an error, so it can be requested again. */
  private requested: string | null = null;
  /**
   * Set by `pause()`: every further request would start the login again,
   * while the user is copying the changes that can no longer be saved.
   */
  private stopped = false;

  constructor() {
    inject(DestroyRef).onDestroy(() => this.close());
  }

  /** Starts with the state of the form, then follows its changes. */
  open(versionId: string, form: EditorForm): void {
    this.close();
    const changes = merge(form.valueChanges, this.resumed);
    this.subscription = changes
      .pipe(
        startWith(null),
        debounceTime(PREVIEW_DEBOUNCE_MS),
        filter(() => !this.stopped),
        map(() => captureState(form, true)),
        // Not every event is a change of the state (e.g. opening a task builds its controls).
        filter((sent) => sent.json !== this.requested),
        switchMap((sent) => this.request(versionId, sent, changes)),
      )
      .subscribe(({ sent, preview }) => {
        this.unavailable.set(false);
        this.yaml.set(preview.yaml);
        this.answers.next({ sent, errors: preview.errors });
      });
  }

  close(): void {
    this.subscription?.unsubscribe();
    this.subscription = null;
    this.requested = null;
    this.stopped = false;
    this.unavailable.set(false);
    this.yaml.set(null);
  }

  /** The session has expired (401), here or in another request of the editor. */
  pause(): void {
    this.stopped = true;
  }

  /** After a successful save the session works again. */
  resume(): void {
    if (this.stopped) {
      this.stopped = false;
      this.resumed.next();
    }
  }

  /** Requests the same state again: the playbook was renamed, so its YAML is another one. */
  refresh(): void {
    this.requested = null;
    this.resumed.next();
  }

  private request(
    versionId: string,
    sent: SentState,
    changes: Observable<unknown>,
  ): Observable<{ sent: SentState; preview: YamlPreview }> {
    const call = previewVersionYaml(
      this.http,
      this.config.rootUrl,
      { versionId, body: sent.body },
      new HttpContext().set(SKIP_ERROR_NOTIFICATION, true).set(SKIP_NOT_FOUND_PAGE, true),
    );
    this.requested = sent.json;
    return call.pipe(
      catchError((err: unknown) => {
        if (!(err instanceof HttpErrorResponse && err.status === 429)) {
          return throwError(() => err);
        }
        this.fail(err);
        // One retry; any newer change cancels it at once.
        return timer(retryAfterSeconds(err, RATE_LIMIT_RETRY_AFTER_FALLBACK) * 1000).pipe(
          takeUntil(changes),
          switchMap(() => {
            this.requested = sent.json;
            return call;
          }),
        );
      }),
      catchError((err: unknown) => {
        this.fail(err);
        return EMPTY;
      }),
      map((r) => ({ sent, preview: r.body })),
    );
  }

  private fail(err: unknown): void {
    this.requested = null;
    this.unavailable.set(true);
    if (err instanceof HttpErrorResponse && err.status === 401) {
      this.pause();
    }
  }
}
