import { HttpClient, HttpContext } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { MatButton } from '@angular/material/button';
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
import { finalize, Subscription } from 'rxjs';
import { ApiConfiguration } from '../../../api/generated/api-configuration';
import { archiveHostGroup } from '../../../api/generated/fn/host-groups/archive-host-group';
import { listHostGroups } from '../../../api/generated/fn/host-groups/list-host-groups';
import { HostGroup } from '../../../api/generated/models/host-group';
import { HostGroupAction } from '../../../api/generated/models/host-group-action';
import { SKIP_NOT_FOUND_PAGE } from '../../../core/http/error.interceptor';
import { isResultUnknown, statusOf } from '../../../core/http/request-result';
import { ConfirmDialog, ConfirmDialogData } from '../../../shared/confirm-dialog/confirm-dialog';
import { HostGroupDialog } from '../host-group-dialog/host-group-dialog';

/** `/admin/host-groups`: all groups incl. archived; the row actions follow `allowedActions`. */
@Component({
  selector: 'app-host-groups-page',
  imports: [
    MatButton,
    MatIcon,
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
  ],
  templateUrl: './host-groups-page.html',
  styleUrl: '../admin-page.scss',
})
export class HostGroupsPage {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ApiConfiguration);
  private readonly dialog = inject(MatDialog);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly columns = ['name', 'description', 'actions'];
  protected readonly groups = signal<HostGroup[] | null>(null);
  protected readonly failed = signal(false);
  protected readonly busy = signal(false);
  protected readonly notice = signal<string | null>(null);
  private request: Subscription | null = null;

  constructor() {
    this.load();
    this.destroyRef.onDestroy(() => this.request?.unsubscribe());
  }

  protected can(group: HostGroup, action: HostGroupAction): boolean {
    return group.allowedActions.includes(action);
  }

  protected create(): void {
    this.openForm(null);
  }

  protected edit(group: HostGroup): void {
    this.openForm(group);
  }

  protected archive(group: HostGroup): void {
    this.dialog
      .open<ConfirmDialog, ConfirmDialogData, boolean>(ConfirmDialog, {
        width: '560px',
        data: {
          title: 'Archive host group',
          message:
            `Archive the host group "${group.name}"? This cannot be undone. ` +
            'The name stays taken forever: no new group can ever use it. ' +
            'The group can no longer be added to a draft, and drafts that use it cannot be submitted until it is removed. ' +
            'Submitted versions keep it.',
          confirmLabel: 'Archive',
          guardDoubleClick: true,
        },
      })
      .afterClosed()
      .subscribe((confirmed) => {
        if (!confirmed || this.destroyRef.destroyed) {
          return;
        }
        this.busy.set(true);
        this.notice.set(null);
        archiveHostGroup(
          this.http,
          this.config.rootUrl,
          { groupId: group.id },
          new HttpContext().set(SKIP_NOT_FOUND_PAGE, true),
        )
          .pipe(finalize(() => this.busy.set(false)))
          // Errors are shown by the interceptor; the list shows the state after both.
          .subscribe({
            next: () => this.load(),
            error: (err: unknown) => {
              if (isResultUnknown(statusOf(err))) {
                this.notice.set(
                  `It is not known whether "${group.name}" was archived. The list was loaded again.`,
                );
              }
              this.load();
            },
          });
      });
  }

  protected load(): void {
    if (this.destroyRef.destroyed) {
      return;
    }
    this.request?.unsubscribe();
    this.failed.set(false);
    this.request = listHostGroups(this.http, this.config.rootUrl, {
      includeArchived: true,
    }).subscribe({
      next: (r) => this.groups.set(r.body),
      error: () => this.failed.set(true),
    });
  }

  private openForm(group: HostGroup | null): void {
    this.notice.set(null);
    this.dialog
      .open<HostGroupDialog, HostGroup | null, HostGroup>(HostGroupDialog, {
        data: group,
        width: '560px',
      })
      .afterClosed()
      // Also after Cancel: an attempt without a definite answer may have changed the list.
      .subscribe(() => this.load());
  }
}
