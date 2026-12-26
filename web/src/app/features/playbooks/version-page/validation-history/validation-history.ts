import { DatePipe } from '@angular/common';
import { HttpClient, HttpContext } from '@angular/common/http';
import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { MatButton } from '@angular/material/button';
import { Subscription } from 'rxjs';
import { ApiConfiguration } from '../../../../api/generated/api-configuration';
import { listValidations } from '../../../../api/generated/fn/validation/list-validations';
import { PlaybookVersion } from '../../../../api/generated/models/playbook-version';
import { ValidationRun } from '../../../../api/generated/models/validation-run';
import { SKIP_NOT_FOUND_PAGE } from '../../../../core/http/error.interceptor';
import { ValidationRunView } from '../../../../shared/validation-run/validation-run';

/** The runs of one validation: they share `createdAt` (ansible-integration.md §6.3). */
interface Entry {
  createdAt: string;
  runs: ValidationRun[];
  /** Checked exactly the YAML that the version has now. */
  current: boolean;
  taskNames: string[];
  lintSkipped: boolean;
}

/** Validation runs of a version, newest first (`listValidations`, frontend.md §5). */
@Component({
  selector: 'app-validation-history',
  imports: [DatePipe, MatButton, ValidationRunView],
  template: `
    @if (failed()) {
      <p class="muted" data-testid="history-failed">The validation history could not be loaded.</p>
      <button mat-stroked-button type="button" (click)="load()" data-testid="history-retry">
        Retry
      </button>
    } @else if (runs() === null) {
      <p class="muted" data-testid="history-loading">Loading the validation history…</p>
    } @else {
      @for (entry of entries(); track entry.createdAt) {
        <div class="entry" data-testid="history-entry">
          <h3>
            {{ entry.createdAt | date: 'yyyy-MM-dd HH:mm:ss' }}
            @if (entry.current) {
              <span class="muted" data-testid="history-current">– current content</span>
            }
          </h3>
          @for (run of entry.runs; track run.id) {
            <app-validation-run [run]="run" [showIssues]="true" [taskNames]="entry.taskNames" />
          }
          @if (entry.lintSkipped) {
            <p class="muted" data-testid="lint-skipped">
              <strong>ansible-lint</strong> was not run, because the syntax check failed.
            </p>
          }
        </div>
      } @empty {
        <p class="muted" data-testid="history-empty">No validation runs.</p>
      }
    }
  `,
  styles: `
    .entry {
      padding: 8px 0;
      border-top: 1px solid var(--mat-sys-outline-variant);
    }
    h3 {
      margin: 0 0 4px;
      font: var(--mat-sys-title-small);
    }
    p {
      margin: 4px 0;
    }
    .muted {
      color: var(--mat-sys-on-surface-variant);
    }
  `,
})
export class ValidationHistory {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ApiConfiguration);

  readonly version = input.required<PlaybookVersion>();

  protected readonly runs = signal<ValidationRun[] | null>(null);
  protected readonly failed = signal(false);

  protected readonly entries = computed<Entry[]>(() => {
    const runs = this.runs() ?? [];
    const { validation, tasks } = this.version();
    // Passed and Failed are about the current YAML, so the latest run carries its hash. In any
    // other state no run is known to belong to the current content.
    const hash = ['Passed', 'Failed'].includes(validation.status)
      ? runs.find((run) => run.createdAt === validation.checkedAt)?.yamlSha256
      : undefined;
    const names = tasks.map((task) => task.name);
    return [...new Set(runs.map((run) => run.createdAt))].map((createdAt) => {
      const own = runs.filter((run) => run.createdAt === createdAt);
      const current = own.every((run) => run.yamlSha256 === hash);
      return {
        createdAt,
        current,
        // The positions of an older run belong to its own content, not to the tasks of today.
        taskNames: current ? names : [],
        // The order in which the tools ran.
        runs: [
          ...own.filter((run) => run.tool === 'syntax-check'),
          ...own.filter((run) => run.tool !== 'syntax-check'),
        ],
        lintSkipped: own.every((run) => run.tool === 'syntax-check' && !run.success),
      };
    });
  });

  private request: Subscription | null = null;

  constructor() {
    effect((onCleanup) => {
      this.version();
      untracked(() => this.load());
      onCleanup(() => this.request?.unsubscribe());
    });
  }

  protected load(): void {
    this.request?.unsubscribe();
    this.failed.set(false);
    this.runs.set(null);
    const { id, validation } = this.version();
    if (validation.status === 'NotRun') {
      this.runs.set([]);
      return;
    }
    // A secondary request: its 404 must not open the not-found page (frontend.md §7).
    this.request = listValidations(
      this.http,
      this.config.rootUrl,
      { versionId: id },
      new HttpContext().set(SKIP_NOT_FOUND_PAGE, true),
    ).subscribe({
      next: (r) => this.runs.set(r.body),
      error: () => this.failed.set(true),
    });
  }
}
