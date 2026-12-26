import { Location } from '@angular/common';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { MATERIAL_ANIMATIONS } from '@angular/material/core';
import { Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { OidcSecurityService } from 'angular-auth-oidc-client';
import { of } from 'rxjs';
import { environment } from '../environments/environment';
import { PlaybookVersion } from './api/generated/models/playbook-version';
import { appConfig } from './app.config';

const DRAFT: PlaybookVersion = {
  id: 'v1',
  playbookId: 'p1',
  playbookName: 'Demo',
  versionNumber: 1,
  parentVersionId: null,
  status: 'Draft',
  targetGroups: [],
  become: false,
  gatherFacts: true,
  tasks: [{ id: 't1', position: 1, name: 'One', moduleFqcn: 'ansible.builtin.debug', params: {} }],
  createdBy: { id: 'a', displayName: 'Anna Author' },
  createdAt: '2026-12-01T10:00:00Z',
  updatedAt: '2026-12-01T10:00:00Z',
  submittedAt: null,
  review: null,
  validation: { status: 'NotRun', checkedAt: null },
  allowedActions: ['Edit'],
  rowVersion: 1,
};

/** The providers of the real application; only HTTP and the Keycloak session are replaced. */
describe('appConfig router', () => {
  // Loads the real lazy routes: more than the default 5 s on a busy machine.
  it(
    'Back refused by the editor keeps the history: the next Back reaches the playbook',
    { timeout: 20_000 },
    async () => {
      TestBed.configureTestingModule({
        providers: [
          ...appConfig.providers,
          provideHttpClientTesting(),
          { provide: MATERIAL_ANIMATIONS, useValue: { animationsDisabled: true } },
          {
            provide: OidcSecurityService,
            useValue: {
              checkAuth: () => of({ isAuthenticated: true }),
              isAuthenticated$: of({ isAuthenticated: true }),
            },
          },
        ],
      });
      const router = TestBed.inject(Router);
      const location = TestBed.inject(Location);
      const harness = await RouterTestingHarness.create('/playbooks');
      router.setUpLocationChangeListener();
      await harness.navigateByUrl('/playbooks/p1');
      await harness.navigateByUrl('/versions/v1/edit');
      TestBed.inject(HttpTestingController)
        .expectOne(`${environment.apiBaseUrl}/api/v1/versions/v1`)
        .flush(DRAFT);
      await harness.fixture.whenStable();

      const input = document.querySelector<HTMLInputElement>('[data-testid="task-name"]')!;
      input.value = 'Renamed';
      input.dispatchEvent(new Event('input'));

      const buttons = () =>
        document.querySelectorAll<HTMLButtonElement>('mat-dialog-actions button');
      const backAndAnswer = async (button: 0 | 1) => {
        location.back();
        await vi.waitFor(() => expect(buttons()).toHaveLength(2));
        buttons()[button].click();
        await vi.waitFor(() => expect(buttons()).toHaveLength(0));
        await harness.fixture.whenStable();
      };

      await backAndAnswer(0);
      expect(router.url).toBe('/versions/v1/edit');
      expect(location.path()).toBe('/versions/v1/edit');

      await backAndAnswer(1);
      await vi.waitFor(() => expect(router.url).toBe('/playbooks/p1'));
      expect(location.path()).toBe('/playbooks/p1');
    },
  );
});
