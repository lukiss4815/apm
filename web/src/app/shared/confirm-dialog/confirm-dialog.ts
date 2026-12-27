import { Component, inject } from '@angular/core';
import { MatButton } from '@angular/material/button';
import {
  MAT_DIALOG_DATA,
  MatDialogActions,
  MatDialogClose,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';

export interface ConfirmDialogData {
  title: string;
  message: string;
  confirmLabel: string;
  /** Default: "Cancel". */
  cancelLabel?: string;
  /**
   * For actions that cannot be undone: the second click of a double click on the button that opened
   * the dialog must neither confirm it (the new button can be under the pointer) nor close it.
   */
  guardDoubleClick?: boolean;
}

/** The longest double click with the default settings of Windows. */
export const DOUBLE_CLICK_MS = 500;

/** Yes/no dialog; closes with `true` on confirm. */
@Component({
  selector: 'app-confirm-dialog',
  imports: [MatButton, MatDialogTitle, MatDialogContent, MatDialogActions, MatDialogClose],
  template: `
    <h2 mat-dialog-title>{{ data.title }}</h2>
    <mat-dialog-content>{{ data.message }}</mat-dialog-content>
    <mat-dialog-actions align="end">
      <button
        mat-button
        type="button"
        [mat-dialog-close]="false"
        data-testid="confirm-dialog-cancel"
      >
        {{ data.cancelLabel ?? 'Cancel' }}
      </button>
      <button
        mat-flat-button
        type="button"
        (click)="confirm()"
        data-testid="confirm-dialog-confirm"
      >
        {{ data.confirmLabel }}
      </button>
    </mat-dialog-actions>
  `,
})
export class ConfirmDialog {
  protected readonly data = inject<ConfirmDialogData>(MAT_DIALOG_DATA);
  private readonly dialogRef = inject<MatDialogRef<ConfirmDialog, boolean>>(MatDialogRef);
  private readonly openedAt = Date.now();

  constructor() {
    if (this.data.guardDoubleClick) {
      this.dialogRef.disableClose = true;
      setTimeout(() => (this.dialogRef.disableClose = false), DOUBLE_CLICK_MS);
    }
  }

  protected confirm(): void {
    if (!this.data.guardDoubleClick || Date.now() - this.openedAt >= DOUBLE_CLICK_MS) {
      this.dialogRef.close(true);
    }
  }
}
