import { ParamMap, Params } from '@angular/router';
import { ListPlaybooks$Params } from '../../../api/generated/fn/playbooks/list-playbooks';
import { VersionStatus } from '../../../api/generated/models/version-status';
import {
  changedQueryParams,
  DEFAULT_PAGING,
  Paging,
  parsePaging,
} from '../../../shared/paging/paging';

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
/** Contract limit (openapi.yaml `listPlaybooks`, api.md §7). */
export const SEARCH_MAX_LENGTH = 100;

/** State of the playbook list; kept only in the URL query parameters. */
export interface ListQuery extends Paging {
  search: string;
  status: VersionStatus | null;
  includeArchived: boolean;
  sort: PlaybookSort;
}

export const DEFAULT_QUERY: ListQuery = {
  search: '',
  status: null,
  includeArchived: false,
  sort: 'updatedAt_desc',
  ...DEFAULT_PAGING,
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
    ...parsePaging(params),
  };
}

/** State change → query parameters; default values are removed from the URL. */
export function toQueryParams(patch: Partial<ListQuery>): Params {
  return changedQueryParams(patch, DEFAULT_QUERY);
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
