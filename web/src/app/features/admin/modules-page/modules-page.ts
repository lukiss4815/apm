import { HttpClient, HttpContext } from '@angular/common/http';
import { Component, computed, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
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
import { RouterLink } from '@angular/router';
import { finalize, Subscription } from 'rxjs';
import { ApiConfiguration } from '../../../api/generated/api-configuration';
import { listModules } from '../../../api/generated/fn/modules/list-modules';
import { updateModuleSettings } from '../../../api/generated/fn/modules/update-module-settings';
import { ModuleSummary } from '../../../api/generated/models/module-summary';
import { SKIP_NOT_FOUND_PAGE } from '../../../core/http/error.interceptor';
import { isResultUnknown, statusOf } from '../../../core/http/request-result';
import { AnsibleMarkup } from '../../../shared/ansible-markup/ansible-markup';
import { ConfirmDialog, ConfirmDialogData } from '../../../shared/confirm-dialog/confirm-dialog';
import { ModuleImport } from './module-import';

/**
 * `/admin/modules`: the catalog incl. disabled modules. A module has no `allowedActions` in the
 * contract: the Admin guard of the route decides about the page, and the API about every request
 * (frontend.md §1). So the actions are always rendered.
 */
@Component({
  selector: 'app-modules-page',
  imports: [
    RouterLink,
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
    AnsibleMarkup,
  ],
  templateUrl: './modules-page.html',
  styleUrl: '../admin-page.scss',
  host: { '(window:beforeunload)': 'onBeforeUnload($event)' },
})
export class ModulesPage {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ApiConfiguration);
  private readonly dialog = inject(MatDialog);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly import = inject(ModuleImport);

  protected readonly columns = ['fqcn', 'description', 'actions'];
  protected readonly modules = signal<ModuleSummary[] | null>(null);
  protected readonly failed = signal(false);
  protected readonly notice = signal<string | null>(null);
  private readonly changing = signal(false);
  /** One change at a time: the import loads the list again. */
  protected readonly blocked = computed(() => this.changing() || this.import.running());
  private request: Subscription | null = null;

  constructor() {
    this.load();
    this.import.finished.pipe(takeUntilDestroyed()).subscribe(() => this.load());
    this.destroyRef.onDestroy(() => {
      this.request?.unsubscribe();
      if (!this.import.running()) {
        this.import.outcome.set(null);
      }
    });
  }

  /** Reloading or closing the tab cancels the request, and the server aborts the import. */
  protected onBeforeUnload(event: BeforeUnloadEvent): void {
    if (this.import.running()) {
      event.preventDefault();
    }
  }

  protected toggle(module: ModuleSummary): void {
    if (!module.isEnabled) {
      this.setEnabled(module, true);
      return;
    }
    this.dialog
      .open<ConfirmDialog, ConfirmDialogData, boolean>(ConfirmDialog, {
        width: '560px',
        data: {
          title: 'Disable module',
          message:
            `Disable ${module.fqcn}? ` +
            'Drafts that contain it can no longer be saved, validated or submitted until the task is removed or the module is enabled again, even if they already passed validation. ' +
            'Submitted and approved versions are not affected. You can enable it again at any time.',
          confirmLabel: 'Disable',
        },
      })
      .afterClosed()
      .subscribe((confirmed) => {
        if (confirmed && !this.destroyRef.destroyed && !this.blocked()) {
          this.setEnabled(module, false);
        }
      });
  }

  protected load(): void {
    if (this.destroyRef.destroyed) {
      return;
    }
    this.request?.unsubscribe();
    this.failed.set(false);
    this.request = listModules(this.http, this.config.rootUrl, {
      includeDisabled: true,
    }).subscribe({
      next: (r) => this.modules.set(r.body),
      error: () => this.failed.set(true),
    });
  }

  private setEnabled({ fqcn }: ModuleSummary, isEnabled: boolean): void {
    this.changing.set(true);
    this.notice.set(null);
    updateModuleSettings(
      this.http,
      this.config.rootUrl,
      { fqcn, body: { isEnabled } },
      new HttpContext().set(SKIP_NOT_FOUND_PAGE, true),
    )
      .pipe(finalize(() => this.changing.set(false)))
      // Errors are shown by the interceptor; the list shows the state after both.
      .subscribe({
        next: () => this.load(),
        error: (err: unknown) => {
          if (isResultUnknown(statusOf(err))) {
            this.notice.set(
              `It is not known whether ${fqcn} was ${isEnabled ? 'enabled' : 'disabled'}. The list was loaded again.`,
            );
          }
          this.load();
        },
      });
  }
}
