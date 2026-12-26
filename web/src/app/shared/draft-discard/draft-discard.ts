import { HttpClient, HttpContext, HttpErrorResponse } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { MatDialog } from '@angular/material/dialog';
import { catchError, map, Observable, of, throwError } from 'rxjs';
import { ApiConfiguration } from '../../api/generated/api-configuration';
import { deleteDraft } from '../../api/generated/fn/versions/delete-draft';
import { PlaybookVersion } from '../../api/generated/models/playbook-version';
import { SKIP_NOT_FOUND_PAGE } from '../../core/http/error.interceptor';
import { ConfirmDialog, ConfirmDialogData } from '../confirm-dialog/confirm-dialog';

/** "Discard draft" of the editor and of the version view (frontend.md §5, §6). */
@Injectable({ providedIn: 'root' })
export class DraftDiscard {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ApiConfiguration);
  private readonly dialog = inject(MatDialog);

  confirm(version: PlaybookVersion): Observable<boolean> {
    return this.dialog
      .open<ConfirmDialog, ConfirmDialogData, boolean>(ConfirmDialog, {
        data: {
          title: 'Discard draft',
          message: `Discard the draft v${version.versionNumber} of "${version.playbookName}"? It is deleted with all its changes. This cannot be undone.`,
          confirmLabel: 'Discard',
        },
      })
      .afterClosed()
      .pipe(map((confirmed) => confirmed === true));
  }

  /** A 404 is a success too: the draft is already gone. */
  delete(versionId: string): Observable<void> {
    return deleteDraft(
      this.http,
      this.config.rootUrl,
      { versionId },
      new HttpContext().set(SKIP_NOT_FOUND_PAGE, true),
    ).pipe(
      map(() => undefined),
      catchError((err: unknown) =>
        err instanceof HttpErrorResponse && err.status === 404
          ? of(undefined)
          : throwError(() => err),
      ),
    );
  }
}
