import { CdkDropList } from '@angular/cdk/drag-drop';
import { TestbedHarnessEnvironment } from '@angular/cdk/testing/testbed';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { MATERIAL_ANIMATIONS } from '@angular/material/core';
import { MatSelectHarness } from '@angular/material/select/testing';
import { By } from '@angular/platform-browser';
import { provideRouter, Router, withComponentInputBinding } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { ApiConfiguration } from '../../../api/generated/api-configuration';
import { GroupRef } from '../../../api/generated/models/group-ref';
import { HostGroup } from '../../../api/generated/models/host-group';
import { PlaybookVersion } from '../../../api/generated/models/playbook-version';
import { SKIP_NOT_FOUND_PAGE } from '../../../core/http/error.interceptor';
import { editorRoutes } from '../editor.routes';
import { MODULES } from '../testing/module-fixtures';
import { EditorPage } from './editor-page';

@Component({ template: 'stub page' })
class StubPage {}

const API = 'http://localhost:5080/api/v1';

/** Sorted by name, like the API; the stored order in the tests differs from it on purpose. */
const GROUPS: HostGroup[] = [
  group('g-db', 'database'),
  group('g-mon', 'monitoring'),
  group('g-old', 'old_servers', true),
  group('g-gone', 'unused_archived', true),
  group('g-web', 'web'),
];

function group(id: string, name: string, isArchived = false): HostGroup {
  return { id, name, isArchived, description: null, allowedActions: [] };
}

function draft(id: string, overrides: Partial<PlaybookVersion> = {}): PlaybookVersion {
  return {
    id,
    playbookId: 'p1',
    playbookName: `Playbook ${id}`,
    versionNumber: 2,
    parentVersionId: null,
    status: 'Draft',
    targetGroups: [{ id: 'g-web', name: 'web' }],
    become: true,
    gatherFacts: true,
    tasks: ['One', 'Two', 'Three'].map((name, i) => ({
      id: `${id}-t${i + 1}`,
      position: i + 1,
      name,
      moduleFqcn: 'ansible.builtin.debug',
      params: { msg: name },
      condition: null,
      become: null,
      changedWhen: null,
    })),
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

describe('EditorPage', () => {
  let backend: HttpTestingController;
  let harness: RouterTestingHarness;
  let router: Router;

  beforeEach(async () => {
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
            { path: 'other', component: StubPage },
          ],
          withComponentInputBinding(),
        ),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ApiConfiguration, useValue: { rootUrl: 'http://localhost:5080' } },
        { provide: MATERIAL_ANIMATIONS, useValue: { animationsDisabled: true } },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
    harness = await RouterTestingHarness.create();
  });

  // Reset even when verify() throws, so one failing test does not break the next ones.
  afterEach(() => {
    try {
      previews(); // sent by a timer, see editor-save.spec.ts; everything else is verified
      backend.verify();
    } finally {
      TestBed.resetTestingModule();
    }
  });

  const previews = () => backend.match((r) => r.url.endsWith('/preview'));
  /** Answers the module definitions that the selected task asks for. */
  const answerModules = () => {
    const requests = backend.match((r) => r.url.startsWith(`${API}/modules/`));
    for (const request of requests) {
      expect(request.request.context.get(SKIP_NOT_FOUND_PAGE)).toBe(true);
      request.flush(MODULES[decodeURIComponent(request.request.url.split('/').at(-1) as string)]);
    }
    return requests.length;
  };
  const settle = async () => {
    await harness.fixture.whenStable();
    // On a slow machine a newer state may already have cancelled a request.
    for (const request of previews().filter((r) => !r.cancelled)) {
      request.flush({ yaml: 'yaml', errors: {} });
    }
    if (answerModules()) {
      await harness.fixture.whenStable();
    }
  };
  const page = () => harness.routeDebugElement?.componentInstance as EditorPage;
  /** Also finds elements of dialogs (rendered outside the page). */
  const byId = <T extends HTMLElement>(id: string) =>
    document.querySelector<T>(`[data-testid="${id}"]`);
  const rowElements = () => [...document.querySelectorAll<HTMLElement>('[data-testid="task-row"]')];
  const rowNames = () =>
    rowElements().map((r) => r.querySelector('[data-testid="task-row-name"]')?.textContent?.trim());
  const rowKeys = () => rowElements().map((r) => r.dataset['key']);
  const versionRequest = (id: string) => backend.expectOne(`${API}/versions/${id}`);
  const groupsRequest = () => backend.expectOne(`${API}/host-groups?includeArchived=true`);

  async function click(id: string) {
    byId(id)?.click();
    await settle();
  }

  async function rowAction(index: number, action: string) {
    const button = rowElements()[index].querySelector<HTMLButtonElement>(
      `[data-action="${action}"]`,
    );
    button?.focus();
    button?.click();
    await settle();
  }

  async function type(id: string, value: string) {
    const input = byId<HTMLInputElement>(id) as HTMLInputElement;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    await settle();
  }

  async function open(id: string, overrides: Partial<PlaybookVersion> = {}, groups = GROUPS) {
    await harness.navigateByUrl(`/versions/${id}/edit`);
    versionRequest(id).flush(draft(id, overrides));
    groupsRequest().flush(groups);
    await settle();
  }

  describe('loading', () => {
    it('opens a draft, keeps secondary 404s away from the not-found page', async () => {
      await harness.navigateByUrl('/versions/A/edit');
      const version = versionRequest('A');
      const groups = groupsRequest();
      expect(version.request.context.get(SKIP_NOT_FOUND_PAGE)).toBe(false);
      expect(groups.request.context.get(SKIP_NOT_FOUND_PAGE)).toBe(true);
      version.flush(draft('A'));
      groups.flush(GROUPS);
      await settle();
      expect(rowNames()).toEqual(['1. One', '2. Two', '3. Three']);
      expect(page().isDirty()).toBe(false);
    });

    it('redirects to the read-only view without Edit, replacing the URL', async () => {
      const navigate = vi.spyOn(router, 'navigate');
      await harness.navigateByUrl('/versions/A/edit');
      const groups = groupsRequest();
      versionRequest('A').flush(draft('A', { allowedActions: ['Delete', 'Download'] }));
      await settle();
      expect(navigate).toHaveBeenCalledExactlyOnceWith(['/versions', 'A'], { replaceUrl: true });
      expect(router.url).toBe('/versions/A');
      expect(groups.cancelled).toBe(true);
    });

    it('shows Retry when the version cannot be loaded', async () => {
      await harness.navigateByUrl('/versions/A/edit');
      groupsRequest().flush(GROUPS);
      versionRequest('A').flush(null, { status: 500, statusText: 'Server Error' });
      await settle();
      expect(byId('load-failed')).not.toBeNull();

      await click('retry');
      versionRequest('A').flush(draft('A'));
      await settle();
      expect(rowNames()).toHaveLength(3);
    });

    it('loads the new version when the route id changes and ignores the old response', async () => {
      await harness.navigateByUrl('/versions/A/edit');
      const old = versionRequest('A');
      groupsRequest().flush(GROUPS);
      const first = page();

      await harness.navigateByUrl('/versions/B/edit');
      // The same component instance: only the route id changed.
      expect(page()).toBe(first);
      expect(old.cancelled).toBe(true);
      versionRequest('B').flush(draft('B'));
      await settle();
      expect(document.querySelector('h1')?.textContent).toContain('Playbook B');
      expect(page().isDirty()).toBe(false);
    });

    it('replaces the state of a loaded version when the route id changes', async () => {
      await open('A');
      await harness.navigateByUrl('/versions/B/edit');
      expect(document.querySelector('h1')).toBeNull();
      versionRequest('B').flush(draft('B', { tasks: [] }));
      await settle();
      expect(document.querySelector('h1')?.textContent).toContain('Playbook B');
      expect(rowNames()).toEqual([]);
      expect(byId('no-task-selected')).not.toBeNull();
    });
  });

  it('renders the buttons from allowedActions; unsaved changes disable Validate and Submit', async () => {
    await open('A', { allowedActions: ['Edit', 'Validate', 'Submit', 'Delete', 'Download'] });
    const disabled = () =>
      ['save', 'discard', 'validate', 'submit'].map((id) => byId<HTMLButtonElement>(id)?.disabled);
    expect(disabled()).toEqual([false, false, false, false]);
    expect(byId('action-block')).toBeNull();
    await type('task-name', 'Changed');
    expect(disabled()).toEqual([false, false, true, true]);
    expect(byId('action-block')?.textContent).toContain('Save your changes first.');
    await type('task-name', 'One');
    expect(disabled()).toEqual([false, false, false, false]);
  });

  it('hides the buttons of actions that are not allowed', async () => {
    await open('A', { allowedActions: ['Edit'] });
    expect(byId('save')).not.toBeNull();
    for (const id of ['validate', 'submit', 'discard']) {
      expect(byId(id)).toBeNull();
    }
  });

  describe('task list', () => {
    const drop = async (previousIndex: number, currentIndex: number) => {
      harness.fixture.debugElement
        .query(By.directive(CdkDropList))
        .triggerEventHandler('cdkDropListDropped', { previousIndex, currentIndex });
      await settle();
    };

    it('drag & drop keeps the client keys; there and back is clean', async () => {
      await open('A');
      const [k1, k2, k3] = rowKeys();
      await drop(0, 2);
      expect(rowKeys()).toEqual([k2, k3, k1]);
      expect(rowNames()).toEqual(['1. Two', '2. Three', '3. One']);
      expect(page().isDirty()).toBe(true);
      await drop(2, 0);
      expect(rowKeys()).toEqual([k1, k2, k3]);
      expect(page().isDirty()).toBe(false);
    });

    it('the buttons keep the client keys and the focus; there and back is clean', async () => {
      await open('A');
      const [k1, k2, k3] = rowKeys();
      const focused = () => {
        const active = document.activeElement as HTMLElement;
        return [
          active.closest<HTMLElement>('[data-key]')?.dataset['key'],
          active.dataset['action'],
        ];
      };

      await rowAction(0, 'down');
      expect(rowKeys()).toEqual([k2, k1, k3]);
      expect(focused()).toEqual([k1, 'down']);
      expect(page().isDirty()).toBe(true);

      // Last place: "down" is disabled, the focus goes to "up".
      await rowAction(1, 'down');
      expect(rowKeys()).toEqual([k2, k3, k1]);
      expect(focused()).toEqual([k1, 'up']);

      await rowAction(2, 'up');
      await rowAction(1, 'up');
      expect(rowKeys()).toEqual([k1, k2, k3]);
      expect(focused()).toEqual([k1, 'down']);
      expect(page().isDirty()).toBe(false);
    });

    it('keeps the selected task selected while it moves', async () => {
      await open('A');
      await rowAction(1, 'select');
      const key = rowKeys()[1];
      await drop(1, 0);
      expect(document.querySelector('.selected')?.getAttribute('data-key')).toBe(key);
      expect(byId<HTMLInputElement>('task-name')?.value).toBe('Two');
    });

    it('disables up on the first and down on the last task', async () => {
      await open('A');
      const disabled = (row: number, action: string) =>
        rowElements()[row].querySelector<HTMLButtonElement>(`[data-action="${action}"]`)?.disabled;
      expect([disabled(0, 'up'), disabled(0, 'down')]).toEqual([true, false]);
      expect([disabled(2, 'up'), disabled(2, 'down')]).toEqual([false, true]);
    });

    it('adds a task at the end and selects it', async () => {
      await open('A');
      await click('add-task');
      backend
        .expectOne(`${API}/modules`)
        .flush([{ fqcn: 'ansible.builtin.copy', shortDescription: 'Copy', isEnabled: true }]);
      await settle();
      document.querySelector<HTMLInputElement>('[data-testid="module-option"] input')?.click();
      await type('new-task-name', 'Four');
      await click('add-task-confirm');

      expect(rowNames()).toEqual(['1. One', '2. Two', '3. Three', '4. Four']);
      expect(new Set(rowKeys()).size).toBe(4);
      expect(byId<HTMLInputElement>('task-name')?.value).toBe('Four');
      expect(byId('task-module')?.textContent).toBe('ansible.builtin.copy');
      expect(page().isDirty()).toBe(true);
    });

    it('removes a task after confirmation and selects its neighbour', async () => {
      await open('A');
      await rowAction(2, 'select');
      await rowAction(2, 'remove');
      expect(rowNames()).toHaveLength(3);
      await click('confirm-dialog-confirm');

      expect(rowNames()).toEqual(['1. One', '2. Two']);
      expect(byId<HTMLInputElement>('task-name')?.value).toBe('Two');
      expect(page().isDirty()).toBe(true);
    });
  });

  describe('task name', () => {
    it('renaming is dirty, restoring the old name is clean again', async () => {
      await open('A');
      const keys = rowKeys();
      await type('task-name', 'One renamed');
      expect(rowNames()[0]).toBe('1. One renamed');
      expect(page().isDirty()).toBe(true);

      await type('task-name', 'One');
      expect(rowNames()[0]).toBe('1. One');
      expect(page().isDirty()).toBe(false);
      expect(rowKeys()).toEqual(keys);
    });

    it('shows the errors at the field', async () => {
      await open('A');
      const error = async (value: string) => {
        await type('task-name', value);
        byId('task-name')?.dispatchEvent(new Event('blur'));
        await settle();
        return byId('task-panel')?.querySelector('mat-error')?.textContent ?? null;
      };
      expect(await error('  ')).toBe('Name is required.');
      expect(await error('a'.repeat(201))).toBe('Use at most 200 characters.');
      expect(await error('a\tb')).toBe(
        'Use a single line without tabs or other control characters.',
      );
      expect(await error('a'.repeat(200))).toBeNull();
    });

    it('edits only the selected task', async () => {
      await open('A');
      await rowAction(1, 'select');
      await type('task-name', 'Second');
      expect(rowNames()).toEqual(['1. One', '2. Second', '3. Three']);
      await rowAction(0, 'select');
      expect(byId<HTMLInputElement>('task-name')?.value).toBe('One');
    });
  });

  describe('task form', () => {
    const task = (n: number, module: string, params: Record<string, unknown>) => ({
      id: `t${n}`,
      position: n,
      name: `Task ${n}`,
      moduleFqcn: `ansible.builtin.${module}`,
      params,
      condition: null,
      become: null,
      changedWhen: null,
    });
    const TASKS = [
      task(1, 'wait_for', { port: 80, host: 'a' }),
      task(2, 'debug', { msg: 'x' }),
      task(3, 'wait_for', { port: 81 }),
    ];
    const field = (name: string) =>
      document.querySelector<HTMLInputElement>(
        `[data-option="${name}"] [data-testid="option-input"]`,
      ) as HTMLInputElement;
    const typeField = async (name: string, value: string) => {
      const input = field(name);
      input.value = value;
      input.dispatchEvent(new Event('input'));
      await settle();
    };

    it('text that is no number blocks Save, also after another task was selected', async () => {
      await open('A', { tasks: TASKS });
      expect(field('port').value).toBe('80');
      expect(byId('save-blocked')).toBeNull();

      await typeField('port', 'abc');
      expect(byId('save-blocked')?.textContent).toContain('(task 1)');
      await rowAction(1, 'select');
      expect(field('port')).toBeNull();
      expect(byId('save-blocked')?.textContent).toContain('(task 1)');
      await rowAction(0, 'down');
      expect(byId('save-blocked')?.textContent).toContain('(task 2)');
      await rowAction(1, 'up');

      await rowAction(0, 'select');
      expect(field('port').value).toBe('abc');
      expect(byId('task-panel')?.querySelector('mat-error')?.textContent).toContain('whole number');
      await typeField('port', '80');
      expect(byId('save-blocked')).toBeNull();
      expect(page().isDirty()).toBe(false);
    });

    it('opening every task is no change; one request per module', async () => {
      await harness.navigateByUrl('/versions/A/edit');
      versionRequest('A').flush(draft('A', { tasks: TASKS }));
      groupsRequest().flush(GROUPS);
      await harness.fixture.whenStable();
      expect(answerModules()).toBe(1); // wait_for
      await harness.fixture.whenStable();
      rowElements()[1].querySelector<HTMLButtonElement>('[data-action="select"]')?.click();
      await harness.fixture.whenStable();
      expect(answerModules()).toBe(1); // debug
      await harness.fixture.whenStable();
      rowElements()[2].querySelector<HTMLButtonElement>('[data-action="select"]')?.click();
      await harness.fixture.whenStable();
      expect(answerModules()).toBe(0); // wait_for is cached
      expect(field('port').value).toBe('81');
      expect(page().isDirty()).toBe(false);
    });

    it('typed list text is an unsaved change before Enter or blur', async () => {
      await open('A', { tasks: [task(1, 'apt', { state: 'present' })] });
      const input = document.querySelector<HTMLInputElement>(
        '[data-option="name"] [data-testid="list-input"]',
      ) as HTMLInputElement;
      input.value = 'nginx';
      input.dispatchEvent(new Event('input'));
      await settle();
      expect(page().isDirty()).toBe(true);
      input.value = '';
      input.dispatchEvent(new Event('input'));
      await settle();
      expect(page().isDirty()).toBe(false);
    });

    it('turning gather_facts off disables the condition of the task and keeps it', async () => {
      const condition = { fact: 'os_family', operator: '==', value: 'Debian' } as const;
      await open('A', { tasks: [{ ...TASKS[1], position: 1, condition }] });
      const value = () => byId<HTMLInputElement>('condition-value') as HTMLInputElement;
      expect(value().disabled).toBe(false);

      byId('gather-facts')?.querySelector('button')?.click();
      await settle();
      expect(value().disabled).toBe(true);
      expect(value().value).toBe('Debian');
      expect(byId('condition-disabled')).not.toBeNull();

      byId('gather-facts')?.querySelector('button')?.click();
      await settle();
      expect(value().disabled).toBe(false);
      expect(page().isDirty()).toBe(false);
    });
  });

  /** Through the real MatSelect: the order depends on Material's own sorting. */
  describe('target groups', () => {
    const WEB: GroupRef = { id: 'g-web', name: 'web' };
    const OLD: GroupRef = { id: 'g-old', name: 'old_servers' };
    const MON: GroupRef = { id: 'g-mon', name: 'monitoring' };
    const select = () =>
      TestbedHarnessEnvironment.loader(harness.fixture).getHarness(MatSelectHarness);
    const value = () =>
      (
        page() as unknown as { editor(): { form: { value: { targetGroupIds: string[] } } } }
      ).editor().form.value.targetGroupIds;

    it('keeps the stored order and appends new groups at the end', async () => {
      await open('A', { targetGroups: [WEB, MON] });
      const field = await select();
      expect(await field.getValueText()).toBe('web, monitoring');

      await field.open();
      await field.clickOptions({ text: 'database' });
      expect(value()).toEqual(['g-web', 'g-mon', 'g-db']);
      expect(await field.getValueText()).toBe('web, monitoring, database');
      expect(page().isDirty()).toBe(true);

      await field.clickOptions({ text: 'database' });
      expect(value()).toEqual(['g-web', 'g-mon']);
      expect(page().isDirty()).toBe(false);
    });

    it('keeps an archived group of the draft selected and marked after the options load', async () => {
      await harness.navigateByUrl('/versions/A/edit');
      versionRequest('A').flush(draft('A', { targetGroups: [WEB, OLD, MON] }));
      await settle();
      const field = await select();
      expect(await field.getValueText()).toBe('web, old_servers, monitoring');

      groupsRequest().flush(GROUPS);
      await settle();
      expect(await field.getValueText()).toBe('web, old_servers (archived), monitoring');
      expect(value()).toEqual(['g-web', 'g-old', 'g-mon']);
      expect(page().isDirty()).toBe(false);

      await field.open();
      const [archived] = await field.getOptions({ text: /old_servers/ });
      expect(await archived.isSelected()).toBe(true);
      expect(await archived.isDisabled()).toBe(false);
      // Archived groups that the draft does not use are not offered at all.
      expect(await field.getOptions({ text: /unused_archived/ })).toHaveLength(0);

      await field.clickOptions({ text: 'database' });
      expect(value()).toEqual(['g-web', 'g-old', 'g-mon', 'g-db']);
    });

    it('keeps the order when the options load while the panel is open', async () => {
      await harness.navigateByUrl('/versions/A/edit');
      versionRequest('A').flush(draft('A', { targetGroups: [WEB, OLD, MON] }));
      await settle();
      const field = await select();
      await field.open();
      groupsRequest().flush(GROUPS);
      await settle();
      await field.clickOptions({ text: 'database' });
      expect(value()).toEqual(['g-web', 'g-old', 'g-mon', 'g-db']);
    });

    it('lets an archived group be removed but not added again', async () => {
      await open('A', { targetGroups: [WEB, OLD, MON] });
      const field = await select();
      await field.open();
      await field.clickOptions({ text: /old_servers/ });
      expect(value()).toEqual(['g-web', 'g-mon']);

      const [archived] = await field.getOptions({ text: /old_servers/ });
      expect(await archived.isDisabled()).toBe(true);
      await archived.click();
      expect(await archived.isSelected()).toBe(false);
      expect(value()).toEqual(['g-web', 'g-mon']);
    });

    it('keeps the groups of the draft when the list cannot be loaded; Retry loads it', async () => {
      await harness.navigateByUrl('/versions/A/edit');
      versionRequest('A').flush(draft('A', { targetGroups: [WEB, OLD] }));
      groupsRequest().flush(null, { status: 500, statusText: 'Server Error' });
      await settle();
      expect(byId('groups-failed')).not.toBeNull();
      expect(value()).toEqual(['g-web', 'g-old']);

      await click('groups-retry');
      groupsRequest().flush(GROUPS);
      await settle();
      expect(byId('groups-failed')).toBeNull();
      expect(await (await select()).getValueText()).toBe('web, old_servers (archived)');
    });
  });

  describe('unsaved changes', () => {
    const dialog = () => document.querySelector('mat-dialog-container');
    /**
     * Navigates, answers the question of the guard and returns the result of the navigation.
     * No `whenStable()` before the answer: it also waits for the pending navigation.
     */
    const navigateAndAnswer = async (url: string, answer: 'stay' | 'leave') => {
      const navigation = router.navigateByUrl(url);
      await vi.waitFor(() => expect(dialog()?.textContent).toContain('unsaved changes'));
      backend.expectNone(`${API}/versions/B`);
      const [stay, leave] = document.querySelectorAll<HTMLButtonElement>(
        'mat-dialog-actions button',
      );
      (answer === 'stay' ? stay : leave).click();
      const result = await navigation;
      harness.detectChanges();
      return result;
    };

    it('leaves without a question when clean, also after reorder-and-back', async () => {
      await open('A');
      await rowAction(0, 'down');
      await rowAction(1, 'up');
      await router.navigateByUrl('/other');
      expect(dialog()).toBeNull();
      expect(router.url).toBe('/other');
    });

    it('asks when dirty: stay keeps the changes, leave goes on', async () => {
      await open('A');
      await type('task-name', 'Changed');

      expect(await navigateAndAnswer('/other', 'stay')).toBe(false);
      await settle();
      expect(router.url).toBe('/versions/A/edit');
      expect(rowNames()[0]).toBe('1. Changed');
      expect(page().isDirty()).toBe(true);

      expect(await navigateAndAnswer('/other', 'leave')).toBe(true);
      expect(router.url).toBe('/other');
    });

    it('asks between two drafts: stay keeps A with its changes, leave loads B', async () => {
      await open('A');
      await rowAction(0, 'down');
      await type('task-name', 'Changed');

      expect(await navigateAndAnswer('/versions/B/edit', 'stay')).toBe(false);
      await settle();
      backend.expectNone(`${API}/versions/B`);
      expect(router.url).toBe('/versions/A/edit');
      expect(document.querySelector('h1')?.textContent).toContain('Playbook A');
      expect(rowNames()).toEqual(['1. Two', '2. Changed', '3. Three']);
      expect(page().isDirty()).toBe(true);

      expect(await navigateAndAnswer('/versions/B/edit', 'leave')).toBe(true);
      versionRequest('B').flush(draft('B'));
      await settle();
      expect(router.url).toBe('/versions/B/edit');
      expect(document.querySelector('h1')?.textContent).toContain('Playbook B');
      expect(rowNames()).toEqual(['1. One', '2. Two', '3. Three']);
      expect(page().isDirty()).toBe(false);
    });

    it('beforeunload warns only when dirty', async () => {
      await open('A');
      const warns = () => {
        const event = new Event('beforeunload', { cancelable: true });
        window.dispatchEvent(event);
        return event.defaultPrevented;
      };
      expect(warns()).toBe(false);
      await rowAction(0, 'down');
      expect(warns()).toBe(true);
      await rowAction(1, 'up');
      expect(warns()).toBe(false);
    });

    describe('typed text that cannot be sent (it is not part of dirty)', () => {
      const warns = () => {
        const event = new Event('beforeunload', { cancelable: true });
        window.dispatchEvent(event);
        return event.defaultPrevented;
      };
      const waitFor = (params: Record<string, unknown>) => ({
        id: 't1',
        position: 1,
        name: 'Wait',
        moduleFqcn: 'ansible.builtin.wait_for',
        params,
        condition: null,
        become: null,
        changedWhen: null,
      });
      const port = () =>
        document.querySelector(
          '[data-option="port"] [data-testid="option-input"]',
        ) as HTMLInputElement | null;
      const typePort = async (value: string) => {
        const input = port() as HTMLInputElement;
        input.value = value;
        input.dispatchEvent(new Event('input'));
        await settle();
      };

      it('asks: stay keeps the text, leave goes on; no question once it is removed', async () => {
        await open('A', { tasks: [waitFor({})] });
        expect(warns()).toBe(false);
        await typePort('abc');
        expect(page().isDirty()).toBe(false);
        expect(warns()).toBe(true);

        expect(await navigateAndAnswer('/other', 'stay')).toBe(false);
        await settle();
        expect(router.url).toBe('/versions/A/edit');
        expect(port()?.value).toBe('abc');

        await typePort('');
        expect(warns()).toBe(false);
        await typePort('abc');
        expect(await navigateAndAnswer('/other', 'leave')).toBe(true);
        expect(router.url).toBe('/other');
      });

      it('a stored value that blocks Save is no change: no question', async () => {
        const stored = JSON.parse('{"port": 9007199254740993}') as Record<string, unknown>;
        await open('A', { tasks: [waitFor(stored)] });
        expect(byId('save-blocked')).not.toBeNull();
        expect(warns()).toBe(false);
        await router.navigateByUrl('/other');
        expect(dialog()).toBeNull();
        expect(router.url).toBe('/other');
      });
    });
  });
});
