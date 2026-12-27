import {
  editorHarness,
  issue,
  NO_SUBMIT,
  PASSED,
  result,
  run,
  T1,
  T2,
  task,
  WITH_SUBMIT,
} from '../testing/editor-harness';

const WAIT_FOR = task(1, 'Wait', { moduleFqcn: 'ansible.builtin.wait_for', params: {} });
const COPY = { moduleFqcn: 'ansible.builtin.copy', params: { dest: '/c' } };
const FAILED = result([
  issue({ taskPosition: 2, message: 'For Two.' }),
  issue({ message: 'For all.' }),
]);

describe('EditorPage: validate', () => {
  let ui: Awaited<ReturnType<typeof editorHarness>>;
  beforeEach(async () => (ui = await editorHarness()));
  afterEach(() => ui.verify());

  const option = (name: string) =>
    document.querySelector<HTMLInputElement>(`[data-option="${name}"] input`);
  const issueButtons = () => [
    ...document.querySelectorAll<HTMLButtonElement>('[data-testid="issue"] button'),
  ];

  describe('when it is disabled', () => {
    it('a value that cannot be sent blocks, although the draft is not dirty', async () => {
      await ui.open({ tasks: [WAIT_FOR], allowedActions: WITH_SUBMIT, validation: PASSED });
      await ui.typeIn(option('port'), 'abc');
      expect(ui.page().isDirty()).toBe(false);
      expect([ui.disabled('validate'), ui.disabled('submit')]).toEqual([true, true]);
      expect(ui.text('action-block')).toBe('Correct the marked values first (task 1).');
    });

    it('while a save or a validation runs; the methods check it too', async () => {
      await ui.open({ allowedActions: WITH_SUBMIT, validation: PASSED });
      ui.byId('save')?.click();
      const save = ui.backend.expectOne((r) => r.method === 'PUT');
      await ui.settle();
      expect([ui.disabled('validate'), ui.disabled('submit')]).toEqual([true, true]);
      expect(ui.text('action-block')).toBe('Wait until the save has finished.');
      const page = ui.page() as unknown as { validate(): void; submit(): void };
      page.validate();
      page.submit();
      await ui.settle();
      expect(ui.dialog()).toBeNull();
      await ui.fail(save, 400);

      const request = ui.validate();
      await ui.settle();
      expect(['save', 'validate', 'submit', 'discard'].map(ui.disabled)).toEqual([
        true,
        true,
        true,
        true,
      ]);
      expect(ui.text('action-block')).toBe('Wait until the validation has finished.');
      expect(ui.text('save-status')).toContain('Validating…');
      request.flush(result());
      await ui.settle();
      expect(ui.disabled('save')).toBe(true); // until the draft was compared
      await ui.latest({ allowedActions: WITH_SUBMIT });
      expect(ui.text('action-block')).toBeNull();
    });

    it('while a discard or a reload runs', async () => {
      await ui.open();
      await ui.click('discard');
      await ui.click('confirm-dialog-confirm');
      expect(ui.text('action-block')).toBe('Wait until the discard has finished.');
      await ui.fail(
        ui.backend.expectOne((r) => r.method === 'DELETE'),
        500,
      );
      expect(ui.text('action-block')).toBeNull();
    });

    it('says nothing when neither action is allowed', async () => {
      await ui.open({ allowedActions: ['Edit'] });
      await ui.type('task-name', 'Changed');
      expect(ui.byId('action-block')).toBeNull();
    });
  });

  describe('success', () => {
    it('Submit appears after the comparison, without rebuilding the form', async () => {
      await ui.open();
      expect(ui.byId('submit')).toBeNull();
      const form = ui.form();
      const request = ui.validate();
      request.flush(result());
      await ui.settle();
      expect(ui.text('validation-badge')).toBe('Passed');
      expect(ui.byId('submit')).toBeNull();
      expect(ui.byId('missing-submit')).toBeNull(); // the allowedActions are not known yet
      await ui.latest({
        validation: { status: 'Passed', checkedAt: T2 },
        allowedActions: WITH_SUBMIT,
      });
      expect(ui.disabled('submit')).toBe(false);
      expect(ui.form()).toBe(form);
      expect(ui.byId('save-notice')).toBeNull();
      expect(ui.notify).not.toHaveBeenCalled();
    });

    it('edits made during the validation stay and keep Submit disabled', async () => {
      await ui.open();
      const request = ui.validate();
      await ui.type('task-name', 'Later');
      request.flush(result());
      await ui.settle();
      await ui.latest({
        validation: { status: 'Passed', checkedAt: T2 },
        allowedActions: WITH_SUBMIT,
      });
      expect(ui.texts('task-row-name')[0]).toBe('1. Later');
      expect(ui.page().isDirty()).toBe(true);
      expect(ui.disabled('submit')).toBe(true);
      expect(ui.text('action-block')).toContain('Save your changes first.');
      expect(ui.text('validation-dirty')).toContain('For the saved draft');
    });

    it('shows both runs and every issue; warnings are no errors', async () => {
      await ui.open();
      await ui.validated(
        result([
          issue({ taskPosition: 2, field: 'msg', rule: 'args[module]', message: 'Bad.' }),
          issue({ taskPosition: 2, field: 'nope', message: 'No control.', severity: 'warning' }),
          issue({ message: 'Play.' }),
          issue({ taskPosition: 9, message: 'Nowhere.' }),
        ]),
      );
      expect(ui.texts('run-summary')).toEqual([
        'syntax-check 1.2.3 – passed (1.8 s)',
        'ansible-lint 1.2.3 – failed, 3 errors, 1 warning (1.8 s)',
      ]);
      expect(ui.issueGroups()).toEqual([
        ['Whole playbook', 'Error Play. rule'],
        ['Task 2 "Two"', 'Error msg: Bad. args[module]', 'Warning nope: No control. rule'],
        ['Task 9', 'Error Nowhere. rule'],
      ]);
      expect(ui.text('validation-counts')).toBe('3 errors, 1 warning');
      expect(issueButtons()).toHaveLength(2);
    });

    it('a failed syntax check: ansible-lint was not run', async () => {
      await ui.open();
      const failed = run({ tool: 'syntax-check', success: false, issues: [] });
      await ui.validated({ runs: [failed], state: { status: 'Failed', checkedAt: T2 } });
      expect(ui.text('lint-skipped')).toContain('was not run');
      expect(ui.text('run-no-issues')).toContain('see its raw output');
    });

    it('clears the errors of an earlier rejected validation', async () => {
      await ui.open();
      await ui.fail(ui.validate(), 400, {
        code: 'validation_failed',
        errors: { 'tasks[1].moduleFqcn': ['Disabled.'] },
      });
      expect(ui.texts('problem')).toEqual(['Task 2: Disabled.']);
      await ui.validated(result(), { allowedActions: WITH_SUBMIT });
      expect(ui.texts('problem')).toEqual([]);
    });
  });

  describe('an issue selects its task and field', () => {
    const select = async (n: number) => {
      issueButtons()[n].click();
      await ui.settle();
    };
    const selected = () => ui.byId<HTMLInputElement>('task-name')?.value;

    it('after a reorder too', async () => {
      await ui.open();
      await ui.validated(FAILED);
      await ui.rowAction(1, 'down');
      expect(ui.texts('issue-group')[1]).toContain('Task 3 "Two"');
      await select(0);
      expect(selected()).toBe('Two');
      expect(document.activeElement).toBe(ui.byId('task-heading')); // no field
    });

    it('a removed task keeps its issue, without a link', async () => {
      await ui.open();
      await ui.validated(FAILED);
      await ui.rowAction(1, 'remove');
      await ui.click('confirm-dialog-confirm');
      expect(ui.issueGroups()[1]).toEqual(['Removed task "Two"', 'Error For Two. rule']);
      expect(issueButtons()).toHaveLength(0);
    });

    it('waits for the module, opens the advanced options and focuses once', async () => {
      await ui.open({ tasks: [task(1, 'One'), task(2, 'Copy', COPY)] });
      await ui.validated(result([issue({ taskPosition: 2, field: 'backup' })]));
      issueButtons()[0].click();
      await ui.settle(false);
      expect(option('backup')).toBeNull();
      await ui.settle();
      const field = document.querySelector('[data-option="backup"]');
      expect(ui.byId<HTMLDetailsElement>('advanced')?.open).toBe(true);
      expect(field?.contains(document.activeElement)).toBe(true);

      // The same issue again: the focus comes back.
      ui.byId('add-task')?.focus();
      issueButtons()[0].click();
      await ui.settle();
      expect(field?.contains(document.activeElement)).toBe(true);

      // A later selection of the same task must not move the focus again.
      ui.byId('add-task')?.focus();
      await ui.rowAction(0, 'select');
      await ui.rowAction(1, 'select');
      expect(ui.byId<HTMLInputElement>('task-name')?.value).toBe('Copy');
      expect(ui.byId<HTMLDetailsElement>('advanced')?.open).toBe(false);
      expect(document.querySelector('app-task-form')?.contains(document.activeElement)).toBe(false);
    });

    it('selecting another task by hand drops a waiting request', async () => {
      await ui.open({ tasks: [task(1, 'One'), task(2, 'Copy', COPY)] });
      await ui.validated(result([issue({ taskPosition: 2, field: 'dest' })]));
      issueButtons()[0].click();
      await ui.settle(false);
      ui.all('task-row')[0].querySelector<HTMLElement>('[data-action="select"]')?.click();
      await ui.settle();
      expect(document.activeElement).not.toBe(ui.byId('task-heading'));
      await ui.rowAction(1, 'select');
      expect(option('dest')).not.toBeNull();
      expect(document.activeElement).not.toBe(option('dest'));
    });

    it('a field without a control: the task gets the focus and the issue stays listed', async () => {
      await ui.open();
      await ui.validated(result([issue({ taskPosition: 2, field: 'nope', message: 'Bad.' })]));
      await select(0);
      expect(selected()).toBe('Two');
      expect(document.activeElement).toBe(ui.byId('task-heading'));
      expect(ui.text('issue')).toBe('Error nope: Bad. rule');
    });
  });

  describe('results of an older content', () => {
    it('after an edit: badge and results stay, for the saved draft', async () => {
      await ui.open();
      await ui.validated(FAILED);
      expect(ui.byId('validation-dirty')).toBeNull();
      await ui.type('task-name', 'Changed');
      expect(ui.text('validation-badge')).toBe('Failed');
      expect(ui.text('validation-dirty')).toContain('your changes are not validated');
      expect(ui.byId('validation-outdated')).toBeNull();
      expect(ui.all('issue')).toHaveLength(2);
    });

    it('after a save that changed the content: outdated, still linked', async () => {
      await ui.open();
      await ui.validated(FAILED);
      await ui.type('task-name', 'Changed');
      await ui.save({ validation: { status: 'Outdated', checkedAt: T2 } });
      expect(ui.text('validation-badge')).toBe('Outdated');
      expect(ui.text('validation-outdated')).toContain('older than the saved draft');
      expect(issueButtons()).toHaveLength(1);
    });

    it('after a save with the same content: current', async () => {
      await ui.open();
      await ui.validated(FAILED);
      await ui.save({ validation: { status: 'Failed', checkedAt: T2 } });
      expect(ui.byId('validation-outdated')).toBeNull();
      expect(ui.byId('validation-newer')).toBeNull();
    });

    it('a newer validation elsewhere', async () => {
      await ui.open();
      await ui.validated(FAILED);
      await ui.save({
        validation: { status: 'Passed', checkedAt: '2026-12-01T12:00:00Z' },
        allowedActions: WITH_SUBMIT,
      });
      expect(ui.text('validation-newer')).toContain('A newer validation exists');
      expect(ui.byId('validation-newer')?.querySelector('a')?.getAttribute('href')).toBe(
        '/versions/A',
      );
      expect(ui.byId('validation-outdated')).toBeNull();
    });

    it.each([
      ['NotRun', null, 'has not been validated yet'],
      ['Outdated', T1, 'has changed since the last validation'],
      ['Failed', T1, 'validation history'],
      ['Passed', T1, 'validation history'],
    ] as const)('a reopened draft: %s', async (status, checkedAt, hint) => {
      await ui.open({ validation: { status, checkedAt }, allowedActions: WITH_SUBMIT });
      expect(ui.text('validation-hint')).toContain(hint);
      expect(ui.all('issue')).toHaveLength(0);
    });

    it('a failed validation keeps the earlier results', async () => {
      await ui.open();
      await ui.validated(FAILED);
      await ui.fail(ui.validate(), 429, { code: 'rate_limited' }, '7');
      expect(ui.all('issue')).toHaveLength(2);
      expect(ui.text('validation-badge')).toBe('Failed');
    });
  });

  describe('the draft was saved somewhere else', () => {
    const changed = async () => {
      await ui.open();
      ui.validate().flush(FAILED);
      await ui.settle();
      await ui.latest({ rowVersion: 7, allowedActions: WITH_SUBMIT });
    };

    it('results without links, a dialog, and both actions disabled', async () => {
      await changed();
      expect(ui.dialog()).toContain('saved somewhere else');
      await ui.click('confirm-dialog-cancel');
      expect(ui.byId('validation-unverified')).not.toBeNull();
      expect(issueButtons()).toHaveLength(0);
      expect(ui.disabled('validate')).toBe(true);
      expect(ui.text('action-block')).toContain('Reload the latest version first.');
    });

    it('the other rowVersion is never taken over: the next save must conflict', async () => {
      await changed();
      await ui.click('confirm-dialog-cancel');
      expect(ui.byId('submit')).toBeNull();
      ui.byId('save')?.click();
      const save = ui.backend.expectOne((r) => r.method === 'PUT');
      expect((save.request.body as { rowVersion: number }).rowVersion).toBe(1);
      await ui.fail(save, 409, { code: 'concurrency_conflict' });
    });

    it('"Reload latest" loads it and lifts the block', async () => {
      await changed();
      await ui.click('confirm-dialog-cancel');
      await ui.click('reload-stale');
      await ui.latest({ rowVersion: 7, playbookName: 'Demo', tasks: [task(1, 'Other')] });
      expect(ui.texts('task-row-name')).toEqual(['1. Other']);
      expect(ui.text('action-block')).toBeNull();
      expect(ui.disabled('validate')).toBe(false);
      expect(ui.all('issue')).toHaveLength(0);
    });

    it('"Reload latest" asks when there are changes', async () => {
      await changed();
      await ui.click('confirm-dialog-cancel');
      await ui.type('task-name', 'Mine');
      await ui.click('reload-stale');
      ui.noVersionRequest();
      expect(ui.dialog()).toContain('lose your local changes');
      await ui.click('confirm-dialog-cancel');
      expect(ui.texts('task-row-name')[0]).toBe('1. Mine');
    });

    it('"Reload latest" also asks for a typed value that is not in the state', async () => {
      await ui.open({ tasks: [WAIT_FOR] });
      ui.validate().flush(result());
      await ui.settle();
      await ui.latest({ rowVersion: 7, tasks: [WAIT_FOR] });
      await ui.click('confirm-dialog-cancel');
      await ui.typeIn(option('port'), 'abc');
      expect(ui.page().isDirty()).toBe(false);
      await ui.click('reload-stale');
      ui.noVersionRequest();
      expect(ui.dialog()).toContain('lose your local changes');
      await ui.click('confirm-dialog-cancel');
      expect(option('port')?.value).toBe('abc');
    });

    it('a rename is no other content of the form: name and preview are updated', async () => {
      await ui.open();
      await vi.waitFor(async () => {
        await ui.settle();
        expect(ui.previewed).toHaveLength(1); // the one after opening
      });
      ui.validate().flush(result());
      await ui.settle();
      const before = ui.previewed.length;
      await ui.latest({
        playbookName: 'Renamed',
        validation: { status: 'Outdated', checkedAt: T2 },
      });
      await vi.waitFor(async () => {
        await ui.settle();
        expect(ui.previewed.length).toBe(before + 1);
      });
      expect(document.querySelector('h1')?.textContent).toContain('Renamed');
      expect(ui.text('validation-badge')).toBe('Outdated');
      expect(ui.dialog()).toBeNull();
    });
  });

  describe('the comparison fails', () => {
    it('results without links, no Submit; "Check again" repeats only the comparison', async () => {
      await ui.open();
      ui.validate().flush(FAILED);
      await ui.settle();
      await ui.latestFails(500);
      expect(ui.text('save-notice')).toContain(
        'The validation has finished. The latest version could not be checked.',
      );
      expect(issueButtons()).toHaveLength(0);
      await ui.click('check-status');
      await ui.latest({ validation: FAILED.state });
      expect(issueButtons()).toHaveLength(1);
      expect(ui.byId('save-notice')).toBeNull();
    });

    it('404: the draft is gone, no not-found page', async () => {
      await ui.open();
      ui.validate().flush(FAILED);
      await ui.settle();
      await ui.latestFails(404);
      expect(ui.text('save-notice')).toContain('This draft no longer exists.');
      expect(ui.router.url).toBe('/versions/A/edit');
    });
  });

  describe('errors', () => {
    it('400: at the fields, through the validated order', async () => {
      await ui.open();
      const request = ui.validate();
      await ui.rowAction(0, 'down');
      await ui.fail(request, 400, {
        code: 'validation_failed',
        errors: { 'tasks[0].name': ['Bad.'], targetGroupIds: ['None.'] },
      });
      expect(ui.text('save-notice')).toContain('The draft was not validated. Correct');
      expect(ui.texts('problem')).toEqual(['Task 2 – name: Bad.', 'Target groups: None.']);
      ui.noVersionRequest();
    });

    it('400: says so when an edit has solved the problems', async () => {
      await ui.open();
      await ui.fail(ui.validate(), 400, {
        code: 'validation_failed',
        errors: { 'tasks[0].name': ['Bad.'] },
      });
      await ui.type('task-name', 'Better');
      await vi.waitFor(async () => {
        await ui.settle();
        expect(ui.text('save-notice')).toBe(
          'The draft was not validated. No problems are left; save and validate again.',
        );
      });
    });

    it('401: nothing was validated, the preview stops', async () => {
      await ui.open();
      await ui.fail(ui.validate(), 401);
      expect(ui.login).toHaveBeenCalledOnce();
      expect(ui.text('save-notice')).toContain('Your session has expired. The draft was not');
      const before = ui.previewed.length;
      await ui.type('task-name', 'Changed');
      await new Promise((resolve) => setTimeout(resolve, 400));
      await ui.settle();
      expect(ui.previewed.length).toBe(before);
    });

    it('404: no not-found page', async () => {
      await ui.open();
      await ui.fail(ui.validate(), 404);
      expect(ui.text('save-notice')).toBe(
        'The draft was not validated. This draft no longer exists.',
      );
      expect(ui.router.url).toBe('/versions/A/edit');
    });

    it('403: loads the state again without touching the form', async () => {
      await ui.open();
      const request = ui.validate();
      await ui.type('task-name', 'Mine');
      await ui.fail(request, 403, { code: 'forbidden', detail: 'Only the author.' });
      await ui.latest({ allowedActions: ['Edit'] });
      expect(ui.text('save-notice')).toBe('The draft was not validated. Only the author.');
      expect(ui.byId('validate')).toBeNull();
      expect(ui.texts('task-row-name')[0]).toBe('1. Mine');
    });

    it.each(['version_not_draft', 'playbook_archived'])(
      '409 %s: offers the read-only version, never by itself',
      async (code) => {
        await ui.open();
        await ui.fail(ui.validate(), 409, { code, detail: 'Closed.' });
        await ui.latest({ allowedActions: ['Download'] });
        expect(ui.router.url).toBe('/versions/A/edit');
        expect(ui.text('save-notice')).toContain('The draft was not validated. Closed.');
        await ui.click('confirm-dialog-confirm');
        await ui.latest({ allowedActions: ['Download'] });
        expect(ui.router.url).toBe('/versions/A');
      },
    );

    it.each([
      [429, 'rate_limited', 'Too many requests; try again in 7 s.'],
      [503, 'ansible_service_unavailable', 'is unavailable. Nothing was stored; try again in 7 s.'],
      [503, 'ansible_service_timeout', 'did not finish in time. Nothing was stored; try'],
    ])('%i %s: a lasting notice, the editor stays usable', async (status, code, text) => {
      await ui.open();
      await ui.fail(ui.validate(), status, { code }, '7');
      expect(ui.text('save-notice')).toContain(text);
      expect(ui.byId('check-status')).toBeNull();
      expect(ui.notify).toHaveBeenCalledOnce();
      expect(ui.disabled('validate')).toBe(false);
      ui.noVersionRequest();
    });

    it.each([0, 500])('%i: unknown; "Check status" tells', async (status) => {
      await ui.open({ validation: { status: 'Failed', checkedAt: T1 } });
      const unknown = async () => {
        await ui.fail(ui.validate(), status);
        expect(ui.text('save-notice')).toContain(
          'It is not known whether the validation finished.',
        );
        await ui.click('check-status');
      };
      await unknown();
      await ui.latest({ validation: { status: 'Failed', checkedAt: T1 } });
      expect(ui.text('save-notice')).toContain('has not finished so far');
      await unknown();
      await ui.latest({
        validation: { status: 'Passed', checkedAt: T2 },
        allowedActions: WITH_SUBMIT,
      });
      expect(ui.text('save-notice')).toBe('The validation has finished.');
      expect(ui.disabled('submit')).toBe(false);
    });

    it('leaving the editor cancels a validation', async () => {
      await ui.open({ allowedActions: NO_SUBMIT });
      const request = ui.validate();
      await ui.router.navigateByUrl('/other');
      expect(request.cancelled).toBe(true);
    });
  });
});
