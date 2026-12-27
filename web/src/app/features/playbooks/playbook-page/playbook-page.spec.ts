import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { ApiConfiguration } from '../../../api/generated/api-configuration';
import { Playbook } from '../../../api/generated/models/playbook';
import { PlaybookAction } from '../../../api/generated/models/playbook-action';
import { VersionSummary } from '../../../api/generated/models/version-summary';
import { CurrentUserService } from '../../../core/auth/current-user.service';
import { SKIP_NOT_FOUND_PAGE } from '../../../core/http/error.interceptor';
import { NotificationService } from '../../../core/http/notification.service';
import { VersionYamlService } from '../../../shared/version-yaml/version-yaml';
import { PlaybookPage } from './playbook-page';

const API = 'http://localhost:5080';
const ID = 'b1';

function playbook(allowedActions: PlaybookAction[]): Playbook {
  return {
    id: ID,
    name: 'Install nginx',
    description: 'Installs nginx',
    owner: { id: 'a', displayName: 'Anna Author' },
    targetGroups: [{ id: 'g1', name: 'web' }],
    latestVersion: { versionId: 'c2', versionNumber: 2, status: 'Approved' },
    latestApprovedVersion: { versionId: 'c2', versionNumber: 2, status: 'Approved' },
    isArchived: false,
    updatedAt: '2026-11-10T07:30:00Z',
    createdAt: '2026-11-09T08:00:00Z',
    draftVersionId: null,
    allowedActions,
  };
}

const versions: VersionSummary[] = [
  {
    id: 'c2',
    versionNumber: 2,
    status: 'Approved',
    createdBy: { id: 'a', displayName: 'Anna Author' },
    createdAt: '2026-11-09T10:00:00Z',
    submittedAt: '2026-11-09T11:00:00Z',
    reviewedAt: '2026-11-09T14:00:00Z',
  },
  {
    id: 'c1',
    versionNumber: 1,
    status: 'Rejected',
    createdBy: { id: 'a', displayName: 'Anna Author' },
    createdAt: '2026-11-09T08:00:00Z',
    submittedAt: '2026-11-09T08:30:00Z',
    reviewedAt: '2026-11-09T09:15:00Z',
  },
];

describe('PlaybookPage', () => {
  let backend: HttpTestingController;
  let fixture: ComponentFixture<PlaybookPage>;

  async function render(actions: PlaybookAction[], overrides: Partial<Playbook> = {}) {
    TestBed.configureTestingModule({
      imports: [PlaybookPage],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ApiConfiguration, useValue: { rootUrl: API } },
        { provide: NotificationService, useValue: { error: vi.fn() } },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(PlaybookPage);
    fixture.componentRef.setInput('id', ID);
    fixture.detectChanges();
    backend
      .expectOne(`${API}/api/v1/playbooks/${ID}`)
      .flush({ ...playbook(actions), ...overrides });
    const list = backend.expectOne(`${API}/api/v1/playbooks/${ID}/versions`);
    expect(list.request.context.get(SKIP_NOT_FOUND_PAGE)).toBe(true);
    list.flush(versions);
    fixture.detectChanges();
    await fixture.whenStable();
    return fixture.nativeElement as HTMLElement;
  }

  const has = (el: HTMLElement, id: string) => el.querySelector(`[data-testid="${id}"]`) !== null;

  // Reset even when verify() throws, so one failing test does not break the next ones.
  afterEach(() => {
    try {
      backend.verify();
    } finally {
      TestBed.resetTestingModule();
    }
  });

  /** Fixture for `id`, without answering any request. */
  function create(id: string) {
    TestBed.configureTestingModule({
      imports: [PlaybookPage],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ApiConfiguration, useValue: { rootUrl: API } },
        { provide: NotificationService, useValue: { error: vi.fn() } },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(PlaybookPage);
    fixture.componentRef.setInput('id', id);
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  it('shows an error with Retry instead of "Loading…" when getPlaybook fails', () => {
    const el = create(ID);
    backend
      .expectOne(`${API}/api/v1/playbooks/${ID}`)
      .flush(
        { status: 500, code: 'internal_error', title: 'x', traceId: 't' },
        { status: 500, statusText: 'Server Error' },
      );
    backend.expectOne(`${API}/api/v1/playbooks/${ID}/versions`).flush(versions);
    fixture.detectChanges();

    expect(has(el, 'load-failed')).toBe(true);
    expect(el.textContent).not.toContain('Loading…');

    (el.querySelector('[data-testid="retry"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    backend.expectOne(`${API}/api/v1/playbooks/${ID}`).flush(playbook(['Update']));
    backend.expectOne(`${API}/api/v1/playbooks/${ID}/versions`).flush(versions);
    fixture.detectChanges();
    expect(has(el, 'load-failed')).toBe(false);
    expect(has(el, 'action-update')).toBe(true);
  });

  it('cancels the requests of the previous id when the route id changes', () => {
    create('old');
    const oldPlaybook = backend.expectOne(`${API}/api/v1/playbooks/old`);
    const oldVersions = backend.expectOne(`${API}/api/v1/playbooks/old/versions`);
    fixture.componentRef.setInput('id', ID);
    fixture.detectChanges();

    expect(oldPlaybook.cancelled).toBe(true);
    expect(oldVersions.cancelled).toBe(true);
    backend.expectOne(`${API}/api/v1/playbooks/${ID}`).flush(playbook([]));
    backend.expectOne(`${API}/api/v1/playbooks/${ID}/versions`).flush(versions);
  });

  it('keeps each row busy until its own download finishes', async () => {
    const el = await render([]);
    vi.spyOn(TestBed.inject(VersionYamlService), 'save').mockImplementation(() => undefined);
    const buttons = () =>
      Array.from(el.querySelectorAll('[data-testid="download-version"]')) as HTMLButtonElement[];
    buttons()[0].click(); // c2
    buttons()[1].click(); // c1
    fixture.detectChanges();
    expect(buttons().map((b) => b.disabled)).toEqual([true, true]);

    backend.expectOne(`${API}/api/v1/versions/c1/yaml`).flush(new Blob(['x']));
    fixture.detectChanges();
    expect(buttons().map((b) => b.disabled)).toEqual([true, false]);

    backend.expectOne(`${API}/api/v1/versions/c2/yaml`).flush(new Blob(['y']));
    fixture.detectChanges();
    expect(buttons().map((b) => b.disabled)).toEqual([false, false]);
  });

  it('shows every action listed in allowedActions', async () => {
    const el = await render(['Update', 'Archive', 'CreateDraft']);
    expect(has(el, 'action-update')).toBe(true);
    expect(has(el, 'action-archive')).toBe(true);
    expect(has(el, 'action-create-draft')).toBe(true);
  });

  it('labels the Update action "Edit details" (F3 adds a version Edit)', async () => {
    const el = await render(['Update']);
    const label = el.querySelector('[data-testid="action-update"]')?.textContent ?? '';
    expect(label.replace('edit', '').trim()).toBe('Edit details');
  });

  it('shows no action when allowedActions is empty', async () => {
    const el = await render([]);
    expect(has(el, 'action-update')).toBe(false);
    expect(has(el, 'action-archive')).toBe(false);
    expect(has(el, 'action-create-draft')).toBe(false);
  });

  it.each<PlaybookAction>(['Update', 'Archive', 'CreateDraft'])(
    'shows only %s when it is the only allowed action',
    async (action) => {
      const el = await render([action]);
      expect(has(el, 'action-update')).toBe(action === 'Update');
      expect(has(el, 'action-archive')).toBe(action === 'Archive');
      expect(has(el, 'action-create-draft')).toBe(action === 'CreateDraft');
    },
  );

  it('always offers Download for the latest approved version and every history row', async () => {
    const el = await render([]);
    expect(has(el, 'download-latest-approved')).toBe(true);
    expect(el.querySelectorAll('[data-testid="download-version"]').length).toBe(versions.length);
  });

  it('Create draft opens the new version in the editor', async () => {
    const el = await render(['CreateDraft']);
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    (el.querySelector('[data-testid="action-create-draft"]') as HTMLButtonElement).click();
    const req = backend.expectOne(`${API}/api/v1/playbooks/${ID}/versions`);
    expect(req.request.method).toBe('POST');
    req.flush({ id: 'c3' });

    expect(navigate).toHaveBeenCalledWith(['/versions', 'c3', 'edit']);
  });

  it('"Open draft" links to the editor', async () => {
    const el = await render([], { draftVersionId: 'c3' });
    const link = el.querySelector<HTMLAnchorElement>('[data-testid="draft-link"]');
    expect(link?.getAttribute('href')).toBe('/versions/c3/edit');
  });

  it('reloads the playbook when Create draft fails (allowedActions may have changed)', async () => {
    const el = await render(['CreateDraft']);
    (el.querySelector('[data-testid="action-create-draft"]') as HTMLButtonElement).click();
    backend
      .expectOne((r) => r.method === 'POST')
      .flush(
        { status: 409, code: 'draft_already_exists', title: 'x', traceId: 't' },
        { status: 409, statusText: 'Conflict' },
      );

    backend.expectOne(`${API}/api/v1/playbooks/${ID}`).flush(playbook([]));
    backend.expectOne(`${API}/api/v1/playbooks/${ID}/versions`).flush(versions);
    fixture.detectChanges();
    expect(has(el, 'action-create-draft')).toBe(false);
  });

  it('links to the audit log of this playbook only for an Admin', async () => {
    const el = await render([]);
    const link = () => el.querySelector('[data-testid="audit-link"]');
    const me = TestBed.inject(CurrentUserService).me;
    me.set({ id: 'u', displayName: 'U', email: null, roles: ['Author', 'Reviewer'] });
    fixture.detectChanges();
    expect(link()).toBeNull();
    me.set({ id: 'u', displayName: 'U', email: null, roles: ['Admin'] });
    fixture.detectChanges();
    expect(link()?.getAttribute('href')).toBe(`/admin/audit?playbookId=${ID}`);
  });
});
