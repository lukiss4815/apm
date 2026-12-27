import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { ApiConfiguration } from '../../../api/generated/api-configuration';
import { PendingReview } from '../../../api/generated/models/pending-review';
import { ReviewQueuePage } from './review-queue-page';

const URL = 'http://localhost:5080/api/v1/reviews/pending';

function pending(versionId: string, playbookName: string, submittedAt: string): PendingReview {
  return {
    versionId,
    playbookId: 'p',
    playbookName,
    versionNumber: 3,
    targetGroups: [
      { id: 'g1', name: 'web' },
      { id: 'g2', name: 'database' },
    ],
    author: { id: 'a', displayName: 'Anna Author' },
    submittedAt,
  };
}

describe('ReviewQueuePage', () => {
  let backend: HttpTestingController;
  let fixture: ComponentFixture<ReviewQueuePage>;
  let el: HTMLElement;

  beforeEach(async () => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ApiConfiguration, useValue: { rootUrl: 'http://localhost:5080' } },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(ReviewQueuePage);
    el = fixture.nativeElement as HTMLElement;
    await fixture.whenStable();
  });
  afterEach(() => backend.verify());

  const byId = <T extends HTMLElement>(id: string) => el.querySelector<T>(`[data-testid="${id}"]`);
  const links = () => [...el.querySelectorAll<HTMLAnchorElement>('[data-testid="queue-review"]')];
  const answer = async (list: PendingReview[]) => {
    backend.expectOne(URL).flush(list);
    await fixture.whenStable();
  };
  const fail = async (status: number) => {
    backend.expectOne(URL).flush(null, { status, statusText: 'x' });
    await fixture.whenStable();
  };

  it('keeps the order of the API and links to the review', async () => {
    // Not sorted on purpose: the client must not sort.
    await answer([
      pending('v2', 'Zeta', '2026-12-02T10:00:00Z'),
      pending('v1', 'Alpha', '2026-12-01T10:00:00Z'),
      pending('v3', 'Beta', '2026-12-03T10:00:00Z'),
    ]);
    expect(links().map((a) => [a.textContent?.trim(), a.getAttribute('href')])).toEqual([
      ['Zeta', '/reviews/v2'],
      ['Alpha', '/reviews/v1'],
      ['Beta', '/reviews/v3'],
    ]);
    const row = el.querySelector('tr.mat-mdc-row')?.textContent?.replace(/\s+/g, ' ');
    for (const text of ['v3', 'Anna Author', 'web, database', '2026-12-02']) {
      expect(row).toContain(text);
    }
  });

  it('empty queue', async () => {
    await answer([]);
    expect(byId('queue-empty')).not.toBeNull();
    expect(byId('queue-table')).toBeNull();
  });

  it('Refresh loads the list again', async () => {
    await answer([pending('v1', 'Alpha', '2026-12-01T10:00:00Z')]);
    byId('refresh')?.click();
    await fixture.whenStable();
    expect(links()).toHaveLength(1); // the old list stays until the answer
    expect(byId<HTMLButtonElement>('refresh')?.disabled).toBe(true);
    await answer([]);
    expect(byId('queue-empty')).not.toBeNull();
  });

  it('403: explains the role, without Retry', async () => {
    await fail(403);
    expect(byId('queue-forbidden')?.textContent).toContain('Reviewer role');
    expect(el.querySelector('a')?.getAttribute('href')).toBe('/playbooks');
    expect(byId('refresh')).toBeNull();
  });

  it('another error: Retry', async () => {
    await fail(500);
    expect(byId('queue-failed')).not.toBeNull();
    expect(byId('queue-forbidden')).toBeNull();
    expect(byId('refresh')?.textContent?.trim()).toBe('Retry');
    byId('refresh')?.click();
    await answer([pending('v1', 'Alpha', '2026-12-01T10:00:00Z')]);
    expect(byId('queue-failed')).toBeNull();
    expect(links()).toHaveLength(1);
  });
});
