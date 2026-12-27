import { HttpClient, HttpContext, HttpErrorResponse } from '@angular/common/http';
import {
  Component,
  computed,
  DestroyRef,
  effect,
  ElementRef,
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
import { validateVersion } from '../../../api/generated/fn/validation/validate-version';
import { getVersion } from '../../../api/generated/fn/versions/get-version';
import { submitVersion } from '../../../api/generated/fn/versions/submit-version';
import { updateDraft } from '../../../api/generated/fn/versions/update-draft';
import { HostGroup } from '../../../api/generated/models/host-group';
import { PlaybookVersion } from '../../../api/generated/models/playbook-version';
import { VersionAction } from '../../../api/generated/models/version-action';
import { SKIP_NOT_FOUND_PAGE } from '../../../core/http/error.interceptor';
import { NotificationService } from '../../../core/http/notification.service';
import { toProblemDetails } from '../../../core/http/problem-details';
import { ConfirmDialog, ConfirmDialogData } from '../../../shared/confirm-dialog/confirm-dialog';
import { DraftDiscard } from '../../../shared/draft-discard/draft-discard';
import { TARGET_GROUPS_MAX, taskNameError } from '../../../shared/form-validators/form-validators';
import { StatusChip } from '../../../shared/status-chip/status-chip';
import { YamlViewer } from '../../../shared/yaml-viewer/yaml-viewer';
import { AddTaskDialog, NewTask } from '../add-task-dialog/add-task-dialog';
import {
  closedReason,
  compareDraft,
  conflictReason,
  describeFailure,
  DraftAction,
  isResultUnknown,
  missingSubmitReason,
  NOT_DONE,
  SAVED_ELSEWHERE,
  statusOf,
} from '../draft-actions';
import { DraftPreview, PreviewAnswer } from '../draft-preview';
import {
  applySaved,
  buildEditorForm,
  buildTaskForm,
  captureState,
  EditorForm,
  EditorState,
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
import { validatedTasks, ValidationResults } from '../validation-issues';
import { IssueTarget, ValidationPanel } from '../validation-panel/validation-panel';

/**
 * The loaded Draft, its form and the last saved state: serialized right after the form was built,
 * after a save the state that was sent. A save replaces this object but never the form.
 */
interface Editor {
  version: PlaybookVersion;
  form: EditorForm;
  snapshot: string;
  /** The saved content. `version` keeps the tasks and groups that were opened. */
  stored: EditorState;
}

type Busy = 'saving' | 'discarding' | 'reloading' | 'validating' | 'submitting' | 'checking';

const BUSY: Record<Busy, { noun: string; progress: string | null }> = {
  saving: { noun: 'the save', progress: null },
  discarding: { noun: 'the discard', progress: null },
  reloading: { noun: 'loading the latest version', progress: 'Loading the latest version…' },
  validating: { noun: 'the validation', progress: 'Validating… This can take a few seconds.' },
  submitting: { noun: 'the submit', progress: 'Submitting…' },
  checking: { noun: 'the check', progress: 'Checking the latest version…' },
};

/** Result of the last action that needs attention; stays until the next one. */
interface Notice {
  text: string;
  /** Rejected with field errors: the list of problems belongs here. */
  problems: boolean;
  /** Replaces `text` when no problem is left. */
  solved?: string;
  /** Add why Submit is missing (it can become known later than this notice). */
  missingSubmit?: boolean;
  /** Offers to load the state again: after an unknown result, or when that has failed. */
  check?: DraftAction | 'latest';
}

/** What to say around a comparison with the stored draft. */
interface CheckTexts {
  title: string;
  /** Before the reason when the draft was changed or closed, and when it cannot be loaded. */
  problem: string;
  /** When the draft is still the same one. */
  same: (latest: PlaybookVersion) => Notice | null;
  retry: DraftAction | 'latest';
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
const OWN_SAVE = 'This may be your own earlier save, whose answer did not arrive.';
const DRAFT_GONE = 'This draft no longer exists. Your changes cannot be saved; copy them first.';

interface GroupOption {
  id: string;
  label: string;
  disabled: boolean;
}

/**
 * `/versions/:id/edit` (frontend.md §6): top bar, target groups, task list, task form, preview,
 * save, validate, submit, discard and the unsaved-changes check.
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
    ValidationPanel,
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
  private readonly notifications = inject(NotificationService);
  protected readonly preview = inject(DraftPreview);
  private readonly taskList = viewChild(TaskList);
  private readonly taskHeading = viewChild<ElementRef<HTMLElement>>('taskHeading');

  /** Route parameter `:id`. */
  readonly id = input.required<string>();

  protected readonly editor = signal<Editor | null>(null);
  protected readonly loadFailed = signal(false);
  protected readonly hostGroups = signal<HostGroup[] | null>(null);
  protected readonly groupsFailed = signal(false);
  protected readonly selectedKey = signal<string | null>(null);
  /** Increased on every change of the form, so the views below follow it (zoneless). */
  private readonly revision = signal(0);

  protected readonly busy = signal<Busy | null>(null);
  protected readonly progress = computed(() => {
    const busy = this.busy();
    return busy && BUSY[busy].progress;
  });
  protected readonly notice = signal<Notice | null>(null);
  /** "Saved" until the next change. */
  protected readonly saved = signal<string | null>(null);
  private readonly serverProblems = signal<Problem[]>([]);
  protected readonly results = signal<ValidationResults | null>(null);
  /** The stored draft is another one than the one shown here; only loading it again helps. */
  protected readonly stale = signal(false);
  /** Option of the selected task that gets the focus once it is rendered. */
  protected readonly focusOption = signal<string | null>(null);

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

  protected readonly dirty = computed(() => {
    this.revision();
    const editor = this.editor();
    return editor !== null && !isClean(editor);
  });

  /**
   * Anything that would be lost, also typed text that is left out of the serialized state because it
   * cannot be sent. A stored value that blocks Save is no change of the user.
   */
  private readonly hasLocalChanges = computed(() => {
    this.revision();
    const tasks = this.editor()?.form.controls.tasks.controls ?? [];
    return this.dirty() || tasks.some((task) => task.controls.params.hasUnsentText());
  });

  /**
   * Why Validate and Submit are disabled. Both work on the stored draft, so it must be exactly what
   * the form shows. A value that cannot be sent is left out of the serialized state: with it the
   * form can differ from the stored draft without being dirty.
   */
  protected readonly actionBlock = computed(() => {
    const busy = this.busy();
    if (busy) {
      return `Wait until ${BUSY[busy].noun} has finished.`;
    }
    if (this.stale()) {
      return 'This draft was saved somewhere else. Reload the latest version first.';
    }
    if (this.blockingTasks()) {
      return `Correct the marked values first (task ${this.blockingTasks()}).`;
    }
    return this.dirty()
      ? 'Save your changes first. Validate and Submit use the saved draft.'
      : null;
  });

  protected readonly missingSubmit = computed(() => {
    const editor = this.editor();
    // A validation has answered, but its allowedActions are not known yet.
    if (!editor || this.results()?.verified === false) {
      return null;
    }
    return missingSubmitReason(editor.version, editor.stored, this.hostGroups());
  });

  /**
   * Active groups plus every group that the Draft had when it was opened, has now, or that is
   * selected: a group can be archived while the editor is open. Each of them must have an option:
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
    const kept = [...stored.map((s) => s.id), ...editor.stored.targetGroupIds, ...selected];
    return [
      ...all.filter((g) => !g.isArchived || kept.includes(g.id)),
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
  /** The running save, validation, check or reload; a confirmed discard or submit is never cancelled. */
  private actionRequest: Subscription | null = null;
  /** The state whose answer `serverProblems` shows. */
  private answered: { sent: SentState; rejected: boolean } | null = null;
  /** A save ended without a definite answer: a later conflict may be the user's own save. */
  private resultUnknown = false;
  /** The same for a submit: a submitted version may be the user's own submit. */
  private submitUnknown = false;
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
    return !this.leaving && editor !== null && !isClean(editor);
  }

  /** Used by the `canDeactivate` guard. */
  canLeave(): boolean | Observable<boolean> {
    if (!this.wouldLoseChanges()) {
      return true;
    }
    return this.confirm({
      title: 'Unsaved changes',
      message: 'This draft has unsaved changes. Leave the editor and lose them?',
      confirmLabel: 'Leave',
    });
  }

  protected onBeforeUnload(event: BeforeUnloadEvent): void {
    if (this.wouldLoseChanges()) {
      event.preventDefault();
    }
  }

  private wouldLoseChanges(): boolean {
    return !this.leaving && this.hasLocalChanges();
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

  protected selectTask(key: string): void {
    this.focusOption.set(null);
    this.selectedKey.set(key);
  }

  protected selectIssue({ taskKey, field }: IssueTarget): void {
    this.selectTask(taskKey);
    if (field === null) {
      this.optionFocused(false);
    } else {
      this.focusOption.set(field);
    }
  }

  protected optionFocused(found: boolean): void {
    this.focusOption.set(null);
    if (!found) {
      this.taskHeading()?.nativeElement.focus();
    }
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
        this.selectTask(task.controls.key.value);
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
        if (this.isShown(editor)) {
          this.busy.set(null);
          then();
        }
      };
      this.draftDiscard.delete(editor.version.id).subscribe({
        next: ifOpen(() => void this.leaveTo(['/playbooks', editor.version.playbookId])),
        error: (err: unknown) => ifOpen(() => this.discardFailed(editor, err))(),
      });
    });
  }

  /** Validates the stored draft, then compares it with the one shown here. */
  protected validate(): void {
    const editor = this.editor();
    if (!editor || !this.can('Validate') || this.actionBlock()) {
      return;
    }
    // Nothing is unsaved, so this is the stored content: positions and error keys belong to it.
    const sent = captureState(editor.form);
    this.start('validating');
    this.actionRequest = validateVersion(
      this.http,
      this.config.rootUrl,
      { versionId: editor.version.id },
      new HttpContext().set(SKIP_NOT_FOUND_PAGE, true),
    ).subscribe({
      next: ({ body: { runs, state } }) => {
        this.updateVersion({ validation: state });
        this.results.set({
          runs,
          checkedAt: state.checkedAt,
          tasks: validatedTasks(sent),
          verified: false,
        });
        if (!this.answered || this.answered.sent.order <= sent.order) {
          this.showErrors(sent, {}, false);
        }
        // Still 'validating'. The answer has no allowedActions, so Submit appears only now.
        this.checkDraft(editor, {
          title: 'Draft changed',
          problem: 'The validation has finished.',
          same: () => null,
          retry: 'latest',
        });
      },
      error: (err: unknown) => this.actionFailed(editor, 'validate', sent, err),
    });
  }

  /**
   * Submit cannot be undone and sends no `rowVersion`. So the stored draft is compared after the
   * confirmation, right before the request. Leaving the editor does not cancel a confirmed submit.
   */
  protected submit(): void {
    const editor = this.editor();
    if (!editor || !this.can('Submit') || this.actionBlock()) {
      return;
    }
    const { id, versionNumber, playbookName } = editor.version;
    this.confirm({
      title: 'Submit for review',
      message: `Submit v${versionNumber} of "${playbookName}" for review? The version becomes immutable: it can no longer be edited or discarded. Later changes need a new draft.`,
      confirmLabel: 'Submit',
    }).subscribe((confirmed) => {
      if (!confirmed || !this.isOpen(editor) || !this.can('Submit') || this.actionBlock()) {
        return;
      }
      const sent = captureState(editor.form);
      this.start('submitting');
      this.fetchVersion(id).subscribe({
        next: ({ body: latest }) => {
          const allowed =
            compareDraft(editor.version, latest) === 'same' &&
            latest.allowedActions.includes('Submit') &&
            latest.playbookName === playbookName &&
            isClean(editor);
          if (allowed) {
            this.sendSubmit(editor, sent);
          } else if (this.isShown(editor)) {
            this.draftChecked(editor, latest, {
              title: 'Draft not submitted',
              problem: NOT_DONE.submit,
              same: (same) => submitStopped(same, playbookName),
              retry: 'submit',
            });
          } else {
            this.notifications.error(`${NOT_DONE.submit} It has changed since you confirmed.`);
          }
        },
        error: (err: unknown) => {
          const text = `${NOT_DONE.submit} The latest version could not be checked.`;
          if (this.isShown(editor)) {
            this.busy.set(null);
            this.versionFailed(err, { text, problems: false });
          } else {
            this.notifications.error(text);
          }
        },
      });
    });
  }

  private sendSubmit(editor: Editor, sent: SentState): void {
    submitVersion(
      this.http,
      this.config.rootUrl,
      { versionId: editor.version.id },
      new HttpContext().set(SKIP_NOT_FOUND_PAGE, true),
    ).subscribe({
      next: ({ body }) => {
        if (this.isShown(editor)) {
          this.submitted(body);
        }
      },
      error: (err: unknown) => {
        if (this.isShown(editor)) {
          this.actionFailed(editor, 'submit', sent, err);
        } else {
          this.notifications.error(describeFailure('submit', err).text);
        }
      },
    });
  }

  /** Opens the read-only view; the editor stays busy, so nothing can be changed until then. */
  private submitted({ id, status, rowVersion, allowedActions, validation }: PlaybookVersion): void {
    this.busy.set('submitting');
    this.updateVersion({ status, rowVersion, allowedActions, validation });
    void this.leaveTo(['/versions', id]).finally(() => this.busy.set(null));
  }

  private actionFailed(editor: Editor, action: DraftAction, sent: SentState, err: unknown): void {
    this.busy.set(null);
    const { kind, text } = describeFailure(action, err);
    const problem = err instanceof HttpErrorResponse ? toProblemDetails(err) : null;
    switch (kind) {
      case 'invalid':
        this.showRejected(sent, problem?.errors ?? {}, {
          text,
          solved: `${NOT_DONE[action]} No problems are left; save and validate again.`,
        });
        return;
      case 'expired':
        this.preview.pause();
        break;
      case 'unknown':
        this.submitUnknown ||= action === 'submit';
        this.notice.set({ text, problems: false, check: action });
        return;
      case 'check': {
        const own =
          action === 'submit' && problem?.code === 'version_not_draft' && this.submitUnknown
            ? ' This may be your own earlier submit, whose answer did not arrive.'
            : '';
        const notice: Notice = {
          text: text + own,
          problems: false,
          missingSubmit: problem?.code === 'host_group_archived',
        };
        this.notice.set(notice);
        this.busy.set('checking');
        this.checkDraft(editor, {
          title: action === 'validate' ? 'Draft not validated' : 'Draft not submitted',
          problem: notice.text,
          same: () => notice,
          retry: 'latest',
        });
        return;
      }
    }
    this.showNotice(text);
  }

  /** "Check status" after an unknown result, "Check again" after a failed check. */
  protected checkAgain(what: DraftAction | 'latest'): void {
    const editor = this.editor();
    if (!editor || this.busy()) {
      return;
    }
    const before = editor.version.validation.checkedAt;
    this.start('checking');
    this.checkDraft(editor, {
      title: 'Draft changed',
      problem: '',
      same: ({ validation }) =>
        what === 'latest'
          ? null
          : {
              problems: false,
              text:
                what === 'submit'
                  ? 'The draft has not been submitted so far. You can submit it again.'
                  : validation.checkedAt === before
                    ? 'The validation has not finished so far. You can validate again.'
                    : 'The validation has finished.',
            },
      retry: what,
    });
  }

  /**
   * Loads the stored draft and compares it. The form, its changes and the selection are never
   * touched; `busy` must be set and ends here.
   */
  private checkDraft(editor: Editor, texts: CheckTexts): void {
    this.actionRequest = this.fetchVersion(editor.version.id).subscribe({
      next: ({ body }) => this.draftChecked(editor, body, texts),
      error: (err: unknown) => {
        this.busy.set(null);
        this.versionFailed(err, {
          text: `${texts.problem} The latest version could not be checked.`.trim(),
          problems: false,
          check: texts.retry,
        });
      },
    });
  }

  private draftChecked(editor: Editor, latest: PlaybookVersion, texts: CheckTexts): void {
    this.busy.set(null);
    const outcome = compareDraft(editor.version, latest);
    if (outcome === 'same') {
      // The rowVersion is still the shown one, so nobody has saved since: the results are about it.
      this.results.update((results) => results && { ...results, verified: true });
      const { playbookName, allowedActions, validation } = latest;
      const renamed = playbookName !== editor.version.playbookName;
      this.updateVersion({ playbookName, allowedActions, validation });
      if (renamed) {
        this.preview.refresh();
      }
      this.refreshArchivedGroups();
      this.notice.set(texts.same(latest));
      return;
    }
    if (
      outcome === 'closed' &&
      this.submitUnknown &&
      latest.status !== 'Draft' &&
      !this.hasLocalChanges()
    ) {
      this.submitted(latest);
      return;
    }
    // The rowVersion of the other content is never taken over: the next save would overwrite it.
    const reasons = [outcome === 'changed' ? SAVED_ELSEWHERE : closedReason(latest)];
    if (outcome === 'changed') {
      this.stale.set(true);
      if (this.resultUnknown) {
        reasons.push(OWN_SAVE);
      }
    }
    this.offerReload(editor, texts.title, reasons.join(' '), texts.problem);
  }

  /** A failed load of the latest version: `notice`, unless the reason is known. */
  private versionFailed(err: unknown, notice: Notice): void {
    const status = statusOf(err);
    if (status === 401) {
      this.preview.pause();
    }
    this.notice.set(
      status === 404
        ? { text: DRAFT_GONE, problems: false }
        : status === 401
          ? { text: `${notice.text} ${SESSION_EXPIRED}`, problems: false }
          : notice,
    );
  }

  protected reloadStale(): void {
    const editor = this.editor();
    if (!editor || this.busy()) {
      return;
    }
    if (this.hasLocalChanges()) {
      this.offerReload(editor, 'Reload the latest version', SAVED_ELSEWHERE, KEPT);
    } else {
      this.reloadLatest(editor);
    }
  }

  private fetchVersion(versionId: string) {
    return getVersion(
      this.http,
      this.config.rootUrl,
      { versionId },
      new HttpContext().set(SKIP_NOT_FOUND_PAGE, true),
    );
  }

  /** Never replaces the form or the snapshot. */
  private updateVersion(changes: Partial<PlaybookVersion>): void {
    this.editor.update(
      (editor) => editor && { ...editor, version: { ...editor.version, ...changes } },
    );
  }

  /** A group may have been archived after the list was loaded; its name explains the obstacle. */
  private refreshArchivedGroups(): void {
    if (this.missingSubmit()) {
      this.loadGroups();
    }
  }

  private start(action: Busy): void {
    this.busy.set(action);
    this.notice.set(null);
    this.saved.set(null);
  }

  /** The same form is still shown (a save replaces the `Editor` object, but not its form). */
  private isOpen(editor: Editor): boolean {
    return this.editor()?.form === editor.form;
  }

  /** Also `false` after the editor was left. */
  private isShown(editor: Editor): boolean {
    return !this.destroyRef.destroyed && this.isOpen(editor);
  }

  private saveSucceeded(editor: Editor, sent: SentState, saved: PlaybookVersion): void {
    // Only these parts of the response: the form keeps its own state, which may already be newer.
    const { rowVersion, allowedActions, validation } = saved;
    this.editor.set({
      form: editor.form,
      version: { ...editor.version, rowVersion, allowedActions, validation },
      snapshot: applySaved(editor.form, sent, saved.tasks),
      stored: sent.body,
    });
    // Accepted with the shown rowVersion, so nobody else had saved before.
    this.results.update((results) => results && { ...results, verified: true });
    this.resultUnknown = false;
    this.refreshArchivedGroups();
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
          this.showRejected(sent, problem?.errors ?? {}, {
            text: 'The draft was not saved. Correct the marked values and save again.',
            solved: 'The draft was not saved. No problems are left; save again.',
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
          reasons.push(OWN_SAVE);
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
    this.showNotice(`${notice} ${reason}`.trim());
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
    this.actionRequest = this.fetchVersion(id)
      .pipe(finalize(() => this.busy.set(null)))
      .subscribe({
        next: (r) => {
          if (r.body.allowedActions.includes('Edit')) {
            this.open(r.body);
          } else {
            void this.leaveTo(['/versions', id]);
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

  /** Field errors of a rejected request, at their fields and in the summary. */
  private showRejected(
    sent: SentState,
    errors: Record<string, string[]>,
    texts: { text: string; solved: string },
  ): void {
    // The preview of a newer state may have answered first: its errors are the current ones.
    const last = this.answered;
    if (!last || last.sent.order < sent.order || last.sent.json === sent.json) {
      this.showErrors(sent, errors, true);
    }
    this.notice.set({ ...texts, problems: true });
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
  private leaveTo(commands: string[]): Promise<boolean> {
    this.leaving = true;
    return this.router
      .navigate(commands, { replaceUrl: true })
      .finally(() => (this.leaving = false));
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
    this.submitUnknown = false;
    this.results.set(null);
    this.stale.set(false);
    this.focusOption.set(null);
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
    this.editor.set({
      version,
      form,
      snapshot: snapshotOf(form),
      stored: captureState(form).body,
    });
    this.selectedKey.set(form.controls.tasks.controls[0]?.controls.key.value ?? null);
    this.preview.open(version.id, form);
    this.refreshArchivedGroups();
  }
}

function isClean(editor: Editor): boolean {
  return snapshotOf(editor.form) === editor.snapshot;
}

/** Why a confirmed submit was not sent although nobody else has saved the draft. */
function submitStopped(latest: PlaybookVersion, confirmedName: string): Notice {
  const problems = false;
  if (!latest.allowedActions.includes('Submit')) {
    return latest.validation.status === 'Passed'
      ? { text: NOT_DONE.submit, problems, missingSubmit: true }
      : { text: `${NOT_DONE.submit} It is no longer validated; validate again.`, problems };
  }
  return {
    text:
      latest.playbookName === confirmedName
        ? `${NOT_DONE.submit} It was changed in the meantime.`
        : `${NOT_DONE.submit} The playbook was renamed to "${latest.playbookName}". Check the draft and submit it again.`,
    problems,
  };
}
