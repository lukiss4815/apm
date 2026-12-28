import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Type } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { FormGroup } from '@angular/forms';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { ApiConfiguration } from '../../api/generated/api-configuration';
import { EditPlaybookDialog } from './edit-playbook-dialog/edit-playbook-dialog';
import { NewPlaybookDialog } from './new-playbook-dialog/new-playbook-dialog';

const ROOT = 'http://localhost:5080';
const API = `${ROOT}/api/v1`;

/** The text limits count code points; a `maxlength` attribute would cut and check UTF-16 units. */
describe.each<{ title: string; dialog: Type<unknown>; prefix: string; submit: string }>([
  { title: 'NewPlaybookDialog', dialog: NewPlaybookDialog, prefix: 'np', submit: 'np-create' },
  { title: 'EditPlaybookDialog', dialog: EditPlaybookDialog, prefix: 'ep', submit: 'ep-save' },
])('$title: text limits', ({ dialog, prefix, submit }) => {
  let backend: HttpTestingController;
  let fixture: ComponentFixture<unknown>;
  let el: HTMLElement;

  beforeEach(async () => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ApiConfiguration, useValue: { rootUrl: ROOT } },
        { provide: MAT_DIALOG_DATA, useValue: { id: 'p1', name: 'Old', description: null } },
        { provide: MatDialogRef, useValue: { close: vi.fn() } },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(dialog);
    el = fixture.nativeElement as HTMLElement;
    fixture.detectChanges();
    if (dialog === NewPlaybookDialog) {
      backend.expectOne((r) => r.url === `${API}/host-groups`).flush([]);
      const { form } = fixture.componentInstance as unknown as { form: FormGroup };
      form.patchValue({ targetGroupIds: ['g1'] });
    }
    await fixture.whenStable();
  });
  afterEach(() => backend.verify());

  const byId = <T extends HTMLElement>(id: string) =>
    el.querySelector<T>(`[data-testid="${prefix}-${id}"]`)!;
  async function type(id: string, value: string) {
    const input = byId<HTMLInputElement>(id);
    input.value = value;
    input.dispatchEvent(new Event('input'));
    await fixture.whenStable();
  }
  async function save() {
    el.querySelector<HTMLElement>(`[data-testid="${submit}"]`)!.click();
    await fixture.whenStable();
  }
  const errors = () => [...el.querySelectorAll('mat-error')].map((e) => e.textContent?.trim());

  it('accepts 200 and 2000 emoji and sends them unchanged', async () => {
    const [name, description] = ['😀'.repeat(200), '😀'.repeat(2000)];
    await type('name', name);
    await type('description', description);
    await save();
    expect(errors()).toEqual([]);
    const request = backend.expectOne((r) => r.url.startsWith(`${API}/playbooks`));
    expect(request.request.body).toMatchObject({ name, description });
    request.flush({});
  });

  it('accepts a name of 200 characters pasted with spaces around it and sends it trimmed', async () => {
    await type('name', ` ${'a'.repeat(200)} `);
    await save();
    expect(errors()).toEqual([]);
    const request = backend.expectOne((r) => r.url.startsWith(`${API}/playbooks`));
    expect(request.request.body).toMatchObject({ name: 'a'.repeat(200) });
    request.flush({});
  });

  it('refuses one more with a message and without a request', async () => {
    await type('name', '😀'.repeat(201));
    await type('description', '😀'.repeat(2001));
    await save();
    expect(errors()).toEqual(['Use at most 200 characters.', 'Use at most 2000 characters.']);
  });

  it('has no maxlength attribute, so the browser does not cut pasted text', () => {
    expect(byId('name').hasAttribute('maxlength')).toBe(false);
    expect(byId('description').hasAttribute('maxlength')).toBe(false);
  });
});
