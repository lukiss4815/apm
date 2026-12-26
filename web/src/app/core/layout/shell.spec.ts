import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { MATERIAL_ANIMATIONS } from '@angular/material/core';
import { provideRouter, Router, Routes, withComponentInputBinding } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { of } from 'rxjs';
import { ApiConfiguration } from '../../api/generated/api-configuration';
import { Me } from '../../api/generated/models/me';
import { PlaybookVersion } from '../../api/generated/models/playbook-version';
import { routes } from '../../app.routes';
import { AuthService } from '../auth/auth.service';
import { NotFoundPage } from '../pages/not-found-page';
import { Shell } from './shell';

const API = 'http://localhost:5080';

describe('Shell', () => {
  let logout: ReturnType<typeof vi.fn>;

  async function render(me: Me) {
    logout = vi.fn();
    TestBed.configureTestingModule({
      imports: [Shell],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ApiConfiguration, useValue: { rootUrl: API } },
        {
          provide: AuthService,
          useValue: {
            isAuthenticated: () => of(true),
            login: vi.fn(),
            logout,
            forceRefresh: vi.fn(),
          },
        },
      ],
    });
    const fixture = TestBed.createComponent(Shell);
    fixture.detectChanges();
    TestBed.inject(HttpTestingController).expectOne(`${API}/api/v1/me`).flush(me);
    await fixture.whenStable();
    return fixture.nativeElement as HTMLElement;
  }

  const author: Me = { id: 'a', displayName: 'Anna Author', email: null, roles: ['Author'] };
  const reviewer: Me = { id: 'r', displayName: 'Rita Reviewer', email: null, roles: ['Reviewer'] };
  const admin: Me = {
    id: 'ad',
    displayName: 'Adam Admin',
    email: null,
    roles: ['Author', 'Reviewer', 'Admin'],
  };

  it('shows the Admin menu for Admin', async () => {
    const el = await render(admin);
    expect(el.querySelector('[data-testid="nav-admin"]')).not.toBeNull();
    expect(el.querySelector('[data-testid="user-name"]')?.textContent).toBe('Adam Admin');
  });

  it('hides the Admin menu and Reviews for Author', async () => {
    const el = await render(author);
    expect(el.querySelector('[data-testid="nav-admin"]')).toBeNull();
    expect(el.querySelector('[data-testid="nav-reviews"]')).toBeNull();
    expect(el.querySelector('[data-testid="user-name"]')?.textContent).toBe('Anna Author');
  });

  it('shows Reviews but no Admin menu for Reviewer', async () => {
    const el = await render(reviewer);
    expect(el.querySelector('[data-testid="nav-reviews"]')).not.toBeNull();
    expect(el.querySelector('[data-testid="nav-admin"]')).toBeNull();
  });

  it('logs out', async () => {
    const el = await render(author);
    (el.querySelector('[data-testid="logout"]') as HTMLButtonElement).click();
    // Asynchronous: the shell leaves the current page first.
    await vi.waitFor(() => expect(logout).toHaveBeenCalledTimes(1));
  });
});

/** With the real routes and the real editor: only "stay" in its dialog may stop the logout. */
describe('Shell logout', () => {
  let backend: HttpTestingController;
  let harness: RouterTestingHarness;
  let router: Router;
  /** One entry per `auth.logout()`: would the browser ask (`beforeunload`) at that moment? */
  let logouts: boolean[];

  async function start(appRoutes: Routes, url: string) {
    logouts = [];
    TestBed.configureTestingModule({
      providers: [
        provideRouter(appRoutes, withComponentInputBinding()),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ApiConfiguration, useValue: { rootUrl: API } },
        { provide: MATERIAL_ANIMATIONS, useValue: { animationsDisabled: true } },
        {
          provide: AuthService,
          useValue: {
            isAuthenticated: () => of(true),
            login: vi.fn(),
            forceRefresh: vi.fn(),
            logout: () => logouts.push(browserWouldAsk()),
          },
        },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
    harness = await RouterTestingHarness.create(url);
  }

  function browserWouldAsk(): boolean {
    const event = new Event('beforeunload', { cancelable: true });
    window.dispatchEvent(event);
    return event.defaultPrevented;
  }

  const byId = <T extends HTMLElement>(id: string) =>
    document.querySelector<T>(`[data-testid="${id}"]`) as T;
  const clickLogout = () => byId<HTMLButtonElement>('logout').click();
  const dialogButtons = () =>
    document.querySelectorAll<HTMLButtonElement>('mat-dialog-actions button');

  async function openEditor() {
    await start(routes, '/versions/v1/edit');
    const draft: PlaybookVersion = {
      id: 'v1',
      playbookId: 'p1',
      playbookName: 'Demo',
      versionNumber: 1,
      parentVersionId: null,
      status: 'Draft',
      targetGroups: [],
      become: false,
      gatherFacts: true,
      tasks: [
        { id: 't1', position: 1, name: 'One', moduleFqcn: 'ansible.builtin.debug', params: {} },
      ],
      createdBy: { id: 'a', displayName: 'Anna Author' },
      createdAt: '2026-12-01T10:00:00Z',
      updatedAt: '2026-12-01T10:00:00Z',
      submittedAt: null,
      review: null,
      validation: { status: 'NotRun', checkedAt: null },
      allowedActions: ['Edit'],
      rowVersion: 1,
    };
    backend.expectOne(`${API}/api/v1/versions/v1`).flush(draft);
    await harness.fixture.whenStable();
  }

  async function rename() {
    const input = byId<HTMLInputElement>('task-name');
    input.value = 'Renamed';
    input.dispatchEvent(new Event('input'));
    await harness.fixture.whenStable();
    expect(browserWouldAsk()).toBe(true);
  }

  it.each(['/playbooks', '/playbooks?search=nginx&page=2'])('logs out on %s', async (url) => {
    await start(routes, url);
    expect(router.url).toBe(url);
    clickLogout();
    await vi.waitFor(() => expect(logouts).toEqual([false]));
  });

  it('logs out from a clean editor without a question', async () => {
    await openEditor();
    clickLogout();
    await vi.waitFor(() => expect(logouts).toEqual([false]));
    expect(dialogButtons()).toHaveLength(0);
  });

  it('dirty editor, "stay": keeps the session and the changes; a later logout works', async () => {
    await openEditor();
    await rename();
    clickLogout();
    await vi.waitFor(() => expect(dialogButtons()).toHaveLength(2));
    expect(logouts).toEqual([]);
    dialogButtons()[0].click();
    await harness.fixture.whenStable();

    expect(logouts).toEqual([]);
    expect(router.url).toBe('/versions/v1/edit');
    expect(byId<HTMLInputElement>('task-name').value).toBe('Renamed');

    clickLogout();
    await vi.waitFor(() => expect(dialogButtons()).toHaveLength(2));
    dialogButtons()[1].click();
    await vi.waitFor(() => expect(logouts).toEqual([false]));
  });

  it('dirty editor, "leave": logs out and the browser does not ask again', async () => {
    await openEditor();
    await rename();
    clickLogout();
    await vi.waitFor(() => expect(dialogButtons()).toHaveLength(2));
    dialogButtons()[1].click();
    await vi.waitFor(() => expect(logouts).toEqual([false]));
  });

  it('logs out when the navigation fails', async () => {
    const failed = vi.fn(() => Promise.reject(new Error('chunk not found')));
    await start(
      [
        {
          path: '',
          component: Shell,
          children: [
            { path: 'reviews', component: NotFoundPage },
            { path: 'playbooks', loadChildren: failed },
          ],
        },
      ],
      '/reviews',
    );
    clickLogout();
    await vi.waitFor(() => expect(logouts).toEqual([false]));
    expect(failed).toHaveBeenCalledTimes(1);
  });
});
