import { ParamMap, Params } from '@angular/router';
import { ListPlaybooks$Params } from '../../../api/generated/fn/playbooks/list-playbooks';
import { VersionStatus } from '../../../api/generated/models/version-status';

export type PlaybookSort = NonNullable<ListPlaybooks$Params['sort']>;

export const VERSION_STATUSES: readonly VersionStatus[] = [
  'Draft',
  'InReview',
  'Approved',
  'Rejected',
];
export const SORTS: readonly PlaybookSort[] = [
  'updatedAt_desc',
  'updatedAt_asc',
  'name_asc',
  'name_desc',
];
/** Contract limits (openapi.yaml `listPlaybooks`, api.md §7). */
export const SEARCH_MAX_LENGTH = 100;
export const PAGE_SIZE_MAX = 100;

/** State of the playbook list; kept only in the URL query parameters. */
export interface ListQuery {
  search: string;
  status: VersionStatus | null;
  includeArchived: boolean;
  sort: PlaybookSort;
  page: number;
  pageSize: number;
}

export const DEFAULT_QUERY: ListQuery = {
  search: '',
  status: null,
  includeArchived: false,
  sort: 'updatedAt_desc',
  page: 1,
  pageSize: 20,
};

/** URL → state. Values outside the contract fall back to the defaults. */
export function parseListQuery(params: ParamMap): ListQuery {
  const search = params.get('search') ?? '';
  const status = params.get('status');
  const sort = params.get('sort');
  return {
    search: search.length <= SEARCH_MAX_LENGTH ? search : DEFAULT_QUERY.search,
    status: VERSION_STATUSES.includes(status as VersionStatus) ? (status as VersionStatus) : null,
    includeArchived: params.get('includeArchived') === 'true',
    sort: SORTS.includes(sort as PlaybookSort) ? (sort as PlaybookSort) : DEFAULT_QUERY.sort,
    page: intInRange(params.get('page'), 1, Number.MAX_SAFE_INTEGER) ?? DEFAULT_QUERY.page,
    pageSize: intInRange(params.get('pageSize'), 1, PAGE_SIZE_MAX) ?? DEFAULT_QUERY.pageSize,
  };
}

/**
 * State change → query parameters for `router.navigate(..., {queryParamsHandling: 'merge'})`.
 * Default values become `null`, which removes them from the URL.
 */
export function toQueryParams(patch: Partial<ListQuery>): Params {
  const params: Params = {};
  for (const key of Object.keys(patch) as (keyof ListQuery)[]) {
    const value = patch[key];
    params[key] = value === DEFAULT_QUERY[key] || value === '' ? null : value;
  }
  return params;
}

/** State → `listPlaybooks` parameters (defaults left to the API, except paging). */
export function toApiParams(query: ListQuery): ListPlaybooks$Params {
  return {
    search: query.search.trim() || undefined,
    status: query.status ?? undefined,
    includeArchived: query.includeArchived || undefined,
    sort: query.sort,
    page: query.page,
    pageSize: query.pageSize,
  };
}

function intInRange(value: string | null, min: number, max: number): number | null {
  if (value === null || !/^\d+$/.test(value)) {
    return null;
  }
  const n = Number(value);
  return n >= min && n <= max ? n : null;
}
