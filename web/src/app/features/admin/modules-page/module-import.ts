import { HttpClient, HttpContext, HttpErrorResponse } from '@angular/common/http';
import { inject, Injectable, signal } from '@angular/core';
import { Subject } from 'rxjs';
import { ApiConfiguration } from '../../../api/generated/api-configuration';
import { importModules } from '../../../api/generated/fn/modules/import-modules';
import { SKIP_ERROR_NOTIFICATION, SKIP_NOT_FOUND_PAGE } from '../../../core/http/error.interceptor';
import { NotificationService } from '../../../core/http/notification.service';
import { toProblemDetails } from '../../../core/http/problem-details';
import {
  ansibleServiceFailure,
  isResultUnknown,
  statusOf,
} from '../../../core/http/request-result';

export interface ImportOutcome {
  kind: 'done' | 'failed' | 'unknown';
  text: string;
}

const NOT_IMPORTED = 'The modules were not imported. Nothing was changed.';

/**
 * The module import (`importModules`). It can take longer than a visit to the page, and cancelling
 * the request would abort it on the server. So the state lives here, not in the page.
 */
@Injectable({ providedIn: 'root' })
export class ModuleImport {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ApiConfiguration);
  private readonly notifications = inject(NotificationService);

  readonly running = signal(false);
  readonly outcome = signal<ImportOutcome | null>(null);
  /** Emits after every import; without a subscriber (the page was left) a snackbar reports it. */
  readonly finished = new Subject<void>();

  start(): void {
    if (this.running()) {
      return;
    }
    this.running.set(true);
    this.outcome.set(null);
    importModules(
      this.http,
      this.config.rootUrl,
      {},
      new HttpContext().set(SKIP_ERROR_NOTIFICATION, true).set(SKIP_NOT_FOUND_PAGE, true),
    ).subscribe({
      next: ({ body }) =>
        this.finish({
          kind: 'done',
          text: `Imported ${body.imported} modules (ansible-core ${body.ansibleCore}).`,
        }),
      error: (err: unknown) => this.finish(describeImportFailure(err)),
    });
  }

  private finish(outcome: ImportOutcome): void {
    this.running.set(false);
    this.outcome.set(outcome);
    if (this.finished.observed) {
      this.finished.next();
    } else if (outcome.kind === 'done') {
      this.notifications.info(outcome.text);
    } else {
      this.notifications.error(outcome.text);
    }
  }
}

/** What a failed import means (frontend.md §5). */
export function describeImportFailure(err: unknown): ImportOutcome {
  const tooling = ansibleServiceFailure(err);
  if (tooling) {
    return {
      kind: 'failed',
      text: `${NOT_IMPORTED} ${tooling.reason} Try again in ${tooling.seconds} s.`,
    };
  }
  const status = statusOf(err);
  if (isResultUnknown(status)) {
    return {
      kind: 'unknown',
      text: 'It is not known whether the import finished. It may still be running.',
    };
  }
  const detail = err instanceof HttpErrorResponse ? toProblemDetails(err)?.detail : null;
  switch (status) {
    case 401:
      return { kind: 'failed', text: `Your session has expired. ${NOT_IMPORTED}` };
    case 403:
      return {
        kind: 'failed',
        text: `${NOT_IMPORTED} ${detail ?? 'You are not allowed to do this.'}`,
      };
  }
  return { kind: 'failed', text: detail ? `${NOT_IMPORTED} ${detail}` : NOT_IMPORTED };
}
