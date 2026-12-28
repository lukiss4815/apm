import { HttpClient, HttpContext, HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import {
  AbstractControl,
  FormControl,
  FormGroup,
  ReactiveFormsModule,
  ValidationErrors,
  Validators,
} from '@angular/forms';
import { MatButton } from '@angular/material/button';
import {
  MAT_DIALOG_DATA,
  MatDialogActions,
  MatDialogClose,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';
import { MatError, MatFormField, MatHint, MatLabel } from '@angular/material/form-field';
import { MatInput } from '@angular/material/input';
import { ApiConfiguration } from '../../../api/generated/api-configuration';
import { createHostGroup } from '../../../api/generated/fn/host-groups/create-host-group';
import { updateHostGroup } from '../../../api/generated/fn/host-groups/update-host-group';
import { HostGroup } from '../../../api/generated/models/host-group';
import { SKIP_NOT_FOUND_PAGE } from '../../../core/http/error.interceptor';
import { toProblemDetails } from '../../../core/http/problem-details';
import { isResultUnknown, statusOf } from '../../../core/http/request-result';
import { descriptionOrNull, maxCodePoints } from '../../../shared/form-validators/form-validators';
import { applyServerErrors } from '../../../shared/form-validators/server-errors';

/** `HostGroupCreate.name` (openapi.yaml). */
const NAME_PATTERN = /^[a-z][a-z0-9_]{0,62}$/;
const RESERVED_NAMES = ['all', 'ungrouped', 'localhost'];
/** Contract limit of the description, in Unicode code points. */
const DESCRIPTION_MAX_LENGTH = 500;

function notReserved(control: AbstractControl<string>): ValidationErrors | null {
  return RESERVED_NAMES.includes(control.value) ? { reserved: true } : null;
}

/**
 * Creates a host group, or edits the description of `data`; closes with the stored group. The name
 * is immutable. The page loads the list again whenever the dialog closes.
 */
@Component({
  selector: 'app-host-group-dialog',
  imports: [
    ReactiveFormsModule,
    MatButton,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatDialogClose,
    MatFormField,
    MatLabel,
    MatHint,
    MatError,
    MatInput,
  ],
  templateUrl: './host-group-dialog.html',
  styles: `
    .fields {
      display: flex;
      flex-direction: column;
      gap: 16px;
      min-width: 420px;
    }
    .name,
    .error {
      margin: 0;
    }
    .error {
      color: var(--mat-sys-error);
    }
    .hint {
      margin-left: 8px;
      color: var(--mat-sys-on-surface-variant);
      font: var(--mat-sys-body-small);
    }
  `,
})
export class HostGroupDialog {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ApiConfiguration);
  private readonly dialogRef = inject<MatDialogRef<HostGroupDialog, HostGroup>>(MatDialogRef);
  /** `null` = create. */
  protected readonly group = inject<HostGroup | null>(MAT_DIALOG_DATA);

  protected readonly descriptionMax = DESCRIPTION_MAX_LENGTH;
  protected readonly saving = signal(false);
  protected readonly messages = signal<string[]>([]);
  /** The name of a create without a definite answer: a later 409 can be about that group. */
  private unresolvedName: string | null = null;

  protected readonly form = new FormGroup({
    name: new FormControl(this.group?.name ?? '', {
      nonNullable: true,
      validators: [Validators.required, Validators.pattern(NAME_PATTERN), notReserved],
    }),
    description: new FormControl(this.group?.description ?? '', {
      nonNullable: true,
      validators: maxCodePoints(DESCRIPTION_MAX_LENGTH),
    }),
  });

  protected nameError(): string | null {
    const name = this.form.controls.name;
    if (name.hasError('required')) {
      return 'Name is required.';
    }
    if (name.hasError('pattern')) {
      return 'Start with a lowercase letter; use only lowercase letters, digits and "_" (at most 63 characters).';
    }
    if (name.hasError('reserved')) {
      return 'This name is reserved by Ansible.';
    }
    return name.getError('server') as string | null;
  }

  protected submit(): void {
    if (this.form.invalid || this.saving()) {
      this.form.markAllAsTouched();
      return;
    }
    const { name, description: text } = this.form.getRawValue();
    const description = descriptionOrNull(text);
    this.setSaving(true);
    this.messages.set([]);
    const context = new HttpContext().set(SKIP_NOT_FOUND_PAGE, true);
    const { http, config, group } = this;
    const request = group
      ? updateHostGroup(http, config.rootUrl, { groupId: group.id, body: { description } }, context)
      : createHostGroup(http, config.rootUrl, { body: { name, description } }, context);
    request.subscribe({
      next: (r) => this.dialogRef.close(r.body),
      error: (err: unknown) => {
        this.setSaving(false);
        this.failed(err, name);
      },
    });
  }

  /** The interceptor shows its message too; here is what it means for the form. */
  private failed(err: unknown, name: string): void {
    const status = statusOf(err);
    if (isResultUnknown(status)) {
      if (this.group) {
        this.messages.set([
          'It is not known whether the description was saved. You can save it again.',
        ]);
      } else {
        this.unresolvedName = name;
        this.messages.set([
          'It is not known whether the group was created. Close this dialog and look at the list before you try again.',
        ]);
      }
      return;
    }
    const other = applyServerErrors(this.form, err);
    if (other) {
      this.messages.set(other);
      return;
    }
    if (this.group && [403, 404, 409].includes(status)) {
      // The group or the permissions have changed: the page loads the list again.
      this.dialogRef.close();
      return;
    }
    const problem = err instanceof HttpErrorResponse ? toProblemDetails(err) : null;
    if (problem?.code === 'host_group_name_taken') {
      const own =
        name === this.unresolvedName ? ' It can be the group from your earlier attempt.' : '';
      this.form.controls.name.setErrors({
        server: `${problem.detail ?? 'This name is already taken.'} Archived groups keep their names too.${own}`,
      });
      this.form.controls.name.markAsTouched();
      return;
    }
    this.messages.set([
      this.group ? 'The description was not saved.' : 'The host group was not created.',
    ]);
  }

  /** Closing while the request runs would hide its result. */
  private setSaving(saving: boolean): void {
    this.saving.set(saving);
    this.dialogRef.disableClose = saving;
  }
}
