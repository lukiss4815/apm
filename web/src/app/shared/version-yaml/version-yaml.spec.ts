import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { ApiConfiguration } from '../../api/generated/api-configuration';
import { SKIP_NOT_FOUND_PAGE } from '../../core/http/error.interceptor';
import { NotificationService } from '../../core/http/notification.service';
import { fileNameFromContentDisposition, VersionYamlService } from './version-yaml';

describe('fileNameFromContentDisposition', () => {
  it.each([
    ['attachment; filename="install-nginx-v2.yml"', 'install-nginx-v2.yml'],
    ['attachment; filename=install-nginx-v2.yml', 'install-nginx-v2.yml'],
    [
      'attachment; filename="x.yml"; filename*=UTF-8\'\'install%20nginx-v2.yml',
      'install nginx-v2.yml',
    ],
    ['attachment; filename="../../etc/passwd"', 'passwd'],
    ['attachment; filename="a\\\\b.yml"', 'b.yml'],
  ])('%s → %s', (header, expected) => {
    expect(fileNameFromContentDisposition(header, 2)).toBe(expected);
  });

  it.each([
    null,
    undefined,
    '',
    'attachment',
    'attachment; filename=""',
    'attachment; filename=".."',
  ])('falls back to playbook-v<n>.yml for %s', (header) => {
    expect(fileNameFromContentDisposition(header, 7)).toBe('playbook-v7.yml');
  });
});

describe('VersionYamlService.fetch', () => {
  it('returns the Blob and the file name, opting out of the not-found page', async () => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ApiConfiguration, useValue: { rootUrl: 'http://api' } },
        { provide: NotificationService, useValue: { error: vi.fn() } },
      ],
    });
    const pending = firstValueFrom(TestBed.inject(VersionYamlService).fetch('v1', 3));
    const req = TestBed.inject(HttpTestingController).expectOne(
      'http://api/api/v1/versions/v1/yaml',
    );
    expect(req.request.responseType).toBe('blob');
    expect(req.request.context.get(SKIP_NOT_FOUND_PAGE)).toBe(true);
    req.flush(new Blob(['- hosts: web\n']), {
      headers: { 'Content-Disposition': 'attachment; filename="install-nginx-v3.yml"' },
    });

    const file = await pending;
    expect(file.fileName).toBe('install-nginx-v3.yml');
    expect(await file.blob.text()).toBe('- hosts: web\n');
  });
});
