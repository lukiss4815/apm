import { HttpClient } from '@angular/common/http';
import { Component, inject, OnInit, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButton } from '@angular/material/button';
import {
  MatDialogActions,
  MatDialogClose,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';
import { MatError, MatFormField, MatHint, MatLabel } from '@angular/material/form-field';
import { MatInput } from '@angular/material/input';
import { MatOption, MatSelect } from '@angular/material/select';
import { ApiConfiguration } from '../../../api/generated/api-configuration';
import { listHostGroups } from '../../../api/generated/fn/host-groups/list-host-groups';
import { createPlaybook } from '../../../api/generated/fn/playbooks/create-playbook';
import { HostGroup } from '../../../api/generated/models/host-group';
import { Playbook } from '../../../api/generated/models/playbook';
import {
  TARGET_GROUPS_MAX,
  TARGET_GROUPS_MIN,
} from '../../../shared/form-validators/form-validators';
import {
  applyServerErrors,
  DESCRIPTION_MAX_LENGTH,
  descriptionOrNull,
  descriptionValidators,
  NAME_MAX_LENGTH,
  nameValidators,
} from '../playbook-form';

/** "New playbook": name, description, target groups → `createPlaybook` (creates Draft v1). */
@Component({
  selector: 'app-new-playbook-dialog',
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
    MatSelect,
    MatOption,
  ],
  templateUrl: './new-playbook-dialog.html',
  styleUrl: '../playbook-dialog.scss',
})
export class NewPlaybookDialog implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ApiConfiguration);
  private readonly dialogRef = inject<MatDialogRef<NewPlaybookDialog, Playbook>>(MatDialogRef);

  protected readonly nameMax = NAME_MAX_LENGTH;
  protected readonly descriptionMax = DESCRIPTION_MAX_LENGTH;
  protected readonly groupsMax = TARGET_GROUPS_MAX;
  protected readonly hostGroups = signal<HostGroup[] | null>(null);
  protected readonly saving = signal(false);
  protected readonly otherErrors = signal<string[]>([]);

  protected readonly form = new FormGroup({
    name: new FormControl('', { nonNullable: true, validators: nameValidators }),
    description: new FormControl('', { nonNullable: true, validators: descriptionValidators }),
    targetGroupIds: new FormControl<string[]>([], {
      nonNullable: true,
      validators: [
        Validators.required,
        Validators.minLength(TARGET_GROUPS_MIN),
        Validators.maxLength(TARGET_GROUPS_MAX),
      ],
    }),
  });

  ngOnInit(): void {
    // Only active groups can be targeted (includeArchived defaults to false).
    listHostGroups(this.http, this.config.rootUrl).subscribe({
      next: (r) => this.hostGroups.set(r.body),
      error: () => this.hostGroups.set([]),
    });
  }

  protected submit(): void {
    if (this.form.invalid || this.saving()) {
      this.form.markAllAsTouched();
      return;
    }
    const value = this.form.getRawValue();
    this.saving.set(true);
    this.otherErrors.set([]);
    createPlaybook(this.http, this.config.rootUrl, {
      body: {
        name: value.name.trim(),
        description: descriptionOrNull(value.description),
        targetGroupIds: value.targetGroupIds,
      },
    }).subscribe({
      next: (r) => this.dialogRef.close(r.body),
      error: (err: unknown) => {
        this.saving.set(false);
        this.otherErrors.set(applyServerErrors(this.form, err) ?? []);
      },
    });
  }
}
