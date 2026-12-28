import { HttpClient } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { MatButton } from '@angular/material/button';
import {
  MAT_DIALOG_DATA,
  MatDialogActions,
  MatDialogClose,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';
import { MatError, MatFormField, MatLabel } from '@angular/material/form-field';
import { MatInput } from '@angular/material/input';
import { ApiConfiguration } from '../../../api/generated/api-configuration';
import { updatePlaybook } from '../../../api/generated/fn/playbooks/update-playbook';
import { Playbook } from '../../../api/generated/models/playbook';
import {
  applyServerErrors,
  DESCRIPTION_MAX_LENGTH,
  descriptionOrNull,
  descriptionValidators,
  NAME_MAX_LENGTH,
  nameValidators,
} from '../playbook-form';

/** Update name and description (`updatePlaybook`); closes with the updated playbook. */
@Component({
  selector: 'app-edit-playbook-dialog',
  imports: [
    ReactiveFormsModule,
    MatButton,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatDialogClose,
    MatFormField,
    MatLabel,
    MatError,
    MatInput,
  ],
  template: `
    <h2 mat-dialog-title>Edit playbook</h2>
    <form [formGroup]="form" (ngSubmit)="submit()">
      <mat-dialog-content class="fields">
        <mat-form-field>
          <mat-label>Name</mat-label>
          <input matInput formControlName="name" data-testid="ep-name" />
          @if (form.controls.name.hasError('required')) {
            <mat-error>Name is required.</mat-error>
          } @else if (form.controls.name.hasError('maxlength')) {
            <mat-error>Use at most {{ nameMax }} characters.</mat-error>
          } @else if (form.controls.name.hasError('server')) {
            <mat-error>{{ form.controls.name.getError('server') }}</mat-error>
          }
        </mat-form-field>
        <mat-form-field>
          <mat-label>Description</mat-label>
          <textarea
            matInput
            rows="3"
            formControlName="description"
            data-testid="ep-description"
          ></textarea>
          @if (form.controls.description.hasError('maxlength')) {
            <mat-error>Use at most {{ descriptionMax }} characters.</mat-error>
          } @else if (form.controls.description.hasError('server')) {
            <mat-error>{{ form.controls.description.getError('server') }}</mat-error>
          }
        </mat-form-field>
        @for (message of otherErrors(); track $index) {
          <p class="error">{{ message }}</p>
        }
      </mat-dialog-content>
      <mat-dialog-actions align="end">
        <button mat-button type="button" mat-dialog-close>Cancel</button>
        <button mat-flat-button type="submit" [disabled]="saving()" data-testid="ep-save">
          Save
        </button>
      </mat-dialog-actions>
    </form>
  `,
  styleUrl: '../playbook-dialog.scss',
})
export class EditPlaybookDialog {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ApiConfiguration);
  private readonly dialogRef = inject<MatDialogRef<EditPlaybookDialog, Playbook>>(MatDialogRef);
  private readonly playbook = inject<Playbook>(MAT_DIALOG_DATA);

  protected readonly nameMax = NAME_MAX_LENGTH;
  protected readonly descriptionMax = DESCRIPTION_MAX_LENGTH;
  protected readonly saving = signal(false);
  protected readonly otherErrors = signal<string[]>([]);

  protected readonly form = new FormGroup({
    name: new FormControl(this.playbook.name, { nonNullable: true, validators: nameValidators }),
    description: new FormControl(this.playbook.description ?? '', {
      nonNullable: true,
      validators: descriptionValidators,
    }),
  });

  protected submit(): void {
    if (this.form.invalid || this.saving()) {
      this.form.markAllAsTouched();
      return;
    }
    const value = this.form.getRawValue();
    this.saving.set(true);
    this.otherErrors.set([]);
    updatePlaybook(this.http, this.config.rootUrl, {
      playbookId: this.playbook.id,
      body: { name: value.name.trim(), description: descriptionOrNull(value.description) },
    }).subscribe({
      next: (r) => this.dialogRef.close(r.body),
      error: (err: unknown) => {
        this.saving.set(false);
        const fieldErrors = applyServerErrors(this.form, err);
        if (fieldErrors === null) {
          // 403/404/409 were shown by the interceptor; the page reloads the playbook.
          this.dialogRef.close(undefined);
          return;
        }
        this.otherErrors.set(fieldErrors);
      },
    });
  }
}
