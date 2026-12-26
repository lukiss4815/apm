import { Location } from '@angular/common';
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
import { HostGroup } from '../../../api/generated/models/host-group';
import { PlaybookTask } from '../../../api/generated/models/playbook-task';
import { PlaybookVersion } from '../../../api/generated/models/playbook-version';
import { ValidationIssue } from '../../../api/generated/models/validation-issue';
import { ValidationResult } from '../../../api/generated/models/validation-result';
import { ValidationRun } from '../../../api/generated/models/validation-run';
import { VersionAction } from '../../../api/generated/models/version-action';
import { VersionUpdate } from '../../../api/generated/models/version-update';
import { AuthService } from '../../../core/auth/auth.service';
import { errorInterceptor } from '../../../core/http/error.interceptor';
import { NotificationService } from '../../../core/http/notification.service';
import { EditorForm } from '../editor-form';
import type { EditorPage } from '../editor-page/editor-page';
import { editorRoutes } from '../editor.routes';
import { MODULES } from './module-fixtures';

@Component({ template: 'stub page' })
class StubPage {}

export const API = 'http://localhost:5080/api/v1';
export const URL = `${API}/versions/A`;
export const T1 = '2026-12-01T10:00:00Z';
export const T2 = '2026-12-01T11:00:00Z';

export const NO_SUBMIT: VersionAction[] = ['Edit', 'Validate', 'Delete', 'Download'];
export const WITH_SUBMIT: VersionAction[] = [...NO_SUBMIT, 'Submit'];
export const PASSED = { status: 'Passed', checkedAt: T1 } as const;

export function task(n: number, name: string, overrides: Partial<PlaybookTask> = {}): PlaybookTask {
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

export function draft(overrides: Partial<PlaybookVersion> = {}): PlaybookVersion {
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
    createdAt: T1,
    updatedAt: T1,
    submittedAt: null,
    review: null,
    validation: { status: 'NotRun', checkedAt: null },
    allowedActions: NO_SUBMIT,
    rowVersion: 1,
    ...overrides,
  };
}

export function group(id: string, name: string, isArchived = false): HostGroup {
  return {
    id,
    name,
    description: null,
    isArchived,
    createdAt: T1,
    allowedActions: [],
  } as HostGroup;
}

export function issue(overrides: Partial<ValidationIssue> = {}): ValidationIssue {
  return {
    taskPosition: null,
    field: null,
    rule: 'rule',
    message: 'Message.',
    severity: 'error',
    ...overrides,
  };
}

export function run(overrides: Partial<ValidationRun> = {}): ValidationRun {
  const tool = overrides.tool ?? 'ansible-lint';
  const issues = overrides.issues ?? [];
  return {
    id: `${tool}-${overrides.createdAt ?? T2}`,
    tool,
    toolVersion: '1.2.3',
    success: !issues.some((i) => i.severity === 'error'),
    issues,
    output: 'raw output',
    yamlSha256: 'sha',
    durationMs: 1830,
    createdAt: T2,
    ...overrides,
  };
}

/** Both runs; syntax-check passed and ansible-lint found `issues`. */
export function result(issues: ValidationIssue[] = [], checkedAt = T2): ValidationResult {
  const lint = run({ issues });
  return {
    runs: [run({ tool: 'syntax-check' }), lint],
    state: { status: lint.success ? 'Passed' : 'Failed', checkedAt },
  };
}

/** The editor in its routes with a fake backend. Call it in `beforeEach`, `verify()` afterwards. */
export async function editorHarness() {
  const notify = vi.fn();
  const login = vi.fn();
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
  const backend = TestBed.inject(HttpTestingController);
  const router = TestBed.inject(Router);
  const location = TestBed.inject(Location);
  const harness = await RouterTestingHarness.create();

  /** Bodies of the previews that were answered. */
  const previewed: unknown[] = [];
  const answerPreviews = () => {
    // On a slow machine a newer state may already have cancelled a request.
    const previews = backend.match((r) => r.url.endsWith('/preview'));
    for (const request of previews.filter((r) => !r.cancelled)) {
      previewed.push(request.request.body);
      request.flush({ yaml: 'yaml', errors: {} });
    }
  };
  const settle = async (modules = true) => {
    await harness.fixture.whenStable();
    if (modules) {
      for (const request of backend.match((r) => r.url.startsWith(`${API}/modules/`))) {
        request.flush(MODULES[decodeURIComponent(request.request.url.split('/').at(-1) as string)]);
      }
    }
    answerPreviews();
    await harness.fixture.whenStable();
  };
  const page = () => harness.routeDebugElement?.componentInstance as EditorPage;
  const byId = <T extends HTMLElement>(id: string) =>
    document.querySelector<T>(`[data-testid="${id}"]`);
  const clean = (e: Element | null) => e?.textContent?.replace(/\s+/g, ' ').trim() ?? null;
  const all = (id: string) => [...document.querySelectorAll<HTMLElement>(`[data-testid="${id}"]`)];

  const ui = {
    backend,
    router,
    location,
    notify,
    login,
    previewed,
    settle,
    page,
    byId,
    all,
    form: () => (page() as unknown as { editor(): { form: EditorForm } }).editor().form,
    text: (id: string) => clean(byId(id)),
    texts: (id: string) => all(id).map(clean),
    /** Title and issues of every group in the validation panel. */
    issueGroups: () =>
      all('issue-group').map((g) => [
        clean(g.querySelector('h3')),
        ...[...g.querySelectorAll('li')].map(clean),
      ]),
    dialog: () => clean(document.querySelector('mat-dialog-container')),
    disabled: (id: string) => byId<HTMLButtonElement>(id)?.disabled,
    async click(id: string) {
      byId(id)?.click();
      await settle();
    },
    async rowAction(index: number, action: string) {
      all('task-row')[index].querySelector<HTMLButtonElement>(`[data-action="${action}"]`)?.click();
      await settle();
    },
    async type(id: string, value: string) {
      await ui.typeIn(byId<HTMLInputElement>(id), value);
    },
    async typeIn(input: HTMLInputElement | null, value: string) {
      (input as HTMLInputElement).value = value;
      input?.dispatchEvent(new Event('input'));
      await settle();
    },
    async open(overrides: Partial<PlaybookVersion> = {}, groups = [group('g-web', 'web')]) {
      await harness.navigateByUrl('/versions/A/edit');
      backend.expectOne(URL).flush(draft(overrides));
      ui.groupsRequest().flush(groups);
      await settle();
    },
    /** The live request: a newer one cancels the one before it. */
    groupsRequest(): TestRequest {
      const live = backend
        .match(`${API}/host-groups?includeArchived=true`)
        .filter((r) => !r.cancelled);
      expect(live).toHaveLength(1);
      return live[0];
    },
    /** The answer of the `getVersion` that is waiting. */
    async latest(overrides: Partial<PlaybookVersion> = {}) {
      backend.expectOne((r) => r.method === 'GET' && r.url === URL).flush(draft(overrides));
      await settle();
    },
    async latestFails(status: number) {
      await ui.fail(
        backend.expectOne((r) => r.method === 'GET' && r.url === URL),
        status,
      );
    },
    noVersionRequest: () => backend.expectNone(URL),
    /** Clicks Validate and returns the request, unanswered. */
    validate(): TestRequest {
      byId('validate')?.click();
      return backend.expectOne((r) => r.method === 'POST' && r.url === `${URL}/validations`);
    },
    async validated(answer: ValidationResult, latest: Partial<PlaybookVersion> = {}) {
      const request = ui.validate();
      request.flush(answer);
      await settle();
      await ui.latest({ validation: answer.state, ...latest });
    },
    submitRequest: () => backend.expectOne((r) => r.method === 'POST' && r.url === `${URL}/submit`),
    noSubmit: () => backend.expectNone(`${URL}/submit`),
    /** Clicks Submit and confirms: the comparison with the stored draft is waiting then. */
    async confirmSubmit() {
      await ui.click('submit');
      await ui.click('confirm-dialog-confirm');
    },
    /** Saves the current state; the backend answers with `answer`. */
    async save(answer: Partial<PlaybookVersion>) {
      byId('save')?.click();
      const request = backend.expectOne((r) => r.method === 'PUT' && r.url === URL);
      const { tasks } = request.request.body as VersionUpdate;
      request.flush(
        draft({
          tasks: tasks.map((t) => ({ ...t, id: t.id ?? `new-${t.position}` })),
          rowVersion: 2,
          ...answer,
        }),
      );
      await settle();
    },
    async fail(request: TestRequest, status: number, problem: object = {}, retryAfter?: string) {
      if (status === 0) {
        request.error(new ProgressEvent('error'), { status: 0, statusText: '' });
      } else {
        request.flush(
          { status, code: 'internal_error', title: 'x', traceId: 't', ...problem },
          {
            status,
            statusText: 'x',
            headers: retryAfter ? { 'Retry-After': retryAfter } : {},
          },
        );
      }
      await settle();
    },
    /** Every request except previews must have been expected. */
    verify() {
      try {
        answerPreviews();
        backend.verify();
      } finally {
        TestBed.resetTestingModule();
      }
    },
    harness,
  };
  return ui;
}
