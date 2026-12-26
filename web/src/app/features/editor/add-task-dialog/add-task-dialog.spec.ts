import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialogRef } from '@angular/material/dialog';
import { ApiConfiguration } from '../../../api/generated/api-configuration';
import { ModuleSummary } from '../../../api/generated/models/module-summary';
import { SKIP_NOT_FOUND_PAGE } from '../../../core/http/error.interceptor';
import { AddTaskDialog } from './add-task-dialog';

const URL = 'http://localhost:5080/api/v1/modules';
const MODULES: ModuleSummary[] = [
  { fqcn: 'ansible.builtin.apt', shortDescription: 'Manages apt-packages', isEnabled: true },
  { fqcn: 'ansible.builtin.copy', shortDescription: 'Copy files to V(remote)', isEnabled: true },
  {
    fqcn: 'ansible.builtin.debug',
    shortDescription: 'Print <img src=x onerror=alert(1)>',
    isEnabled: true,
  },
];

describe('AddTaskDialog', () => {
  let backend: HttpTestingController;
  let fixture: ComponentFixture<AddTaskDialog>;
  let el: HTMLElement;
  const close = vi.fn();

  beforeEach(() => {
    close.mockClear();
    TestBed.configureTestingModule({
      imports: [AddTaskDialog],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ApiConfiguration, useValue: { rootUrl: 'http://localhost:5080' } },
        { provide: MatDialogRef, useValue: { close } },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(AddTaskDialog);
    fixture.detectChanges();
    el = fixture.nativeElement as HTMLElement;
  });

  afterEach(() => {
    backend.verify();
  });

  const byId = <T extends HTMLElement>(id: string) =>
    el.querySelector<T>(`[data-testid="${id}"]`) as T;
  const options = () => [...el.querySelectorAll<HTMLElement>('[data-testid="module-option"]')];

  function flush() {
    const req = backend.expectOne((r) => r.url === URL);
    // Enabled modules only: never asks for the disabled ones.
    expect(req.request.params.keys()).toEqual([]);
    expect(req.request.context.get(SKIP_NOT_FOUND_PAGE)).toBe(true);
    req.flush(MODULES);
    fixture.detectChanges();
  }

  function type(id: string, value: string) {
    const input = byId<HTMLInputElement>(id);
    input.value = value;
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
  }

  function submit() {
    byId<HTMLButtonElement>('add-task-confirm').click();
    fixture.detectChanges();
  }

  it('searches by FQCN and description, ignoring case', () => {
    flush();
    expect(options()).toHaveLength(3);

    type('module-search', 'COPY');
    expect(options().map((o) => o.querySelector('code')?.textContent)).toEqual([
      'ansible.builtin.copy',
    ]);
    type('module-search', 'manages');
    expect(options().map((o) => o.querySelector('code')?.textContent)).toEqual([
      'ansible.builtin.apt',
    ]);
    type('module-search', 'nothing like this');
    expect(byId('no-modules')).not.toBeNull();
  });

  it('renders the markup of shortDescription and shows HTML as text', () => {
    flush();
    const description = options()[1].querySelector('.description');
    expect(description?.textContent?.trim()).toBe('Copy files to remote');
    expect(description?.querySelector('code')?.textContent).toBe('remote');
    expect(options()[2].textContent).toContain('<img src=x onerror=alert(1)>');
    expect(el.querySelector('img')).toBeNull();
  });

  it('returns the module and the name, also when the search hides the chosen module', () => {
    flush();
    options()[1].querySelector('input')?.click();
    type('module-search', 'apt');
    expect(byId('selected-module').textContent).toContain('ansible.builtin.copy');
    type('new-task-name', 'Upload config');
    submit();
    expect(close).toHaveBeenCalledExactlyOnceWith({
      moduleFqcn: 'ansible.builtin.copy',
      name: 'Upload config',
    });
  });

  it('needs a module and a valid name', () => {
    flush();
    submit();
    expect(close).not.toHaveBeenCalled();
    expect(byId('module-error')).not.toBeNull();
    expect(el.textContent).toContain('Name is required.');
  });

  it('offers Retry when the modules cannot be loaded', () => {
    backend
      .expectOne((r) => r.url === URL)
      .flush(null, { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();
    expect(byId('modules-failed')).not.toBeNull();

    byId<HTMLButtonElement>('modules-retry').click();
    fixture.detectChanges();
    flush();
    expect(options()).toHaveLength(3);
  });
});
