import { HttpClient, HttpContext } from '@angular/common/http';
import {
  Component,
  computed,
  DestroyRef,
  effect,
  inject,
  input,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { ReactiveFormsModule } from '@angular/forms';
import { MatButton } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatError, MatFormField, MatLabel } from '@angular/material/form-field';
import { MatInput } from '@angular/material/input';
import { MatOption, MatSelect } from '@angular/material/select';
import { MatSlideToggle } from '@angular/material/slide-toggle';
import { Router, RouterLink } from '@angular/router';
import { map, Observable, Subscription } from 'rxjs';
import { ApiConfiguration } from '../../../api/generated/api-configuration';
import { listHostGroups } from '../../../api/generated/fn/host-groups/list-host-groups';
import { getVersion } from '../../../api/generated/fn/versions/get-version';
import { HostGroup } from '../../../api/generated/models/host-group';
import { PlaybookVersion } from '../../../api/generated/models/playbook-version';
import { VersionAction } from '../../../api/generated/models/version-action';
import { SKIP_NOT_FOUND_PAGE } from '../../../core/http/error.interceptor';
import { ConfirmDialog, ConfirmDialogData } from '../../../shared/confirm-dialog/confirm-dialog';
import { TARGET_GROUPS_MAX, taskNameError } from '../../../shared/form-validators/form-validators';
import { StatusChip } from '../../../shared/status-chip/status-chip';
import { AddTaskDialog, NewTask } from '../add-task-dialog/add-task-dialog';
import {
  buildEditorForm,
  buildTaskForm,
  EditorForm,
  moveTask,
  saveBlockers,
  snapshotOf,
} from '../editor-form';
import { ModuleDefinitions } from '../module-definitions';
import { TaskFormPanel } from '../task-form/task-form';
import { TaskList, TaskMove, TaskRow } from '../task-list/task-list';

/** The loaded Draft, its form and the serialized state right after the form was built. */
interface Editor {
  version: PlaybookVersion;
  form: EditorForm;
  snapshot: string;
}

interface GroupOption {
  id: string;
  label: string;
  disabled: boolean;
}

/**
 * `/versions/:id/edit` (frontend.md §6): top bar, target groups, task list, task name, task form
 * (F3b) and the unsaved-changes check. Preview and save are added in F3c.
 */
@Component({
  selector: 'app-editor-page',
  imports: [
    RouterLink,
    ReactiveFormsModule,
    MatButton,
    MatFormField,
    MatLabel,
    MatError,
    MatInput,
    MatSelect,
    MatOption,
    MatSlideToggle,
    StatusChip,
    TaskFormPanel,
    TaskList,
  ],
  providers: [ModuleDefinitions],
  templateUrl: './editor-page.html',
  styleUrl: './editor-page.scss',
  host: { '(window:beforeunload)': 'onBeforeUnload($event)' },
})
export class EditorPage {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ApiConfiguration);
  private readonly router = inject(Router);
  private readonly dialog = inject(MatDialog);
  private readonly taskList = viewChild(TaskList);

  /** Route parameter `:id`. */
  readonly id = input.required<string>();

  protected readonly editor = signal<Editor | null>(null);
  protected readonly loadFailed = signal(false);
  protected readonly hostGroups = signal<HostGroup[] | null>(null);
  protected readonly groupsFailed = signal(false);
  protected readonly selectedKey = signal<string | null>(null);
  /** Increased on every change of the form, so the views below follow it (zoneless). */
  private readonly revision = signal(0);

  protected readonly rows = computed<TaskRow[]>(() => {
    this.revision();
    return (this.editor()?.form.controls.tasks.controls ?? []).map((task) => ({
      key: task.controls.key.value,
      name: task.controls.name.value,
      moduleFqcn: task.controls.moduleFqcn.value,
    }));
  });

  /** The selected task as a list of 0–1 items: `@for` rebuilds the field for another task. */
  protected readonly selectedTasks = computed(() => {
    this.revision();
    const key = this.selectedKey();
    return (this.editor()?.form.controls.tasks.controls ?? []).filter(
      (task) => task.controls.key.value === key,
    );
  });

  protected readonly gatherFacts = computed(() => {
    this.revision();
    return this.editor()?.form.controls.gatherFacts.value ?? false;
  });

  /** Numbers of the tasks with a value that cannot be sent; F3c also disables Save with it. */
  protected readonly blockingTasks = computed(() => {
    this.revision();
    const editor = this.editor();
    return editor
      ? saveBlockers(editor.form)
          .map((index) => index + 1)
          .join(', ')
      : '';
  });

  /**
   * Active groups plus every group stored in the Draft. A stored group must always have an option:
   * MatSelect drops ids without one from its value on the next selection. An archived group can be
   * removed, but not added again.
   */
  protected readonly groupOptions = computed<GroupOption[]>(() => {
    this.revision();
    const editor = this.editor();
    if (!editor) {
      return [];
    }
    const selected = editor.form.controls.targetGroupIds.value;
    const all = this.hostGroups() ?? [];
    const stored = editor.version.targetGroups;
    return [
      ...all.filter((g) => !g.isArchived || stored.some((s) => s.id === g.id)),
      ...stored
        .filter((s) => !all.some((g) => g.id === s.id))
        .map((s) => ({ ...s, isArchived: false })),
    ].map((g) => ({
      id: g.id,
      label: g.isArchived ? `${g.name} (archived)` : g.name,
      disabled: g.isArchived && !selected.includes(g.id),
    }));
  });

  protected readonly groupsMax = TARGET_GROUPS_MAX;
  protected readonly nameError = taskNameError;
  /** Keeps the order of selection: stored groups first, new ones at the end (frontend.md §6). */
  protected readonly keepOrder = () => 0;

  private versionRequest: Subscription | null = null;
  private groupsRequest: Subscription | null = null;
  private formChanges: Subscription | null = null;

  constructor() {
    effect(() => {
      const id = this.id();
      untracked(() => this.load(id));
    });
    this.loadGroups();
    inject(DestroyRef).onDestroy(() => {
      this.versionRequest?.unsubscribe();
      this.groupsRequest?.unsubscribe();
      this.formChanges?.unsubscribe();
    });
  }

  protected can(action: VersionAction): boolean {
    return this.editor()?.version.allowedActions.includes(action) ?? false;
  }

  /** Dirty = the serialized state differs from the snapshot; Angular's `dirty` is not used. */
  isDirty(): boolean {
    const editor = this.editor();
    return editor !== null && snapshotOf(editor.form) !== editor.snapshot;
  }

  /** Used by the `canDeactivate` guard. */
  canLeave(): boolean | Observable<boolean> {
    if (!this.isDirty()) {
      return true;
    }
    return this.confirm({
      title: 'Unsaved changes',
      message: 'This draft has unsaved changes. Leave the editor and lose them?',
      confirmLabel: 'Leave',
    });
  }

  protected onBeforeUnload(event: BeforeUnloadEvent): void {
    if (this.isDirty()) {
      event.preventDefault();
    }
  }

  protected retry(): void {
    this.load(this.id());
  }

  protected loadGroups(): void {
    this.groupsRequest?.unsubscribe();
    this.groupsFailed.set(false);
    this.groupsRequest = listHostGroups(
      this.http,
      this.config.rootUrl,
      { includeArchived: true },
      new HttpContext().set(SKIP_NOT_FOUND_PAGE, true),
    ).subscribe({
      next: (r) => this.hostGroups.set(r.body),
      error: () => this.groupsFailed.set(true),
    });
  }

  protected move(move: TaskMove): void {
    const editor = this.editor();
    if (editor) {
      moveTask(editor.form.controls.tasks, move.from, move.to);
    }
  }

  protected addTask(): void {
    const editor = this.editor();
    this.dialog
      .open<AddTaskDialog, void, NewTask>(AddTaskDialog, { width: '640px' })
      .afterClosed()
      .subscribe((added) => {
        // Another version may have been opened meanwhile.
        if (!added || !editor || this.editor() !== editor) {
          return;
        }
        const task = buildTaskForm(added);
        editor.form.controls.tasks.push(task);
        this.selectedKey.set(task.controls.key.value);
      });
  }

  protected removeTask(key: string): void {
    const editor = this.editor();
    const row = this.rows().find((r) => r.key === key);
    if (!editor || !row) {
      return;
    }
    this.confirm({
      title: 'Remove task',
      message: `Remove the task "${row.name}"?`,
      confirmLabel: 'Remove',
    }).subscribe((confirmed) => {
      const tasks = editor.form.controls.tasks;
      const index = tasks.controls.findIndex((t) => t.controls.key.value === key);
      if (!confirmed || this.editor() !== editor || index < 0) {
        return;
      }
      tasks.removeAt(index);
      const neighbour = tasks.controls[Math.min(index, tasks.length - 1)];
      const neighbourKey = neighbour?.controls.key.value ?? null;
      if (this.selectedKey() === key) {
        this.selectedKey.set(neighbourKey);
      }
      this.taskList()?.focusTask(neighbourKey);
    });
  }

  private confirm(data: ConfirmDialogData): Observable<boolean> {
    return this.dialog
      .open<ConfirmDialog, ConfirmDialogData, boolean>(ConfirmDialog, { data })
      .afterClosed()
      .pipe(map((confirmed) => confirmed === true));
  }

  private load(id: string): void {
    // A late response of an earlier id must not overwrite this one.
    this.versionRequest?.unsubscribe();
    this.formChanges?.unsubscribe();
    this.editor.set(null);
    this.selectedKey.set(null);
    this.loadFailed.set(false);
    // Main resource of the route: a 404 opens the not-found page (error interceptor);
    // any other error is shown here with a Retry (the interceptor shows the message).
    this.versionRequest = getVersion(this.http, this.config.rootUrl, { versionId: id }).subscribe({
      next: (r) => {
        if (r.body.allowedActions.includes('Edit')) {
          this.open(r.body);
        } else {
          void this.router.navigate(['/versions', id], { replaceUrl: true });
        }
      },
      error: () => this.loadFailed.set(true),
    });
  }

  private open(version: PlaybookVersion): void {
    const form = buildEditorForm(version);
    this.formChanges = form.valueChanges.subscribe(() => this.revision.update((n) => n + 1));
    this.editor.set({ version, form, snapshot: snapshotOf(form) });
    this.selectedKey.set(form.controls.tasks.controls[0]?.controls.key.value ?? null);
  }
}
