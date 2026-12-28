import { ParamMap, Params } from '@angular/router';
import { ListAuditEvents$Params } from '../../../api/generated/fn/audit/list-audit-events';
import { AuditAction } from '../../../api/generated/models/audit-action';
import { AUDIT_ACTION } from '../../../api/generated/models/audit-action-array';
import { AuditEvent } from '../../../api/generated/models/audit-event';
import {
  changedQueryParams,
  DEFAULT_PAGING,
  Paging,
  parsePaging,
} from '../../../shared/paging/paging';

export const AUDIT_ACTIONS: readonly AuditAction[] = AUDIT_ACTION;

/** State of the audit log; kept only in the URL query parameters. */
export interface AuditQuery extends Paging {
  playbookId: string | null;
  versionId: string | null;
  actorId: string | null;
  action: AuditAction | null;
  /** UTC instants with `Z`; `from` is inclusive, `to` exclusive (api.md §7). */
  from: string | null;
  to: string | null;
}

export const DEFAULT_AUDIT_QUERY: AuditQuery = {
  playbookId: null,
  versionId: null,
  actorId: null,
  action: null,
  from: null,
  to: null,
  ...DEFAULT_PAGING,
};

const UUID = /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;
/** RFC 3339 with `Z` or an offset, like the API. */
const INSTANT = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d{1,7})?(Z|[+-]\d{2}:\d{2})$/;

/** URL → state. Values outside the contract are ignored. */
export function parseAuditQuery(params: ParamMap): AuditQuery {
  const action = params.get('action') as AuditAction;
  return {
    playbookId: uuid(params.get('playbookId')),
    versionId: uuid(params.get('versionId')),
    actorId: uuid(params.get('actorId')),
    action: AUDIT_ACTIONS.includes(action) ? action : null,
    from: instant(params.get('from')),
    to: instant(params.get('to')),
    ...parsePaging(params),
  };
}

/** State change → query parameters; default values are removed from the URL. */
export function toAuditQueryParams(patch: Partial<AuditQuery>): Params {
  return changedQueryParams(patch, DEFAULT_AUDIT_QUERY);
}

/** State → `listAuditEvents` parameters. */
export function toAuditApiParams(query: AuditQuery): ListAuditEvents$Params {
  return {
    playbookId: query.playbookId ?? undefined,
    versionId: query.versionId ?? undefined,
    actorId: query.actorId ?? undefined,
    action: query.action ?? undefined,
    from: query.from ?? undefined,
    to: query.to ?? undefined,
    page: query.page,
    pageSize: query.pageSize,
  };
}

/**
 * Value of `<input type="datetime-local">` (local time) → UTC instant; `null` when it is no date
 * the API accepts. In the hour that repeats in autumn this is the first occurrence.
 */
export function localToInstant(value: string): string | null {
  const date = new Date(value);
  if (!/^\d{4}-\d{2}-\d{2}T/.test(value) || Number.isNaN(date.getTime())) {
    return null;
  }
  return instant(date.toISOString());
}

/** UTC instant → value of `<input type="datetime-local">`; seconds only when there are any. */
export function instantToLocal(value: string | null): string {
  if (value === null) {
    return '';
  }
  const date = new Date(value);
  const pad = (n: number, length = 2) => String(n).padStart(length, '0');
  const seconds = date.getMilliseconds()
    ? `:${pad(date.getSeconds())}.${pad(date.getMilliseconds(), 3)}`
    : date.getSeconds()
      ? `:${pad(date.getSeconds())}`
      : '';
  return (
    `${pad(date.getFullYear(), 4)}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}` +
    `T${pad(date.getHours())}:${pad(date.getMinutes())}${seconds}`
  );
}

/** What an event is about. */
export interface AuditSubject {
  label: string;
  text: string;
  /** The whole id, when `text` is shortened. */
  id: string | null;
  link: string[] | null;
  filter: Partial<AuditQuery> | null;
}

/** `deletedVersions`: discarded drafts; their older events stay in the log, but the page is gone. */
export function subjectsOf(
  event: AuditEvent,
  deletedVersions: ReadonlySet<string> = new Set(),
): AuditSubject[] {
  const subjects: AuditSubject[] = [];
  if (event.versionId) {
    subjects.push({
      label: 'version',
      text: shortId(event.versionId),
      id: event.versionId,
      link:
        event.action === 'version.draft_deleted' || deletedVersions.has(event.versionId)
          ? null
          : ['/versions', event.versionId],
      filter: { versionId: event.versionId },
    });
  }
  if (event.playbookId) {
    subjects.push({
      label: 'playbook',
      text: shortId(event.playbookId),
      id: event.playbookId,
      link: ['/playbooks', event.playbookId],
      filter: { playbookId: event.playbookId },
    });
  }
  if (subjects.length) {
    return subjects;
  }
  const name: unknown = event.details?.['name'];
  switch (event.entityType) {
    case 'module':
      return [plain('module', event.entityId === '*' ? 'all modules' : event.entityId)];
    case 'host_group':
      return [plain('host group', typeof name === 'string' ? name : event.entityId)];
  }
  return [plain(event.entityType, event.entityId)];
}

/** `details` as text: "key: value"; anything that is no string as JSON. */
export function detailsOf(event: AuditEvent): string[] {
  return Object.entries(event.details ?? {}).map(
    ([key, value]) => `${key}: ${typeof value === 'string' ? value : JSON.stringify(value)}`,
  );
}

function plain(label: string, text: string): AuditSubject {
  return { label, text, id: null, link: null, filter: null };
}

function shortId(id: string): string {
  return id.slice(0, 8);
}

function uuid(value: string | null): string | null {
  return value !== null && UUID.test(value) ? value.toLowerCase() : null;
}

function instant(value: string | null): string | null {
  if (value === null || !INSTANT.test(value)) {
    return null;
  }
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? null : date.toISOString();
}
