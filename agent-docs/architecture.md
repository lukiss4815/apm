# Architecture

> **Read this when:** you create or change projects, add dependencies, move code between layers, add a container, or need to know which component owns a responsibility.
> **Related:** [backend-architecture.md](backend-architecture.md) (backend coding conventions) · [database.md](database.md) · [api.md](api.md) · [ansible-integration.md](ansible-integration.md) · [authentication.md](authentication.md) · [docker.md](docker.md)

## 1. System overview

```mermaid
flowchart LR
    subgraph Clients
        WEB["Web app<br/>Angular (./web)"]
        MOB["Mobile app<br/>React Native (./mobile)"]
    end
    KC["Keycloak<br/>realm apm"]
    API["APM API<br/>ASP.NET Core (.NET 10)"]
    TOOL["Ansible tooling service<br/>.NET + ansible-core + ansible-lint"]
    PG[("PostgreSQL<br/>db: apm, db: keycloak")]

    WEB -- "OIDC code + PKCE" --> KC
    MOB -- "OIDC code + PKCE" --> KC
    WEB -- "REST /api/v1 + Bearer" --> API
    MOB -- "REST /api/v1 + Bearer" --> API
    API -- "JWKS / metadata" --> KC
    API -- "EF Core (Npgsql)" --> PG
    KC -- "JDBC" --> PG
    API -- "internal HTTP<br/>(isolated network)" --> TOOL
```

| Component | Responsibility | Must NOT |
|---|---|---|
| Web app | Authoring, validation, review, history, admin screens | Implement business rules or authorization decisions; it renders `allowedActions` |
| Mobile app | Pending reviews, version details, approve / reject | Author playbooks (no editor in MVP) |
| Keycloak | Users, login, tokens, realm roles | Hold APM business data |
| APM API | All business logic, authorization, persistence, YAML generation, level-1 validation, audit | Run Ansible processes itself; issue tokens |
| Ansible tooling service | Runs `ansible-doc`, `ansible-playbook --syntax-check`, `ansible-lint` on request | Access the database, hold secrets, reach the internet or real hosts, execute playbooks |
| PostgreSQL | One instance, two databases (`apm`, `keycloak`), two users | — |

**Fundamental boundary:** APM never executes playbooks, never opens SSH connections and never stores infrastructure credentials. Ansible is used only for documentation and static validation.

## 2. Backend solution layout (`./backend`)

```
backend/
├── Apm.slnx                              # solution (.NET 10 SDK default format; .sln is acceptable)
├── Directory.Build.props                 # net10.0, Nullable=enable, TreatWarningsAsErrors=true, ImplicitUsings
├── Directory.Packages.props              # central package versions (pinned)
├── global.json                           # opts `dotnet test` in to Microsoft.Testing.Platform (§2.3)
├── config/
│   └── modules.json                      # module catalog configuration (copy of agent-docs/reference/modules.json)
├── src/
│   ├── Apm.Domain/                       # entities, value objects, domain rules – no dependencies
│   ├── Apm.Application/                  # use cases, ports (interfaces), permissions, validation level 1
│   ├── Apm.Infrastructure/               # EF Core, migrations, YAML generator, tooling HTTP client
│   ├── Apm.Api/                          # ASP.NET Core host: endpoints, auth, ProblemDetails, OpenAPI
│   ├── Apm.AnsibleTooling/               # separate deployable: minimal API wrapping Ansible CLIs via CliWrap
│   └── Apm.AnsibleTooling.Contracts/     # request/response DTOs shared by Infrastructure and the tooling service
├── tests/
│   ├── Directory.Build.props             # shared test settings: xunit.v3, OutputType Exe (§2.3)
│   ├── Apm.Domain.Tests/
│   ├── Apm.Application.Tests/
│   ├── Apm.Infrastructure.Tests/         # generator golden tests, EF mapping tests
│   ├── Apm.Api.IntegrationTests/         # WebApplicationFactory + Testcontainers PostgreSQL
│   └── Apm.AnsibleTooling.Tests/         # run inside the tooling image (needs real ansible)
└── docker/                               # Dockerfiles for api and tooling (see docker.md)
```

### 2.1 Dependency rules (enforced by project references)

```mermaid
flowchart TB
    Api["Apm.Api"] --> App["Apm.Application"]
    Api --> Infra["Apm.Infrastructure"]
    Infra --> App
    App --> Dom["Apm.Domain"]
    Infra --> Contracts["Apm.AnsibleTooling.Contracts"]
    Tool["Apm.AnsibleTooling"] --> Contracts
```

- `Apm.Domain` references nothing (no EF Core attributes, no ASP.NET types).
- `Apm.Application` has a project reference only to `Apm.Domain`. Like Infrastructure, it may use `Microsoft.Extensions.*.Abstractions` packages (e.g. `Microsoft.Extensions.DependencyInjection.Abstractions` for its `AddApplication` registration), pinned in `Directory.Packages.props`; no other framework or ASP.NET Core references. It defines ports such as the specialized repositories (`IPlaybookRepository`, `IVersionRepository`, …), `IUnitOfWork`, `IPlaybookYamlGenerator`, `IAnsibleTooling`, `ICurrentUser`, `IAuditLog`. Time comes from the built-in `TimeProvider` (no own clock interface).
- `Apm.Infrastructure` implements the ports. EF Core, Npgsql, YamlDotNet and `HttpClient` live here. It does **not** reference the ASP.NET Core shared framework (`<FrameworkReference Include="Microsoft.AspNetCore.App" />`) or any `Microsoft.AspNetCore.*` package. For hosting-related contracts it uses the `Microsoft.Extensions.*` abstraction packages (e.g. `Microsoft.Extensions.Diagnostics.HealthChecks.Abstractions`, `…DependencyInjection.Abstractions`, `…Configuration.Abstractions`, `…Logging.Abstractions`), pinned in `Directory.Packages.props` at the 10.0.x version matching the shared framework. ASP.NET Core types (`HttpContext`, middleware, endpoint mapping, `IClaimsTransformation`, JWT bearer) exist only in `Apm.Api`. Example: `DatabaseHealthCheck` (an `IHealthCheck`) lives in Infrastructure; `MapHealthChecks` is called in Api.
- `Apm.Api` wires everything (DI), maps HTTP ↔ application commands/queries, and contains no business rules.
- `Apm.AnsibleTooling` does not reference Domain/Application/Infrastructure. It is the only project that references CliWrap.

### 2.2 Layer responsibilities

| Layer | Contains | Examples |
|---|---|---|
| Domain | Aggregates and invariants that do not need I/O | `Playbook`, `PlaybookVersion` (status transitions, `EnsureEditable()`), `PlaybookTask`, `TaskCondition`, `HostGroupName` value object, `VersionStatus` |
| Application | One handler per use case (feature folders), authorization (resource-based), level-1 validation (hand-written), computing `allowedActions` and `ValidationState`, audit recording, the user provisioning use case, repository and unit-of-work interfaces | `SaveDraftHandler`, `SubmitVersionHandler`, `CreateReviewHandler`, `VersionPermissions`, `ProvisionCurrentUserHandler` |
| Infrastructure | Persistence (`AppDbContext`, repositories incl. the user repository used by provisioning, unit of work), migrations (incl. SQL triggers), YAML generator, tooling client | `AppDbContext`, `PlaybookRepository`, `UserRepository`, `YamlPlaybookGenerator`, `AnsibleToolingClient` |
| API | Controllers (one per resource, see [api.md §2](api.md#2-endpoints)), JWT bearer, claims transformation, user provisioning middleware (calls the Application use case; no persistence logic), ProblemDetails mapping, rate limiting, OpenAPI document | `PlaybooksController`, `KeycloakRolesClaimsTransformation`, `UserProvisioningMiddleware` |

Guidelines:
- Use plain handler classes injected via DI. **Do not add MediatR, AutoMapper, FluentValidation, Serilog or a generic repository** unless the team decides so in a PR (AD-13); mapping is done by hand.
- Data access goes through specialized repositories; `IUnitOfWork.SaveChangesAsync` commits. One transaction per command (one `SaveChangesAsync`). Audit events are written in the same transaction as the change they describe.
- Errors are expressed as application results/exceptions carrying an `ErrorCode` from [api.md §6](api.md#6-errors); the API layer maps them to ProblemDetails. Database errors follow the table in [api.md §6.2](api.md#62-database-errors-implementation):
  - **Trigger errors** (SQLSTATE `23514` without a constraint name) come from a race the Application check could not see: 409 with the code of that table, logged at warning level.
  - **`CHECK` constraint violations** (SQLSTATE `23514` with a constraint name) mean level 1 let an invalid value through – our bug: 500 `internal_error`, logged as an error ([database.md §4](database.md#4-invariants-where-each-one-is-enforced): fix the handler).
  - **Unique violations** (SQLSTATE `23505`) from a race between concurrent requests are expected and mapped by the use case: `host_groups_name_uq` → 409 `host_group_name_taken`; `playbook_versions_one_draft_uq` / `playbook_versions_number_uq` → 409 `draft_already_exists`; any `23505` during a module import (serialized by an advisory lock, [database.md §4](database.md#4-invariants-where-each-one-is-enforced)) → 409 `module_import_failed`; `user_identities_issuer_subject_uq` → reload the identity ([authentication.md §4.1](authentication.md#41-just-in-time-provisioning)). Any other `23505` → 500.
  - **The unit of work** (`Apm.Infrastructure/Persistence/UnitOfWork.cs`) is the single place that translates them: it maps `DbUpdateConcurrencyException` to an application exception that becomes 409 `concurrency_conflict`, and it translates errors raised at commit time (deferred constraints are checked at `COMMIT`, so `IUnitOfWorkTransaction.CommitAsync` throws a bare `PostgresException`, not a `DbUpdateException`) exactly like errors from `SaveChangesAsync`.
- Time comes from `TimeProvider` (built into .NET) so tests can control it.

### 2.3 Build and test conventions

- **Test framework and runner:** xUnit v3 (`xunit.v3`) on **Microsoft.Testing.Platform** (MTP). The .NET 10 SDK no longer runs MTP-based test projects through the VSTest path, so `backend/global.json` opts in:
  ```json
  { "test": { "runner": "Microsoft.Testing.Platform" } }
  ```
  Do not add `Microsoft.NET.Test.Sdk` or `xunit.runner.visualstudio` (VSTest-only).
- **Commands** (run in `backend/`): `dotnet build Apm.slnx` and `dotnet test --solution Apm.slnx`. In MTP mode, `dotnet test` takes `--solution` / `--project` instead of a positional path. CI runs the same commands (`.github/workflows/ci.yml`, job `backend`); the tests that need Ansible are skipped there and run in the job `tooling`, inside the tooling image (docker.md §6). The other jobs: `web` (F0) and `config` (copies of the reference files, version pins, realm check, compose file).
- **Shared test settings** are in `backend/tests/Directory.Build.props`. It imports the parent props and sets `IsTestProject`, `OutputType=Exe`, the `xunit.v3` reference and `using Xunit`. Test `.csproj` files contain only their project reference and any extra packages.
- **"Zero tests ran" is a failure** (MTP exit code 8). Do not suppress it with `--ignore-exit-code 8`. Every test project has at least one test; since B0 that is a smoke test (a dependency-rule check from §2.1 in each of the four other test projects – Domain, Application, Infrastructure, AnsibleTooling – and a `/health/live` test in `Apm.Api.IntegrationTests`).
- Warnings are errors (`TreatWarningsAsErrors`), including the xUnit analyzers (e.g. pass `TestContext.Current.CancellationToken` to async calls).
- **One consistency test per project, no cross-component test references.** A test project references only its own component (§2.1). When the same rule lives in two components (e.g. the FQCN pattern in Domain and in the tooling service), each component's test project compares its own copy with the shared source (`agent-docs/reference/schema.sql`, `modules.json`, …) – never one test that references both components.

## 3. Communication

| From → To | Protocol | Notes |
|---|---|---|
| Clients → API | HTTPS/HTTP REST JSON, `/api/v1` | Contract: [reference/openapi.yaml](reference/openapi.yaml). Bearer access token on every call. |
| Clients → Keycloak | OIDC Authorization Code + PKCE | Public clients `apm-web`, `apm-mobile`. |
| API → Keycloak | HTTP (OIDC metadata + JWKS) | Backchannel URL inside Docker network; issuer stays the public URL. See [authentication.md](authentication.md). |
| API → PostgreSQL | Npgsql | Database `apm`, user `apm`. |
| API → tooling | HTTP JSON on an internal Docker network | Synchronous calls with timeouts; contract in [ansible-integration.md §7](ansible-integration.md#7-ansible-tooling-service). |

All calls are synchronous request/response. There are no message queues, background workers or WebSockets in the MVP. Validation is synchronous because it takes a few seconds; if it ever becomes slow, the planned evolution is a background job + polling endpoint (not part of the MVP).

## 4. Key architectural decisions

| # | Decision | Rationale | Rejected alternative |
|---|---|---|---|
| AD-1 | The backend is the single source of truth for business rules; clients show actions based on `allowedActions` returned by the API. | Two clients (web + mobile) must behave identically; agents tend to duplicate rules in UIs. | Rules re-implemented in Angular / React Native. |
| AD-2 | Contract-first API: `agent-docs/reference/openapi.yaml` is agreed before implementation; the frontend generates its client from it. | Frontend and backend are built in parallel by different people/agents. | Code-first only (frontend waits for backend). |
| AD-3 | YAML is generated only on the backend (YamlDotNet). Clients never build YAML. | One generator = one behaviour for preview, validation, download and hashing. | Client-side generation. |
| AD-4 | Ansible CLIs run in a **separate container** (tooling service) without database credentials, secrets or internet access. | `ansible-playbook --syntax-check` and `ansible-lint` template parts of a playbook (verified: `lookup('pipe', …)` in the play name or `hosts` executes during syntax-check). Even with all user values tagged `!unsafe`, a generator bug must not expose secrets. | Running Ansible inside the API container. |
| AD-5 | Every user-provided string is emitted with the `!unsafe` tag – except a template-free string (`[A-Za-z0-9 \t._:+~<=-]`, plus one trailing `\n`) that YAML 1.1 would resolve as another type: it is double-quoted without the tag (D-17, ansible-integration.md §5.2); conditions are structured (`fact`/`operator`/`value`), never free-form Jinja. | Literal values only = no template injection and predictable output. | Allowing Jinja variables in fields. |
| AD-6 | Versions are immutable once submitted; the generated YAML is frozen at submission. A change to an approved playbook always creates a new Draft version. | An approval must refer to exact bytes. | Editing approved versions in place. |
| AD-7 | Business rules are enforced in the Application layer **and** guarded by PostgreSQL constraints/triggers. | Clear API errors + integrity even with bugs or manual SQL. | Application-only rules. |
| AD-8 | Keycloak from stage 0, no "dev login" bypass. Integration tests use a test authentication handler. | Avoids a security-sensitive code path that could reach production; every environment uses the same token validation. | Fake login endpoint in the API. |
| AD-9 | Host groups are a dictionary of **Ansible inventory group names** managed by Admin. APM does not manage hosts or inventories. | Exported playbooks run against the user's own inventory; `hosts:` must contain real group names. | Free-text `hosts`, or an inventory module. |
| AD-10 | Module definitions are imported from `ansible-doc` into the database (not read live on each request). | Fast catalog, stable forms, explicit upgrade step. | Calling `ansible-doc` per request. |
| AD-11 | The API uses **Controllers** (one per resource); `operationId`s are set as endpoint names. | Familiar structure, attribute-based authorization, matches api.md. | Minimal APIs. |
| AD-12 | Migrations run on API startup **only** in `Development` with `Database__ApplyMigrationsOnStartup=true` (set in compose); elsewhere an explicit EF migration bundle is a deployment step. Development seeding follows the same rule with its own flag `Database__SeedDataOnStartup=true` (set in compose, off in the integration-test host): host groups synchronously after migrations, the initial module import in the background ([database.md §9](database.md#9-seed-data)). | `docker compose up` from a clean clone must give a working environment (B0/B6) without a .NET SDK on the host; production migrations stay deliberate. A separate seeding flag keeps integration tests free of seeded data and tooling calls although their host runs in `Development`. | Manual host-side `dotnet ef` only; auto-migrate everywhere; seeding tied to the environment alone. |
| AD-13 | Built-in platform libraries only: `ILogger` with the JSON console formatter, hand-written request/level-1 validation, built-in DI, rate limiter, health checks, `TimeProvider`. | Fewer dependencies; level-1 rules are data-driven from module definitions, which a fluent validator does not fit. | Serilog, FluentValidation, MediatR, AutoMapper. |
| AD-14 | External identities are stored in `user_identities (issuer, subject)`; `users` holds only the local profile and role snapshot. | Several identity providers without changing user references; email never links accounts. | `users.keycloak_sub`. |
| AD-15 | The tooling service is **not** a readiness or startup dependency of the API. | Browsing, reviewing and downloading must work while validation is unavailable; tooling-dependent calls return 503. | API readiness includes tooling. |
| AD-16 | The generated Angular API client (`web/src/app/api/generated/`, ng-openapi-gen from `reference/openapi.yaml`) is **committed** and never edited by hand. The CI `web` job regenerates it and fails on any difference. | Contract changes show up as a reviewable client diff in the same PR; the build needs no generation step and cannot drift from the contract unnoticed. | Generating at build time and ignoring the folder in git; generating from the running backend. |
| AD-17 | Validate and submit are serialized with row locks, not new triggers. Validate holds **no** lock during the tooling call; it stores its runs in one transaction that locks the playbook row (`FOR UPDATE`) and re-reads the version (ansible-integration.md §6.3). Submit locks the playbook row and then the Draft's target groups (`FOR SHARE`, ordered by id) before the `host_group_archived` check, so archiving a group (its row `FOR UPDATE`) and submitting wait for each other (B4). | A lock held across a tooling call (up to 75 s) would block edits of the playbook; the submit branch of the database trigger does not check group status, and a shared lock closes that race without a schema change. | Holding the playbook lock across the tooling call; a trigger that re-checks group status on submit. |
| AD-18 | Tooling responses are untrusted input to the API. The tooling service normalizes tool output into its contract at the source (e.g. a SARIF result without or with an empty `ruleId` gets the rule `"ansible-lint"`, an empty `level` the SARIF default `warning`); the API checks every 200 body strictly – a missing field, lint present without a passing syntax-check (or missing after one), a negative duration or output over 256 KB → logged error, 503 `ansible_service_unavailable`, nothing stored. A tooling 400 or 413 is an API bug → logged error, 500 (B4). | Tool output is external process output (AGENTS.md §2.5); fixing a quirk where it appears keeps one contract for both sides, and a strict client never stores a half-valid run. | A lenient API client that repairs tooling responses. |
| AD-19 | The API serializes the `POST /v1/validate` request with `JavaScriptEncoder.UnsafeRelaxedJsonEscaping` (only this service-to-service request, never JSON embedded in HTML): worst case 3× the YAML size, below the tooling's 4 MB body limit for 1 MiB of YAML (ansible-integration.md §7.1, B4). | The default encoder writes HTML-sensitive ASCII as 6-byte `\u00XX`, so YAML that passes level 1 could exceed the body limit (413 → 500). | The default encoder with a higher tooling body limit. |

## 5. Cross-cutting concerns

- **Configuration:** `appsettings.json` + environment variables (`Section__Key`). No secrets in the repository; local defaults live in `.env` (git-ignored) created from `.env.example`. See [docker.md](docker.md).
- **Logging:** built-in `ILogger`, JSON console output in containers. Log request ids, the internal APM user id, entity ids, YAML hashes. Never log access tokens, `Authorization` headers or full request bodies.
- **Health:** API `/health/live` (process) and `/health/ready` (database only – tooling is not a readiness dependency, AD-15); tooling `/health`.
- **OpenAPI (stage B6):** from B6 the API serves its generated document at `/openapi/v1.json` in Development (`Microsoft.AspNetCore.OpenApi`); before B6 there is no generated document and the operationIds are checked by `EndpointNameTests` ([api.md §2](api.md#2-endpoints)). It is configured for OpenAPI 3.0 (`options.OpenApiVersion = Microsoft.OpenApi.OpenApiSpecVersion.OpenApi3_0`; .NET 10 defaults to 3.1) so it can be compared with the reference contract. See [api.md §10](api.md#10-openapi-and-contract-checks).
- **Rate limiting:** ASP.NET Core rate limiter on validation and preview endpoints (per user). See [api.md](api.md#9-limits).
- **Time and ids:** UTC everywhere; `Guid` keys generated by the application (Npgsql generates UUIDv7 for `Guid` keys).

## 6. Future extensions that shape today's decisions

| Possible extension | What the MVP keeps open |
|---|---|
| Playbook execution / SSH (former "variant C") | The tooling service boundary and isolated network already exist; execution would be a new, separately isolated runner — never the API. No credential tables exist in the MVP. |
| More modules, nested `suboptions` | `ModuleOption` already carries `suboptions`; the form builder must be recursive-ready. |
| Multiple plays, roles, handlers | `playbook_versions` holds one play's settings; adding plays means a new `plays` table between versions and tasks. Do not flatten play fields into unrelated tables. |
| Version diffs | Frozen YAML per version makes text diffs trivial. |
| External identity providers (Microsoft Entra ID, AD/LDAP, other OIDC) – deferred, D-01 | Handled entirely in Keycloak (user federation / identity brokering); the API only trusts Keycloak tokens. |
| Asynchronous validation | Validation runs are already stored as records; a job status can be added without changing their shape. |
