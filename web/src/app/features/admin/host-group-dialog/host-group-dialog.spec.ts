import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
  TestRequest,
} from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { ApiConfiguration } from '../../../api/generated/api-configuration';
import { HostGroup } from '../../../api/generated/models/host-group';
import { HostGroupDialog } from './host-group-dialog';

const URL = 'http://localhost:5080/api/v1/host-groups';
const WEB: HostGroup = {
  id: 'g1',
  name: 'web',
  description: 'Web servers',
  isArchived: false,
  allowedActions: ['Update', 'Archive'],
};

describe('HostGroupDialog', () => {
  let backend: HttpTestingController;
  let fixture: ComponentFixture<HostGroupDialog>;
  let el: HTMLElement;
  let ref: { close: ReturnType<typeof vi.fn>; disableClose: boolean };

  async function render(group: HostGroup | null) {
    ref = { close: vi.fn(), disableClose: false };
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ApiConfiguration, useValue: { rootUrl: 'http://localhost:5080' } },
        { provide: MAT_DIALOG_DATA, useValue: group },
        { provide: MatDialogRef, useValue: ref },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(HostGroupDialog);
    el = fixture.nativeElement as HTMLElement;
    await fixture.whenStable();
  }
  afterEach(() => backend.verify());

  const byId = <T extends HTMLElement>(id: string) => el.querySelector<T>(`[data-testid="${id}"]`);
  const text = (id: string) => byId(id)?.textContent?.replace(/\s+/g, ' ').trim() ?? null;
  async function type(id: string, value: string) {
    const input = byId<HTMLInputElement>(id)!;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    await fixture.whenStable();
  }
  async function save() {
    byId('hg-save')!.click();
    await fixture.whenStable();
  }
  async function fail(request: TestRequest, status: number, code?: string, extra = {}) {
    if (status === 0) {
      request.error(new ProgressEvent('error'), { status: 0, statusText: '' });
    } else {
      request.flush(code ? { status, code, title: 'x', traceId: 't', ...extra } : null, {
        status,
        statusText: 'x',
      });
    }
    await fixture.whenStable();
  }

  describe('create', () => {
    beforeEach(() => render(null));

    it('says that the name is final and stays taken', () => {
      expect(text('hg-name-hint')).toBe(
        'Cannot be changed later. The name stays taken even after the group is archived.',
      );
    });

    it('sends name and description and closes with the group', async () => {
      await type('hg-name', 'backup_1');
      await type('hg-description', 'Backup servers');
      await save();
      const request = backend.expectOne({ url: URL, method: 'POST' });
      expect(request.request.body).toEqual({ name: 'backup_1', description: 'Backup servers' });
      request.flush(WEB);
      expect(ref.close).toHaveBeenCalledExactlyOnceWith(WEB);
    });

    it('a blank description is sent as null', async () => {
      await type('hg-name', 'web');
      await type('hg-description', '  ');
      await save();
      const request = backend.expectOne(URL);
      expect(request.request.body).toEqual({ name: 'web', description: null });
      request.flush(WEB);
    });

    it.each([
      ['', 'Name is required.'],
      ['Web', 'Start with a lowercase letter'],
      ['1web', 'Start with a lowercase letter'],
      ['web-1', 'Start with a lowercase letter'],
      [' web', 'Start with a lowercase letter'],
      ['a'.repeat(64), 'at most 63 characters'],
      ['all', 'reserved by Ansible'],
      ['ungrouped', 'reserved by Ansible'],
      ['localhost', 'reserved by Ansible'],
    ])('name %j: error, no request', async (name, message) => {
      await type('hg-name', name);
      await save();
      expect(text('hg-name-error')).toContain(message);
      backend.expectNone(URL);
    });

    it('accepts a name of 63 characters', async () => {
      await type('hg-name', 'a'.repeat(63));
      await save();
      backend.expectOne(URL).flush(WEB);
    });

    it('description: 500 code points at most, like the contract', async () => {
      await type('hg-name', 'web');
      await type('hg-description', '😀'.repeat(501));
      await save();
      expect(text('hg-description-error')).toBe('Use at most 500 characters.');
      backend.expectNone(URL);
      await type('hg-description', '😀'.repeat(500));
      await save();
      const request = backend.expectOne(URL);
      expect(request.request.body).toEqual({ name: 'web', description: '😀'.repeat(500) });
      request.flush(WEB);
    });

    it('one request for two clicks; the dialog cannot be closed while it runs', async () => {
      await type('hg-name', 'web');
      byId('hg-save')!.click();
      byId('hg-save')!.click();
      await fixture.whenStable();
      expect(ref.disableClose).toBe(true);
      expect(byId<HTMLButtonElement>('hg-cancel')!.disabled).toBe(true);
      await fail(backend.expectOne(URL), 500);
      expect(ref.disableClose).toBe(false);
      expect(byId<HTMLButtonElement>('hg-cancel')!.disabled).toBe(false);
    });

    it('409 host_group_name_taken: at the name, also for archived groups; typing removes it', async () => {
      await type('hg-name', 'web');
      await save();
      await fail(backend.expectOne(URL), 409, 'host_group_name_taken', {
        detail: "A host group named 'web' already exists.",
      });
      expect(text('hg-name-error')).toBe(
        "A host group named 'web' already exists. Archived groups keep their names too.",
      );
      expect(ref.close).not.toHaveBeenCalled();
      await type('hg-name', 'web2');
      expect(byId('hg-name-error')).toBeNull();
    });

    it('400: at the fields, the rest in the dialog', async () => {
      await type('hg-name', 'web');
      await save();
      await fail(backend.expectOne(URL), 400, 'validation_failed', {
        errors: { name: ['Bad name.'], description: ['Bad text.'], '': ['Bad body.'] },
      });
      expect(text('hg-name-error')).toBe('Bad name.');
      expect(text('hg-description-error')).toBe('Bad text.');
      expect(text('hg-message')).toBe('Bad body.');
    });

    it.each([0, 500, 503])(
      '%i: the result is not known; a later 409 can be the own group',
      async (s) => {
        await type('hg-name', 'web');
        await save();
        await fail(backend.expectOne(URL), s);
        expect(text('hg-message')).toContain('It is not known whether the group was created.');
        expect(text('hg-message')).not.toMatch(/not created/);
        expect(byId<HTMLInputElement>('hg-name')!.value).toBe('web');
        expect(ref.close).not.toHaveBeenCalled();
        await save();
        await fail(backend.expectOne(URL), 409, 'host_group_name_taken', { detail: 'Taken.' });
        expect(text('hg-name-error')).toContain('It can be the group from your earlier attempt.');
        expect(byId('hg-message')).toBeNull();
      },
    );

    it.each([401, 403, 413])('%i: not created, the text stays', async (status) => {
      await type('hg-name', 'web');
      await save();
      await fail(backend.expectOne(URL), status, 'forbidden');
      expect(text('hg-message')).toBe('The host group was not created.');
      expect(ref.close).not.toHaveBeenCalled();
    });
  });

  describe('edit', () => {
    beforeEach(() => render(WEB));

    it('the name is text only; only the description is sent', async () => {
      expect(text('hg-fixed-name')).toContain('web');
      expect(byId('hg-name')).toBeNull();
      expect(byId<HTMLTextAreaElement>('hg-description')!.value).toBe('Web servers');
      await type('hg-description', 'New');
      await save();
      const request = backend.expectOne({ url: `${URL}/g1`, method: 'PUT' });
      expect(request.request.body).toEqual({ description: 'New' });
      request.flush({ ...WEB, description: 'New' });
      expect(ref.close).toHaveBeenCalledExactlyOnceWith({ ...WEB, description: 'New' });
    });

    it.each([403, 404, 409])('%i: closes, the page loads the list again', async (status) => {
      await save();
      await fail(backend.expectOne(`${URL}/g1`), status, 'host_group_archived');
      expect(ref.close).toHaveBeenCalledExactlyOnceWith();
    });

    it('unknown result: stays open with the text and can be saved again', async () => {
      await type('hg-description', 'New');
      await save();
      await fail(backend.expectOne(`${URL}/g1`), 0);
      expect(text('hg-message')).toBe(
        'It is not known whether the description was saved. You can save it again.',
      );
      expect(byId<HTMLTextAreaElement>('hg-description')!.value).toBe('New');
      await save();
      backend.expectOne(`${URL}/g1`).flush(WEB);
    });
  });
});
