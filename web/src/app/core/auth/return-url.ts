/** Where the user lands after login when no (valid) deep link was saved. */
export const DEFAULT_RETURN_URL = '/playbooks';

/** Longest in-app URL we restore after login. */
export const MAX_RETURN_URL_LENGTH = 2000;

const STORAGE_KEY = 'apm.returnUrl';

/**
 * Accepts only a same-app relative path ("/admin/audit?x=1#y"); anything else → `DEFAULT_RETURN_URL`.
 * Rejected: not starting with "/", "//" and "/\" (protocol-relative – browsers treat "\" like "/"),
 * a scheme ("https:", "javascript:"), control characters/whitespace (browsers strip tabs and
 * newlines, so "/\t/evil" would become "//evil"), and anything longer than `MAX_RETURN_URL_LENGTH`.
 * As a last check the value must resolve to the app's own origin.
 */
export function safeReturnUrl(value: unknown, origin: string): string {
  if (
    typeof value !== 'string' ||
    value.length > MAX_RETURN_URL_LENGTH ||
    !value.startsWith('/') ||
    value.startsWith('//') ||
    value.startsWith('/\\') ||
    hasControlOrSpace(value)
  ) {
    return DEFAULT_RETURN_URL;
  }
  try {
    const url = new URL(value, origin);
    if (url.origin !== origin) {
      return DEFAULT_RETURN_URL;
    }
    return `${url.pathname}${url.search}${url.hash}`;
  } catch {
    return DEFAULT_RETURN_URL;
  }
}

function hasControlOrSpace(value: string): boolean {
  return (
    /\s/.test(value) ||
    [...value].some((c) => {
      const code = c.charCodeAt(0);
      return code < 0x20 || code === 0x7f;
    })
  );
}

/** Saves the in-app URL to return to after the login redirect (sessionStorage, this tab only). */
export function saveReturnUrl(url: string, storage: Storage): void {
  storage.setItem(STORAGE_KEY, url);
}

/** Reads and removes the saved URL; validated with `safeReturnUrl`, null if nothing was saved. */
export function takeReturnUrl(storage: Storage, origin: string): string | null {
  const value = storage.getItem(STORAGE_KEY);
  if (value === null) {
    return null;
  }
  storage.removeItem(STORAGE_KEY);
  return safeReturnUrl(value, origin);
}
