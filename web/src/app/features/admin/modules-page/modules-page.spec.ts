import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { ApiConfiguration } from '../../../api/generated/api-configuration';
import { ModuleSummary } from '../../../api/generated/models/module-summary';
import { NotificationService } from '../../../core/http/notification.service';
import { ConfirmDialogData } from '../../../shared/confirm-dialog/confirm-dialog';
import { ModulesPage } from './modules-page';

const URL = 'http://localhost:5080/api/v1/modules';
const COPY: ModuleSummary = {
  fqcn: 'ansible.builtin.copy',
  shortDescription: 'Copy I(files)',
  isEnabled: true,
};
const DEBUG: ModuleSummary = {
  fqcn: 'ansible.builtin.debug',
  shortDescription: 'Print <b>x</b>',
  isEnabled: false,
};

describe('ModulesPage', () => {
  let backend: HttpTestingController;
  let fixture: ComponentFixture<ModulesPage>;
  let el: HTMLElement;
  let open: ReturnType<typeof vi.fn>;
  const info = vi.fn();
  const error = vi.fn();

  async function visit() {
    fixture = TestBed.createComponent(ModulesPage);
    el = fixture.nativeElement as HTMLElement;
    await fixture.whenStable();
  }

  beforeEach(async () => {
    info.mockClear();
    error.mockClear();
    open = vi.fn(() => ({ afterClosed: () => of(true) }));
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ApiConfiguration, useValue: { rootUrl: 'http://localhost:5080' } },
        { provide: MatDialog, useValue: { open } },
        { provide: NotificationService, useValue: { info, error } },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
    await visit();
  });
  afterEach(() => backend.verify());

  const byId = <T extends HTMLElement>(id: string) => el.querySelector<T>(`[data-testid="${id}"]`);
  const text = (id: string) => byId(id)?.textContent?.replace(/\s+/g, ' ').trim() ?? null;
  const toggles = () => [
    ...el.querySelectorAll<HTMLButtonElement>('[data-testid="module-toggle"]'),
  ];
  const list = async (modules: ModuleSummary[]) => {
    const request = backend.expectOne((r) => r.url === URL);
    expect(request.request.params.get('includeDisabled')).toBe('true');
    request.flush(modules);
    await fixture.whenStable();
  };
  const click = async (button: HTMLElement | null) => {
    button!.click();
    await fixture.whenStable();
  };
  const answerImport = async () => {
    backend.expectOne(`${URL}/import`).flush({ imported: 21, ansibleCore: '2.22.0' });
    await fixture.whenStable();
  };
  const unloadPrevented = () => {
    const event = new Event('beforeunload', { cancelable: true });
    window.dispatchEvent(event);
    return event.defaultPrevented;
  };

  it('shows disabled modules too; the button follows isEnabled; markup without HTML', async () => {
    await list([COPY, DEBUG]);
    expect(toggles().map((b) => b.textContent?.trim())).toEqual(['Disable', 'Enable']);
    expect(el.querySelectorAll('[data-testid="module-disabled"]')).toHaveLength(1);
    expect(el.querySelector('td em')?.textContent).toBe('files');
    expect(el.querySelector('td b')).toBeNull();
    expect(el.textContent).toContain('Print <b>x</b>');
  });

  it('disabling asks first and says what happens to drafts and submitted versions', async () => {
    open.mockReturnValue({ afterClosed: () => of(false) });
    await list([COPY]);
    await click(toggles()[0]);
    const { data } = open.mock.calls[0][1] as { data: ConfirmDialogData };
    for (const part of [
      'ansible.builtin.copy',
      'can no longer be saved, validated or submitted',
      'even if they already passed validation',
      'Submitted and approved versions are not affected',
    ]) {
      expect(data.message).toContain(part);
    }
    backend.expectNone(`${URL}/${COPY.fqcn}`);
  });

  it('disables after the confirmation and loads the list again', async () => {
    await list([COPY]);
    await click(toggles()[0]);
    expect(toggles()[0].disabled).toBe(true);
    expect(byId<HTMLButtonElement>('import')!.disabled).toBe(true);
    const request = backend.expectOne({ url: `${URL}/${COPY.fqcn}`, method: 'PATCH' });
    expect(request.request.body).toEqual({ isEnabled: false });
    request.flush({ ...COPY, isEnabled: false });
    await list([{ ...COPY, isEnabled: false }]);
    expect(toggles()[0].textContent?.trim()).toBe('Enable');
    expect(toggles()[0].disabled).toBe(false);
  });

  it('enables without a question', async () => {
    await list([DEBUG]);
    await click(toggles()[0]);
    expect(open).not.toHaveBeenCalled();
    const request = backend.expectOne(`${URL}/${DEBUG.fqcn}`);
    expect(request.request.body).toEqual({ isEnabled: true });
    request.flush({ ...DEBUG, isEnabled: true });
    await list([{ ...DEBUG, isEnabled: true }]);
  });

  it.each([
    [403, null],
    [500, 'It is not known whether ansible.builtin.debug was enabled. The list was loaded again.'],
  ])('a change fails with %i: the list shows the state', async (status, notice) => {
    await list([DEBUG]);
    await click(toggles()[0]);
    backend.expectOne(`${URL}/${DEBUG.fqcn}`).flush(null, { status, statusText: 'x' });
    await list([DEBUG]);
    expect(text('modules-notice')).toBe(notice);
    expect(toggles()[0].textContent?.trim()).toBe('Enable');
  });

  it('import: one request for a double click, everything blocked, result, list again', async () => {
    await list([COPY]);
    byId('import')!.click();
    byId('import')!.click();
    await fixture.whenStable();
    expect(byId<HTMLButtonElement>('import')!.disabled).toBe(true);
    expect(toggles()[0].disabled).toBe(true);
    expect(byId('import-running')).not.toBeNull();
    expect(unloadPrevented()).toBe(true);
    await answerImport();
    await list([COPY, DEBUG]);
    expect(text('import-outcome')).toBe('Imported 21 modules (ansible-core 2.22.0).');
    expect(byId('import-running')).toBeNull();
    expect(byId<HTMLButtonElement>('import')!.disabled).toBe(false);
    expect(unloadPrevented()).toBe(false);
    expect(info).not.toHaveBeenCalled();
  });

  it('import with an unknown result: link to the audit log, list again', async () => {
    await list([COPY]);
    await click(byId('import'));
    backend.expectOne(`${URL}/import`).error(new ProgressEvent('error'));
    await list([COPY]);
    expect(text('import-outcome')).toContain('It is not known whether the import finished.');
    expect(byId('import-audit')?.getAttribute('href')).toBe('/admin/audit?action=module.imported');
    expect(error).not.toHaveBeenCalled();
  });

  it('import with a definite failure: no link', async () => {
    await list([COPY]);
    await click(byId('import'));
    backend.expectOne(`${URL}/import`).flush(
      {
        status: 409,
        code: 'module_import_failed',
        detail: 'Bad file.',
        title: 'x',
        traceId: 't',
      },
      { status: 409, statusText: 'x' },
    );
    await list([COPY]);
    expect(text('import-outcome')).toContain('Nothing was changed. Bad file.');
    expect(byId('import-audit')).toBeNull();
  });

  it('leaving during the import: not cancelled, still blocked after coming back', async () => {
    await list([COPY]);
    await click(byId('import'));
    fixture.destroy();
    await visit();
    await list([COPY]);
    expect(byId<HTMLButtonElement>('import')!.disabled).toBe(true);
    expect(toggles()[0].disabled).toBe(true);
    await answerImport();
    await list([COPY]);
    expect(text('import-outcome')).toContain('Imported 21 modules');
    expect(info).not.toHaveBeenCalled();
  });

  it('a result that came while away: snackbar, on the page after coming back, then gone', async () => {
    await list([COPY]);
    await click(byId('import'));
    fixture.destroy();
    await answerImport();
    expect(info).toHaveBeenCalledTimes(1);
    await visit();
    await list([COPY]);
    expect(text('import-outcome')).toContain('Imported 21 modules');
    fixture.destroy();
    await visit();
    await list([COPY]);
    expect(byId('import-outcome')).toBeNull();
  });

  it('empty catalog; error with Retry', async () => {
    backend.expectOne((r) => r.url === URL).flush(null, { status: 500, statusText: 'x' });
    await fixture.whenStable();
    expect(byId('modules-failed')).not.toBeNull();
    await click(byId('retry'));
    await list([]);
    expect(byId('modules-empty')).not.toBeNull();
  });
});
