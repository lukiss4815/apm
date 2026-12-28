import { HttpClient, HttpContext, HttpErrorResponse } from '@angular/common/http';
import { DatePipe } from '@angular/common';
import { Component, DestroyRef, effect, inject, input, signal, untracked } from '@angular/core';
import { MatAnchor, MatButton } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatIcon } from '@angular/material/icon';
import {
  MatCell,
  MatCellDef,
  MatColumnDef,
  MatHeaderCell,
  MatHeaderCellDef,
  MatHeaderRow,
  MatHeaderRowDef,
  MatRow,
  MatRowDef,
  MatTable,
} from '@angular/material/table';
import { MatTooltip } from '@angular/material/tooltip';
import { Router, RouterLink } from '@angular/router';
import { finalize, Subscription } from 'rxjs';
import { ApiConfiguration } from '../../../api/generated/api-configuration';
import { archivePlaybook } from '../../../api/generated/fn/playbooks/archive-playbook';
import { getPlaybook } from '../../../api/generated/fn/playbooks/get-playbook';
import { createDraft } from '../../../api/generated/fn/versions/create-draft';
import { listVersions } from '../../../api/generated/fn/versions/list-versions';
import { Playbook } from '../../../api/generated/models/playbook';
import { PlaybookAction } from '../../../api/generated/models/playbook-action';
import { VersionSummary } from '../../../api/generated/models/version-summary';
import { CurrentUserService } from '../../../core/auth/current-user.service';
import { SKIP_NOT_FOUND_PAGE } from '../../../core/http/error.interceptor';
import { ConfirmDialog, ConfirmDialogData } from '../../../shared/confirm-dialog/confirm-dialog';
import { StatusChip } from '../../../shared/status-chip/status-chip';
import { VersionYamlService } from '../../../shared/version-yaml/version-yaml';
import { EditPlaybookDialog } from '../edit-playbook-dialog/edit-playbook-dialog';

/**
 * `/playbooks/:id`: header, latest approved version, version history and the playbook actions.
 * Actions are shown only when listed in `allowedActions`; Download is always allowed (D-15).
 */
@Component({
  selector: 'app-playbook-page',
  imports: [
    RouterLink,
    DatePipe,
    MatAnchor,
    MatButton,
    MatIcon,
    MatTooltip,
    MatTable,
    MatColumnDef,
    MatHeaderCell,
    MatHeaderCellDef,
    MatCell,
    MatCellDef,
    MatHeaderRow,
    MatHeaderRowDef,
    MatRow,
    MatRowDef,
    StatusChip,
  ],
  templateUrl: './playbook-page.html',
  styleUrl: './playbook-page.scss',
})
export class PlaybookPage {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ApiConfiguration);
  private readonly router = inject(Router);
  private readonly dialog = inject(MatDialog);
  private readonly yaml = inject(VersionYamlService);
  /** Only for the link to the admin screen (navigation, frontend.md §1). */
  protected readonly currentUser = inject(CurrentUserService);

  /** Route parameter `:id`. */
  readonly id = input.required<string>();

  protected readonly playbook = signal<Playbook | null>(null);
  protected readonly versions = signal<VersionSummary[] | null>(null);
  protected readonly versionsFailed = signal(false);
  protected readonly loadFailed = signal(false);
  protected readonly busy = signal(false);
  /** Version ids with a download in progress (one busy state per row). */
  protected readonly downloading = signal<ReadonlySet<string>>(new Set());
  /** Requests of the current load; cancelled when the route id changes or on reload. */
  private loadSub = new Subscription();
  protected readonly columns = [
    'version',
    'status',
    'createdBy',
    'created',
    'submitted',
    'reviewed',
    'download',
  ];

  constructor() {
    effect(() => {
      const id = this.id();
      untracked(() => {
        this.playbook.set(null);
        this.versions.set(null);
        this.load(id);
      });
    });
    inject(DestroyRef).onDestroy(() => this.loadSub.unsubscribe());
  }

  protected can(action: PlaybookAction): boolean {
    return this.playbook()?.allowedActions.includes(action) ?? false;
  }

  protected isDownloading(versionId: string): boolean {
    return this.downloading().has(versionId);
  }

  protected retry(): void {
    this.load(this.id());
  }

  protected download(versionId: string, versionNumber: number): void {
    if (this.isDownloading(versionId)) {
      return;
    }
    this.downloading.update((ids) => new Set(ids).add(versionId));
    this.yaml
      .download(versionId, versionNumber)
      .pipe(
        finalize(() =>
          this.downloading.update((ids) => {
            const next = new Set(ids);
            next.delete(versionId);
            return next;
          }),
        ),
      )
      .subscribe();
  }

  protected edit(): void {
    const playbook = this.playbook();
    if (!playbook) {
      return;
    }
    this.dialog
      .open<EditPlaybookDialog, Playbook, Playbook>(EditPlaybookDialog, {
        data: playbook,
        width: '560px',
      })
      .afterClosed()
      .subscribe((updated) => {
        if (updated) {
          this.playbook.set(updated);
        } else {
          // Cancelled, or failed (403/404/409 shown by the interceptor): allowedActions may differ.
          this.load(playbook.id);
        }
      });
  }

  protected archive(): void {
    const playbook = this.playbook();
    if (!playbook) {
      return;
    }
    this.dialog
      .open<ConfirmDialog, ConfirmDialogData, boolean>(ConfirmDialog, {
        data: {
          title: 'Archive playbook',
          message: `Archive "${playbook.name}"? Archiving cannot be undone; no new drafts can be created.`,
          confirmLabel: 'Archive',
        },
      })
      .afterClosed()
      .subscribe((confirmed) => {
        if (!confirmed) {
          return;
        }
        this.busy.set(true);
        archivePlaybook(this.http, this.config.rootUrl, { playbookId: playbook.id })
          .pipe(finalize(() => this.busy.set(false)))
          // Success and failure (shown by the interceptor) both reload the playbook.
          .subscribe({
            next: () => this.load(playbook.id),
            error: () => this.load(playbook.id),
          });
      });
  }

  protected createDraft(): void {
    const playbook = this.playbook();
    if (!playbook) {
      return;
    }
    this.busy.set(true);
    createDraft(this.http, this.config.rootUrl, { playbookId: playbook.id })
      .pipe(finalize(() => this.busy.set(false)))
      .subscribe({
        next: (r) => void this.router.navigate(['/versions', r.body.id, 'edit']),
        error: () => this.load(playbook.id),
      });
  }

  private load(id: string): void {
    // A late response of an earlier load (other id) must not overwrite this one.
    this.loadSub.unsubscribe();
    this.loadSub = new Subscription();
    this.loadFailed.set(false);
    this.versionsFailed.set(false);
    // Main resource of the route: a 404 opens the not-found page (error interceptor);
    // any other error is shown here with a Retry (the interceptor shows the message).
    this.loadSub.add(
      getPlaybook(this.http, this.config.rootUrl, { playbookId: id }).subscribe({
        next: (r) => this.playbook.set(r.body),
        error: () => this.loadFailed.set(true),
      }),
    );
    this.loadSub.add(
      listVersions(
        this.http,
        this.config.rootUrl,
        { playbookId: id },
        new HttpContext().set(SKIP_NOT_FOUND_PAGE, true),
      ).subscribe({
        next: (r) => this.versions.set(r.body),
        error: (err: unknown) => {
          // A 404 here means the playbook is gone – getPlaybook shows the not-found page.
          if (!(err instanceof HttpErrorResponse && err.status === 404)) {
            this.versionsFailed.set(true);
          }
        },
      }),
    );
  }
}
