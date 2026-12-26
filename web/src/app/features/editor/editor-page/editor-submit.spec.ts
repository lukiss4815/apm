import { TestbedHarnessEnvironment } from '@angular/cdk/testing/testbed';
import { MatSelectHarness } from '@angular/material/select/testing';
import { PlaybookVersion } from '../../../api/generated/models/playbook-version';
import {
  draft,
  editorHarness,
  group,
  NO_SUBMIT,
  PASSED,
  result,
  T1,
  T2,
  task,
  URL,
  WITH_SUBMIT,
} from '../testing/editor-harness';

const READY: Partial<PlaybookVersion> = { validation: PASSED, allowedActions: WITH_SUBMIT };
const IN_REVIEW: Partial<PlaybookVersion> = {
  status: 'InReview',
  validation: PASSED,
  allowedActions: ['Download'],
  rowVersion: 9,
};
const NOT = 'The draft was not submitted.';
const UNKNOWN = 'It is not known whether the draft was submitted.';
const WEB_ARCHIVED = 'The target group "web" is archived. Remove it, save and validate again.';

describe('EditorPage: submit', () => {
  let ui: Awaited<ReturnType<typeof editorHarness>>;
  beforeEach(async () => (ui = await editorHarness()));
  afterEach(() => ui.verify());

  /** Up to the submit request, unanswered. */
  const sent = async () => {
    await ui.confirmSubmit();
    await ui.latest(READY);
    return ui.submitRequest();
  };

  it('confirms, compares the draft, and only then submits', async () => {
    await ui.open(READY);
    await ui.click('submit');
    expect(ui.dialog()).toContain('Submit v2 of "Demo" for review? The version becomes immutable');
    ui.noVersionRequest();
    await ui.click('confirm-dialog-confirm');
    ui.noSubmit();
    await ui.latest(READY);
    expect(ui.submitRequest().request.body).toBeNull();
  });

  it('nothing without a confirmation', async () => {
    await ui.open(READY);
    await ui.click('submit');
    await ui.click('confirm-dialog-cancel');
    ui.noVersionRequest();
    expect(ui.disabled('submit')).toBe(false);
  });

  it('nothing can be edited from the confirmation until the answer', async () => {
    await ui.open(READY);
    const inert = () => document.querySelectorAll('[inert]').length;
    expect(inert()).toBe(0);
    await ui.confirmSubmit();
    expect(inert()).toBe(2);
    await ui.latest(READY);
    expect(inert()).toBe(2);
    expect(ui.text('save-status')).toBe('Submitting…');
    await ui.fail(ui.submitRequest(), 500);
    expect(inert()).toBe(0);
  });

  it('a change that got in anyway stops it', async () => {
    await ui.open(READY);
    await ui.confirmSubmit();
    ui.form().controls.become.setValue(false);
    await ui.latest(READY);
    ui.noSubmit();
    expect(ui.text('save-notice')).toBe(`${NOT} It was changed in the meantime.`);
  });

  describe('success', () => {
    it('opens the version without a dialog; Back does not return to the editor', async () => {
      await ui.harness.navigateByUrl('/other');
      await ui.open(READY);
      const request = await sent();
      request.flush(draft(IN_REVIEW));
      await ui.settle();
      expect(ui.router.url).toBe('/versions/A');
      expect(ui.dialog()).toBeNull();
      ui.location.back();
      expect(ui.location.path()).toBe('/other');
    });

    it('a failed navigation offers no action any more', async () => {
      await ui.open(READY);
      const request = await sent();
      vi.spyOn(ui.router, 'navigate').mockResolvedValue(false);
      request.flush(draft(IN_REVIEW));
      await ui.settle();
      expect(['save', 'validate', 'submit', 'discard'].map((id) => ui.byId(id))).toEqual([
        null,
        null,
        null,
        null,
      ]);
      expect(ui.text('status-chip')).toBe('In review');
      expect(document.querySelectorAll('[inert]')).toHaveLength(0);
    });
  });

  describe('the comparison stops it', () => {
    const compared = async (latest: Partial<PlaybookVersion>) => {
      await ui.open(READY);
      await ui.confirmSubmit();
      await ui.latest({ ...READY, ...latest });
      ui.noSubmit();
    };

    it('saved somewhere else, although it has passed there too', async () => {
      await compared({ rowVersion: 2 });
      expect(ui.dialog()).toContain('saved somewhere else');
      await ui.click('confirm-dialog-cancel');
      expect(ui.text('save-notice')).toContain(NOT);
      expect([ui.disabled('validate'), ui.disabled('submit')]).toEqual([true, true]);
      expect(ui.disabled('save')).toBe(false);
    });

    it('already submitted somewhere else', async () => {
      await compared(IN_REVIEW);
      expect(ui.dialog()).toContain('already been submitted');
      expect(ui.router.url).toBe('/versions/A/edit');
    });

    it('renamed: the frozen YAML would carry a name that was never shown', async () => {
      await compared({ playbookName: 'Renamed' });
      expect(ui.text('save-notice')).toContain('The playbook was renamed to "Renamed".');
      await ui.click('submit');
      expect(ui.dialog()).toContain('Submit v2 of "Renamed"');
    });

    it('no longer validated', async () => {
      await compared({
        allowedActions: NO_SUBMIT,
        validation: { status: 'Outdated', checkedAt: T1 },
      });
      expect(ui.text('save-notice')).toBe(`${NOT} It is no longer validated; validate again.`);
      expect(ui.byId('missing-submit')).toBeNull();
      expect(ui.byId('submit')).toBeNull();
    });

    it('a group was archived: named as soon as the groups arrive', async () => {
      await compared({ allowedActions: NO_SUBMIT });
      const general = 'cannot be submitted now';
      expect(ui.text('save-notice')).toContain(general);
      ui.groupsRequest().flush([group('g-web', 'web', true)]);
      await ui.settle();
      expect(ui.text('save-notice')).toBe(`${NOT} ${WEB_ARCHIVED}`);
      expect(ui.text('missing-submit')).toBe(WEB_ARCHIVED);
      expect(ui.byId('submit')).toBeNull();
    });

    it.each([0, 401, 404, 500])('it fails with %i: not submitted', async (status) => {
      await ui.open(READY);
      await ui.confirmSubmit();
      await ui.latestFails(status);
      ui.noSubmit();
      const text = status === 404 ? 'This draft no longer exists.' : `${NOT} The latest version`;
      expect(ui.text('save-notice')).toContain(text);
      expect(ui.disabled('submit')).toBe(false);
    });
  });

  describe('passed without Submit', () => {
    const blocked: Partial<PlaybookVersion> = { validation: PASSED, allowedActions: NO_SUBMIT };

    it('loads the groups again: the list was older than the archiving', async () => {
      await ui.harness.navigateByUrl('/versions/A/edit');
      ui.groupsRequest().flush([group('g-web', 'web')]);
      ui.backend.expectOne(URL).flush(draft(blocked));
      await ui.settle();
      expect(ui.text('missing-submit')).toContain('cannot be submitted now');
      ui.groupsRequest().flush([group('g-web', 'web', true)]);
      await ui.settle();
      expect(ui.text('missing-submit')).toBe(WEB_ARCHIVED);
    });

    it('the groups cannot be loaded: a general text', async () => {
      await ui.open();
      await ui.validated(result());
      await ui.fail(ui.groupsRequest(), 500);
      expect(ui.text('missing-submit')).toContain('cannot be submitted now');
      expect(ui.text('groups-failed')).toContain('could not be loaded again');
    });

    it('no task', async () => {
      await ui.open({ ...blocked, tasks: [] });
      expect(ui.text('missing-submit')).toContain('At least one task is needed.');
    });

    it('stays while the removal is not saved, ends with the save', async () => {
      const archived = [group('g-web', 'web', true), group('g-db', 'db')];
      await ui.open(blocked, archived);
      ui.form().controls.targetGroupIds.setValue(['g-db']);
      await ui.settle();
      expect(ui.text('missing-submit')).toBe(WEB_ARCHIVED);

      await ui.save({
        targetGroups: [{ id: 'g-db', name: 'db' }],
        validation: { status: 'Outdated', checkedAt: T1 },
      });
      expect(ui.byId('missing-submit')).toBeNull();
      // Passed again but still without Submit: the removed group is no reason any more.
      await ui.validated(result(), { rowVersion: 2 });
      ui.groupsRequest().flush(archived);
      await ui.settle();
      expect(ui.text('missing-submit')).toContain('cannot be submitted now');
    });

    it.each([
      ['saved after opening', true],
      ['not saved yet', false],
    ])('a group that was added, %s, and then archived can be removed', async (_, saved) => {
      await ui.open({}, [group('g-web', 'web'), group('g-db', 'db')]);
      const groups = ui.form().controls.targetGroupIds;
      if (saved) {
        groups.setValue(['g-web', 'g-db']);
        await ui.settle();
        await ui.save({ validation: { status: 'NotRun', checkedAt: null } });
      }
      const request = ui.validate();
      if (!saved) {
        groups.setValue(['g-web', 'g-db']);
        await ui.settle();
      }
      request.flush(result());
      await ui.settle();
      await ui.latest({
        rowVersion: saved ? 2 : 1,
        validation: { status: 'Passed', checkedAt: T2 },
      });
      ui.groupsRequest().flush([group('g-web', 'web'), group('g-db', 'db', true)]);
      await ui.settle();

      const select = await TestbedHarnessEnvironment.documentRootLoader(
        ui.harness.fixture,
      ).getHarness(MatSelectHarness.with({ selector: '[data-testid="target-groups"]' }));
      expect(await select.getValueText()).toBe('web, db (archived)');
      await select.open();
      await (await select.getOptions({ text: 'db (archived)' }))[0].click();
      expect(groups.value).toEqual(['g-web']);
      // While it is still in the saved draft it stays in the list, but cannot be added again.
      const left = await select.getOptions({ text: 'db (archived)' });
      expect(await Promise.all(left.map((o) => o.isDisabled()))).toEqual(saved ? [true] : []);
      await select.close();
    });

    it('after a validation and after a save', async () => {
      await ui.open();
      await ui.validated(result());
      ui.groupsRequest().flush([group('g-web', 'web', true)]);
      await ui.settle();
      expect(ui.text('missing-submit')).toBe(WEB_ARCHIVED);
      await ui.save({ validation: { status: 'Passed', checkedAt: T2 } });
      ui.groupsRequest().flush([group('g-web', 'web')]);
      await ui.settle();
      expect(ui.text('missing-submit')).toContain('cannot be submitted now');
    });
  });

  describe('errors', () => {
    it('400: at the fields; not submitted', async () => {
      await ui.open(READY);
      await ui.fail(await sent(), 400, {
        code: 'validation_failed',
        errors: { tasks: ['Need one.'], 'tasks[1].moduleFqcn': ['Disabled.'] },
      });
      expect(ui.text('save-notice')).toContain(`${NOT} Correct the marked values`);
      expect(ui.texts('problem')).toEqual(['Need one.', 'Task 2: Disabled.']);
    });

    it('401, 404 and 429: not submitted', async () => {
      await ui.open(READY);
      await ui.fail(await sent(), 401);
      expect(ui.text('save-notice')).toContain(`Your session has expired. ${NOT}`);
      await ui.fail(await sent(), 404);
      expect(ui.text('save-notice')).toBe(`${NOT} This draft no longer exists.`);
      await ui.fail(await sent(), 429, { code: 'rate_limited' }, '7');
      expect(ui.text('save-notice')).toBe(`${NOT} Too many requests; try again in 7 s.`);
      expect(ui.router.url).toBe('/versions/A/edit');
    });

    it('409 host_group_archived: names the group', async () => {
      await ui.open(READY);
      await ui.fail(await sent(), 409, { code: 'host_group_archived', detail: 'x' });
      await ui.latest({ ...READY, allowedActions: NO_SUBMIT });
      ui.groupsRequest().flush([group('g-web', 'web', true)]);
      await ui.settle();
      expect(ui.text('save-notice')).toBe(`${NOT} ${WEB_ARCHIVED}`);
    });

    it('409 validation_required: validate again', async () => {
      await ui.open(READY);
      await ui.fail(await sent(), 409, { code: 'validation_required', detail: 'x' });
      await ui.latest({ validation: { status: 'Outdated', checkedAt: T1 } });
      expect(ui.text('save-notice')).toContain('The content changed after the last validation');
      expect(ui.text('validation-badge')).toBe('Outdated');
      expect(ui.byId('submit')).toBeNull();
    });

    it('403 and a failed comparison: "Check again"', async () => {
      await ui.open(READY);
      await ui.fail(await sent(), 403, { code: 'forbidden', detail: 'No.' });
      await ui.latestFails(500);
      expect(ui.text('save-notice')).toContain(
        `${NOT} No. The latest version could not be checked.`,
      );
      await ui.click('check-status');
      await ui.latest(READY);
      expect(ui.byId('save-notice')).toBeNull();
    });
  });

  describe('unknown result', () => {
    const unknown = async (status: number) => {
      await ui.open(READY);
      await ui.fail(await sent(), status);
      expect(ui.text('save-notice')).toContain(UNKNOWN);
      expect(ui.text('save-notice')).not.toContain(NOT);
      expect(ui.router.url).toBe('/versions/A/edit');
    };

    it.each([0, 500, 503])('%i: still a Draft', async (status) => {
      await unknown(status);
      await ui.click('check-status');
      await ui.latest(READY);
      expect(ui.text('save-notice')).toContain('has not been submitted so far. You can submit it');
      expect(ui.disabled('submit')).toBe(false);
    });

    it('it was submitted: like a success', async () => {
      await unknown(0);
      await ui.click('check-status');
      await ui.latest(IN_REVIEW);
      expect(ui.dialog()).toBeNull();
      expect(ui.router.url).toBe('/versions/A');
    });

    it('it was submitted, but there are later changes: asks', async () => {
      await unknown(0);
      await ui.type('task-name', 'Later');
      await ui.click('check-status');
      await ui.latest(IN_REVIEW);
      expect(ui.router.url).toBe('/versions/A/edit');
      expect(ui.dialog()).toContain('already been submitted');
      expect(ui.dialog()).toContain('lose your local changes');
    });

    it('it was submitted, but a typed value is not in the state: asks', async () => {
      const tasks = [task(1, 'Wait', { moduleFqcn: 'ansible.builtin.wait_for', params: {} })];
      await ui.open({ ...READY, tasks });
      await ui.confirmSubmit();
      await ui.latest({ ...READY, tasks });
      await ui.fail(ui.submitRequest(), 0);
      await ui.typeIn(document.querySelector('[data-option="port"] input'), 'abc');
      expect(ui.page().isDirty()).toBe(false);
      await ui.click('check-status');
      await ui.latest(IN_REVIEW);
      expect(ui.router.url).toBe('/versions/A/edit');
      expect(ui.dialog()).toContain('already been submitted');
    });

    it('the check fails: it can be repeated', async () => {
      await unknown(0);
      await ui.click('check-status');
      await ui.latestFails(0);
      expect(ui.text('save-notice')).toContain('could not be checked');
      await ui.click('check-status');
      await ui.latest(IN_REVIEW);
      expect(ui.router.url).toBe('/versions/A');
    });

    it('a second submit gets 409: names the own earlier one', async () => {
      await unknown(0);
      await ui.fail(await sent(), 409, { code: 'version_not_draft', detail: 'Not a Draft.' });
      expect(ui.text('save-notice')).toContain('This may be your own earlier submit');
      await ui.latest(IN_REVIEW);
      expect(ui.router.url).toBe('/versions/A');
    });
  });

  describe('leaving after the confirmation', () => {
    const leave = async () => {
      expect(await ui.router.navigateByUrl('/other')).toBe(true);
      await ui.settle();
    };

    it('does not cancel the submit and does not navigate', async () => {
      await ui.open(READY);
      await ui.confirmSubmit();
      await leave();
      await ui.latest(READY);
      const request = ui.submitRequest();
      expect(request.cancelled).toBe(false);
      request.flush(draft(IN_REVIEW));
      await ui.settle();
      expect(ui.router.url).toBe('/other');
      expect(ui.notify).not.toHaveBeenCalled();
    });

    it('tells when the comparison stops it', async () => {
      await ui.open(READY);
      await ui.confirmSubmit();
      await leave();
      await ui.latest({ ...READY, rowVersion: 2 });
      ui.noSubmit();
      expect(ui.notify).toHaveBeenCalledExactlyOnceWith(
        `${NOT} It has changed since you confirmed.`,
      );
    });

    it('tells when the comparison or the submit fails', async () => {
      await ui.open(READY);
      await ui.confirmSubmit();
      await leave();
      await ui.latestFails(404);
      expect(ui.notify).toHaveBeenLastCalledWith(`${NOT} The latest version could not be checked.`);
      await ui.open(READY);
      const request = await sent();
      await leave();
      ui.notify.mockClear();
      await ui.fail(request, 400, { code: 'validation_failed', errors: { tasks: ['x'] } });
      expect(ui.notify).toHaveBeenLastCalledWith(expect.stringContaining(NOT));
    });
  });

  it('the draft without tasks of a Passed validation keeps its form', async () => {
    await ui.open({ ...READY, tasks: [task(1, 'Only')] });
    const form = ui.form();
    await ui.confirmSubmit();
    await ui.latest({ ...READY, allowedActions: NO_SUBMIT });
    ui.groupsRequest().flush([]);
    await ui.settle();
    expect(ui.form()).toBe(form);
  });
});
