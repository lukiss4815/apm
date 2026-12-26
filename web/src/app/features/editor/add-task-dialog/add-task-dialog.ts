import { HttpClient, HttpContext } from '@angular/common/http';
import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButton } from '@angular/material/button';
import {
  MatDialogActions,
  MatDialogClose,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';
import { MatError, MatFormField, MatLabel } from '@angular/material/form-field';
import { MatInput } from '@angular/material/input';
import { ApiConfiguration } from '../../../api/generated/api-configuration';
import { listModules } from '../../../api/generated/fn/modules/list-modules';
import { ModuleSummary } from '../../../api/generated/models/module-summary';
import { SKIP_NOT_FOUND_PAGE } from '../../../core/http/error.interceptor';
import { AnsibleMarkup } from '../../../shared/ansible-markup/ansible-markup';
import { taskNameError, taskNameValidators } from '../../../shared/form-validators/form-validators';

export interface NewTask {
  moduleFqcn: string;
  name: string;
}

/**
 * "Add task": one enabled module and a task name. `listModules` returns the whole (small) catalog
 * of enabled modules, so the search filters it here, with the same rule as the API parameter.
 */
@Component({
  selector: 'app-add-task-dialog',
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
    AnsibleMarkup,
  ],
  templateUrl: './add-task-dialog.html',
  styleUrl: './add-task-dialog.scss',
})
export class AddTaskDialog implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ApiConfiguration);
  private readonly dialogRef = inject<MatDialogRef<AddTaskDialog, NewTask>>(MatDialogRef);

  protected readonly modules = signal<ModuleSummary[] | null>(null);
  protected readonly loadFailed = signal(false);
  protected readonly search = signal('');
  protected readonly filtered = computed(() => {
    const term = this.search().trim().toLowerCase();
    return (this.modules() ?? []).filter(
      (m) => m.fqcn.toLowerCase().includes(term) || m.shortDescription.toLowerCase().includes(term),
    );
  });
  protected readonly nameError = taskNameError;

  protected readonly form = new FormGroup({
    moduleFqcn: new FormControl('', { nonNullable: true, validators: [Validators.required] }),
    name: new FormControl('', { nonNullable: true, validators: taskNameValidators }),
  });

  ngOnInit(): void {
    this.load();
  }

  protected load(): void {
    this.loadFailed.set(false);
    listModules(
      this.http,
      this.config.rootUrl,
      undefined,
      new HttpContext().set(SKIP_NOT_FOUND_PAGE, true),
    ).subscribe({
      next: (r) => this.modules.set(r.body),
      error: () => this.loadFailed.set(true),
    });
  }

  protected submit(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    this.dialogRef.close(this.form.getRawValue());
  }
}
