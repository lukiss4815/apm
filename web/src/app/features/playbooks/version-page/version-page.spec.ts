import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { MATERIAL_ANIMATIONS } from '@angular/material/core';
import { ApiConfiguration } from '../../../api/generated/api-configuration';
import { PlaybookVersion } from '../../../api/generated/models/playbook-version';
import { VersionAction } from '../../../api/generated/models/version-action';
import { ValidationState } from '../../../api/generated/models/validation-state';
import { VersionStatus } from '../../../api/generated/models/version-status';
import { CurrentUserService } from '../../../core/auth/current-user.service';
import { SKIP_NOT_FOUND_PAGE } from '../../../core/http/error.interceptor';
import { NotificationService } from '../../../core/http/notification.service';
import { VersionYamlService } from '../../../shared/version-yaml/version-yaml';
import { VersionPage } from './version-page';

const API = 'http://localhost:5080';
const ID = 'c2';
const VERSION_URL = `${API}/api/v1/versions/${ID}`;
const YAML_URL = `${VERSION_URL}/yaml`;
const YAML = '- name: !unsafe "Install nginx"\n  hosts: web\n';

function version(
  status: VersionStatus,
  allowedActions: VersionAction[] = ['Download'],
): PlaybookVersion {
  return {
    id: ID,
    playbookId: 'b1',
    playbookName: 'Install nginx',
    versionNumber: 2,
    parentVersionId: null,
    status,
    targetGroups: [{ id: 'g1', name: 'web' }],
    become: true,
    gatherFacts: true,
    tasks: [
      {
        id: 't1',
        position: 1,
        name: 'Say {{ hi }}',
        moduleFqcn: 'ansible.builtin.debug',
        params: { msg: '<script>x</script>' },
        condition: null,
        become: null,
        changedWhen: null,
      },
    ],
    createdBy: { id: 'a', displayName: 'Anna Author' },
    createdAt: '2026-11-09T10:00:00Z',
    updatedAt: '2026-11-09T10:00:00Z',
    submittedAt: status === 'Draft' ? null : '2026-11-09T11:00:00Z',
    review:
      status === 'Approved' || status === 'Rejected'
        ? {
            id: 'r1',
            versionId: ID,
            decision: status === 'Approved' ? 'Approved' : 'Rejected',
            reviewer: { id: 'r', displayName: 'Rita Reviewer' },
            comment: 'Looks good',
            createdAt: '2026-11-09T14:00:00Z',
          }
        : null,
    validation: { status: 'Passed', checkedAt: '2026-11-09T10:30:00Z' },
    allowedActions,
    rowVersion: 1,
  };
}

describe('VersionPage', () => {
  let backend: HttpTestingController;
  let fixture: ComponentFixture<VersionPage>;
  let save: ReturnType<typeof vi.spyOn>;

  async function render(status: VersionStatus, actions?: VersionAction[]) {
    TestBed.configureTestingModule({
      imports: [VersionPage],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ApiConfiguration, useValue: { rootUrl: API } },
        { provide: NotificationService, useValue: { error: vi.fn() } },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
    save = vi.spyOn(TestBed.inject(VersionYamlService), 'save').mockImplementation(() => undefined);
    fixture = TestBed.createComponent(VersionPage);
    fixture.componentRef.setInput('id', ID);
    fixture.detectChanges();
    backend.expectOne(VERSION_URL).flush(version(status, actions));
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  async function flushYaml() {
    const req = backend.expectOne(YAML_URL);
    expect(req.request.context.get(SKIP_NOT_FOUND_PAGE)).toBe(true);
    req.flush(new Blob([YAML]), {
      headers: { 'Content-Disposition': 'attachment; filename="install-nginx-v2.yml"' },
    });
    // Blob.text() resolves asynchronously.
    await new Promise((resolve) => setTimeout(resolve));
    fixture.detectChanges();
    await fixture.whenStable();
  }

  const yamlText = (el: HTMLElement) =>
    el.querySelector('[data-testid="yaml-text"]')?.textContent ?? null;

  // Reset even when verify() throws, so one failing test does not break the next ones.
  afterEach(() => {
    try {
      backend.match((r) => r.url.endsWith('/validations')); // see validation-history.spec.ts
      backend.verify();
    } finally {
      TestBed.resetTestingModule();
    }
  });

  /** Fixture for `id`, without answering any request. */
  function create(id: string) {
    TestBed.configureTestingModule({
      imports: [VersionPage],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ApiConfiguration, useValue: { rootUrl: API } },
        { provide: NotificationService, useValue: { error: vi.fn() } },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
    save = vi.spyOn(TestBed.inject(VersionYamlService), 'save').mockImplementation(() => undefined);
    fixture = TestBed.createComponent(VersionPage);
    fixture.componentRef.setInput('id', id);
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  const serverError = { status: 500, statusText: 'Server Error' };
  const problem500 = { status: 500, code: 'internal_error', title: 'x', traceId: 't' };

  it('shows an error with Retry instead of "Loading…" when getVersion fails', async () => {
    const el = create(ID);
    backend.expectOne(VERSION_URL).flush(problem500, serverError);
    fixture.detectChanges();

    expect(el.querySelector('[data-testid="load-failed"]')).not.toBeNull();
    expect(el.textContent).not.toContain('Loading…');

    (el.querySelector('[data-testid="retry"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    backend.expectOne(VERSION_URL).flush(version('Approved'));
    fixture.detectChanges();
    expect(el.querySelector('[data-testid="load-failed"]')).toBeNull();
    expect(el.querySelector('[data-testid="show-yaml"]')).not.toBeNull();
  });

  it('cancels the request of the previous id when the route id changes', async () => {
    create('old');
    const old = backend.expectOne(`${API}/api/v1/versions/old`);
    fixture.componentRef.setInput('id', ID);
    fixture.detectChanges();

    expect(old.cancelled).toBe(true);
    backend.expectOne(VERSION_URL).flush(version('Approved'));
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('v2');
  });

  describe('draft actions', () => {
    const byId = <T extends HTMLElement>(id: string) =>
      document.querySelector<T>(`[data-testid="${id}"]`);
    const discard = async () => {
      byId('discard-draft')?.click();
      await fixture.whenStable();
      expect(document.querySelector('mat-dialog-container')?.textContent).toContain(
        'Discard the draft v2 of "Install nginx"?',
      );
    };
    const confirmed = async () => {
      await discard();
      byId('confirm-dialog-confirm')?.click();
      await fixture.whenStable();
      return backend.expectOne((r) => r.method === 'DELETE' && r.url === VERSION_URL);
    };
    beforeEach(() => {
      TestBed.configureTestingModule({
        providers: [{ provide: MATERIAL_ANIMATIONS, useValue: { animationsDisabled: true } }],
      });
    });

    it.each<[VersionAction[], boolean, boolean]>([
      [['Edit', 'Delete'], true, true],
      [['Edit'], true, false], // version 1
      [['Delete'], false, true], // Admin who is not the author
      [[], false, false],
    ])('%j: Edit draft %s, Discard draft %s', async (actions, edit, remove) => {
      await render('Draft', actions);
      expect(byId('edit-draft') !== null).toBe(edit);
      expect(byId('discard-draft') !== null).toBe(remove);
      if (edit) {
        expect(byId('edit-draft')?.getAttribute('href')).toBe(`/versions/${ID}/edit`);
      }
    });

    it('Discard: nothing without a confirmation', async () => {
      await render('Draft', ['Delete']);
      await discard();
      byId('confirm-dialog-cancel')?.click();
      await fixture.whenStable();
      backend.expectNone(VERSION_URL);
    });

    it.each([204, 404])('Discard %i: opens the playbook', async (status) => {
      await render('Draft', ['Delete']);
      const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
      const request = await confirmed();
      expect(request.request.context.get(SKIP_NOT_FOUND_PAGE)).toBe(true);
      request.flush(null, { status, statusText: 'x' });
      expect(navigate).toHaveBeenCalledExactlyOnceWith(['/playbooks', 'b1'], { replaceUrl: true });
    });

    it.each([403, 409])('Discard %i: reloads the version', async (status) => {
      await render('Draft', ['Delete']);
      const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
      (await confirmed()).flush('{}', { status, statusText: 'x' });
      backend.expectOne(VERSION_URL).flush(version('InReview', []));
      await fixture.whenStable();
      expect(byId('discard-draft')).toBeNull();
      expect(navigate).not.toHaveBeenCalled();
    });

    it('Discard: does not navigate after the user has left the page', async () => {
      await render('Draft', ['Delete']);
      const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
      const request = await confirmed();
      fixture.destroy();
      request.flush(null, { status: 204, statusText: 'x' });
      expect(navigate).not.toHaveBeenCalled();
    });
  });

  it('Draft: Download fetches again (the auto-loaded copy may be stale)', async () => {
    const el = await render('Draft');
    await flushYaml();
    (el.querySelector('[data-testid="download"]') as HTMLButtonElement).click();

    backend.expectOne(YAML_URL).flush(new Blob(['- changed\n']));
    expect(save).toHaveBeenCalledTimes(1);
  });

  it.each<VersionStatus>(['InReview', 'Rejected'])(
    '%s (submitted, immutable): Download saves the auto-loaded copy without a request',
    async (status) => {
      const el = await render(status);
      await flushYaml();
      (el.querySelector('[data-testid="download"]') as HTMLButtonElement).click();

      backend.expectNone(YAML_URL);
      expect(save).toHaveBeenCalledTimes(1);
    },
  );

  it('Approved: a failed "Show YAML" says so and offers the button again', async () => {
    const el = await render('Approved');
    (el.querySelector('[data-testid="show-yaml"]') as HTMLButtonElement).click();
    backend.expectOne(YAML_URL).flush(new Blob([JSON.stringify(problem500)]), serverError);
    fixture.detectChanges();

    expect(el.querySelector('[data-testid="yaml-failed"]')).not.toBeNull();
    expect(el.querySelector('[data-testid="show-yaml"]')).not.toBeNull();
  });

  it.each<VersionStatus>(['Draft', 'InReview', 'Rejected'])(
    '%s loads the YAML automatically',
    async (status) => {
      const el = await render(status);
      await flushYaml();
      expect(yamlText(el)).toBe(YAML);
      expect(el.querySelector('[data-testid="show-yaml"]')).toBeNull();
    },
  );

  it.each<VersionStatus>(['Draft', 'InReview', 'Approved', 'Rejected'])(
    '%s without Download in allowedActions: no YAML request, no Show YAML, no Download',
    async (status) => {
      const el = await render(status, []);
      backend.expectNone(YAML_URL);
      expect(el.querySelector('[data-testid="show-yaml"]')).toBeNull();
      expect(el.querySelector('[data-testid="download"]')).toBeNull();
      expect(el.querySelector('[data-testid="yaml-unavailable"]')).not.toBeNull();
    },
  );

  it('Approved does not request the YAML until "Show YAML", then exactly once', async () => {
    const el = await render('Approved');
    backend.expectNone(YAML_URL);
    expect(yamlText(el)).toBeNull();

    const button = el.querySelector('[data-testid="show-yaml"]') as HTMLButtonElement;
    expect(button.textContent).toContain('recorded as a download');
    button.click();
    fixture.detectChanges();
    await flushYaml();

    expect(yamlText(el)).toBe(YAML);
    expect(el.querySelector('[data-testid="show-yaml"]')).toBeNull();
    backend.expectNone(YAML_URL);
  });

  it('Approved: Show YAML then Download sends exactly one /yaml request', async () => {
    const el = await render('Approved');
    (el.querySelector('[data-testid="show-yaml"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    await flushYaml();

    (el.querySelector('[data-testid="download"]') as HTMLButtonElement).click();
    fixture.detectChanges();

    backend.expectNone(YAML_URL);
    expect(save).toHaveBeenCalledTimes(1);
    expect(save.mock.calls[0][0]).toMatchObject({ fileName: 'install-nginx-v2.yml' });
  });

  it('Approved: Download without Show YAML fetches once and saves', async () => {
    const el = await render('Approved');
    (el.querySelector('[data-testid="download"]') as HTMLButtonElement).click();
    backend
      .expectOne(YAML_URL)
      .flush(new Blob([YAML]), { headers: { 'Content-Disposition': 'attachment' } });

    expect(save).toHaveBeenCalledTimes(1);
    expect(save.mock.calls[0][0]).toMatchObject({ fileName: 'playbook-v2.yml' });
  });

  it('shows tasks, validation state and review as literal text', async () => {
    const el = await render('Rejected');
    await flushYaml();
    expect(el.querySelector('[data-testid="task"]')?.textContent).toContain('Say {{ hi }}');
    expect(el.textContent).toContain('<script>x</script>');
    expect(el.querySelector('script')).toBeNull();
    expect(el.querySelector('[data-testid="validation-status"]')?.textContent).toContain('Passed');
    expect(el.querySelector('[data-testid="review"]')?.textContent).toContain('Rita Reviewer');
    expect(el.querySelector('[data-testid="review"]')?.textContent).toContain('Looks good');
  });

  it.each<[ValidationState['status'], string]>([
    ['NotRun', 'Not run'],
    ['Passed', 'Passed'],
    ['Failed', 'Failed'],
    ['Outdated', 'Outdated'],
  ])('shows validation state %s as "%s"', async (status, label) => {
    TestBed.configureTestingModule({
      imports: [VersionPage],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ApiConfiguration, useValue: { rootUrl: API } },
        { provide: NotificationService, useValue: { error: vi.fn() } },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(VersionPage);
    fixture.componentRef.setInput('id', ID);
    fixture.detectChanges();
    // Without Download no YAML request is made, so only the version is answered.
    backend
      .expectOne(VERSION_URL)
      .flush({ ...version('Draft', []), validation: { status, checkedAt: null } });
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const text = el.querySelector('[data-testid="validation-status"]')?.textContent?.trim();
    expect(text).toBe(label);
  });

  it('links to the audit log of this version only for an Admin', async () => {
    const el = await render('Approved');
    const link = () => el.querySelector('[data-testid="audit-link"]');
    const me = TestBed.inject(CurrentUserService).me;
    me.set({ id: 'u', displayName: 'U', email: null, roles: ['Author', 'Reviewer'] });
    fixture.detectChanges();
    expect(link()).toBeNull();
    me.set({ id: 'u', displayName: 'U', email: null, roles: ['Admin'] });
    fixture.detectChanges();
    expect(link()?.getAttribute('href')).toBe(`/admin/audit?versionId=${ID}`);
  });
});
