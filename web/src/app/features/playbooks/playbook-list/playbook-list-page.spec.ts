import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { convertToParamMap, ParamMap, provideRouter, Router } from '@angular/router';
import { ActivatedRoute } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { ApiConfiguration } from '../../../api/generated/api-configuration';
import { Me } from '../../../api/generated/models/me';
import { PlaybookPage } from '../../../api/generated/models/playbook-page';
import { CurrentUserService } from '../../../core/auth/current-user.service';
import { parseListQuery, toQueryParams } from './list-query';
import { PlaybookListPage } from './playbook-list-page';

const API = 'http://localhost:5080';
const LIST = `${API}/api/v1/playbooks`;

const page: PlaybookPage = {
  page: 1,
  pageSize: 20,
  totalCount: 1,
  items: [
    {
      id: 'b1',
      name: 'Install nginx',
      description: '<b>not html</b>',
      owner: { id: 'a', displayName: 'Anna Author' },
      targetGroups: [{ id: 'g1', name: 'web' }],
      latestVersion: { versionId: 'c1', versionNumber: 1, status: 'Draft' },
      latestApprovedVersion: null,
      isArchived: true,
      updatedAt: '2026-11-10T07:30:00Z',
    },
  ],
};

describe('list-query', () => {
  it('parses valid values', () => {
    expect(
      parseListQuery(
        convertToParamMap({
          search: 'nginx',
          status: 'Approved',
          includeArchived: 'true',
          sort: 'name_asc',
          page: '3',
          pageSize: '50',
        }),
      ),
    ).toEqual({
      search: 'nginx',
      status: 'Approved',
      includeArchived: true,
      sort: 'name_asc',
      page: 3,
      pageSize: 50,
    });
  });

  it('falls back to defaults for values outside the contract', () => {
    expect(
      parseListQuery(
        convertToParamMap({
          search: 'x'.repeat(101),
          status: 'Archived',
          includeArchived: 'yes',
          sort: 'owner_asc',
          page: '0',
          pageSize: '500',
        }),
      ),
    ).toEqual({
      search: '',
      status: null,
      includeArchived: false,
      sort: 'updatedAt_desc',
      page: 1,
      pageSize: 20,
    });
    expect(parseListQuery(convertToParamMap({ page: '-1', pageSize: '1.5' }))).toMatchObject({
      page: 1,
      pageSize: 20,
    });
  });

  it('removes default values from the URL', () => {
    expect(
      toQueryParams({ search: '', status: null, includeArchived: false, page: 1, pageSize: 20 }),
    ).toEqual({ search: null, status: null, includeArchived: null, page: null, pageSize: null });
    expect(toQueryParams({ status: 'Draft', page: 2, includeArchived: true })).toEqual({
      status: 'Draft',
      page: 2,
      includeArchived: true,
    });
  });
});

describe('PlaybookListPage', () => {
  let queryParamMap: BehaviorSubject<ParamMap>;
  let backend: HttpTestingController;
  let navigate: ReturnType<typeof vi.spyOn>;

  async function render(query: Record<string, string>, roles: Me['roles'] = ['Author']) {
    queryParamMap = new BehaviorSubject(convertToParamMap(query));
    TestBed.configureTestingModule({
      imports: [PlaybookListPage],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ApiConfiguration, useValue: { rootUrl: API } },
        { provide: ActivatedRoute, useValue: { queryParamMap } },
        {
          provide: CurrentUserService,
          useValue: {
            me: signal({ id: 'a', displayName: 'A', email: null, roles }),
            hasRole: (role: string) => (roles as string[]).includes(role),
          },
        },
      ],
    });
    navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    backend = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(PlaybookListPage);
    fixture.detectChanges();
    return fixture;
  }

  function expectList() {
    return backend.expectOne((r) => r.url === LIST);
  }

  // Reset even when verify() throws, so one failing test does not break the next ones.
  afterEach(() => {
    try {
      backend.verify();
    } finally {
      TestBed.resetTestingModule();
    }
  });

  it('sends the URL query parameters to listPlaybooks', async () => {
    await render({
      search: 'nginx',
      status: 'InReview',
      includeArchived: 'true',
      sort: 'name_desc',
      page: '2',
      pageSize: '50',
    });
    const req = expectList();
    const params = req.request.params;
    expect(params.get('search')).toBe('nginx');
    expect(params.get('status')).toBe('InReview');
    expect(params.get('includeArchived')).toBe('true');
    expect(params.get('sort')).toBe('name_desc');
    expect(params.get('page')).toBe('2');
    expect(params.get('pageSize')).toBe('50');
    req.flush(page);
  });

  it('sends defaults (no search/status/includeArchived) for an empty or invalid URL', async () => {
    await render({ status: 'bogus', pageSize: '500', includeArchived: '1' });
    const req = expectList();
    const params = req.request.params;
    expect(params.has('search')).toBe(false);
    expect(params.has('status')).toBe(false);
    expect(params.has('includeArchived')).toBe(false);
    expect(params.get('sort')).toBe('updatedAt_desc');
    expect(params.get('page')).toBe('1');
    expect(params.get('pageSize')).toBe('20');
    req.flush(page);
  });

  it('reloads when the URL query changes', async () => {
    const fixture = await render({});
    expectList().flush(page);
    queryParamMap.next(convertToParamMap({ page: '2' }));
    fixture.detectChanges();
    expect(expectList().request.params.get('page')).toBe('2');
  });

  it('"Show archived" writes includeArchived=true to the URL and resets the page', async () => {
    const fixture = await render({ page: '3' });
    expectList().flush(page);
    await fixture.whenStable();
    const toggle = (fixture.nativeElement as HTMLElement).querySelector(
      '[data-testid="filter-archived"] button',
    ) as HTMLButtonElement;
    toggle.click();
    fixture.detectChanges();

    expect(navigate).toHaveBeenCalledWith(
      [],
      expect.objectContaining({
        queryParams: { includeArchived: true, page: null },
        queryParamsHandling: 'merge',
      }),
    );
    // The URL drives the request.
    queryParamMap.next(convertToParamMap({ includeArchived: 'true' }));
    fixture.detectChanges();
    expect(expectList().request.params.get('includeArchived')).toBe('true');
  });

  it('writes the search to the URL after the debounce and resets the page', async () => {
    vi.useFakeTimers();
    try {
      const fixture = await render({ page: '4' });
      expectList().flush(page);
      const input = (fixture.nativeElement as HTMLElement).querySelector(
        '[data-testid="filter-search"]',
      ) as HTMLInputElement;
      input.value = 'web';
      input.dispatchEvent(new Event('input'));
      vi.advanceTimersByTime(300);

      expect(navigate).toHaveBeenCalledWith(
        [],
        expect.objectContaining({ queryParams: { search: 'web', page: null } }),
      );
    } finally {
      vi.useRealTimers();
    }
  });

  it('filters again when the same search is typed after the URL was reset', async () => {
    vi.useFakeTimers();
    try {
      const fixture = await render({});
      expectList().flush(page);
      const input = (fixture.nativeElement as HTMLElement).querySelector(
        '[data-testid="filter-search"]',
      ) as HTMLInputElement;
      const type = (value: string) => {
        input.value = value;
        input.dispatchEvent(new Event('input'));
        vi.advanceTimersByTime(300);
      };

      type('nginx');
      queryParamMap.next(convertToParamMap({ search: 'nginx' }));
      expectList().flush(page);
      // e.g. the toolbar "Playbooks" link or Back: the URL has no search any more.
      queryParamMap.next(convertToParamMap({}));
      expectList().flush(page);
      expect(input.value).toBe('');
      navigate.mockClear();

      type('nginx');
      expect(navigate).toHaveBeenCalledWith(
        [],
        expect.objectContaining({ queryParams: { search: 'nginx', page: null } }),
      );
    } finally {
      vi.useRealTimers();
    }
  });

  it('moves to the last page (replacing the URL) when the page is out of range', async () => {
    const fixture = await render({ page: '5' });
    expectList().flush({ page: 5, pageSize: 20, totalCount: 30, items: [] });
    fixture.detectChanges();

    expect(navigate).toHaveBeenCalledWith(
      [],
      expect.objectContaining({
        queryParams: { page: 2 },
        queryParamsHandling: 'merge',
        replaceUrl: true,
      }),
    );
  });

  it('removes page from the URL when the last page is page 1', async () => {
    await render({ page: '3' });
    expectList().flush({ page: 3, pageSize: 20, totalCount: 4, items: [] });

    expect(navigate).toHaveBeenCalledWith(
      [],
      expect.objectContaining({ queryParams: { page: null }, replaceUrl: true }),
    );
  });

  it('shows "No playbooks found." without navigating when nothing matches', async () => {
    const fixture = await render({ page: '1' });
    expectList().flush({ page: 1, pageSize: 20, totalCount: 0, items: [] });
    fixture.detectChanges();

    expect(navigate).not.toHaveBeenCalled();
    expect(
      (fixture.nativeElement as HTMLElement).querySelector('[data-testid="empty"]'),
    ).not.toBeNull();
  });

  it('renders rows with an Archived badge and user text as text only', async () => {
    const fixture = await render({});
    expectList().flush(page);
    fixture.detectChanges();
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('[data-testid="playbook-link"]')?.textContent?.trim()).toBe(
      'Install nginx',
    );
    expect(el.querySelector('[data-testid="archived-badge"]')).not.toBeNull();
    expect(el.textContent).toContain('<b>not html</b>');
    expect(el.querySelector('b')).toBeNull();
  });

  it('shows "New playbook" for Author', async () => {
    const fixture = await render({}, ['Author']);
    expectList().flush(page);
    fixture.detectChanges();
    expect(
      (fixture.nativeElement as HTMLElement).querySelector('[data-testid="new-playbook"]'),
    ).not.toBeNull();
  });

  it('hides "New playbook" without the Author role', async () => {
    const fixture = await render({}, ['Reviewer']);
    expectList().flush(page);
    fixture.detectChanges();
    expect(
      (fixture.nativeElement as HTMLElement).querySelector('[data-testid="new-playbook"]'),
    ).toBeNull();
  });
});
