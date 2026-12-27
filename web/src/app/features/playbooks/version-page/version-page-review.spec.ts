import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { ApiConfiguration } from '../../../api/generated/api-configuration';
import { PlaybookVersion } from '../../../api/generated/models/playbook-version';
import { VersionAction } from '../../../api/generated/models/version-action';
import { VersionPage } from './version-page';

const URL = 'http://localhost:5080/api/v1/versions/v2';

describe('VersionPage: Review', () => {
  it.each<[VersionAction[], string | null]>([
    [['Review'], '/reviews/v2'],
    [['Delete'], null],
  ])('%j: link to the review %s', async (allowedActions, href) => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ApiConfiguration, useValue: { rootUrl: 'http://localhost:5080' } },
      ],
    });
    const fixture = TestBed.createComponent(VersionPage);
    fixture.componentRef.setInput('id', 'v2');
    await fixture.whenStable();
    TestBed.inject(HttpTestingController)
      .expectOne(URL)
      .flush({
        id: 'v2',
        status: 'InReview',
        targetGroups: [],
        tasks: [],
        createdBy: { id: 'a', displayName: 'Anna Author' },
        validation: { status: 'NotRun', checkedAt: null },
        review: null,
        allowedActions,
      } as unknown as PlaybookVersion);
    await fixture.whenStable();
    const link = (fixture.nativeElement as HTMLElement).querySelector(
      '[data-testid="review-version"]',
    );
    expect(link?.getAttribute('href') ?? null).toBe(href);
  });
});
