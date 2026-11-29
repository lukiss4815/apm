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
- **Read:** workflow.md, ansible-integration.md §4–5, api.md, database.md §6, backend-architecture.md §17, reference/examples/.
- **Deliver:** playbook endpoints (create with v1, list with paging/filter/sort, get, update, archive); versions list; create Draft (copy rules); save Draft (level 1, full replace, `rowVersion`); preview; download; generator with line map; `allowedActions` for playbooks and versions (Edit/Delete/Download at this stage). Also two items carried over from B1/B2 (`doc/PROGRESS.md` #10, #15): database trigger errors (SQLSTATE `23514`) raised by the new write endpoints are mapped to HTTP 409 with the closest code and logged at warning level (architecture.md §2.2); level-1 validation rejects denied options at every nesting level (`suboptions`), not only top-level options – the import removes `deniedOptions` only from top-level options.
- **Acceptance:**
  1. Golden test: generator output equals `reference/examples/install-nginx.yml` byte by byte.
  2. Level-1 tests: each row of ansible-integration.md §4.3 has a test asserting the error key.
  3. Saving with a stale `rowVersion` → 409 `concurrency_conflict`; saving only a task change bumps `rowVersion`.
  4. Reordering tasks (swap positions) saves without constraint errors.
  5. Create Draft when one exists → 409 `draft_already_exists`; archived groups are not copied.
  6. Download: correct `Content-Disposition` filename and `X-Content-Sha256`.
  7. A forced trigger violation (SQLSTATE `23514`) in a write endpoint returns 409 ProblemDetails, not 500 (test); a denied option inside `suboptions` gives a level-1 error with its full key (unit test with a synthetic definition).

### B4 – Validation and submit
- **Read:** ansible-integration.md §6–8, workflow.md §2 and §6, api.md §9.
- **Deliver:** tooling `POST /v1/validate`; validation endpoint (sync), runs history, `ValidationState`, submit, rate limiting (incl. the 429 `rate_limited` ProblemDetails wiring, api.md §6.1), error mapping for tooling failures/timeouts.
- **Acceptance:**
  1. The golden playbook validates as `Passed`; changing one param makes it `Outdated`; validating again → `Passed`.
  2. A `command` task without `changedWhen`/`creates` → `Failed` with an issue `no-changed-when` mapped to that task's `taskPosition`.
  3. A `name[casing]` finding is a warning and does not block submit.
  4. Submit without Passed → 409 `validation_required`; with Passed → `InReview`, `generated_yaml` equals the validated YAML (hash).
  5. Tooling stopped → 503 `ansible_service_unavailable`; a forced long process is killed after the timeout (tooling test) and no child process remains.
  6. Tooling output in responses contains no absolute container paths.
  7. A tooling failure or timeout stores no validation run and writes no audit event; `ValidationState` follows ansible-integration.md §6.5 in every case (unit test per rule).

### B5 – Review, pending list, audit, end-to-end
- **Read:** workflow.md (all), api.md §5–6.
- **Deliver:** review endpoint, pending reviews, audit events endpoint with filters and access rules, complete `allowedActions` (Submit, Review, Archive, CreateDraft).
- **Acceptance:**
  1. The scenario in workflow.md §8 runs as one integration test with the five test users.
  2. Self-review → 403 `self_review_forbidden` (also for a user with Admin); reject without comment → 400.
  3. Every operation writes exactly the audit events listed for it in workflow.md §2 and §7 (create playbook writes two: `playbook.created` + `version.draft_created`; every other operation one), with the listed `details` keys.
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
| F2 | Playbook list (paging/search/sort), playbook page with version history, version view (read-only), download | Works against mock and against B3 |
| F3 | Draft editor: target groups, settings, task list with drag & drop, dynamic module forms, live preview, save with `rowVersion` | Form for all 21 modules renders; server error keys appear on the right fields; conflict dialog on 409 |
| F4 | Validation panel and submit | Issues link to tasks; warnings vs errors; Submit enabled only via `allowedActions` |
| F5 | Reviews: pending list, review page (YAML + validation + decision) | Approve/reject flows; self-review not offered |
| F6 | Admin: host groups, module catalog (enable/disable, import), audit log | Admin-only routes guarded; actions follow `allowedActions` |
| F7 (optional) | PWA (`ng add @angular/pwa`) | Installable; no offline writes |

## 5. Mobile stages (React Native, `./mobile`)
Details: [mobile.md](mobile.md).

| Stage | Scope | Acceptance (summary) |
|---|---|---|
| M1 | Project setup (Expo, TypeScript), Keycloak login (PKCE), `/me`, pending reviews list, a `mobile` job in `.github/workflows/ci.yml` (`npm ci`, type check, tests) | Reviewer logs in on an Android emulator and sees the queue |
| M2 | Version details (tasks summary, YAML, validation), approve / reject with comment | Decision appears in the web app and the audit log |
