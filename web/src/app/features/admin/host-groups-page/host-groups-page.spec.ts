import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { of } from 'rxjs';
import { ApiConfiguration } from '../../../api/generated/api-configuration';
import { HostGroup } from '../../../api/generated/models/host-group';
import { ConfirmDialog, ConfirmDialogData } from '../../../shared/confirm-dialog/confirm-dialog';
import { HostGroupDialog } from '../host-group-dialog/host-group-dialog';
import { HostGroupsPage } from './host-groups-page';

const URL = 'http://localhost:5080/api/v1/host-groups';
const group = (name: string, extra: Partial<HostGroup> = {}): HostGroup => ({
  id: `id-${name}`,
  name,
  description: null,
  isArchived: false,
  allowedActions: ['Update', 'Archive'],
  ...extra,
});

describe('HostGroupsPage', () => {
  let backend: HttpTestingController;
  let fixture: ComponentFixture<HostGroupsPage>;
  let el: HTMLElement;
  let open: ReturnType<typeof vi.fn>;

  beforeEach(async () => {
    open = vi.fn(() => ({ afterClosed: () => of(undefined) }));
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ApiConfiguration, useValue: { rootUrl: 'http://localhost:5080' } },
        { provide: MatDialog, useValue: { open } },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(HostGroupsPage);
    el = fixture.nativeElement as HTMLElement;
    await fixture.whenStable();
  });
  afterEach(() => backend.verify());

  const byId = <T extends HTMLElement>(id: string) => el.querySelector<T>(`[data-testid="${id}"]`);
  const list = async (groups: HostGroup[]) => {
    const request = backend.expectOne((r) => r.url === URL && r.method === 'GET');
    expect(request.request.params.get('includeArchived')).toBe('true');
    request.flush(groups);
    await fixture.whenStable();
  };
  const confirmWith = (result: boolean) => open.mockReturnValue({ afterClosed: () => of(result) });

  it('shows archived groups too, in the order of the API, texts as text', async () => {
    await list([
      group('web', { description: '<b>x</b>' }),
      group('old', { isArchived: true, allowedActions: [] }),
    ]);
    const rows = [...el.querySelectorAll('tr.mat-mdc-row')];
    expect(rows.map((r) => r.querySelector('code')?.textContent)).toEqual(['web', 'old']);
    expect(rows.map((r) => r.querySelector('[data-testid="group-archived"]') !== null)).toEqual([
      false,
      true,
    ]);
    expect(rows[0].textContent).toContain('<b>x</b>');
    expect(el.querySelector('td b')).toBeNull();
  });

  it('the row actions follow allowedActions alone, not isArchived', async () => {
    await list([
      group('a', { allowedActions: [] }),
      group('b', { allowedActions: ['Update'] }),
      group('c', { isArchived: true, allowedActions: ['Archive'] }),
    ]);
    const has = (id: string) =>
      [...el.querySelectorAll('tr.mat-mdc-row')].map(
        (r) => r.querySelector(`[data-testid="${id}"]`) !== null,
      );
    expect(has('group-edit')).toEqual([false, true, false]);
    expect(has('group-archive')).toEqual([false, false, true]);
  });

  it('empty list; error with Retry', async () => {
    backend.expectOne((r) => r.url === URL).flush(null, { status: 500, statusText: 'x' });
    await fixture.whenStable();
    expect(byId('groups-failed')).not.toBeNull();
    byId('retry')!.click();
    await list([]);
    expect(byId('groups-failed')).toBeNull();
    expect(byId('groups-empty')).not.toBeNull();
  });

  it('create and edit open the form; closing it always loads the list again', async () => {
    const web = group('web');
    await list([web]);
    byId('new-group')!.click();
    expect(open).toHaveBeenLastCalledWith(HostGroupDialog, expect.objectContaining({ data: null }));
    await list([web]);
    byId('group-edit')!.click();
    expect(open).toHaveBeenLastCalledWith(HostGroupDialog, expect.objectContaining({ data: web }));
    await list([web]);
  });

  it('the archive dialog says that it is final and that the name stays taken', async () => {
    await list([group('web')]);
    confirmWith(false);
    byId('group-archive')!.click();
    const [component, { data }] = open.mock.calls[0] as [unknown, { data: ConfirmDialogData }];
    expect(component).toBe(ConfirmDialog);
    expect(data.guardDoubleClick).toBe(true);
    for (const part of [
      '"web"',
      'cannot be undone',
      'The name stays taken forever',
      'cannot be submitted until it is removed',
      'Submitted versions keep it',
    ]) {
      expect(data.message).toContain(part);
    }
    backend.expectNone(`${URL}/id-web`); // not confirmed
  });

  it('archives and loads the list again', async () => {
    await list([group('web')]);
    confirmWith(true);
    byId('group-archive')!.click();
    await fixture.whenStable();
    expect(byId<HTMLButtonElement>('group-archive')!.disabled).toBe(true);
    backend.expectOne({ url: `${URL}/id-web`, method: 'DELETE' }).flush(null);
    await list([group('web', { isArchived: true, allowedActions: [] })]);
    expect(byId('group-archived')).not.toBeNull();
    expect(byId('groups-notice')).toBeNull();
  });

  it.each([
    [409, false],
    [403, false],
    [0, true],
    [500, true],
  ])('archive fails with %i: list again; "not known" = %s', async (status, unknown) => {
    await list([group('web')]);
    confirmWith(true);
    byId('group-archive')!.click();
    const request = backend.expectOne(`${URL}/id-web`);
    if (status) {
      request.flush(null, { status, statusText: 'x' });
    } else {
      request.error(new ProgressEvent('error'));
    }
    await list([group('web')]);
    expect(byId('groups-notice')?.textContent ?? '').toMatch(unknown ? /not known/ : /^$/);
    expect(byId<HTMLButtonElement>('group-archive')!.disabled).toBe(false);
  });
});
