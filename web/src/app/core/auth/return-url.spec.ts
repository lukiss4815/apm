import {
  DEFAULT_RETURN_URL,
  MAX_RETURN_URL_LENGTH,
  safeReturnUrl,
  saveReturnUrl,
  takeReturnUrl,
} from './return-url';

const ORIGIN = 'http://localhost:4200';

describe('safeReturnUrl', () => {
  it.each(['/admin/audit', '/playbooks?page=2&search=nginx', '/versions/1/edit#task-3', '/'])(
    'keeps the in-app path %s',
    (url) => {
      expect(safeReturnUrl(url, ORIGIN)).toBe(url);
    },
  );

  it.each([
    'https://evil.example',
    'https://evil.example/playbooks',
    '//evil.example',
    '//evil.example/playbooks',
    '/\\evil.example',
    '/\\/evil.example',
    'javascript:alert(1)',
    'JaVaScRiPt:alert(1)',
    'data:text/html,x',
    'http://localhost:4200/playbooks', // absolute, even same origin: not a relative path
    'playbooks', // not starting with "/"
    '',
    '/\t/evil.example', // browsers strip tabs/newlines → "//evil.example"
    '/\n/evil.example',
    '/ /evil.example',
    '/x\u0000',
    `/${'a'.repeat(MAX_RETURN_URL_LENGTH)}`,
  ])('falls back to /playbooks for %j', (url) => {
    expect(safeReturnUrl(url, ORIGIN)).toBe(DEFAULT_RETURN_URL);
  });

  it.each([null, undefined, 42, {}])('falls back to /playbooks for non-string %j', (value) => {
    expect(safeReturnUrl(value, ORIGIN)).toBe(DEFAULT_RETURN_URL);
  });

  it('accepts the maximum length', () => {
    const url = `/${'a'.repeat(MAX_RETURN_URL_LENGTH - 1)}`;
    expect(safeReturnUrl(url, ORIGIN)).toBe(url);
  });
});

describe('saveReturnUrl / takeReturnUrl', () => {
  beforeEach(() => sessionStorage.clear());

  it('returns the saved URL once', () => {
    saveReturnUrl('/admin/audit', sessionStorage);
    expect(takeReturnUrl(sessionStorage, ORIGIN)).toBe('/admin/audit');
    expect(takeReturnUrl(sessionStorage, ORIGIN)).toBeNull();
  });

  it('validates what it reads (storage is writable by page scripts)', () => {
    saveReturnUrl('//evil.example', sessionStorage);
    expect(takeReturnUrl(sessionStorage, ORIGIN)).toBe(DEFAULT_RETURN_URL);
  });

  it('returns null when nothing was saved', () => {
    expect(takeReturnUrl(sessionStorage, ORIGIN)).toBeNull();
  });
});
