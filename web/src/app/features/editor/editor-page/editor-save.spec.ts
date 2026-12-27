import { provideHttpClient, withInterceptors } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
  TestRequest,
} from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { MATERIAL_ANIMATIONS } from '@angular/material/core';
import { provideRouter, Router, withComponentInputBinding } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { of } from 'rxjs';
import { ApiConfiguration } from '../../../api/generated/api-configuration';
import { PlaybookTask } from '../../../api/generated/models/playbook-task';
import { PlaybookVersion } from '../../../api/generated/models/playbook-version';
import { VersionUpdate } from '../../../api/generated/models/version-update';
import { AuthService } from '../../../core/auth/auth.service';
import { errorInterceptor } from '../../../core/http/error.interceptor';
import { NotificationService } from '../../../core/http/notification.service';
import { DraftPreview } from '../draft-preview';
import { captureState, EditorForm } from '../editor-form';
import { editorRoutes } from '../editor.routes';
import { MODULES } from '../testing/module-fixtures';
import { EditorPage } from './editor-page';

@Component({ template: 'stub page' })
class StubPage {}

const API = 'http://localhost:5080/api/v1';
const URL = `${API}/versions/A`;
const UNKNOWN = 'It is not known whether the draft was saved.';
const NOT_SAVED = 'The draft was not saved.';
const OWN_SAVE = 'This may be your own earlier save, whose answer did not arrive.';
const NOT_LOADED = 'The latest version could not be loaded. Your changes are kept.';
const EXPIRED = 'Your session has expired.';

function task(n: number, name: string, overrides: Partial<PlaybookTask> = {}): PlaybookTask {
  return {
    id: `t${n}`,
    position: n,
    name,
    moduleFqcn: 'ansible.builtin.debug',
    params: { msg: name },
    condition: null,
    become: null,
    changedWhen: null,
    ...overrides,
  };
}

function draft(overrides: Partial<PlaybookVersion> = {}): PlaybookVersion {
  return {
    id: 'A',
    playbookId: 'p1',
    playbookName: 'Demo',
    versionNumber: 2,
    parentVersionId: null,
    status: 'Draft',
    targetGroups: [{ id: 'g-web', name: 'web' }],
    become: true,
    gatherFacts: true,
    tasks: [task(1, 'One'), task(2, 'Two'), task(3, 'Three')],
    createdBy: { id: 'a', displayName: 'Anna Author' },
    createdAt: '2026-12-01T10:00:00Z',
    updatedAt: '2026-12-01T10:00:00Z',
    submittedAt: null,
    review: null,
    validation: { status: 'NotRun', checkedAt: null },
    allowedActions: ['Edit', 'Validate', 'Delete', 'Download'],
    rowVersion: 1,
    ...overrides,
  };
}

describe('EditorPage: save, reload, discard', () => {
  let backend: HttpTestingController;
  let harness: RouterTestingHarness;
  let router: Router;
  let notify: ReturnType<typeof vi.fn>;
  let login: ReturnType<typeof vi.fn>;

  beforeEach(async () => {
    notify = vi.fn();
    login = vi.fn();
    TestBed.configureTestingModule({
      providers: [
        provideRouter(
          [
            {
              path: 'versions',
              children: [
                { path: ':id/edit', children: editorRoutes },
                { path: ':id', component: StubPage },
              ],
            },
            { path: 'playbooks/:id', component: StubPage },
            { path: 'other', component: StubPage },
          ],
          withComponentInputBinding(),
        ),
        provideHttpClient(withInterceptors([errorInterceptor])),
        provideHttpClientTesting(),
        { provide: ApiConfiguration, useValue: { rootUrl: 'http://localhost:5080' } },
        { provide: MATERIAL_ANIMATIONS, useValue: { animationsDisabled: true } },
        { provide: NotificationService, useValue: { error: notify } },
        { provide: AuthService, useValue: { forceRefresh: () => of(false), login } },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
    harness = await RouterTestingHarness.create();
  });

  afterEach(() => {
    try {
      previews(); // sent by a timer; everything else must have been expected
      backend.verify();
    } finally {
      TestBed.resetTestingModule();
    }
  });

  const previews = () => backend.match((r) => r.url.endsWith('/preview'));
  const settle = async () => {
    await harness.fixture.whenStable();
    const modules = backend.match((r) => r.url.startsWith(`${API}/modules/`));
    for (const request of modules) {
      request.flush(MODULES[decodeURIComponent(request.request.url.split('/').at(-1) as string)]);
    }
    // On a slow machine a newer state may already have cancelled a request.
    for (const request of previews().filter((r) => !r.cancelled)) {
      request.flush({ yaml: 'yaml', errors: {} });
    }
    await harness.fixture.whenStable();
  };
  const page = () => harness.routeDebugElement?.componentInstance as EditorPage;
  const form = () => (page() as unknown as { editor(): { form: EditorForm } }).editor().form;
  const byId = <T extends HTMLElement>(id: string) =>
    document.querySelector<T>(`[data-testid="${id}"]`);
  const text = (id: string) => byId(id)?.textContent?.replace(/\s+/g, ' ').trim() ?? null;
  const texts = (id: string) =>
    [...document.querySelectorAll(`[data-testid="${id}"]`)].map((e) =>
      e.textContent?.replace(/\s+/g, ' ').trim(),
    );
  const rows = () => [...document.querySelectorAll<HTMLElement>('[data-testid="task-row"]')];
  const rowNames = () => texts('task-row-name');
  const dialog = () => document.querySelector('mat-dialog-container');
  const disabled = (id: string) => byId<HTMLButtonElement>(id)?.disabled;

  async function click(id: string) {
    byId(id)?.click();
    await settle();
  }
  async function rowAction(index: number, action: string) {
    rows()[index].querySelector<HTMLButtonElement>(`[data-action="${action}"]`)?.click();
    await settle();
  }
  async function type(id: string, value: string) {
    const input = byId<HTMLInputElement>(id) as HTMLInputElement;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    await settle();
  }
  async function add(name: string) {
    await click('add-task');
    backend
      .expectOne(`${API}/modules`)
      .flush([{ fqcn: 'ansible.builtin.copy', shortDescription: 'Copy', isEnabled: true }]);
    await settle();
    document.querySelector<HTMLInputElement>('[data-testid="module-option"] input')?.click();
    await type('new-task-name', name);
    await click('add-task-confirm');
  }
  async function open(overrides: Partial<PlaybookVersion> = {}) {
    await harness.navigateByUrl('/versions/A/edit');
    backend.expectOne(URL).flush(draft(overrides));
    backend.expectOne(`${API}/host-groups?includeArchived=true`).flush([]);
    await settle();
  }

  /** Clicks Save and returns the request, unanswered. */
  function save(): TestRequest {
    byId('save')?.click();
    return backend.expectOne((r) => r.method === 'PUT' && r.url === URL);
  }
  const body = (request: TestRequest) => request.request.body as VersionUpdate;
  /** What the backend answers: the sent tasks, new ones with an id, and a new `rowVersion`. */
  function saved(request: TestRequest, rowVersion: number): PlaybookVersion {
    const sent = body(request);
    return draft({
      rowVersion,
      tasks: sent.tasks.map((t) => ({ ...t, id: t.id ?? `new-${t.position}` })),
    });
  }
  async function succeed(request: TestRequest, rowVersion = 2) {
    request.flush(saved(request, rowVersion));
    await settle();
  }
  async function fail(request: TestRequest, status: number, problem: object = {}) {
    if (status === 0) {
      request.error(new ProgressEvent('error'), { status: 0, statusText: '' });
    } else {
      request.flush(
        { status, code: 'internal_error', title: 'x', traceId: 't', ...problem },
        { status, statusText: 'x' },
      );
    }
    await settle();
  }
  const conflict = (request: TestRequest) => fail(request, 409, { code: 'concurrency_conflict' });
  const warnsBeforeUnload = () => {
    const event = new Event('beforeunload', { cancelable: true });
    window.dispatchEvent(event);
    return event.defaultPrevented;
  };

  describe('success', () => {
    it('sends the full state with rowVersion and is clean afterwards', async () => {
      await open();
      await type('task-name', 'One changed');
      const request = save();
      const { rowVersion, ...rest } = body(request);
      expect(rowVersion).toBe(1);
      expect(rest).toEqual(captureState(form()).body);
      expect(rest.tasks.map((t) => [t.id, t.position, t.name])).toEqual([
        ['t1', 1, 'One changed'],
        ['t2', 2, 'Two'],
        ['t3', 3, 'Three'],
      ]);
      const before = form();
      await succeed(request);
      expect(page().isDirty()).toBe(false);
      expect(form()).toBe(before); // not rebuilt
      expect(text('save-status')).toBe('Saved.');
      expect(notify).not.toHaveBeenCalled();
    });

    it('the next save sends the new ids and the new rowVersion', async () => {
      await open();
      await add('Four');
      const first = save();
      expect('id' in body(first).tasks[3]).toBe(false);
      await succeed(first, 5);
      expect(page().isDirty()).toBe(false);

      await type('task-name', 'Four changed');
      expect(text('save-status')).toBe('');
      const second = save();
      expect(body(second).rowVersion).toBe(5);
      expect(body(second).tasks.map((t) => t.id)).toEqual(['t1', 't2', 't3', 'new-4']);
      await succeed(second, 6);
      expect(page().isDirty()).toBe(false);
    });

    it('the snapshot is the sent state, not the normalized response', async () => {
      await open();
      await type('task-name', 'One changed');
      const request = save();
      const response = saved(request, 2);
      response.tasks[1] = { ...response.tasks[1], params: { msg: 'normalized' } };
      request.flush(response);
      await settle();
      expect(page().isDirty()).toBe(false);
      expect(rowNames()).toEqual(['1. One changed', '2. Two', '3. Three']);
      expect(captureState(form()).body.tasks[1].params).toEqual({ msg: 'Two' });
    });

    it('takes the new allowedActions', async () => {
      await open();
      const request = save();
      request.flush({ ...saved(request, 2), allowedActions: ['Edit', 'Validate', 'Submit'] });
      await settle();
      expect(byId('submit')).not.toBeNull();
      expect(byId('discard')).toBeNull();
    });
  });

  describe('changes while the save is running', () => {
    it('only Save and Discard are disabled; an edit stays and is dirty', async () => {
      await open();
      await type('task-name', 'Sent');
      const request = save();
      await settle();
      expect([disabled('save'), disabled('discard')]).toEqual([true, true]);
      expect(text('save')).toBe('Saving…');
      await type('task-name', 'Later');
      await succeed(request);
      expect(rowNames()[0]).toBe('1. Later');
      expect(page().isDirty()).toBe(true);
      expect(text('save-status')).toBe('Saved. Later changes are not saved yet.');
      expect([disabled('save'), disabled('discard')]).toEqual([false, false]);

      await type('task-name', 'Sent');
      expect(page().isDirty()).toBe(false);
    });

    it('new ids go to their tasks after a reorder', async () => {
      await open({ tasks: [] });
      await add('First');
      await add('Second');
      const request = save();
      await rowAction(0, 'down');
      await succeed(request);
      expect(rowNames()).toEqual(['1. Second', '2. First']);
      expect(page().isDirty()).toBe(true);
      expect(captureState(form()).body.tasks.map((t) => [t.name, t.id])).toEqual([
        ['Second', 'new-2'],
        ['First', 'new-1'],
      ]);
      await rowAction(1, 'up');
      expect(page().isDirty()).toBe(false);
    });

    it('a removed new task is deleted by the next save, an added one is created', async () => {
      await open();
      await add('Four');
      const request = save();
      await rowAction(3, 'remove');
      await click('confirm-dialog-confirm');
      await add('Five');
      await succeed(request);
      expect(page().isDirty()).toBe(true);
      const next = save();
      expect(body(next).tasks.map((t) => [t.name, t.id])).toEqual([
        ['One', 't1'],
        ['Two', 't2'],
        ['Three', 't3'],
        ['Five', undefined],
      ]);
      await succeed(next, 3);
      expect(page().isDirty()).toBe(false);
    });

    it('a dialog that was open when the save finished still works', async () => {
      await open();
      const request = save();
      await rowAction(2, 'remove');
      await succeed(request);
      await click('confirm-dialog-confirm');
      expect(rowNames()).toEqual(['1. One', '2. Two']);
    });

    it('leaving asks, and cancels the request', async () => {
      await open();
      await type('task-name', 'Changed');
      const request = save();
      const navigation = router.navigateByUrl('/other');
      await vi.waitFor(() => expect(dialog()?.textContent).toContain('unsaved changes'));
      byId('confirm-dialog-confirm')?.click();
      expect(await navigation).toBe(true);
      expect(request.cancelled).toBe(true);
    });
  });

  describe('Save is blocked only by values that cannot be sent', () => {
    it('a client error does not block', async () => {
      await open();
      await type('task-name', '');
      expect(disabled('save')).toBe(false);
      const request = save();
      expect(body(request).tasks[0].name).toBe('');
      await fail(request, 400, {
        code: 'validation_failed',
        errors: { 'tasks[0].name': ['The name is required.'] },
      });
      expect(text('name-problem')).toBe('The name is required.');
    });

    it('text in a number field blocks', async () => {
      const waitFor = task(1, 'Wait', { moduleFqcn: 'ansible.builtin.wait_for', params: {} });
      await open({ tasks: [waitFor] });
      const port = document.querySelector<HTMLInputElement>(
        '[data-option="port"] input',
      ) as HTMLInputElement;
      port.value = 'abc';
      port.dispatchEvent(new Event('input'));
      await settle();
      expect(disabled('save')).toBe(true);
      expect(text('preview-omits')).toContain('task 1');
      (page() as unknown as { save(): void }).save();
      backend.expectNone(URL);
    });
  });

  describe('400', () => {
    const COPY = [
      task(1, 'Copy', {
        moduleFqcn: 'ansible.builtin.copy',
        params: { content: 'a', src: 'b', dest: '/c' },
      }),
      task(2, 'Debug', { params: { msg: 'x', gone: 1 } }),
    ];
    const reject = (request: TestRequest, errors: Record<string, string[]>) =>
      fail(request, 400, { code: 'validation_failed', errors });
    const inOption = (name: string) =>
      [...document.querySelectorAll(`[data-option="${name}"] [data-testid="server-error"]`)].map(
        (e) => e.textContent,
      );

    it('shows the errors at their fields and a summary', async () => {
      await open({ tasks: COPY });
      await reject(save(), {
        targetGroupIds: ['Bad group.'],
        tasks: ['Too many.'],
        '': ['Body.'],
        'tasks[0].id': ['Bad id.'],
        'tasks[0].name': ['Bad name.'],
        'tasks[0].params.content': ["Set either 'content' or 'src', not both."],
        'tasks[0].condition': ['Bad condition.'],
        'tasks[1].params.gone': ["Unknown option 'gone'."],
      });
      expect(notify).not.toHaveBeenCalled();
      expect(text('save-notice')).toContain(
        'The draft was not saved. Correct the marked values and save again.',
      );
      expect(texts('problem')).toEqual([
        'Target groups: Bad group.',
        'Too many.',
        'Body.',
        'Task 1: Bad id.',
        'Task 1 – name: Bad name.',
        "Task 1 – content: Set either 'content' or 'src', not both.",
        'Task 1 – condition: Bad condition.',
        "Task 2 – gone: Unknown option 'gone'.",
      ]);
      expect(texts('groups-problem')).toEqual(['Bad group.']);
      expect(texts('task-problem')).toEqual(['Bad id.']);
      expect(texts('name-problem')).toEqual(['Bad name.']);
      expect(texts('condition-server-error')).toEqual(['Bad condition.']);
      expect(inOption('content')).toEqual(["Set either 'content' or 'src', not both."]);
      expect(inOption('src')).toEqual([]);
      expect(texts('task-row-problems')).toEqual(['4 problems', '1 problem']);
      expect(byId('preview-problems')).toBeNull(); // the list is shown once

      // The entry selects its task; an option without a control is listed at the task.
      [...document.querySelectorAll<HTMLElement>('[data-testid="problem"] button')].at(-1)?.click();
      await settle();
      expect(byId<HTMLInputElement>('task-name')?.value).toBe('Debug');
      expect(texts('task-problem')).toEqual(["gone: Unknown option 'gone'."]);
    });

    it('follows tasks that were moved or removed after sending', async () => {
      await open();
      const request = save();
      await rowAction(0, 'down'); // Two, One, Three
      await rowAction(2, 'remove');
      await click('confirm-dialog-confirm');
      await reject(request, { 'tasks[0].name': ['For One.'], 'tasks[2].name': ['For Three.'] });
      expect(texts('problem')).toEqual(['Task 2 – name: For One.']);
      expect(rows().map((r) => !!r.querySelector('[data-testid="task-row-problems"]'))).toEqual([
        false,
        true,
      ]);
    });

    it('opens the advanced options for an error inside them', async () => {
      await open({
        tasks: [task(1, 'Copy', { moduleFqcn: 'ansible.builtin.copy', params: { dest: '/c' } })],
      });
      const details = () => byId<HTMLDetailsElement>('advanced');
      expect(details()?.open).toBe(false);
      await reject(save(), { 'tasks[0].params.validate': ['Bad command.'] });
      expect(details()?.open).toBe(true);
      expect(inOption('validate')).toEqual(['Bad command.']);
    });

    it('an error of the client comes first on the same field', async () => {
      await open({ tasks: [task(1, 'Copy', { moduleFqcn: 'ansible.builtin.copy', params: {} })] });
      await reject(save(), { 'tasks[0].params.dest': ["The option 'dest' is required."] });
      // The empty required field already shows its own error.
      expect(document.querySelector('[data-option="dest"] mat-error')?.textContent).toContain(
        'This option is required.',
      );
      expect(inOption('dest')).toEqual([]);
    });

    it('a preview of the rejected state keeps the errors, a newer one replaces them', async () => {
      await open();
      const answers = harness.routeDebugElement?.injector.get(DraftPreview).answers;
      const sent = captureState(form());
      await reject(save(), { 'tasks[0].id': ['Bad id.'], 'tasks[1].name': ['Bad.'] });
      answers?.next({ sent, errors: {} }); // older
      answers?.next({ sent: captureState(form()), errors: {} }); // same state
      await settle();
      expect(texts('problem')).toHaveLength(2);

      form().controls.tasks.at(0).controls.name.setValue('Changed');
      answers?.next({ sent: captureState(form()), errors: { 'tasks[1].name': ['Bad.'] } });
      await settle();
      expect(texts('problem')).toEqual(['Task 2 – name: Bad.']);
      answers?.next({ sent: captureState(form()), errors: {} });
      await settle();
      expect(text('save-notice')).toBe(
        'The draft was not saved. No problems are left; save again.',
      );
    });

    it('does not bring back errors that a newer preview has already cleared', async () => {
      await open();
      const answers = harness.routeDebugElement?.injector.get(DraftPreview).answers;
      const request = save();
      form().controls.tasks.at(0).controls.name.setValue('Fixed');
      answers?.next({ sent: captureState(form()), errors: { 'tasks[2].name': ['New.'] } });
      await reject(request, { 'tasks[0].name': ['Bad.'] });
      expect(texts('problem')).toEqual(['Task 3 – name: New.']);
      expect(text('save-notice')).toContain('The draft was not saved.');

      // The same state again: the save knows more than the preview.
      await succeed(save());
      const second = save();
      answers?.next({ sent: captureState(form()), errors: {} });
      await reject(second, { 'tasks[0].id': ['Bad id.'] });
      expect(texts('problem')).toEqual(['Task 1: Bad id.']);
    });

    it('a successful save removes the errors', async () => {
      await open();
      await reject(save(), { 'tasks[0].name': ['Bad.'] });
      await succeed(save());
      expect(texts('problem')).toEqual([]);
      expect(byId('save-notice')).toBeNull();
    });
  });

  it('shows the errors of the preview at the fields and under the YAML', async () => {
    await open();
    const answers = harness.routeDebugElement?.injector.get(DraftPreview).answers;
    answers?.next({ sent: captureState(form()), errors: { 'tasks[0].name': ['Bad name.'] } });
    await settle();
    expect(text('name-problem')).toBe('Bad name.');
    expect(texts('problem')).toEqual(['Task 1 – name: Bad name.']);
    expect(byId('preview-problems')).not.toBeNull();
    expect(byId('save-notice')).toBeNull();
  });

  it('shows the YAML of the preview 300 ms after opening', async () => {
    await open();
    await vi.waitFor(async () => {
      await settle();
      expect(byId('preview')?.textContent).toContain('yaml');
      expect(byId('yaml-text')?.textContent).toBe('yaml');
    });
    expect(byId('yaml-copy')).not.toBeNull();
  });

  describe('other errors keep the changes', () => {
    const changed = async () => {
      await open();
      await type('task-name', 'Changed');
    };
    const kept = () => {
      expect(rowNames()[0]).toBe('1. Changed');
      expect(page().isDirty()).toBe(true);
      expect(disabled('save')).toBe(false);
    };

    it('413: not saved, may be too large', async () => {
      await changed();
      await fail(save(), 413, { code: 'payload_too_large' });
      expect(notify).toHaveBeenCalledExactlyOnceWith('The request is too large (limit 1 MB).');
      expect(text('save-notice')).toBe(
        `${NOT_SAVED} Your changes are kept. A very large draft (over 1 MB) can cause this.`,
      );
      kept();
    });

    it('0: the result is unknown, may be too large', async () => {
      await changed();
      await fail(save(), 0);
      expect(notify).toHaveBeenCalledExactlyOnceWith('Connection failed. Please try again.');
      expect(text('save-notice')).toBe(
        `${UNKNOWN} Your changes are kept here and you can save again. A very large draft (over 1 MB) can also cause this.`,
      );
      expect(text('save-notice')).not.toContain('not saved');
      kept();
    });

    it.each([500, 503])('%i: the result is unknown', async (status) => {
      await changed();
      await fail(save(), status);
      expect(text('save-notice')).toBe(
        `${UNKNOWN} Your changes are kept here and you can save again.`,
      );
      kept();
    });

    it('404: the draft is gone; no not-found page', async () => {
      await changed();
      await fail(save(), 404, { code: 'not_found' });
      expect(text('save-notice')).toContain('This draft no longer exists.');
      expect(dialog()).toBeNull();
      expect(router.url).toBe('/versions/A/edit');
      kept();
    });

    it('400 without errors and other codes: not saved', async () => {
      await changed();
      await fail(save(), 400);
      expect(text('save-notice')).toBe(`${NOT_SAVED} Your changes are kept.`);
      await fail(save(), 415);
      expect(text('save-notice')).toBe(`${NOT_SAVED} Your changes are kept.`);
      kept();
    });

    it('401 after "stay" at the login redirect: says that saving needs a new login', async () => {
      await changed();
      // The redirect of the login makes the browser ask; the user stays.
      login.mockImplementation(() => expect(warnsBeforeUnload()).toBe(true));
      await fail(save(), 401, { code: 'unauthorized' });
      expect(login).toHaveBeenCalledTimes(1);
      expect(text('save-notice')).toBe(
        `${EXPIRED} The changes cannot be saved until you log in again. The login reloads this page and the changes are lost, so copy them first.`,
      );
      expect(notify).not.toHaveBeenCalled();
      kept();

      // A later save tries again.
      await fail(save(), 401, { code: 'unauthorized' });
      expect(login).toHaveBeenCalledTimes(2);
      kept();
    });

    it('401: edits send no preview until a save succeeds', async () => {
      await changed();
      await fail(save(), 401, { code: 'unauthorized' });
      previews();
      await type('task-name', 'Later');
      await new Promise((resolve) => setTimeout(resolve, 400));
      expect(previews()).toHaveLength(0);

      await succeed(save());
      await vi.waitFor(() => expect(previews()).toHaveLength(1));
    });
  });

  describe('conflict dialog', () => {
    it.each<[string, number, object, string, string | null]>([
      ['concurrency_conflict', 409, {}, 'This draft was saved somewhere else', null],
      ['version_not_draft', 409, { detail: 'Not a draft.' }, 'Not a draft.', 'Not a draft.'],
      ['playbook_archived', 409, { detail: 'Archived.' }, 'Archived.', 'Archived.'],
      [
        'forbidden',
        403,
        { detail: 'Only the author.' },
        'Only the author.',
        'You are not allowed to do this. Only the author.',
      ],
    ])('%s: asks, never reloads by itself', async (code, status, extra, reason, message) => {
      await open();
      await type('task-name', 'Changed');
      await fail(save(), status, { code, ...extra });
      expect(dialog()?.textContent).toContain(reason);
      expect(dialog()?.textContent).not.toContain(OWN_SAVE);
      expect(text('confirm-dialog-confirm')).toBe('Reload latest');
      expect(text('confirm-dialog-cancel')).toBe('Keep editing');
      if (message) {
        expect(notify).toHaveBeenCalledExactlyOnceWith(message);
      } else {
        expect(notify).not.toHaveBeenCalled();
      }
      backend.expectNone(URL);

      await click('confirm-dialog-cancel');
      backend.expectNone(URL);
      expect(rowNames()[0]).toBe('1. Changed');
      expect(page().isDirty()).toBe(true);
      expect(text('save-notice')).toContain(`${NOT_SAVED} Your changes are kept.`);
      expect(text('save-notice')).toContain(reason);
    });

    it.each([0, 500])(
      'after a save with unknown result (%i): may be the own save',
      async (code) => {
        await open();
        await type('task-name', 'Changed');
        await fail(save(), code);
        await conflict(save());
        expect(dialog()?.textContent).toContain(OWN_SAVE);
        await click('confirm-dialog-cancel');
        expect(text('save-notice')).toContain(OWN_SAVE);

        // Still true for the next attempt.
        await conflict(save());
        expect(dialog()?.textContent).toContain(OWN_SAVE);
        await click('confirm-dialog-cancel');
      },
    );

    it('after an unknown result another code gets no such text', async () => {
      await open();
      await fail(save(), 0);
      await fail(save(), 409, { code: 'playbook_archived', detail: 'Archived.' });
      expect(dialog()?.textContent).not.toContain(OWN_SAVE);
      await click('confirm-dialog-cancel');
    });

    it('not any more after a successful save', async () => {
      await open();
      await fail(save(), 0);
      await succeed(save());
      await conflict(save());
      expect(dialog()?.textContent).not.toContain(OWN_SAVE);
      await click('confirm-dialog-cancel');
    });

    it('not any more after a reload', async () => {
      await open();
      await fail(save(), 0);
      await conflict(save());
      await click('confirm-dialog-confirm');
      backend.expectOne(URL).flush(draft({ rowVersion: 9 }));
      await settle();
      await conflict(save());
      expect(dialog()?.textContent).not.toContain(OWN_SAVE);
      await click('confirm-dialog-cancel');
    });
  });

  describe('Reload latest', () => {
    /** A changed draft whose save conflicted; "Reload latest" was clicked. */
    async function reloading() {
      await open();
      await type('task-name', 'Changed');
      await conflict(save());
      await click('confirm-dialog-confirm');
      return backend.expectOne((r) => r.method === 'GET' && r.url === URL);
    }

    it('keeps the form until the new version is there, then replaces it', async () => {
      const request = await reloading();
      const old = form();
      expect(rowNames()[0]).toBe('1. Changed');
      expect(page().isDirty()).toBe(true);
      expect(warnsBeforeUnload()).toBe(true);
      expect([disabled('save'), disabled('discard')]).toEqual([true, true]);
      expect(text('save-status')).toBe('Loading the latest version…');

      request.flush(draft({ rowVersion: 9, tasks: [task(7, 'From the server')] }));
      await settle();
      expect(form()).not.toBe(old);
      expect(rowNames()).toEqual(['1. From the server']);
      expect(byId<HTMLInputElement>('task-name')?.value).toBe('From the server');
      expect(page().isDirty()).toBe(false);
      expect(byId('save-notice')).toBeNull();
      expect(text('save-status')).toBe('');
      expect(disabled('save')).toBe(false);

      const next = save();
      expect(body(next).rowVersion).toBe(9);
      expect(body(next).tasks[0].id).toBe('t7');
      await succeed(next, 10);
    });

    it('without Edit: opens the read-only view without the leave dialog', async () => {
      const request = await reloading();
      request.flush(draft({ status: 'InReview', allowedActions: ['Download'] }));
      await vi.waitFor(() => expect(router.url).toBe('/versions/A'));
      expect(dialog()).toBeNull();
    });

    it.each<[number, string]>([
      [0, NOT_LOADED],
      [500, NOT_LOADED],
      [401, `${NOT_LOADED} ${EXPIRED}`],
      [404, 'This draft no longer exists.'],
    ])('failed with %i: everything stays and it can be repeated', async (status, notice) => {
      const request = await reloading();
      const old = form();
      await fail(request, status);
      expect(form()).toBe(old);
      expect(rowNames()).toEqual(['1. Changed', '2. Two', '3. Three']);
      expect(page().isDirty()).toBe(true);
      expect(warnsBeforeUnload()).toBe(true);
      expect(text('save-notice')).toContain(notice);
      expect(router.url).toBe('/versions/A/edit');
      expect(login).toHaveBeenCalledTimes(status === 401 ? 1 : 0);

      const navigation = router.navigateByUrl('/other');
      await vi.waitFor(() => expect(dialog()?.textContent).toContain('unsaved changes'));
      byId('confirm-dialog-cancel')?.click();
      expect(await navigation).toBe(false);
      await settle();

      const again = save();
      expect(body(again).rowVersion).toBe(1);
      expect(body(again).tasks[0].name).toBe('Changed');
      await conflict(again);
      await click('confirm-dialog-confirm');
      backend.expectOne(URL).flush(draft({ rowVersion: 9 }));
      await settle();
      expect(rowNames()[0]).toBe('1. One');
      expect(page().isDirty()).toBe(false);
    });
  });

  describe('Discard', () => {
    const discard = async () => {
      await click('discard');
      expect(dialog()?.textContent).toContain('Discard the draft v2 of "Demo"?');
      await click('confirm-dialog-confirm');
      return backend.expectOne((r) => r.method === 'DELETE' && r.url === URL);
    };

    it('is hidden without Delete', async () => {
      await open({ allowedActions: ['Edit'] });
      expect(byId('discard')).toBeNull();
    });

    it('does nothing when it is not confirmed', async () => {
      await open();
      await click('discard');
      await click('confirm-dialog-cancel');
      backend.expectNone(URL);
      expect(disabled('discard')).toBe(false);
    });

    it.each([204, 404])('%i: opens the playbook without the leave dialog', async (status) => {
      await open();
      const navigate = vi.spyOn(router, 'navigate');
      await type('task-name', 'Changed');
      const request = await discard();
      request.flush(null, { status, statusText: 'x' });
      await vi.waitFor(() => expect(router.url).toBe('/playbooks/p1'));
      expect(navigate).toHaveBeenCalledExactlyOnceWith(['/playbooks', 'p1'], { replaceUrl: true });
      expect(dialog()).toBeNull();
    });

    it.each([403, 409])('%i: asks, keeps the changes', async (status) => {
      await open();
      await type('task-name', 'Changed');
      const request = await discard();
      // The generated client asks for text, so the body arrives as a string.
      request.flush(
        JSON.stringify({ status, code: 'version_not_draft', detail: 'Already submitted.' }),
        { status, statusText: 'x' },
      );
      await settle();
      expect(notify.mock.calls.at(-1)?.[0]).toContain('Already submitted.');
      expect(dialog()?.textContent).toContain('Already submitted.');
      expect(text('confirm-dialog-confirm')).toBe('Reload latest');
      await click('confirm-dialog-cancel');
      expect(text('save-notice')).toContain('The draft was not discarded.');
      expect(page().isDirty()).toBe(true);
      expect(router.url).toBe('/versions/A/edit');
    });

    it('leaving does not cancel the confirmed discard, and nothing navigates later', async () => {
      await open();
      const request = await discard();
      expect(await router.navigateByUrl('/other')).toBe(true);
      expect(request.cancelled).toBe(false);
      const navigate = vi.spyOn(router, 'navigate');
      request.flush(null, { status: 204, statusText: 'x' });
      await settle();
      expect(navigate).not.toHaveBeenCalled();
      expect(router.url).toBe('/other');
    });

    it('opening another draft meanwhile: it is usable and stays open', async () => {
      await open();
      const request = await discard();
      await harness.navigateByUrl('/versions/B/edit');
      backend.expectOne(`${API}/versions/B`).flush(draft({ id: 'B', playbookId: 'p2' }));
      await settle();
      expect(request.cancelled).toBe(false);
      expect([disabled('save'), disabled('discard')]).toEqual([false, false]);
      request.flush(null, { status: 204, statusText: 'x' });
      await settle();
      expect(router.url).toBe('/versions/B/edit');
    });

    it('0: the result is unknown; leaving still asks', async () => {
      await open();
      await type('task-name', 'Changed');
      (await discard()).error(new ProgressEvent('error'), { status: 0, statusText: '' });
      await settle();
      expect(text('save-notice')).toContain('It is not known whether the draft was discarded.');
      expect(page().isDirty()).toBe(true);
      expect(warnsBeforeUnload()).toBe(true);
    });
  });
});
