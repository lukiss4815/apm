# API

> **Read this when:** you implement or call an endpoint, change a request/response shape, add an error code, or touch paging, downloads or the OpenAPI document.
> **Source of truth:** [reference/openapi.yaml](reference/openapi.yaml) (OpenAPI 3.0.3). This document explains the conventions behind it. If they disagree, stop and raise it – do not pick one silently.
> **Related:** [workflow.md](workflow.md) (state rules and permissions) · [authentication.md](authentication.md) · [ansible-integration.md](ansible-integration.md) (level-1 validation keys, validation results), [backend-architecture.md](backend-architecture.md)

## 1. Conventions

| Topic              | Rule                                                                                                                                                                                                                                                                                                |
| ------------------ | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Base path          | `/api/v1`. A breaking change requires `/api/v2` (not planned for the MVP). Adding optional fields/endpoints is non-breaking.                                                                                                                                                                        |
| Style              | REST resources, plural nouns, kebab-case paths (`/host-groups`), actions as sub-resources (`/submit`, `/reviews`, `/validations`, `/preview`).                                                                                                                                                      |
| Format             | JSON, `camelCase` properties, `application/json`; errors `application/problem+json`; download `application/yaml`.                                                                                                                                                                                   |
| Ids                | UUID strings. Modules are identified by FQCN (`ansible.builtin.copy`).                                                                                                                                                                                                                              |
| Dates              | RFC 3339 (ISO 8601) in UTC. Responses write the offset as `+00:00` and have 0 to 6 fractional digits (`2026-11-10T07:30:00.123456+00:00`). Clients must accept `Z` and any other offset too, and compare instants, never the text. Requests may use `Z` or an offset (§7). |
| Enums              | Strings, exactly as in the contract (`Draft`, `InReview`, …). Clients must tolerate unknown values.                                                                                                                                                                                                 |
| Nulls              | Nullable fields are always present (`null`), never omitted. Absent optional request fields are treated as `null`. Exceptions: `PlaybookTask.condition`, `become` and `changedWhen` are used for both requests and responses, so the schema keeps them optional; responses still always contain them. `ModuleOption.default` is genuinely optional: absent = the option has no default, `null` = its default is null. |
| Created            | `201` with a `Location` header (URL of the created resource) and the created resource in the body. Playbook → `/api/v1/playbooks/{id}`; host group → `/api/v1/host-groups/{id}`; draft → `/api/v1/versions/{id}`; review → the reviewed version `/api/v1/versions/{versionId}`. Like reviews, host groups have **no GET** on that URL (it only supports `PUT`/`DELETE`; a `GET` there is 405) – clients read groups through `listHostGroups`. |
| Unknown fields     | Request properties that are not in the contract are ignored, not rejected – e.g. a `name` sent in `HostGroupUpdate` changes nothing (host group names are immutable).                                                                                                                              |
| List order         | Every list has a defined order: `/modules` by `fqcn` ascending, `/host-groups` by `name` ascending; the other lists as stated in §2 and §7.                                                                                                                                                         |
| Deleted / archived | `204` without body. "Delete" on playbooks and host groups means **archive**.                                                                                                                                                                                                                        |
| Permissions        | Detail resources (`Playbook`, `PlaybookVersion`, `HostGroup`) return `allowedActions` (§5). List summaries (`PlaybookSummary`, `VersionSummary`, `PendingReview`) do not; the client reads the detail resource. `ModuleSummary` has none either: module actions need the Admin role only.                                                                                     |

## 2. Endpoints

All endpoints require a bearer token ([authentication.md](authentication.md)). "Role" = the minimum role; resource rules are in [workflow.md §4](workflow.md#4-permissions).

| Method | Path                                | operationId          | Role                   | Notes                                                                               |
| ------ | ----------------------------------- | -------------------- | ---------------------- | ----------------------------------------------------------------------------------- |
| GET    | `/me`                               | getMe                | any                    | Current user + roles; provisions the profile                                        |
| GET    | `/modules`                          | listModules          | any                    | `search`, `includeDisabled` (honoured for Admin, ignored for other roles – no 403). Sorted by `fqcn` ascending. |
| GET    | `/modules/{fqcn}`                   | getModule            | any                    | Full definition for the task form. A **disabled** module also returns 200 (with `isEnabled: false`) for every role – Drafts and submitted versions that use it must still render; 404 only for an unknown FQCN. |
| PATCH  | `/modules/{fqcn}`                   | updateModuleSettings | Admin                  | `isEnabled`. Sending the current value changes nothing and writes no audit event.  |
| POST   | `/modules/import`                   | importModules        | Admin                  | Synchronous import from ansible-doc ([ansible-integration.md §3.3](ansible-integration.md#33-import-pipeline-post-apiv1modulesimport-admin)) |
| GET    | `/host-groups`                      | listHostGroups       | any                    | `includeArchived`. Sorted by `name` ascending.                                      |
| POST   | `/host-groups`                      | createHostGroup      | Admin                  | Name immutable afterwards                                                           |
| PUT    | `/host-groups/{groupId}`            | updateHostGroup      | Admin                  | Description only. Sending the current description changes nothing and writes no audit event. |
| DELETE | `/host-groups/{groupId}`            | archiveHostGroup     | Admin                  | Archive                                                                             |
| GET    | `/playbooks`                        | listPlaybooks        | any                    | Paged; `search`, `status`, `includeArchived`, `sort`                                |
| POST   | `/playbooks`                        | createPlaybook       | Author                 | Creates the playbook **and** version 1 (Draft)                                      |
| GET    | `/playbooks/{playbookId}`           | getPlaybook          | any                    |                                                                                     |
| PUT    | `/playbooks/{playbookId}`           | updatePlaybook       | owner / Admin          | Name, description                                                                   |
| DELETE | `/playbooks/{playbookId}`           | archivePlaybook      | owner / Admin          | Irreversible                                                                        |
| GET    | `/playbooks/{playbookId}/versions`  | listVersions         | any                    | Newest first                                                                        |
| POST   | `/playbooks/{playbookId}/versions`  | createDraft          | Author                 | Copy of the latest version                                                          |
| GET    | `/versions/{versionId}`             | getVersion           | any                    | With tasks, review, validation state                                                |
| PUT    | `/versions/{versionId}`             | updateDraft          | Author, version author | Full replace of settings, groups, tasks; `rowVersion`                               |
| DELETE | `/versions/{versionId}`             | deleteDraft          | version author / Admin | Not version 1                                                                       |
| POST   | `/versions/{versionId}/preview`     | previewVersionYaml   | any                    | Unsaved state → YAML + level-1 errors                                               |
| GET    | `/versions/{versionId}/yaml`        | downloadVersionYaml  | any                    | File download                                                                       |
| GET    | `/versions/{versionId}/validations` | listValidations      | any                    | History                                                                             |
| POST   | `/versions/{versionId}/validations` | validateVersion      | Author, version author | Synchronous level 1–3                                                               |
| POST   | `/versions/{versionId}/submit`      | submitVersion        | Author, version author | Draft → InReview                                                                    |
| POST   | `/versions/{versionId}/reviews`     | createReview         | Reviewer, not author   | Approve / reject                                                                    |
| GET    | `/reviews/pending`                  | listPendingReviews   | Reviewer               | Oldest first, own versions excluded                                                 |
| GET    | `/audit-events`                     | listAuditEvents      | any (filtered)         | Non-Admin must pass `playbookId`                                                    |

Implementation: ASP.NET Core Controllers. Use one controller class per resource (e.g. `PlaybooksController`, `VersionsController`) under the `/api/v1` route prefix. Apply `[ApiController]` and `[Authorize]` at the controller level, with authorization policies or role requirements applied where needed. Action methods use normal C# names (`GetVersion`); the contract's `operationId` is set as the **endpoint name**, which `Microsoft.AspNetCore.OpenApi` emits as `operationId`: `[HttpGet("{versionId:guid}", Name = "getVersion")]` (or `[EndpointName("getVersion")]`). The method name alone does not produce an `operationId`. Until stage B6 the API has no generated document (`/openapi/v1.json`, §10); the endpoint names are checked from the endpoint metadata by `EndpointNameTests` in `Apm.Api.IntegrationTests` (one row per implemented operation – method, route, operationId – and all endpoint names unique); every stage that adds endpoints adds its rows. Path ids use the `:guid` route constraint.

## 3. Order of checks (determines which error wins)

1. **401** – no/invalid token.
   1b. **403** `forbidden` – the role required by the endpoint's policy (`RequireAuthor`, `RequireReviewer`, `RequireAdmin`) is missing. Policies run in the authorization middleware before model binding, so this wins over every later step.
   1c. **429** `rate_limited` – only on the rate-limited endpoints (§9). The rate limiter runs after authorization (it partitions by the token's `sub`) and before model binding, so it wins over every later step. Every request that reaches the limiter counts, including requests later rejected with 400, 404, 403 or 409.
2. **400** `validation_failed` – malformed request: unparsable JSON, missing required properties, wrong JSON types (model binding), and invalid query values. **Nothing else** in a request body is checked here: the length, pattern, enum and range limits of the request schemas (`minLength`, `maxLength`, `pattern`, `enum`, `minimum`, `minItems`, `maxItems`) are level-1 rules (step 6, [ansible-integration.md §4.3](ansible-integration.md#43-level-1-validation-backend-own-code--runs-on-save-preview-validate-and-submit)), so they lose to 404/403/409 and preview reports them in its 200 body. **Documented exception (B2, D-14):** the bodies of `createHostGroup`, `updateHostGroup` (`HostGroupsController`) and `updateModuleSettings` (`ModulesController`) keep their limits as model-binding attributes at this step. They carry no `rowVersion`, so the only observable difference is a body that breaks a limit **and** addresses a non-existent resource: 400 instead of 404.
3. **404** `not_found` – the addressed resource does not exist.
4. **403** `forbidden` / `self_review_forbidden` – resource-based: the user may not perform this action on this resource (ownership, version author, self-review). A non-Admin calling `GET /audit-events` without `playbookId` gets `forbidden`.
5. **409** – the current state does not allow it (`version_not_draft`, `draft_already_exists`, `concurrency_conflict`, `playbook_archived`, …). A stale `rowVersion` is therefore rejected before level 1. When several state codes apply, the first one wins: `playbook_archived` > `version_not_draft` / `version_not_in_review` (review) > `first_version_not_deletable` > `concurrency_conflict` (e.g. deleting version 1 of an archived playbook → `playbook_archived`; saving a submitted version with a stale `rowVersion` → `version_not_draft`).
6. **400** `validation_failed` – business validation of the content (level 1, incl. the schema limits of step 2).
7. **409** – conflicts that depend on the validated content: on submit, `host_group_archived`, then `validation_required` (when both apply, `host_group_archived` wins – removing the group changes the YAML, so the author validates again anyway).

All authenticated users can read all playbooks in the MVP, so "not visible" never applies: 404 means "does not exist". A malformed path id (not a UUID, or an FQCN that does not match the pattern) is also 404 – the route does not match – not 400. Invalid **query** values (`pageSize=500`, unknown `sort`, bad date) are 400 (step 2) – unlike body limits, query limits stay in step 2.

JSON types are strict for **every** endpoint (B3b decision): a JSON string where the contract has a number (e.g. `"position": "1"`, `"rowVersion": "5"`) is a wrong JSON type → 400 at step 2, keyed by its path (`tasks[0].position`). The API sets `JsonNumberHandling.Strict`; the ASP.NET Core web defaults would otherwise read numbers from strings.

Step 1 applies to routes that exist: a path that matches no route is 404 `not_found` with or without a token (B1 decision – there is no global fallback authorization policy, so an unmatched request never reaches the 401 handler).

## 4. Request/response notes per area

- **Host group description:** the rules of a playbook description ([ansible-integration.md §4.3](ansible-integration.md#43-level-1-validation-backend-own-code--runs-on-save-preview-validate-and-submit)) with a limit of 500 Unicode code points: control characters other than `\n`, `\r`, `\t` (incl. NUL) and unpaired surrogates are rejected, always with the key `description`. Checked at step 2 (§3, D-14).
- **Create playbook:** body `{name, description, targetGroupIds}` → playbook + Draft v1 (`become=false`, `gatherFacts=true`, no tasks). `Location` points to the playbook; `draftVersionId` in the body points to the new Draft. 409 only from a database guard (§6.2), e.g. a selected group archived concurrently → `host_group_archived`.
- **Update playbook:** a request that changes neither name nor description changes nothing: no audit event, `updated_at` untouched; the response is the unchanged playbook.
- **Create draft:** copy of the latest version (by number) as described in [workflow.md §2](workflow.md#2-version-state-machine); the target groups keep their order without the archived ones, renumbered `1..n`. Version number = max(existing numbers) + 1, so a discarded Draft's number may be used again (its audit events keep the old `versionId`).
- **Save draft (`PUT /versions/{id}`):** full replacement. Tasks are sent in order; `position` must equal array index + 1. Existing tasks keep their `id`; tasks without `id` are new; tasks not sent are deleted; an `id` that is not a task of this Draft, or is repeated, is a level-1 error (`tasks[i].id`). Target groups are replaced the same way (kept groups keep their row with the new position, [database.md §6](database.md#6-ef-core-mapping-rules)). `rowVersion` from the last GET is required. The stored params are the normalized ones ([ansible-integration.md §4.2](ansible-integration.md#42-parameter-representation)). Response = the saved version (new `rowVersion`, recomputed `validation`).
- **Preview:** same body shape as save without `rowVersion`; never writes; works for any version but is used for Drafts. Level-1 problems (incl. the schema limits, §3) come back as 200 with `errors` (same keys as §6); the YAML omits every element that has an error ([ansible-integration.md §5.2](ansible-integration.md#52-rules), *Preview*). Only a malformed body (§3 step 2) is 400. `targetGroupIds` may be empty while the user is still editing (`hosts: []`). The rate limit of §9 (429) is wired in B4; before that preview is not limited. The Prism mock still answers bodies that break a schema limit (e.g. an empty task name) with 400 (§6.1).
- **Validate:** no body. Like every write, a Draft of an archived playbook → 409 `playbook_archived`, a non-Draft → 409 `version_not_draft` (§3 step 5). Level-1 errors → 400 (no runs stored); for validate, level 1 also requires at least one target group (key `targetGroupIds`); the keys refer to the stored Draft ([ansible-integration.md §4.3](ansible-integration.md#43-level-1-validation-backend-own-code--runs-on-save-preview-validate-and-submit)). Otherwise 200 with `ValidationResult` even when tools report errors – tool **findings** (syntax-check exit 4, ansible-lint exit 2) are data, not HTTP errors. A tool failure, timeout or overload → 503 (`ansible_service_unavailable` / `ansible_service_timeout`), nothing stored, no audit event. If the Draft was deleted, submitted or its playbook archived while the tooling ran, storing is rejected after the row lock ([database.md §6](database.md#6-ef-core-mapping-rules)): 404 / 409 `version_not_draft` / 409 `playbook_archived`, nothing stored. `ValidationResult.runs` = the runs stored by this request.
- **Submit:** no body. Level 1 → 400, plus the content rules of validate and submit: at least one task (key `tasks`) and at least one target group (key `targetGroupIds`); then 409 `host_group_archived` if a target group was archived meanwhile; then 409 `validation_required` unless `validation.status = Passed` (order: §3 step 7).
- **Delete draft:** 204; the state codes follow the precedence of §3 step 5.
- **Review:** `{decision: Approved|Rejected, comment}`; comment required for `Rejected` (400). 201 with the review; the version is then `Approved`/`Rejected`.
  - Order (§3): no Reviewer role → 403 `forbidden`; malformed body, `decision` missing or `null` → 400; unknown version → 404; own version → 403 `self_review_forbidden` (in every status); 409 `playbook_archived`, then `version_not_in_review`; only then the content (400, keys `decision` and `comment`, both reported together). So an unknown `decision` value or a blank comment on a version that is not InReview is a 409. `decision` is matched exactly (case-sensitive).
  - Comment: *blank* = `null`, empty or only Unicode whitespace – stricter than the database `CHECK`, which trims only spaces. At most 2000 Unicode code points (= PostgreSQL `length()`); control characters other than `\n`, `\r`, `\t` (incl. NUL) and unpaired surrogates are rejected. The text is stored exactly as sent (no trimming, no line-break conversion). For `Approved` it is optional, and a blank one is stored as `null`.
- **Download:** see §8.

## 5. `allowedActions`

Computed by the Application layer (`VersionPermissions`, `PlaybookPermissions`, `HostGroupPermissions`) with the same rules the handlers enforce. A client shows an action iff it is listed. The conditions are defined in [workflow.md §4](workflow.md#4-permissions); in short:

| Resource   | Action              | Present when                                                                              |
| ---------- | ------------------- | ----------------------------------------------------------------------------------------- |
| Version    | `Edit`, `Validate`  | Draft ∧ user is the version author ∧ user has Author ∧ playbook not archived              |
| Version    | `Submit`            | as `Edit` ∧ `validation.status = Passed` ∧ ≥ 1 task ∧ no archived target group            |
| Version    | `Delete`            | Draft ∧ version number > 1 ∧ (user is the version author ∨ Admin) ∧ playbook not archived |
| Version    | `Review`            | InReview ∧ user has Reviewer ∧ user is not the version author                             |
| Version    | `Download`          | always                                                                                    |
| Playbook   | `Update`            | (owner ∨ Admin) ∧ not archived                                                            |
| Playbook   | `Archive`           | (owner ∨ Admin) ∧ not archived ∧ no version InReview                                      |
| Playbook   | `CreateDraft`       | user has Author ∧ not archived ∧ no Draft exists                                          |
| Host group | `Update`, `Archive` | Admin ∧ not archived                                                                      |

`Submit` does **not** run level 1 (computing `allowedActions` never validates content), so a listed `Submit` can still end in 400 – e.g. the module of a task was disabled after the validation, which leaves the YAML and therefore `Passed` unchanged. "≥ 1 target group" needs no own condition: a YAML with `hosts: []` fails syntax-check, so it is never `Passed` ([ansible-integration.md §5.2](ansible-integration.md#52-rules)).

## 6. Errors

Every error response is RFC 7807 ProblemDetails with a mandatory `code` (and a `traceId` for log correlation):

```json
{
  "type": "https://apm.local/errors/validation_failed",
  "title": "One or more fields are invalid.",
  "status": 400,
  "code": "validation_failed",
  "traceId": "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01",
  "errors": {
    "tasks[0].params.state": ["Value must be one of: absent, build-dep, latest, present, fixed."],
    "tasks[2].params.content": ["Set either 'content' or 'src', not both."]
  }
}
```

| `code`                           | HTTP          | When                                                                                                                                                        |
| -------------------------------- | ------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `validation_failed`              | 400           | Malformed request or level-1 validation errors (errors filled); preview reports level-1 in a 200 body instead                                               |
| `unauthorized`                   | 401           | Missing/invalid/expired token                                                                                                                               |
| `forbidden`                      | 403           | Role or ownership rule not met                                                                                                                              |
| `self_review_forbidden`          | 403           | Reviewer is the author of the version                                                                                                                       |
| `not_found`                      | 404           | Resource does not exist, or no route matches (incl. a malformed path id)                                                                                    |
| `method_not_allowed`             | 405           | The route exists but not for this HTTP method                                                                                                               |
| `unsupported_media_type`         | 415           | Request body with a `Content-Type` other than `application/json`                                                                                            |
| `concurrency_conflict`           | 409           | `rowVersion` does not match (someone saved in between)                                                                                                      |
| `draft_already_exists`           | 409           | Creating a Draft when one exists – also when a concurrent create loses the race (SQLSTATE `23505`, §6.2)                                                    |
| `version_not_draft`              | 409           | Edit/validate/submit/delete of a non-Draft                                                                                                                  |
| `version_not_in_review`          | 409           | Review of a version not InReview (incl. second review)                                                                                                      |
| `validation_required`            | 409           | Submit without `validation.status = Passed`                                                                                                                 |
| `first_version_not_deletable`    | 409           | Deleting version 1                                                                                                                                          |
| `playbook_archived`              | 409           | Any write on an archived playbook                                                                                                                           |
| `playbook_has_version_in_review` | 409           | Archiving while a version is InReview                                                                                                                       |
| `host_group_archived`            | 409           | Submit while a target group is archived; updating or archiving an archived group; a selected group archived concurrently (database guard, §6.2)            |
| `host_group_name_taken`          | 409           | Duplicate host group name (archived groups included) – also when a concurrent create loses the race (SQLSTATE `23505` on `host_groups_name_uq`)             |
| `rate_limited`                   | 429           | Rate limit exceeded (`Retry-After` header)                                                                                                                  |
| `payload_too_large`              | 413           | Body over the limit                                                                                                                                         |
| `module_import_failed`           | 409           | Module import rejected, nothing changed: `modules.json` is missing, unreadable, empty, unparsable or invalid (any pre-check of [ansible-integration.md §3.3](ansible-integration.md#33-import-pipeline-post-apiv1modulesimport-admin) step 1: `ansibleCore` not set, `modules` empty or over 100 entries, bad or duplicate FQCN, blank or repeated option names, an option both basic and denied, malformed `constraints`), or does not match the installed Ansible (`ansibleCore` differs, missing module or option), or a unique violation still occurred during the import ([ansible-integration.md §3.3](ansible-integration.md#33-import-pipeline-post-apiv1modulesimport-admin)) |
| `ansible_service_unavailable`    | 503           | Tooling service down, overloaded or failed (`Retry-After: 10`)                                                                                              |
| `ansible_service_timeout`        | 503           | Tooling did not finish in time (`Retry-After: 10`)                                                                                                          |
| `internal_error`                 | 500           | Unhandled exception (details only in logs)                                                                                                                  |

Rules:
- The contract lists `401` on every operation, `413` on every operation with a request body, `400` on every operation with a body or query parameters, and `405`, `415` and `500` only once in the info description (not per operation).
- Use `AddProblemDetails()` + one exception/result mapper; never return plain strings or stack traces. `detail` is a human sentence safe to show; it never contains SQL, file paths, tokens or tool internals.
- **Validation error keys** are camelCase JSON paths of the request body with 0-based indexes: `name`, `targetGroupIds`, `tasks[3].id`, `tasks[3].name`, `tasks[3].params.dest`, `tasks[3].condition`; a nested key continues the path (`tasks[0].params.<opt>.<key>`, `tasks[0].params.<opt>[1].<key>`). An error of the body as a whole (unparsable or empty body) uses the key `""`. The web form maps them to controls ([frontend.md](frontend.md)).
- Tool findings (syntax-check, ansible-lint) are **not** errors of the API – they are returned as `ValidationRun.issues` with `taskPosition` (1-based) and `field`. Note the deliberate difference: error keys use 0-based array indexes (`tasks[0]`), issues use 1-based positions (`taskPosition: 1` = the same task). Test the mapping.

### 6.1 Producing the error shape (implementation)

The contract requires `code` and `traceId` on **every** error. Several framework components do not produce that by default – each needs explicit handling:

| Source | Default behaviour | Required handling |
|---|---|---|
| Authentication challenge (401) and authorization failure (403) | Empty body (+ `WWW-Authenticate` for 401) | **One** custom `IAuthorizationMiddlewareResultHandler` writes both bodies. `Challenged` → `await context.ChallengeAsync()` (the scheme sets 401 and `WWW-Authenticate`), then write ProblemDetails `unauthorized`. `Forbidden` → 403 ProblemDetails `forbidden`. `JwtBearerEvents.OnChallenge` does **not** write a body (no `HandleResponse()`). Because the handler does not depend on the scheme, the same code runs with `TestAuthHandler` (authentication.md §8), whose challenge/forbid must not write a body either. |
| `[ApiController]` model validation (400) | `ValidationProblemDetails` without `code`; keys like `$.tasks[0].position` (JSON errors) or `Tasks[0].Name` (attribute errors), plus an entry keyed by the C# parameter name (`request`) | Register `SystemTextJsonValidationMetadataProvider` (`MvcOptions.ModelMetadataDetailsProviders`) so attribute errors use JSON names. `ApiBehaviorOptions.InvalidModelStateResponseFactory`: add `code = validation_failed`; keys are camelCase JSON paths without `$.` (`tasks[0].position`); an error of the body as a whole (unparsable or empty body, key `$`) uses the key `""`; no entry keyed by the C# parameter name. |
| Kestrel body limit (413) | `BadHttpRequestException`, no body | The limit stays in Kestrel (`KestrelServerOptions.Limits.MaxRequestBodySize`); the exception handler maps the exception to `payload_too_large`. The default `WebApplicationFactory` test server does not run Kestrel, so the 413 test runs against a real Kestrel host (`WebApplicationFactory` with Kestrel, .NET 10). |
| Status codes without a body: unmatched route (404), wrong method (405), unsupported `Content-Type` (415) | Empty body | `UseStatusCodePages()` with `AddProblemDetails` (writes through `IProblemDetailsService`); `CustomizeProblemDetails` sets `code` from the status when no code is set yet: 404 → `not_found`, 405 → `method_not_allowed`, 415 → `unsupported_media_type`. This also covers `[ApiController]` client error results (e.g. 415). |
| Rate limiter (429) | Empty 503 by default | `RejectionStatusCode = 429` + `OnRejected` writing `rate_limited` and `Retry-After`. **Wired in B4** together with the rate-limit policies; B1 has no rate limiter. |
| Unhandled exception (500) | Developer page / empty | `UseExceptionHandler` + `AddProblemDetails` → `internal_error` |
| Any of the above | – | `AddProblemDetails(o => o.CustomizeProblemDetails = …)` adds `traceId` (`Activity.Current?.Id ?? HttpContext.TraceIdentifier`) |

The Prism mock returns its own 401 when the `Authorization` header is missing; only the mock does that. Its body is an example generated from the `ProblemDetails` schema with placeholder values (observed with Prism 5.15.10: `"code": "validation_failed"`), so the frontend must not rely on `code` in mock 401 responses. Likewise, a request that violates the contract (wrong JSON type, missing required field, invalid query value) is answered by Prism itself: with the operation's documented **400**, but the body is a placeholder generated from the schema (observed with Prism 5.15.10: `"status": 0`, `"errors": {"property1": ["string"], …}`); an operation that documents no 400 gets Prism's own **422** instead. Only the real backend produces meaningful `errors` keys, so error-key mapping is tested against the backend or with unit-test fixtures, not against the mock.

### 6.2 Database errors (implementation)

Every rule is checked by the Application layer first ([database.md §4](database.md#4-invariants-where-each-one-is-enforced)); a database error reaching the API means a race or a bug. The unit of work translates PostgreSQL errors – from `SaveChangesAsync` **and** from the commit of an explicit transaction (deferred constraints are checked at `COMMIT`) – into application exceptions; the use case, which knows which statement it ran, maps them:

| Database error | Response | Log |
|---|---|---|
| `DbUpdateConcurrencyException` (the `xmin` of the version changed since it was read) | 409 `concurrency_conflict` | – |
| SQLSTATE `23505` on `host_groups_name_uq` | 409 `host_group_name_taken` | – |
| SQLSTATE `23505` on `playbook_versions_one_draft_uq` or `playbook_versions_number_uq` (two concurrent create-draft requests) | 409 `draft_already_exists` | – |
| SQLSTATE `23505` during a module import | 409 `module_import_failed` | – |
| SQLSTATE `23505` on `user_identities_issuer_subject_uq` | reload the identity ([authentication.md §4.1](authentication.md#41-just-in-time-provisioning)) | – |
| SQLSTATE `23514` raised by a **trigger** (no `ConstraintName`; the trigger function is named in `PostgresException.Where`), see the table below | 409 with the code below | warning |
| SQLSTATE `23514` from a **`CHECK` constraint** (`ConstraintName` set) – level 1 should have rejected the value | 500 `internal_error` | error |
| Any other database error, incl. a `23505` not listed above and a trigger case not listed below | 500 `internal_error` | error |

Trigger errors (SQLSTATE `23514`) and their codes:

| Trigger function | Case | Reachable from (race) | Code |
|---|---|---|---|
| `trg_pvtg_group_active` | a selected group is archived | `createPlaybook`, `createDraft`, `updateDraft` (group archived concurrently) | `host_group_archived` |
| `trg_draft_children_guard` | tasks or groups of a non-Draft | `updateDraft` (version submitted concurrently) | `version_not_draft` |
| `trg_playbook_versions_guard` | INSERT into an archived playbook | `createDraft` | `playbook_archived` |
| `trg_playbook_versions_guard` | UPDATE of a version that is no longer a Draft | `updateDraft` | `version_not_draft` |
| `trg_playbook_versions_guard` | DELETE of a non-Draft | `deleteDraft` | `version_not_draft` |
| `trg_playbook_versions_guard` | DELETE of version 1 | `deleteDraft` | `first_version_not_deletable` |
| `trg_playbook_versions_guard` | submit: playbook archived / no task or group / no successful validation of this YAML | `submitVersion` (B4) | `playbook_archived` / `validation_required` / `validation_required` |
| `trg_playbooks_guard` | archive while a version is InReview | `archivePlaybook` | `playbook_has_version_in_review` |
| `trg_validation_runs_check` | version no longer a Draft | `validateVersion` (B4) | `version_not_draft` |
| `trg_reviews_check` | version no longer InReview | `createReview` (B5) | `version_not_in_review` |

A trigger error is identified by its function (`PostgresException.Where`) **and** its message (B3b rule), not by the statement alone: one statement can hit several cases of one trigger – e.g. the submit `UPDATE` of `trg_playbook_versions_guard` has three distinct messages (archived playbook, no task or group, no successful validation), each mapped to its own code in the row above.

Not in the table (→ 500, error log): the role checks of `trg_playbook_versions_guard` and `trg_reviews_check` (provisioning refreshes `users.roles` from the token before every handler), restoring or deleting a playbook, and the append-only/immutable guards – no handler issues those statements.

**Testing (B3, criterion 7):** a forced trigger violation must go through a real endpoint. Use a `DbCommandInterceptor` registered only in the integration-test host that, right before the `INSERT INTO playbook_version_target_groups` of `createPlaybook`, archives the selected group on a **separate** connection (so the application check has already passed) → 409 `host_group_archived` ProblemDetails, nothing stored, one warning logged. The `CHECK` → 500 mapping is tested at the unit-of-work level (saving an entity that breaks a `CHECK`, created without level 1).

## 7. Paging, filtering, sorting

- Paged lists (`/playbooks`, `/audit-events`): query `page` (1-based, default 1), `pageSize` (default 20, max 100). Response `{items, page, pageSize, totalCount}`. Out-of-range page → empty `items`, not an error; `page` above 2147483647 (32-bit integer) → 400.
- Small dictionaries (`/modules`, `/host-groups`, `/playbooks/{id}/versions`, `/reviews/pending`, `/versions/{versionId}/validations`) return plain arrays.
- Filters are explicit query parameters from the contract; `search` is a case-insensitive substring match (`ILIKE`, input escaped); a `search` value with control characters (e.g. `%00`, `%0A`) is an invalid query value → 400 with the key `search` (B3b decision; PostgreSQL cannot take NUL in a text parameter). Unknown query parameters are ignored.
- Sorting (`/playbooks` only): `sort=<field>_<asc|desc>` from the allowed list in the contract; default `updatedAt_desc`. `/audit-events` has no `sort` parameter: always `occurredAt` descending. Ties are broken by `id` (ascending, in every list) to keep paging stable. `name_asc` / `name_desc` compare the lowercased name in byte order (`lower(name) COLLATE "C"`), independent of the database's default collation, then `id` (B3b decision).
- **`/audit-events` (B5):**
  - All filters are combined with AND. They are filters, not addressed resources: an unknown `playbookId`, or a `versionId` of another playbook, gives 200 with an empty page, never 404.
  - `from` is inclusive and `to` **exclusive**, so adjacent ranges never return an event twice. `from` later than `to` → 400 (key `to`); `from` = `to` → empty page. Both are RFC 3339 date-times with `Z` or an offset (`+` URL-encoded as `%2B`); a value without an offset or a date only → 400.
  - An unknown `action` (exact, case-sensitive) → 400.
  - Invalid query values (400, §3 step 2) win over the role rule (step 4): a non-Admin **must** pass `playbookId`, otherwise 403 – also when `versionId` is given. They read all events of that playbook, by any actor; host group and module events are visible only to an Admin.
- **`/reviews/pending` (B5):** versions InReview not created by the caller (also for an Admin), by `submittedAt` ascending, ties by `versionId` ascending; `targetGroups` in position order, including groups archived since the submit.

## 8. Downloads

`GET /versions/{versionId}/yaml`:
- `200`, `Content-Type: application/yaml; charset=utf-8`, `Content-Disposition: attachment; filename="<slug>-v<n>.yml"`.
- `slug` = the **current** playbook name (also for submitted versions, whose frozen YAML may carry an older name) lowercased (invariant culture), every run of characters outside `[a-z0-9]` replaced by `-`, trimmed of `-`, truncated to 60 characters, then trailing `-` trimmed again; fallback `playbook` when empty. Example: "Install nginx" v3 → `install-nginx-v3.yml`.
- Submitted versions return the frozen `generated_yaml`; Drafts return freshly generated YAML of the stored content (generation never fails, also for a Draft with level-1 problems – [ansible-integration.md §5](ansible-integration.md#5-yaml-generation)).
- Also add `X-Content-Sha256: <hex>` with the hash of the returned bytes (lets users verify an approved file). Both headers must be listed in the CORS exposed headers (authentication.md §3), otherwise the web app cannot read them.
- Downloading an **Approved** version writes audit `version.downloaded`.

## 9. Limits

| Limit | Value |
|---|---|
| Request body | 1 MB (Kestrel `MaxRequestBodySize`) → 413 `payload_too_large`; tested against a real Kestrel host (§6.1) |
| `pageSize` | ≤ 100 |
| Tasks per version / target groups | ≤ 200 / ≤ 10 |
| Validation rate | 10 requests per minute per user (fixed window) → 429 |
| Preview rate | 120 requests per minute per user (sliding window) → 429 |
| Tooling timeouts | per process 30 s; API → tooling HTTP timeout 75 s |
| `Retry-After` of the tooling errors | 10 s for both 503 codes (`ansible_service_unavailable`, `ansible_service_timeout`); the contract does not fix the value, the client shows it |

Use the built-in ASP.NET Core rate limiter (`AddRateLimiter`, partitioned by the token's `sub`). These two policies (validation, preview) are the only rate limits of the API (B4); there is no global or IP-based limiter. Where 429 ranks among the other errors and which requests count: §3 step 1c.

**Configuration (B4).** The thresholds are configurable in the section `RateLimiting` (environment variables `RateLimiting__…`); the defaults are the values of the table above, so no setting is needed:

| Key | Default | Allowed values |
|---|---|---|
| `RateLimiting:Validation:PermitLimit` | `10` | 1–100 000 |
| `RateLimiting:Validation:WindowSeconds` | `60` (fixed window) | 1–3600 |
| `RateLimiting:Preview:PermitLimit` | `120` | 1–100 000 |
| `RateLimiting:Preview:WindowSeconds` | `60` (sliding window) | 1–3600 |
| `RateLimiting:Preview:SegmentsPerWindow` | `6` (segments of 10 s) | 1–`WindowSeconds` |

The section is validated on start (`ValidateOnStart`, run by `Program.cs` before the migrations, like the `Auth` and `Tooling` options): a value outside its range or not a whole number stops the API with a clear message that names the key, its environment variable and the configured value. `Retry-After` of a 429 is the retry time the built-in limiter reports, otherwise the window of the endpoint's policy, rounded up to whole seconds (at least 1). It is an upper bound, not the exact remaining time: the fixed window reports a whole window (60 s) even when the current window ends sooner. The integration-test host raises both limits far above these values; `RateLimitTests` runs with the defaults.

## 10. OpenAPI and contract checks

- **Reference contract:** `agent-docs/reference/openapi.yaml`. Every API change starts by editing this file in a **separate documentation PR that is merged before the stage** (§11, `doc/WORKFLOW.md` G4); a stage PR never changes `agent-docs/reference/`. Keep examples valid against their schemas.
- **Nullable references:** fields like `review`, `condition`, `latestApprovedVersion` use `type: object` + `allOf: [$ref]` + `nullable: true` (OpenAPI 3.0 ignores `nullable` without a sibling `type`). This is the common OpenAPI 3.0 convention; ng-openapi-gen generates `T | null` for it. Every nullable property of a response schema is listed in `required` (present, possibly `null`), matching §1.
- **Generated document (stage B6 – not implemented before):** the API will expose `/openapi/v1.json` in Development via `Microsoft.AspNetCore.OpenApi`, configured with `options.OpenApiVersion = Microsoft.OpenApi.OpenApiSpecVersion.OpenApi3_0` (.NET 10 defaults to 3.1). Endpoint names, tags, status codes and schemas should match the reference. Until B6, operationIds are checked by `EndpointNameTests` (§2).
- **CI check (B6):** generate the document at build time (`Microsoft.Extensions.ApiDescription.Server`) and run `oasdiff breaking agent-docs/reference/openapi.yaml <generated.json>`. Breaking differences (missing endpoint, removed required property, changed type) fail the build. If a finding is a false positive, document it next to the CI step.
- **Frontend client:** `ng-openapi-gen` generates the Angular client from the reference file (never from the running backend).
- **Mock:** `npx @stoplight/prism-cli@5.15.10 mock agent-docs/reference/openapi.yaml -p 4010 --multiprocess=false` (5.15.x crashes in multiprocess mode) serves the examples; it requires an `Authorization` header (any value) and returns 401 without it.

## 11. Changing the contract
1. In a separate documentation branch and PR (`doc/WORKFLOW.md` G4): edit `reference/openapi.yaml` (+ this file if a convention changes).
2. Validate it (`redocly lint`: 0 errors, no new warnings), regenerate the Angular client (`npm run api:generate`, committed in the same PR, AD-16) and describe the change under "API changes".
3. Merge that PR **before** the stage that implements it starts; the stage PR never changes `agent-docs/reference/`.
4. Implement the backend changes in the stage; the contract check (B6) must pass.
