import { HttpClient, HttpContext, HttpErrorResponse } from '@angular/common/http';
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
import { finalize, map, Observable, Subscription } from 'rxjs';
import { ApiConfiguration } from '../../../api/generated/api-configuration';
import { listHostGroups } from '../../../api/generated/fn/host-groups/list-host-groups';
import { getVersion } from '../../../api/generated/fn/versions/get-version';
import { updateDraft } from '../../../api/generated/fn/versions/update-draft';
import { HostGroup } from '../../../api/generated/models/host-group';
import { PlaybookVersion } from '../../../api/generated/models/playbook-version';
import { VersionAction } from '../../../api/generated/models/version-action';
import { SKIP_NOT_FOUND_PAGE } from '../../../core/http/error.interceptor';
import { toProblemDetails } from '../../../core/http/problem-details';
import { ConfirmDialog, ConfirmDialogData } from '../../../shared/confirm-dialog/confirm-dialog';
import { DraftDiscard } from '../../../shared/draft-discard/draft-discard';
import { TARGET_GROUPS_MAX, taskNameError } from '../../../shared/form-validators/form-validators';
import { StatusChip } from '../../../shared/status-chip/status-chip';
import { YamlViewer } from '../../../shared/yaml-viewer/yaml-viewer';
import { AddTaskDialog, NewTask } from '../add-task-dialog/add-task-dialog';
import { DraftPreview, PreviewAnswer } from '../draft-preview';
import {
  applySaved,
  buildEditorForm,
  buildTaskForm,
  captureState,
  EditorForm,
  moveTask,
  saveBlockers,
  SentState,
  snapshotOf,
} from '../editor-form';
import { ModuleDefinitions } from '../module-definitions';
import { ProblemEntry, ProblemList } from '../problem-list/problem-list';
import { mapServerErrors, Problem } from '../server-errors';
import { TaskFormPanel } from '../task-form/task-form';
import { TaskList, TaskMove, TaskRow } from '../task-list/task-list';

/**
 * The loaded Draft, its form and the last saved state: serialized right after the form was built,
 * after a save the state that was sent. A save replaces this object but never the form.
 */
interface Editor {
  version: PlaybookVersion;
  form: EditorForm;
  snapshot: string;
}

/** Result of the last save, discard or reload that needs attention; stays until the next one. */
interface Notice {
  text: string;
  /** The save was rejected with field errors: the list of problems belongs here. */
  problems: boolean;
}

const PLACE_LABELS: Partial<Record<Problem['place'], string>> = {
  groups: 'Target groups',
  name: 'name',
  condition: 'condition',
};

const KEPT = 'Your changes are kept.';
const NOT_SAVED = `The draft was not saved. ${KEPT}`;
const RESULT_UNKNOWN =
  'It is not known whether the draft was saved. Your changes are kept here and you can save again.';
const SESSION_EXPIRED =
  'Your session has expired. The changes cannot be saved until you log in again. The login reloads this page and the changes are lost, so copy them first.';
const DRAFT_GONE = 'This draft no longer exists. Your changes cannot be saved; copy them first.';

interface GroupOption {
  id: string;
  label: string;
  disabled: boolean;
}

/**
 * `/versions/:id/edit` (frontend.md §6): top bar, target groups, task list, task form, preview,
 * save, discard and the unsaved-changes check. Validate and Submit are added in F4.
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
    ProblemList,
    TaskFormPanel,
    TaskList,
    YamlViewer,
  ],
  providers: [ModuleDefinitions, DraftPreview],
  templateUrl: './editor-page.html',
  styleUrl: './editor-page.scss',
  host: { '(window:beforeunload)': 'onBeforeUnload($event)' },
})
export class EditorPage {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ApiConfiguration);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly dialog = inject(MatDialog);
  private readonly draftDiscard = inject(DraftDiscard);
  protected readonly preview = inject(DraftPreview);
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

  protected readonly busy = signal<'saving' | 'discarding' | 'reloading' | null>(null);
  protected readonly notice = signal<Notice | null>(null);
  /** "Saved" until the next change. */
  protected readonly saved = signal<string | null>(null);
  private readonly serverProblems = signal<Problem[]>([]);

  /** Without the problems of tasks that were removed after the request was sent. */
  private readonly problems = computed(() => {
    this.revision();
    const keys = new Set(
      this.editor()?.form.controls.tasks.controls.map((task) => task.controls.key.value),
    );
    return this.serverProblems().filter((p) => p.taskKey === null || keys.has(p.taskKey));
  });
  protected readonly groupProblems = computed(() =>
    this.problems().filter((p) => p.place === 'groups'),
  );
  protected readonly selectedProblems = computed(() =>
    this.problems().filter((p) => p.taskKey !== null && p.taskKey === this.selectedKey()),
  );
  protected readonly nameProblems = computed(() =>
    this.selectedProblems().filter((p) => p.place === 'name'),
  );
  protected readonly taskProblems = computed(() =>
    this.selectedProblems().filter((p) => p.place === 'task'),
  );
  protected readonly problemEntries = computed<ProblemEntry[]>(() => {
    const rows = this.rows();
    return this.problems().map((p) => {
      const where = [
        p.taskKey === null ? '' : `Task ${rows.findIndex((r) => r.key === p.taskKey) + 1}`,
        p.option ?? PLACE_LABELS[p.place] ?? '',
      ];
      const label = where.filter((part) => part).join(' – ');
      return { taskKey: p.taskKey, text: label ? `${label}: ${p.message}` : p.message };
    });
  });

  protected readonly rows = computed<TaskRow[]>(() => {
    this.revision();
    return (this.editor()?.form.controls.tasks.controls ?? []).map((task) => ({
      key: task.controls.key.value,
      name: task.controls.name.value,
      moduleFqcn: task.controls.moduleFqcn.value,
      problems: this.problems().filter((p) => p.taskKey === task.controls.key.value).length,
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

  /** Numbers of the tasks with a value that cannot be sent; they disable Save. */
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
   * removed, but not added again. After a save these are still the groups of the opened version, so
   * a group that was removed and saved stays in the list.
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
  /** The running save or reload; a confirmed discard is never cancelled. */
  private actionRequest: Subscription | null = null;
  /** The state whose answer `serverProblems` shows. */
  private answered: { sent: SentState; rejected: boolean } | null = null;
  /** A save ended without a definite answer: a later conflict may be the user's own save. */
  private resultUnknown = false;
  /** Leaving after Discard or a reload without `Edit`: there is nothing left to ask about. */
  private leaving = false;

  constructor() {
    effect(() => {
      const id = this.id();
      untracked(() => this.load(id));
    });
    this.loadGroups();
    const answers = this.preview.answers.subscribe((answer) => this.showPreviewErrors(answer));
    this.destroyRef.onDestroy(() => {
      answers.unsubscribe();
      this.actionRequest?.unsubscribe();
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
    return !this.leaving && editor !== null && snapshotOf(editor.form) !== editor.snapshot;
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
        if (!added || !editor || !this.isOpen(editor)) {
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
      if (!confirmed || !this.isOpen(editor) || index < 0) {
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

  protected save(): void {
    const editor = this.editor();
    if (!editor || this.busy() || this.blockingTasks()) {
      return;
    }
    const sent = captureState(editor.form);
    this.start('saving');
    this.actionRequest = updateDraft(
      this.http,
      this.config.rootUrl,
      {
        versionId: editor.version.id,
        body: { ...sent.body, rowVersion: editor.version.rowVersion },
      },
      new HttpContext().set(SKIP_NOT_FOUND_PAGE, true),
    )
      .pipe(finalize(() => this.busy.set(null)))
      .subscribe({
        next: (r) => this.saveSucceeded(editor, sent, r.body),
        error: (err: unknown) => this.saveFailed(editor, sent, err),
      });
  }

  protected discard(): void {
    const editor = this.editor();
    if (!editor || this.busy()) {
      return;
    }
    this.draftDiscard.confirm(editor.version).subscribe((confirmed) => {
      if (!confirmed || !this.isOpen(editor) || this.busy()) {
        return;
      }
      this.start('discarding');
      // Leaving the editor must not cancel what the user has confirmed; only the rest is skipped.
      const ifOpen = (then: () => void) => () => {
        if (!this.destroyRef.destroyed && this.isOpen(editor)) {
          this.busy.set(null);
          then();
        }
      };
      this.draftDiscard.delete(editor.version.id).subscribe({
        next: ifOpen(() => this.leaveTo(['/playbooks', editor.version.playbookId])),
        error: (err: unknown) => ifOpen(() => this.discardFailed(editor, err))(),
      });
    });
  }

  private start(action: 'saving' | 'discarding' | 'reloading'): void {
    this.busy.set(action);
    this.notice.set(null);
    this.saved.set(null);
  }

  /** The same form is still shown (a save replaces the `Editor` object, but not its form). */
  private isOpen(editor: Editor): boolean {
    return this.editor()?.form === editor.form;
  }

  private saveSucceeded(editor: Editor, sent: SentState, saved: PlaybookVersion): void {
    // Only these parts of the response: the form keeps its own state, which may already be newer.
    const { rowVersion, allowedActions, validation } = saved;
    this.editor.set({
      form: editor.form,
      version: { ...editor.version, rowVersion, allowedActions, validation },
      snapshot: applySaved(editor.form, sent, saved.tasks),
    });
    this.resultUnknown = false;
    if (!this.answered || this.answered.sent.order <= sent.order) {
      this.showErrors(sent, {}, false);
    }
    this.saved.set(this.isDirty() ? 'Saved. Later changes are not saved yet.' : 'Saved.');
    this.preview.resume();
  }

  private saveFailed(editor: Editor, sent: SentState, err: unknown): void {
    const status = statusOf(err);
    const problem = err instanceof HttpErrorResponse ? toProblemDetails(err) : null;
    if (isResultUnknown(status)) {
      this.resultUnknown = true;
      this.showNotice(
        status === 0
          ? `${RESULT_UNKNOWN} A very large draft (over 1 MB) can also cause this.`
          : RESULT_UNKNOWN,
      );
      return;
    }
    switch (status) {
      case 400:
        if (Object.keys(problem?.errors ?? {}).length) {
          // The preview of a newer state may have answered first: its errors are the current ones.
          const last = this.answered;
          if (!last || last.sent.order < sent.order || last.sent.json === sent.json) {
            this.showErrors(sent, problem?.errors ?? {}, true);
          }
          this.notice.set({
            text: 'The draft was not saved. Correct the marked values and save again.',
            problems: true,
          });
          return;
        }
        break;
      case 401:
        this.preview.pause();
        this.showNotice(SESSION_EXPIRED);
        return;
      case 403:
      case 409: {
        const reasons = [conflictReason(status, problem?.code, problem?.detail)];
        if (problem?.code === 'concurrency_conflict' && this.resultUnknown) {
          reasons.push('This may be your own earlier save, whose answer did not arrive.');
        }
        this.offerReload(editor, 'Draft not saved', reasons.join(' '), NOT_SAVED);
        return;
      }
      case 404:
        this.showNotice(DRAFT_GONE);
        return;
      case 413:
        this.showNotice(`${NOT_SAVED} A very large draft (over 1 MB) can cause this.`);
        return;
    }
    this.showNotice(NOT_SAVED);
  }

  private discardFailed(editor: Editor, err: unknown): void {
    const status = statusOf(err);
    const problem = err instanceof HttpErrorResponse ? toProblemDetails(err) : null;
    const notDiscarded = `The draft was not discarded. ${KEPT}`;
    if (status === 403 || status === 409) {
      const reason = conflictReason(status, problem?.code, problem?.detail);
      this.offerReload(editor, 'Draft not discarded', reason, notDiscarded);
    } else if (isResultUnknown(status)) {
      this.showNotice(`It is not known whether the draft was discarded. ${KEPT}`);
    } else if (status === 401) {
      this.preview.pause();
      this.showNotice(SESSION_EXPIRED);
    } else {
      this.showNotice(notDiscarded);
    }
  }

  /** The editor never reloads by itself: closing the dialog in any other way keeps the changes. */
  private offerReload(editor: Editor, title: string, reason: string, notice: string): void {
    this.showNotice(`${notice} ${reason}`);
    this.confirm({
      title,
      message: `${reason} Reload the latest version and lose your local changes, or keep editing and copy your values manually.`,
      confirmLabel: 'Reload latest',
      cancelLabel: 'Keep editing',
    }).subscribe((reload) => {
      if (reload && this.isOpen(editor) && !this.busy()) {
        this.reloadLatest(editor);
      }
    });
  }

  /**
   * Unlike `load()`, this keeps the form and its changes until the new version has arrived: a failed
   * request must not destroy them.
   */
  private reloadLatest(editor: Editor): void {
    const id = editor.version.id;
    this.start('reloading');
    this.actionRequest = getVersion(
      this.http,
      this.config.rootUrl,
      { versionId: id },
      new HttpContext().set(SKIP_NOT_FOUND_PAGE, true),
    )
      .pipe(finalize(() => this.busy.set(null)))
      .subscribe({
        next: (r) => {
          if (r.body.allowedActions.includes('Edit')) {
            this.open(r.body);
          } else {
            this.leaveTo(['/versions', id]);
          }
        },
        error: (err: unknown) => {
          const status = statusOf(err);
          const failed = `The latest version could not be loaded. ${KEPT}`;
          if (status === 401) {
            this.preview.pause();
          }
          this.showNotice(
            status === 404 ? DRAFT_GONE : status === 401 ? `${failed} ${SESSION_EXPIRED}` : failed,
          );
        },
      });
  }

  private showNotice(text: string): void {
    this.notice.set({ text, problems: false });
  }

  private showErrors(sent: SentState, errors: Record<string, string[]>, rejected: boolean): void {
    this.answered = { sent, rejected };
    this.serverProblems.set(mapServerErrors(errors, sent.keys));
  }

  /**
   * The newest answer wins. The preview of the state that a save has just rejected (or of an older
   * one) does not replace the errors of that save: only a save checks e.g. `tasks[i].id`.
   */
  private showPreviewErrors({ sent, errors }: PreviewAnswer): void {
    const last = this.answered;
    if (last && (sent.order < last.sent.order || (last.rejected && sent.json === last.sent.json))) {
      return;
    }
    this.showErrors(sent, errors, false);
  }

  /** Leaves without the unsaved-changes dialog; Back must not return to this editor. */
  private leaveTo(commands: string[]): void {
    this.leaving = true;
    void this.router.navigate(commands, { replaceUrl: true }).finally(() => (this.leaving = false));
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
    this.actionRequest?.unsubscribe();
    this.busy.set(null);
    this.formChanges?.unsubscribe();
    this.preview.close();
    this.editor.set(null);
    this.selectedKey.set(null);
    this.resetResults();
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

  private resetResults(): void {
    this.notice.set(null);
    this.saved.set(null);
    this.serverProblems.set([]);
    this.answered = null;
    this.resultUnknown = false;
  }

  /** Shows a loaded version; replaces the form of an earlier one in one step. */
  private open(version: PlaybookVersion): void {
    const form = buildEditorForm(version);
    this.formChanges?.unsubscribe();
    this.formChanges = form.valueChanges.subscribe(() => {
      this.revision.update((n) => n + 1);
      this.saved.set(null);
    });
    this.resetResults();
    this.editor.set({ version, form, snapshot: snapshotOf(form) });
    this.selectedKey.set(form.controls.tasks.controls[0]?.controls.key.value ?? null);
    this.preview.open(version.id, form);
  }
}

/** -1 for an error that is no HTTP response. */
function statusOf(err: unknown): number {
  return err instanceof HttpErrorResponse ? err.status : -1;
}

/**
 * No definite answer: no response at all, a success that could not be read, or a 5xx – the API
 * commits first and builds the response afterwards. Never reported as "not saved".
 */
function isResultUnknown(status: number): boolean {
  return status < 400 || status >= 500;
}

function conflictReason(status: number, code?: string, detail?: string): string {
  if (code === 'concurrency_conflict') {
    return 'This draft was saved somewhere else after you opened it, for example in another tab.';
  }
  return (
    detail ??
    (status === 403
      ? 'You are not allowed to do this.'
      : 'The request conflicts with the current state.')
  );
}
