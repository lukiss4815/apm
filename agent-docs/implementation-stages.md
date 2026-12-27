# Implementation Stages

> **Read this when:** you start a stage, write a prompt for an agent, or check whether a stage is done.
> Each stage lists the documents to read, the deliverables and **verifiable** acceptance criteria. A stage is done only when every criterion has been checked and reported (AGENTS.md §4).

## 1. What the backend must deliver (summary for the backend team)

| # | Requirement | Details |
|---|---|---|
| 1 | Implement exactly the REST contract in `reference/openapi.yaml` (27 operations, `/api/v1`) | [api.md](api.md) |
| 2 | Validate Keycloak access tokens (issuer, audience `apm-api`, signature), map `realm_access.roles`, provision `users` + `user_identities` | [authentication.md](authentication.md) |
| 3 | Enforce the state machine and the permission matrix in the Application layer; return `allowedActions` | [workflow.md](workflow.md) |
| 4 | PostgreSQL schema equivalent to `reference/schema.sql`, incl. triggers, via EF Core migrations | [database.md](database.md) |
| 5 | Module catalog import from `ansible-doc`, normalization, `modules.json` settings | [ansible-integration.md §3](ansible-integration.md#3-module-catalog) |
| 6 | Level-1 validation with field-level error keys | [ansible-integration.md §4.3](ansible-integration.md#43-level-1-validation-backend-own-code--runs-on-save-preview-validate-and-submit) |
| 7 | Deterministic YAML generator (YamlDotNet, `!unsafe`, golden test) | [ansible-integration.md §5](ansible-integration.md#5-yaml-generation) |
| 8 | Isolated Ansible tooling service (CliWrap, timeouts, sanitized output) + syntax-check/lint pipeline | [ansible-integration.md §6–7](ansible-integration.md#6-validation-pipeline) |
| 9 | Audit log written in the same transaction | [workflow.md §7](workflow.md#7-audit-log) |
| 10 | Docker Compose environment that starts with one command | [docker.md](docker.md) |
| 11 | Tests: unit, integration (Testcontainers), schema equivalence, DB behaviour, golden YAML, tooling | per stage below |

## 2. Prompt template for a stage

```text
Implement stage <ID> – <name> of APM.
Read first: AGENTS.md, agent-docs/implementation-stages.md (stage <ID>), and: <documents listed for the stage>.
Scope: only the deliverables of stage <ID>. Do not start later stages.
Acceptance: verify every acceptance criterion of stage <ID> and report the result of each one.
If documentation is contradictory or a criterion cannot be met, stop and describe the problem.
```

**Stages that add or change API endpoints** also verify them against the running stack – required, not optional: `docker compose up -d --build --force-recreate` (docker.md §7), then real Keycloak tokens from `apm-dev-cli` (`Get-ApmToken` / `Invoke-Apm`, `doc/WORKFLOW.md` §7) for the happy path and the key 403/409 cases of the stage. The report shows every command with its output and PASS/FAIL per step. Integration tests with `TestAuthHandler` do not replace this check: they do not cover the real JwtBearer configuration, Keycloak tokens or the containers.

## 3. Backend stages

### B0 – Environment and skeleton
- **Read:** architecture.md §2 and §4, backend-architecture.md §3, docker.md, authentication.md §2, ansible-integration.md §2 and §7.3.
- **Deliver:** `backend/` solution with all projects and references from architecture.md §2 (mostly empty); `Directory.Build.props`; Dockerfiles; `docker-compose.yml`, `.env.example` (`.gitattributes`, `.editorconfig` and `.gitignore` already exist), Postgres init script, Keycloak realm import (roles, clients, audience scope, test users); API `/health/live` + `/health/ready` (database check); tooling `/health` returning the real ansible-core and ansible-lint versions.
- **Acceptance:**
  1. `docker compose up -d --build` from a clean clone → `docker compose ps` shows all services healthy.
  2. A token for `author` obtained with `apm-dev-cli` has `iss=http://localhost:8080/realms/apm`, `aud` ∋ `apm-api`, `realm_access.roles` ∋ `Author`; a token for `reviewer` contains `Reviewer` and **not** `Author` (authentication.md §2).
  3. `docker compose exec api curl -s http://ansible-tooling:8080/health` returns `ansibleCore 2.22.0`, `ansibleLint 26.11.0`.
  4. The tooling container cannot reach the internet: `docker compose exec ansible-tooling python3 -c "import urllib.request; urllib.request.urlopen('https://pypi.org', timeout=5)"` fails.
  5. `dotnet build` (0 warnings) and `dotnet test --solution Apm.slnx` succeed; every test project has at least one test (architecture.md §2.3).

### B1 – Persistence and identity
- **Read:** database.md (all), authentication.md §3–4, §8, architecture.md §2.2 and §4 (AD-12), backend-architecture.md §8–11 and §20.3, api.md §1–3 and §6.
- **Deliver:** domain entities; EF Core model; initial migration incl. functions, triggers and deferrable constraints; migrate-on-startup in Development (AD-12); system user seed; JWT bearer + claims transformation + provisioning middleware (`users` + `user_identities`); `GET /api/v1/me`; ProblemDetails with `code` and `traceId` for **every** error source (api.md §6.1); `TestAuthHandler` for integration tests.
- **Acceptance:**
  1. Schema equivalence test (database.md §7) passes.
  2. All database behaviour scenarios (database.md §8) pass against the migrated database.
  3. `GET /api/v1/me` without token → 401 ProblemDetails `code=unauthorized` with `traceId` and a `WWW-Authenticate` header; with a valid token → 200, one `users` row with the token's roles and one `user_identities` row with the token's `iss` and `sub`; concurrent first requests create exactly one user. "Valid token" is proven twice:
     - **automated:** integration tests through the real `JwtBearer` configuration with tokens signed by a locally generated RSA key exposed through test metadata – valid → 200; wrong issuer, wrong audience, expired, bad signature → 401 (backend-architecture.md §20.3);
     - **manual:** the Keycloak smoke test (a token from `apm-dev-cli` against `/api/v1/me`, authentication.md §8), which also shows that a role change in Keycloak appears after the next token.
  4. Integration tests run with Testcontainers `postgres:18`.
  5. Error-shape tests (use a test-only controller registered in the integration test host, since B1 has no other endpoints) – each with `code` and `traceId`:
     - malformed JSON → 400; model-binding error keys use the contract format (`tasks[0].name`, not `$.tasks[0].Name` or `Tasks[0].Name`); an unparsable or empty body uses the key `""`; no entry keyed by the C# parameter name;
     - an Admin-policy endpoint called as Author → 403 **and** called as Admin → 200;
     - body over 1 MB → 413, run against a real Kestrel host (`WebApplicationFactory` with Kestrel, .NET 10 – the default test server does not apply Kestrel limits);
     - unknown route → 404 `not_found`, wrong method → 405 `method_not_allowed`, wrong `Content-Type` → 415 `unsupported_media_type` (api.md §6.1).

### B2 – Host groups and module catalog
- **Read:** ansible-integration.md §2–4.1, §7, api.md, workflow.md §4–5 and §7, database.md §3 and §9, docker.md §5–6, reference/modules.json, reference/openapi.yaml (paths `/host-groups`, `/modules` and the schemas they use).
- **Deliver:** host group endpoints; tooling `POST /v1/module-docs`; import endpoint with normalization; modules list/detail/settings; development seeding behind `Database__SeedDataOnStartup` (AD-12); audit events for these actions.
- **Verification approach:**
  - A recorded fixture of the real `ansible-doc` 2.22.0 output for the 21 modules – the `doc` objects only, i.e. exactly the `docs` part of a `/v1/module-docs` response – is committed with the tests and regenerated from the tooling image when the pins change.
  - `Apm.Api.IntegrationTests` replace the tooling client with a stub that serves the fixture (and can simulate `missing`, another `ansibleCore`, 500, 504 and an unreachable service). Acceptance criteria 1–4 run against it.
  - `POST /v1/module-docs` is tested for real in `Apm.AnsibleTooling.Tests` (inside the tooling image): the 21 modules return their `doc` objects, an unknown module is reported in `missing`, an invalid FQCN → 400 before any process starts, the output is parsed untruncated.
  - One manual compose check: `POST /api/v1/modules/import` as `admin` against the real tooling container returns `imported: 21`, `ansibleCore: "2.22.0"`.
- **Acceptance:**
  1. Import returns `imported: 21`, `ansibleCore: "2.22.0"`; a second import keeps `is_enabled` values.
  2. `GET /modules/ansible.builtin.file` → option `state` has `choices` (list) and `choiceDescriptions`; `GET /modules/ansible.builtin.command` has no `free_form`; `GET /modules/ansible.builtin.copy` has `constraints`.
  3. A config referencing a non-existent option or module fails the import with 409 `module_import_failed`, and the catalog is unchanged (test).
  4. Non-Admin → 403 on create group / import / patch module; group named `all` → 400; duplicate → 409 `host_group_name_taken`.

### B3 – Playbooks, drafts, YAML
Done in two sessions on the same branch (`feat/b3-playbooks-drafts-yaml`, one PR): **B3a** builds the generator and the level-1 validator as pure code, **B3b** the 12 endpoints on top of them. B3a is complete when its criteria pass; B3b reuses its code and does not rewrite it.

#### B3a – YAML generator and level-1 validator (no database)
- **Read:** ansible-integration.md §3.2, §3.4, §4 and §5, architecture.md §2.1–2.2, backend-architecture.md §10, reference/modules.json, reference/examples/ (both files).
- **Deliver:**
  - `IPlaybookYamlGenerator` (Application port) with `GeneratedPlaybook` and `TaskLines`, and `YamlPlaybookGenerator` (Infrastructure, YamlDotNet pinned in `Directory.Packages.props`) following ansible-integration.md §5 exactly: `!unsafe`, string rule, `hosts: []`, params order from the task's `basicOptions`, line map, SHA-256, LF, UTF-8 without BOM.
  - The level-1 validator (Application) as pure code. Input: the request content, the module definitions and host groups it refers to, the current Draft's group and task ids, and the operation (create/update playbook, save, preview, validate, submit). Output: the error dictionary (keys of api.md §6) plus the normalized params (ansible-integration.md §4.2) and, for preview, the elements without errors. This is open item #15 (`doc/PROGRESS.md`): an option with `suboptions` is rejected as a whole, and denied names are checked recursively.
  - No repositories, endpoints, migrations or database access.
- **Acceptance:**
  1. Golden test (`Apm.Infrastructure.Tests`, `basicOptions` from `reference/modules.json`): the output equals `reference/examples/install-nginx.yml` byte by byte, on Windows and in CI.
  2. Every row of ansible-integration.md §4.3 has a unit test asserting its error key. The rows of operations B3 does not expose use the validator's operation parameter. The `dict` and `suboptions` rows use a synthetic definition, and a denied name nested in a value gives its full key (`tasks[0].params.<opt>.<denied>`).
  3. String rule: one generator test each for single-line, `|`, `|-`, `|+`, a first line starting with a space (→ double-quoted), a line ending with a space (→ double-quoted) and non-ASCII text. `{{ lookup('pipe','id') }}` stays a literal `!unsafe` value in the play name, task names, params, list elements and dict values. Zero groups → `hosts: []`, no tasks → `tasks: []`. The same input twice gives identical bytes.
  4. Line map: for the golden file, every task's start and end line and every param key line are asserted.
  5. Preview: one test per omitted element kind (ansible-integration.md §5.2, *Preview*): bad FQCN, unknown option, denied option, invalid dict entry, invalid condition, unknown group.

#### B3b – Playbook and version endpoints
- **Read:** workflow.md, api.md, database.md §4 and §6, backend-architecture.md §8 and §17, architecture.md §2.2, ansible-integration.md §4.2, §5 (introduction and *Preview* row) and §6.5, reference/openapi.yaml (paths `/playbooks` and `/versions` except validations, submit and reviews).
- **Before:** the dev catalog was imported with the old `modules.json`; run *Import modules* once (`POST /api/v1/modules/import` as `admin`) so the `systemd_service` `requiredBy` rules of D-14 are in the database. Integration tests import from the file and need nothing.
- **Deliver:**
  - The 12 operations: `listPlaybooks`, `createPlaybook`, `getPlaybook`, `updatePlaybook`, `archivePlaybook`, `listVersions`, `createDraft`, `getVersion`, `updateDraft`, `deleteDraft`, `previewVersionYaml`, `downloadVersionYaml`.
  - The repositories they need (playbooks, versions, host groups by ids, module definitions by FQCNs), domain behaviour of the playbook entities, and the playbook row lock (database.md §6).
  - Unit of work: `DbUpdateConcurrencyException` → 409 `concurrency_conflict`, trigger/CHECK translation, and translation of errors raised at commit time (api.md §6.2, architecture.md §2.2). This is open item #10.
  - `allowedActions`: **Edit, Delete, Download** (versions) and **Update, Archive, CreateDraft** (playbooks). Validate and Submit come in B4, Review in B5.
  - `validation` of `PlaybookVersion` per ansible-integration.md §6.5 (always `NotRun` until B4 stores runs), the audit events of workflow.md §7, and the `EndpointNameTests` rows.
- **Acceptance:**
  1. Saving with a stale `rowVersion` → 409 `concurrency_conflict`, also when the body breaks a level-1 rule (e.g. an empty task name); saving only a task change bumps `rowVersion`.
  2. Reordering tasks (swap positions) and reordering target groups save without constraint errors; a Draft that keeps an archived group can be saved.
  3. Create Draft when one exists → 409 `draft_already_exists`; archived groups are not copied and the positions are renumbered; `parentVersionId` = source; version number = max + 1.
  4. Download: correct `Content-Disposition` filename (slug rule of api.md §8, incl. truncation) and `X-Content-Sha256` = SHA-256 of the body.
  5. Preview returns 200 with `errors` for a body with level-1 errors (incl. a schema limit such as an empty task name) and omits the invalid elements from the YAML; only malformed JSON or a wrong JSON type gives 400.
  6. A forced trigger violation (`DbCommandInterceptor`, api.md §6.2) in `createPlaybook` returns 409 `host_group_archived` ProblemDetails, stores nothing and logs a warning; a `CHECK` violation maps to 500 (unit-of-work test).
  7. `allowedActions` are asserted for: the author on their own Draft (v1 and v > 1), another Author, an Admin, a Reviewer-only user, and an archived playbook.
  8. Every B3 write operation writes exactly its audit events of workflow.md §7 in the same transaction (create playbook: two); an update without a change writes none.
  9. `EndpointNameTests` contains the 12 operations.

### B4 – Validation and submit
- **Read:** ansible-integration.md §4.3, §5.3 and §6–8, workflow.md §2, §4, §6 and §7, api.md §3–§6.2 and §9, database.md §4 and §6, reference/openapi.yaml (paths `/versions/{versionId}/validations` and `/versions/{versionId}/submit` and the schemas they use).
- **Deliver:** tooling `POST /v1/validate`; validation endpoint (sync, level 1 incl. ≥ 1 target group), runs history, `ValidationState`, submit, `allowedActions` **Validate** and **Submit** (api.md §5), rate limiting (incl. the 429 `rate_limited` ProblemDetails wiring, api.md §6.1), error mapping for tooling failures/timeouts and the B4 rows of api.md §6.2. Also these open items of `doc/PROGRESS.md`:
  - #7 – tool processes get exactly the environment of ansible-integration.md §7.2, nothing inherited;
  - #16 – a test that a timeout kills the whole process tree (a command with child processes, no process remains);
  - #17 – tooling limits of `/v1/validate` (ansible-integration.md §7.1): `yaml` ≤ 1 048 576 UTF-8 bytes, request body ≤ 4 MB;
  - #26 – lint stdout captured separately, lint stderr only logged at Debug (ansible-integration.md §7.2);
  - #27 – the `DataLoader` round-trip test of generated playbooks in the tooling image (ansible-integration.md §5.2);
  - the golden test in the tooling image (ansible-integration.md §5.7): `Apm.AnsibleTooling.Tests` runs syntax-check and ansible-lint with the real configuration on `reference/examples/install-nginx.yml` – both exit 0, zero SARIF results. The Docker build context is `./backend` (docker.md §2), so the test uses a copy of the file under `backend/`, checked against the reference like the other copies.
- **Acceptance:**
  1. The golden playbook validates as `Passed`; changing one param makes it `Outdated`; validating again → `Passed`.
  2. A `command` task without `changedWhen`/`creates` → `Failed` with an issue `no-changed-when` mapped to that task's `taskPosition`.
  3. A `name[casing]` finding is a warning and does not block submit.
  4. Submit without Passed → 409 `validation_required`; with Passed → `InReview`, `generated_yaml` equals the validated YAML (hash).
  5. Tooling stopped → 503 `ansible_service_unavailable`; a forced long process is killed after the timeout (tooling test) and no child process remains.
  6. Tooling output in responses contains no absolute container paths.
  7. A tooling failure or timeout stores no validation run and writes no audit event; `ValidationState` follows ansible-integration.md §6.5 in every case (unit test per rule).

### B5 – Review, pending list, audit, end-to-end
- **Read:** workflow.md (all), api.md §3–7, database.md §4 and §6 (review insert rule), reference/openapi.yaml (paths `/versions/{versionId}/reviews`, `/reviews/pending` and `/audit-events` and the schemas they use).
- **Deliver:** review endpoint, pending reviews, audit events endpoint with filters and access rules, `allowedActions` **Review** (api.md §5) – the other actions exist since B3/B4; B5 checks them all in the end-to-end scenario (e.g. no `Archive` while a version is InReview).
- **Acceptance:**
  1. The scenario in workflow.md §8 runs as one integration test with the five test users (`author`, `author2`, `reviewer`, `lead`, `admin`).
  2. Self-review → 403 `self_review_forbidden` (also for a user with Admin); reject without comment → 400.
  3. Every operation writes exactly the audit events listed for it in workflow.md §2 and §7 with the listed `details` keys. Create playbook writes two (`playbook.created` + `version.draft_created`), a module import one `module.imported` plus one `module.disabled` per enabled module that left `modules.json`, every other successful change one. Reads, preview, changes that change nothing, downloads of a version that is not Approved, and failed requests write none.
  4. Non-Admin calling `/audit-events` without `playbookId` → 403.

### B6 – Hardening and CI
- **Read:** api.md §10, architecture.md §5, AGENTS.md §2.5.
- **Deliver:** contract check (`oasdiff breaking`, with the generated `/openapi/v1.json` – `doc/PROGRESS.md` #18); structured logging review; `.env`/secrets review. Already in CI before B6 (audit, part 2): build + tests (`backend`), tooling image build + in-image tooling tests + runtime-image hygiene + API image build (`tooling`), copy check of `backend/config/modules.json` and `backend/docker/tooling/ansible-lint.yml` against `agent-docs/reference/`, version-pin check, realm check and `docker compose config` (`config`), and the `web` job (F0); B6 reviews them.
- **Acceptance:**
  1. CI is green on a PR; a deliberately removed required property in an API response makes the contract check fail.
  2. Logs of a full scenario contain no access tokens and no `Authorization` headers.
  3. `docker compose down -v && docker compose up -d --build` reproduces a working environment.

### B7 – External identity providers (deferred)
Not part of the current scope (`doc/DECISIONS.md` D-01). Do not implement.

## 4. Web frontend stages (Angular, `./web`)
Can run in parallel with the backend from F0, using the mock (`api-mock`) until the matching backend stage is done. Details: [frontend.md](frontend.md).

| Stage | Scope | Acceptance (summary) |
|---|---|---|
| F0 | Create the Angular 22 project in `./web` (`ng new`, CLI defaults: standalone, zoneless, Vitest, SCSS, no SSR); Angular Material, ESLint, ng-openapi-gen script, environments (`mock` / `local`), lint/test/build scripts, a `web` job in `.github/workflows/ci.yml` (`npm ci`, lint, test, build) | `npm run api:generate` produces the client; `ng serve -c mock` answers via the mock; lint, test and build pass |
| F1 | Auth + shell: Keycloak login (PKCE), `/me`, navigation by role, 401/403 handling | Login/logout with test users; Admin menu only for Admin |
| F2 | Playbook list (paging/search/status filter/sort), playbook page with version history, version view (read-only: tasks, YAML, validation state, review – no runs history), download; actions: New playbook (`createPlaybook` + `listHostGroups`), Update name/description (`updatePlaybook`), Archive (`archivePlaybook`), Create draft (`createDraft`; until F3c it opens `/versions/:id`); 404 opt-out `SKIP_NOT_FOUND_PAGE` (frontend.md §7, D-15) | **Mock:** every F2 screen renders and navigates without errors (Prism ignores `page`/`search`/`sort`). **B3:** paging, search, status filter and sort work on Draft-only data created via the API; InReview/Approved/Rejected are covered by the mock and unit fixtures |
| F3 | Draft editor in three parts (D-18, frontend.md §6): **F3a** route, top bar, target groups, task list with drag & drop, editor state, unsaved-changes guard; **F3b** dynamic module forms, condition, markup renderer; **F3c** live preview, save with `rowVersion`, error mapping, conflict dialog, discard, and the entry links (Create draft / Open draft / Edit draft → `/versions/:id/edit`, Discard draft on `/versions/:id`) | Form for all 21 modules renders; server error keys appear on the right fields; conflict dialog on 409 |
| F4 | Validation panel and submit; runs history in the version view (`listValidations`) | Issues link to tasks; warnings vs errors; Submit enabled only via `allowedActions` |
| F5 | Reviews: pending list, review page (YAML + validation + decision) | Approve/reject flows; self-review not offered |
| F6 | Admin: host groups, module catalog (enable/disable, import), audit log | Admin-only routes guarded; actions follow `allowedActions` |
| F7 (optional) | PWA (`ng add @angular/pwa`) | Installable; no offline writes |

## 5. Mobile stages (React Native, `./mobile`)
Details: [mobile.md](mobile.md).

| Stage | Scope | Acceptance (summary) |
|---|---|---|
| M1 | Project setup (Expo, TypeScript), Keycloak login (PKCE), `/me`, pending reviews list, a `mobile` job in `.github/workflows/ci.yml` (`npm ci`, type check, tests) | Reviewer logs in on an Android emulator and sees the queue |
| M2 | Version details (tasks summary, YAML, validation), approve / reject with comment | Decision appears in the web app and the audit log |
