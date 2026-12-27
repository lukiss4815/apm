import { ParamMap, Params } from '@angular/router';

/** Contract limit of `pageSize` (api.md §7). */
export const PAGE_SIZE_MAX = 100;
/** The API reads `page` as a 32-bit integer; a larger value is a 400 (api.md §7). */
export const PAGE_MAX = 2147483647;

export interface Paging {
  page: number;
  pageSize: number;
}

export const DEFAULT_PAGING: Paging = { page: 1, pageSize: 20 };

/** URL → page and page size. Values the API would reject fall back to the defaults. */
export function parsePaging(params: ParamMap): Paging {
  return {
    page: intInRange(params.get('page'), 1, PAGE_MAX) ?? DEFAULT_PAGING.page,
    pageSize: intInRange(params.get('pageSize'), 1, PAGE_SIZE_MAX) ?? DEFAULT_PAGING.pageSize,
  };
}

/** State after a paginator event; another page size starts again at page 1. */
export function nextPaging(
  current: Paging,
  event: { pageIndex: number; pageSize: number },
): Paging {
  return {
    page: event.pageSize !== current.pageSize ? 1 : event.pageIndex + 1,
    pageSize: event.pageSize,
  };
}

/**
 * The page to show instead of an empty page behind the last one (e.g. an old bookmark after the list
 * shrank); `null` when the page is fine or the whole list is empty.
 */
export function lastPageInstead(
  result: Paging & { items: readonly unknown[]; totalCount: number },
): number | null {
  if (result.items.length > 0 || result.totalCount === 0 || result.page <= 1) {
    return null;
  }
  const lastPage = Math.max(1, Math.ceil(result.totalCount / result.pageSize));
  return lastPage < result.page ? lastPage : null;
}

/**
 * State change → query parameters for `router.navigate(..., {queryParamsHandling: 'merge'})`.
 * Default values become `null`, which removes them from the URL.
 */
export function changedQueryParams<T extends object>(patch: Partial<T>, defaults: T): Params {
  const params: Params = {};
  for (const key of Object.keys(patch) as (keyof T & string)[]) {
    const value = patch[key];
    params[key] = value === defaults[key] || value === '' ? null : value;
  }
  return params;
}

function intInRange(value: string | null, min: number, max: number): number | null {
  if (value === null || !/^\d+$/.test(value)) {
    return null;
  }
  const n = Number(value);
  return n >= min && n <= max ? n : null;
}
