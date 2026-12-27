import { convertToParamMap } from '@angular/router';
import { AuditEvent } from '../../../api/generated/models/audit-event';
import {
  AUDIT_ACTIONS,
  DEFAULT_AUDIT_QUERY,
  detailsOf,
  instantToLocal,
  localToInstant,
  parseAuditQuery,
  subjectsOf,
  toAuditApiParams,
  toAuditQueryParams,
} from './audit-query';

const P = '11111111-1111-1111-1111-111111111111';
const V = '22222222-2222-2222-2222-222222222222';

const event = (extra: Partial<AuditEvent>): AuditEvent => ({
  id: 'e',
  occurredAt: '2026-12-28T09:00:00Z',
  actor: null,
  action: 'version.submitted',
  entityType: 'version',
  entityId: V,
  playbookId: null,
  versionId: null,
  details: {},
  ...extra,
});

describe('audit-query', () => {
  it('URL → state → API parameters', () => {
    const query = parseAuditQuery(
      convertToParamMap({
        playbookId: P.toUpperCase(),
        versionId: V,
        actorId: P,
        action: 'module.imported',
        from: '2026-12-27T23:00:00.000Z',
        to: '2026-12-28T10:00:00+01:00',
        page: '2',
        pageSize: '50',
      }),
    );
    expect(toAuditApiParams(query)).toEqual({
      playbookId: P,
      versionId: V,
      actorId: P,
      action: 'module.imported',
      from: '2026-12-27T23:00:00.000Z',
      to: '2026-12-28T09:00:00.000Z',
      page: 2,
      pageSize: 50,
    });
  });

  it.each([
    { playbookId: 'x' },
    { versionId: `${V}0` },
    { actorId: '' },
    { action: 'module.Imported' },
    { from: '2026-12-28' },
    { from: '2026-12-28T10:00:00' }, // no offset: not the same moment everywhere
    { to: '2026-13-45T10:00:00Z' },
    { page: '0', pageSize: '101' },
  ])('ignores %j', (params) => {
    expect(parseAuditQuery(convertToParamMap(params))).toEqual(DEFAULT_AUDIT_QUERY);
  });

  it('knows every action of the contract', () => {
    expect(AUDIT_ACTIONS).toHaveLength(17);
  });

  it('removes defaults from the URL', () => {
    expect(toAuditQueryParams({ action: null, page: 1, actorId: P })).toEqual({
      action: null,
      page: null,
      actorId: P,
    });
  });

  it('local time ↔ UTC, independent of the time zone of the machine', () => {
    const local = '2026-12-28T10:30';
    const instant = localToInstant(local)!;
    expect(instant).toMatch(/Z$/);
    expect(Date.parse(instant)).toBe(new Date(2026, 11, 28, 10, 30).getTime());
    expect(instantToLocal(instant)).toBe(local);
    expect(instantToLocal(localToInstant('2026-07-01T00:00'))).toBe('2026-07-01T00:00');
  });

  it('keeps seconds and milliseconds only when there are any', () => {
    expect(instantToLocal(localToInstant('2026-12-28T10:30:05'))).toBe('2026-12-28T10:30:05');
    expect(instantToLocal(localToInstant('2026-12-28T10:30:05.120'))).toBe(
      '2026-12-28T10:30:05.120',
    );
    expect(instantToLocal(null)).toBe('');
  });

  it.each(['', '2026-12-28', 'x', '+012026-12-28T10:00', '12026-12-28T10:00'])(
    '%j is no date for the API',
    (value) => expect(localToInstant(value)).toBeNull(),
  );

  it('version event: version and playbook, each with a link and a filter', () => {
    expect(subjectsOf(event({ playbookId: P, versionId: V }))).toEqual([
      {
        label: 'version',
        text: '22222222',
        id: V,
        link: ['/versions', V],
        filter: { versionId: V },
      },
      {
        label: 'playbook',
        text: '11111111',
        id: P,
        link: ['/playbooks', P],
        filter: { playbookId: P },
      },
    ]);
  });

  it('a discarded draft has no link', () => {
    const [version] = subjectsOf(event({ action: 'version.draft_deleted', versionId: V }));
    expect(version.link).toBeNull();
    expect(version.filter).toEqual({ versionId: V });
  });

  it.each([
    ['module', 'ansible.builtin.copy', {}, 'module', 'ansible.builtin.copy'],
    ['module', '*', {}, 'module', 'all modules'],
    ['host_group', 'g1', { name: 'web' }, 'host group', 'web'],
    ['host_group', 'g1', {}, 'host group', 'g1'],
  ] as const)('%s %s %j → %s %s', (entityType, entityId, details, label, text) => {
    expect(subjectsOf(event({ entityType, entityId, details }))).toEqual([
      { label, text, id: null, link: null, filter: null },
    ]);
  });

  it('details as text', () => {
    expect(
      detailsOf(
        event({
          details: { name: '<b>x</b>', taskCount: 3, ansibleLint: null, changed: ['name'] },
        }),
      ),
    ).toEqual(['name: <b>x</b>', 'taskCount: 3', 'ansibleLint: null', 'changed: ["name"]']);
    expect(detailsOf(event({}))).toEqual([]);
  });
});
