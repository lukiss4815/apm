import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import {
  ActivatedRoute,
  convertToParamMap,
  ParamMap,
  provideRouter,
  Router,
} from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { ApiConfiguration } from '../../../api/generated/api-configuration';
import { AuditEvent } from '../../../api/generated/models/audit-event';
import { CurrentUserService } from '../../../core/auth/current-user.service';
import { AuditPage } from './audit-page';
import { localToInstant } from './audit-query';

const API = 'http://localhost:5080/api/v1';
const LIST = `${API}/audit-events`;
const P = '11111111-1111-1111-1111-111111111111';
const V = '22222222-2222-2222-2222-222222222222';
const A = '33333333-3333-3333-3333-333333333333';
const ME = '44444444-4444-4444-4444-444444444444';

const EVENTS: AuditEvent[] = [
  {
    id: 'e1',
    occurredAt: '2026-12-28T09:00:01.5+00:00',
    actor: { id: A, displayName: 'Anna Author' },
    action: 'version.draft_saved',
    entityType: 'version',
    entityId: V,
    playbookId: P,
    versionId: V,
    details: { taskCount: 3, note: '<img src=x onerror=alert(1)>' },
  },
  {
    id: 'e2',
    occurredAt: '2026-12-28T08:00:00+00:00',
    actor: null,
    action: 'module.enabled',
    entityType: 'module',
    entityId: 'ansible.builtin.copy',
    playbookId: null,
    versionId: null,
    details: {},
  },
];

describe('AuditPage', () => {
  let params: BehaviorSubject<ParamMap>;
  let backend: HttpTestingController;
  let fixture: ComponentFixture<AuditPage>;
  let el: HTMLElement;
  let navigate: ReturnType<typeof vi.spyOn>;

  async function render(query: Record<string, string> = {}) {
    params = new BehaviorSubject(convertToParamMap(query));
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ApiConfiguration, useValue: { rootUrl: 'http://localhost:5080' } },
        { provide: ActivatedRoute, useValue: { queryParamMap: params } },
        {
          provide: CurrentUserService,
          useValue: { me: signal({ id: ME, displayName: 'Adam Admin', email: null, roles: [] }) },
        },
      ],
    });
    navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    backend = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(AuditPage);
    el = fixture.nativeElement as HTMLElement;
    await fixture.whenStable();
  }
  afterEach(() => backend.verify());

  const byId = <T extends HTMLElement>(id: string) => el.querySelector<T>(`[data-testid="${id}"]`);
  const text = (id: string) => byId(id)?.textContent?.replace(/\s+/g, ' ').trim() ?? null;
  const request = () => backend.expectOne((r) => r.url === LIST);
  async function answer(items: AuditEvent[], page = 1, totalCount = items.length) {
    const r = request();
    r.flush({ items, page, pageSize: 20, totalCount });
    await fixture.whenStable();
    return r.request.params;
  }
  async function fail(status: number, body: object | null = null) {
    request().flush(body, { status, statusText: 'x' });
    await fixture.whenStable();
  }
  async function goTo(query: Record<string, string>) {
    params.next(convertToParamMap(query));
    await fixture.whenStable();
  }
  function type(id: string, value: string, badInput = false) {
    const input = byId<HTMLInputElement>(id)!;
    input.value = value;
    Object.defineProperty(input, 'validity', { value: { badInput }, configurable: true });
    input.dispatchEvent(new Event('input'));
  }
  async function apply() {
    byId('apply-dates')!.click();
    await fixture.whenStable();
  }
  const lastParams = () =>
    (navigate.mock.lastCall as unknown as [unknown, { queryParams: Record<string, unknown> }])[1]
      .queryParams;

  it('sends every filter and the page of the URL', async () => {
    await render({
      playbookId: P,
      versionId: V,
      actorId: A,
      action: 'version.approved',
      from: '2026-12-01T00:00:00.000Z',
      to: '2026-12-02T00:00:00.000Z',
      page: '3',
      pageSize: '50',
    });
    backend.expectOne(`${API}/playbooks/${P}`).flush({ name: 'x' });
    backend.expectOne(`${API}/versions/${V}`).flush({ versionNumber: 1, playbookName: 'x' });
    const sent = await answer(EVENTS, 3, 200);
    expect(Object.fromEntries(sent.keys().map((k) => [k, sent.get(k)]))).toEqual({
      playbookId: P,
      versionId: V,
      actorId: A,
      action: 'version.approved',
      from: '2026-12-01T00:00:00.000Z',
      to: '2026-12-02T00:00:00.000Z',
      page: '3',
      pageSize: '50',
    });
  });

  it('shows actor, System, objects and details as text, never as HTML', async () => {
    await render();
    await answer(EVENTS);
    const cells = (id: string) =>
      [...el.querySelectorAll(`[data-testid="${id}"]`)].map((c) =>
        c.textContent?.replace(/\s+/g, ' ').trim(),
      );
    expect(cells('audit-actor')).toEqual(['Anna Author', 'System']);
    expect(cells('audit-action')).toEqual(['version.draft_saved', 'module.enabled']);
    expect(cells('audit-subject')).toEqual([
      'version 22222222OpenFilter playbook 11111111OpenFilter',
      'module ansible.builtin.copy',
    ]);
    const [details, none] = el.querySelectorAll('[data-testid="audit-details"]');
    expect([...details.querySelectorAll('.detail')].map((d) => d.textContent)).toEqual([
      'taskCount: 3',
      'note: <img src=x onerror=alert(1)>',
    ]);
    expect(none.textContent?.trim()).toBe('–');
    expect(el.querySelector('img')).toBeNull();
  });

  it('links of a row filter by actor, version and playbook, from page 1', async () => {
    await render({ page: '2' });
    await answer(EVENTS, 2, 30);
    const query = (id: string) =>
      new URL(byId(id)!.getAttribute('href')!, 'http://x').searchParams.toString();
    expect(query('filter-actor')).toBe(`actorId=${A}`);
    expect(query('filter-version')).toBe(`versionId=${V}`);
    expect(query('filter-playbook')).toBe(`playbookId=${P}`);
    expect(byId('open-subject')!.getAttribute('href')).toBe(`/versions/${V}`);
  });

  it('active filters have names and can be removed', async () => {
    await render({ playbookId: P, versionId: V, actorId: A });
    expect(text('active-playbookId')).toContain(P); // until the name is known
    backend.expectOne(`${API}/playbooks/${P}`).flush({ name: 'F4 test' });
    backend.expectOne(`${API}/versions/${V}`).flush({ versionNumber: 2, playbookName: 'F4 test' });
    await answer(EVENTS);
    expect(text('active-playbookId')).toBe('Playbook: F4 test Remove');
    expect(text('active-versionId')).toBe('Version: v2 of F4 test Remove');
    expect(text('active-actorId')).toBe('Actor: Anna Author Remove');
    byId('active-versionId')!.querySelector('button')!.click();
    expect(lastParams()).toEqual({ versionId: null, page: null });
    byId('clear-filters')!.click();
    expect(lastParams()).toEqual({
      playbookId: null,
      versionId: null,
      actorId: null,
      action: null,
      from: null,
      to: null,
      page: null,
      pageSize: null,
    });
  });

  it('a name that cannot be loaded: the id stays, the events are shown', async () => {
    await render({ playbookId: P });
    backend.expectOne(`${API}/playbooks/${P}`).flush(null, { status: 404, statusText: 'x' });
    await answer(EVENTS);
    expect(text('active-playbookId')).toBe(`Playbook: ${P} Remove`);
    expect(byId('audit-table')).not.toBeNull();
  });

  const versionLinks = () => el.querySelectorAll(`a[href="/versions/${V}"]`).length;

  it('older events of a discarded draft have no link either, also on the next page', async () => {
    await render();
    await answer([{ ...EVENTS[0], id: 'e0', action: 'version.draft_deleted' }, EVENTS[0]], 1, 21);
    expect(el.querySelectorAll('[data-testid="filter-version"]')).toHaveLength(2);
    expect(versionLinks()).toBe(0);
    await goTo({ page: '2' });
    await answer([EVENTS[0]], 2, 21);
    expect(versionLinks()).toBe(0);
  });

  it.each([
    [404, 0],
    [500, 1],
  ])('version filter, getVersion answers %i: %i links to the version', async (status, links) => {
    await render({ versionId: V });
    await answer([EVENTS[0]]);
    expect(versionLinks()).toBe(1);
    backend.expectOne(`${API}/versions/${V}`).flush(null, { status, statusText: 'x' });
    await fixture.whenStable();
    expect(versionLinks()).toBe(links);
  });

  it('the own name is known without any event', async () => {
    await render({ actorId: ME });
    await answer([]);
    expect(text('active-actorId')).toBe('Actor: Adam Admin Remove');
  });

  it('dates: local time → UTC, from page 1, only with Apply', async () => {
    await render({ page: '4' });
    await answer(EVENTS, 4, 100);
    type('filter-from', '2026-12-27T00:00');
    type('filter-to', '2026-12-28T10:30');
    expect(navigate).not.toHaveBeenCalled();
    await apply();
    expect(lastParams()).toEqual({
      from: localToInstant('2026-12-27T00:00'),
      to: localToInstant('2026-12-28T10:30'),
      page: null,
    });
  });

  it('dates: From later than To → error at To, no request; equal is allowed', async () => {
    await render();
    await answer(EVENTS);
    type('filter-from', '2026-12-28T10:01');
    type('filter-to', '2026-12-28T10:00');
    await apply();
    expect(text('to-error')).toBe('"To" must not be earlier than "From".');
    expect(navigate).not.toHaveBeenCalled();
    type('filter-from', '2026-12-28T10:00');
    await apply();
    expect(byId('to-error')).toBeNull();
    expect(navigate).toHaveBeenCalledTimes(1);
  });

  it('dates: a half-typed date is an error, not "no filter"', async () => {
    await render({ from: '2026-12-01T00:00:00.000Z' });
    await answer(EVENTS);
    type('filter-from', '', true);
    await apply();
    expect(text('from-error')).toBe('Enter a complete date and time.');
    expect(navigate).not.toHaveBeenCalled();
    type('filter-from', '');
    await apply();
    expect(lastParams()).toEqual({ from: null, to: null, page: null });
  });

  it('dates: an unchanged date keeps its exact instant', async () => {
    const from = '2026-12-01T00:00:07.123Z';
    await render({ from });
    await answer(EVENTS);
    type('filter-to', '2026-12-28T10:00');
    await apply();
    expect(lastParams()['from']).toBe(from);
  });

  it('another filter keeps typed dates; Back changes them', async () => {
    await render();
    await answer(EVENTS);
    type('filter-from', '2026-12-27T00:00');
    await goTo({ action: 'module.enabled' });
    await answer(EVENTS);
    expect(byId<HTMLInputElement>('filter-from')!.value).toBe('2026-12-27T00:00');
    await goTo({ from: localToInstant('2026-12-20T00:00')! });
    await answer(EVENTS);
    expect(byId<HTMLInputElement>('filter-from')!.value).toBe('2026-12-20T00:00');
    await goTo({});
    await answer(EVENTS);
    expect(byId<HTMLInputElement>('filter-from')!.value).toBe('');
  });

  it('400 of a typed URL: at the field, no old events', async () => {
    await render();
    await answer(EVENTS);
    await goTo({ from: '2026-12-02T00:00:00.000Z', to: '2026-12-01T00:00:00.000Z' });
    await fail(400, {
      status: 400,
      code: 'validation_failed',
      title: 'x',
      traceId: 't',
      errors: { to: ['to must not be earlier than from.'] },
    });
    expect(text('to-error')).toBe('to must not be earlier than from.');
    expect(text('audit-invalid')).toBe('Correct the marked filter.');
    expect(byId('audit-table')).toBeNull();
    await goTo({});
    await answer(EVENTS);
    expect(byId('to-error')).toBeNull();
    expect(byId('audit-table')).not.toBeNull();
  });

  it('a page behind the last one: to the last page, replacing the URL, without "No events"', async () => {
    await render({ page: '9' });
    await answer([], 9, 45);
    expect(navigate).toHaveBeenCalledExactlyOnceWith(
      [],
      expect.objectContaining({
        queryParams: { page: 3 },
        queryParamsHandling: 'merge',
        replaceUrl: true,
      }),
    );
    expect(byId('audit-empty')).toBeNull();
  });

  it('no events at all', async () => {
    await render();
    await answer([]);
    expect(text('audit-empty')).toBe('No events found.');
    expect(navigate).not.toHaveBeenCalled();
  });

  it('403 and other errors; Retry and Refresh send the same query', async () => {
    await render({ action: 'module.enabled' });
    await fail(403);
    expect(byId('audit-forbidden')).not.toBeNull();
    byId('refresh')!.click();
    await fail(500);
    expect(byId('audit-failed')).not.toBeNull();
    expect(text('refresh')).toBe('Retry');
    byId('refresh')!.click();
    expect((await answer(EVENTS)).get('action')).toBe('module.enabled');
    expect(text('refresh')).toBe('Refresh');
    byId('refresh')!.click();
    await answer([]);
    expect(byId('audit-empty')).not.toBeNull();
  });

  it('a newer query wins over a slow older one', async () => {
    await render();
    const slow = request();
    await goTo({ action: 'module.enabled' });
    expect(slow.cancelled).toBe(true);
    await answer([]);
    expect(byId('audit-empty')).not.toBeNull();
  });
});
