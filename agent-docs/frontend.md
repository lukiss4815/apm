# Web Frontend (Angular)

> **Read this when:** you work in `./web`.
> **Related:** [api.md](api.md) · [authentication.md §5](authentication.md#5-token-handling-in-clients) · [ansible-integration.md §4](ansible-integration.md#4-from-module-definition-to-form-and-back) (form mapping) · [workflow.md](workflow.md) · [implementation-stages.md §4](implementation-stages.md#4-web-frontend-stages-angular-web)

## 1. Principles
1. **The backend decides.** Show an action only if it is in `allowedActions`; use roles from `/me` only for navigation (e.g. the Admin menu). Never re-implement permission or state rules. Exception: `Download` is always allowed ([api.md §5](api.md#5-allowedactions)), so list rows (version history) and the playbook header (latest approved version) may offer it without loading the detail resource (D-15).
2. **The contract is the client.** The API client is generated from `agent-docs/reference/openapi.yaml` with ng-openapi-gen into `src/app/api/generated/`. Never edit generated files; regenerate after contract changes (`npm run api:generate`) and commit the result – CI fails if the committed client differs from the contract (architecture.md AD-16).
3. **No YAML in the client.** YAML always comes from the API: the editor preview from `previewVersionYaml` (`POST /versions/{id}/preview`), read-only views from `downloadVersionYaml` (`GET /versions/{id}/yaml`, §5). Preview regenerates with the current playbook name, so it cannot show the frozen YAML of a submitted version.
4. **Literal values.** Forms send plain values. The UI must say that `{{ }}` is shown literally and is not a variable.

## 2. Stack
| Concern | Choice |
|---|---|
| Framework | Angular 22 (project created in stage F0 with `ng new`), standalone components, signals; keep the CLI defaults of the generated project (zoneless change detection, Vitest) |
| UI | Angular Material + CDK (drag & drop for tasks) |
| Forms | Typed Reactive Forms (`FormGroup`/`FormControl`) – stable and suited to dynamic forms. Do not use experimental form APIs. |
| HTTP | `HttpClient` + generated client; one interceptor for errors |
| Auth | `angular-auth-oidc-client` (code flow + PKCE, refresh tokens; scope `openid profile email`, never `offline_access`; `secureRoutes` = API base URL with a trailing slash – [authentication.md §5](authentication.md#5-token-handling-in-clients)) |
| Tests | Vitest (CLI default); Playwright e2e optional |
| Tooling | Node version from `web/.nvmrc`, npm version from `packageManager` in `web/package.json` (CI uses both); npm install scripts stay blocked and are not approved – the prebuilt platform binaries are used |

Do not add state-management libraries (NgRx etc.) in the MVP; services with signals are enough.

**Bundle budget** (`angular.json`, `production`): initial **warning 700 kB**, error 1 MB (raw size). Reason: `angular-auth-oidc-client` (≈140 kB) and the Material shell (toolbar, button, menu, snack-bar + CDK overlay, ≈165 kB) must be eager; F2 is ≈659 kB initial (F1: ≈581 kB, F0: ≈220 kB). The remaining ≈40 kB are headroom, not room for features: every feature stays lazy (§3), and a warning means something eager was added that should not be. Import Material components as standalone directives (`MatButton`, `MatMenu`, …), not whole NgModules.

*Lazy code still grows `main`.* esbuild assigns code to chunks per **file**: a library file that `main` already imports (e.g. `@angular/common`, CDK overlay/a11y/scrolling, Material button) is placed in `main` as a whole, including the parts only lazy routes use. So using a Material/CDK/common part in a lazy feature can grow the initial bundle without any eager import of app code. Measured on F1 (one lazy route with a single component, `main` 573.2 kB): `DatePipe` +13.6 kB, `MatSelect` +11.7 kB, `MatPaginator` +31.7 kB. The F2 growth (+78 kB initial) is this effect; no app code of `features/` or `shared/` is in `main` (checked with `ng build --stats-json`). **Rule:** a stage that adds a Material component reports the initial size before and after in its report.

## 3. Structure
```
web/src/app/
├── api/generated/            # ng-openapi-gen output (do not edit)
├── core/                     # auth config, API base URL, error interceptor, ProblemDetails helpers, guards
├── shared/                   # yaml-viewer, ansible-markup pipe, status chip, confirm dialog
└── features/
    ├── playbooks/            # list, playbook page, version history, version view
    ├── editor/               # draft editor: settings, task list, task form, preview, validation panel
    ├── reviews/              # pending list, review page
    └── admin/                # host groups, modules, audit log
```
Lazy-load each feature via routes. Route guards check authentication (and the Admin role for `admin/`), nothing else. Version URLs use **one** top-level `versions` route: its child `:id` (read-only version view) is lazy-loaded from `features/playbooks`, its child `:id/edit` (draft editor, F3) from `features/editor`.

## 4. Environments
| Name | API | Auth |
|---|---|---|
| `local` = `src/environments/environment.ts`, used by the default `development` configuration (`ng serve`) and by `production` (`ng build`). There is **no** `local` configuration – do not use `-c local`. | `http://localhost:5080` | Keycloak `http://localhost:8080/realms/apm`, client `apm-web` |
| `mock` (`ng serve -c mock` = `development,mock`) | `http://localhost:4010` (Prism) | No Keycloak (see below). Only via `fileReplacements` in the `mock` configuration; never in a production build. |

**Mock mode.** The mock auth service supplies only the token (`Authorization: Bearer mock` – Prism only checks that the header exists) and a configurable mock user name (`author` by default, `admin`). An HTTP interceptor that exists only in the `mock` configuration adds `Prefer: example=<user>` to **`GET /api/v1/me` only**, so Prism returns that named example (`author`: Author; `admin`: Author, Reviewer, Admin – `openapi.yaml`). Never send the header to other operations: Prism answers 404 (`exampleKey … does not exist`) for an operation without that named example (verified with Prism 5.15.10). Roles still come **only** from `/me` – the mock auth service never supplies roles. Both the mock auth service and the mock interceptor are provided through `fileReplacements`; the production build contains neither.

## 5. Screens
| Route | Content | API |
|---|---|---|
| `/playbooks` | Table with search, status filter, sort, paging; "New playbook" if the user has Author (dialog: name, description, target groups) | `listPlaybooks`, `createPlaybook`, `listHostGroups` |
| `/playbooks/:id` | Header (name, owner, target groups, latest approved with download), version history (download per row), actions from `allowedActions`: Update name/description, Archive, Create draft (until F3 it opens `/versions/:id`, from F3 `/versions/:id/edit`) | `getPlaybook`, `listVersions`, `updatePlaybook`, `archivePlaybook`, `createDraft`, `downloadVersionYaml` |
| `/versions/:id` | Read-only version: tasks, YAML (see *YAML in read-only views*), validation state (`validation` of the version), review. The validation runs history is added in F4. | `getVersion`, `downloadVersionYaml` (F4: `listValidations`) |
| `/versions/:id/edit` | Draft editor (§6) | `getVersion`, `updateDraft`, `previewVersionYaml`, `validateVersion`, `submitVersion`, `deleteDraft` |
| `/reviews` | Pending reviews (oldest first) | `listPendingReviews` |
| `/reviews/:versionId` | YAML, tasks, validation, decision form (comment required for reject) | `getVersion`, `createReview` |
| `/admin/host-groups`, `/admin/modules`, `/admin/audit` | Admin screens | host group, module and audit endpoints |

**YAML in read-only views (D-15).** The frozen YAML exists only through `downloadVersionYaml`, and downloading an **Approved** version writes the audit event `version.downloaded` ([api.md §8](api.md#8-downloads)). Therefore:
- Draft, InReview and Rejected versions: the view loads the YAML automatically (no audit event).
- Approved versions: the YAML is loaded only after an explicit "Show YAML" action; that action counts as a download (`version.downloaded`), and the button says so. The download button writes the same event. After "Show YAML" the Download button saves the already loaded copy (no second request), so one user action writes one `version.downloaded`.

**Downloads.** The generated `downloadVersionYaml` requests `responseType: 'blob'` although its type says `string`: the body is a `Blob` (save it as a file, or read it with `Blob.text()` for display). The file name comes from `Content-Disposition` (`filename="…"`); when the header is missing or unusable (e.g. the Prism mock), use `playbook-v<n>.yml`. An error response of the download also has a `Blob` body: parse it as JSON before mapping (§7), so `code`, `detail` and `traceId` are not lost. The contract lists only 401 and 404 for the download – do not add handling for codes it does not document.

## 6. Draft editor
Layout (desktop): left – task list; center – selected task form; right – YAML preview. Top bar – play settings (target groups, `become`, `gather_facts`), Save, Validate, Submit, Discard.

- **Task list:** CDK drag & drop plus "move up/down" buttons (keyboard accessible). Add task = choose module from the catalog (search by FQCN/description), enter name.
- **Task form** (built from `GET /modules/{fqcn}`, cached per FQCN):
  - controls per [ansible-integration.md §4.1](ansible-integration.md#41-form-mapping-contract-between-api-metadata-and-the-client); `basicOptions` first, the rest under *Advanced options*;
  - multi-line textarea for `copy.content`, `blockinfile.block`, `debug.msg` (client constant);
  - `default` shown as hint, never pre-filled; unset controls are **omitted** from `params` (no `null`, `""`, `[]`);
  - `constraints` shown as hints ("Set either content or src");
  - condition editor: fact select, operator select, value input (pattern `^[A-Za-z0-9._-]{1,64}$`); disabled with a hint when `gatherFacts` is off;
  - task `become` (inherit / yes / no), `changedWhen` (not set / true / false) – show a hint for `command`/`shell`.
- **Option descriptions:** render Ansible markup with a pipe that produces text and safe elements only: `O(x)`/`V(x)`/`C(x)` → `<code>`, `I(x)` → italic, `B(x)` → bold, `U(url)`/`L(text,url)` → link with `rel="noopener"` (http/https only), `M(fqcn)` → code. Never bind raw description text with `innerHTML`.
- **Preview:** on every change, debounce 300 ms, `switchMap` to `previewVersionYaml` (cancels the previous call). Show `errors` inline (same mapping as save errors). Monospace, read-only, copy button.
- **Save:** sends the full state + `rowVersion`. 400 → map `errors` keys (`tasks[2].params.state` → task index 2, control `state`; `tasks[2].condition` → condition editor; `targetGroupIds` → group selector) and show a summary. 409 `concurrency_conflict` → dialog: reload the latest version (local changes lost) or keep editing and copy values manually.
- **Validate:** disabled while there are unsaved changes (validation runs on the saved Draft). Show both runs; issues grouped by task (`taskPosition`), errors vs warnings, click → select task/field.
- **Submit:** shown when `Submit` ∈ `allowedActions`; confirm dialog stating that the version becomes immutable.
- **Leaving with unsaved changes:** `CanDeactivate` guard asks for confirmation.

## 7. Error handling (interceptor)
| Status | Behaviour |
|---|---|
| 401 | The library does not retry on 401. Once per request and only for API URLs (never Keycloak): `forceRefreshSession()`, then retry the request once; if the refresh or the retry fails with 401 → `authorize()` ([authentication.md §5](authentication.md#5-token-handling-in-clients)) |
| 403 | Snackbar "You are not allowed to do this" (+ `detail`); reload the resource (its `allowedActions` may have changed) |
| 404 | Not-found page – only for the **main resource of the route** (e.g. `getPlaybook` on `/playbooks/:id`). Secondary requests (a sub-list, a download, the YAML of a version) opt out with the `HttpContextToken` `SKIP_NOT_FOUND_PAGE` and handle 404 themselves (`doc/PROGRESS.md` #23) |
| 409 | Show `detail`; for `concurrency_conflict` the editor dialog; reload the resource |
| 429 | "Too many requests, try again in N s" (from `Retry-After`) |
| 503 | "The Ansible service is unavailable, try again in N s" (N from `Retry-After`, 10 s – api.md §9). Generic text: 503 comes from validation **and** module import, with `ansible_service_unavailable` or `ansible_service_timeout` |
| other | Generic error with `traceId` for bug reports |

The body of an error is ProblemDetails JSON, except for requests with `responseType: 'blob'` (the YAML download, §5): there it is a `Blob` that must be parsed as JSON first.

## 8. Tests (minimum)
- Form factory: for each of the 21 modules, the form builds; required/choices/types map correctly (fixtures: saved `GET /modules/{fqcn}` responses).
- Params serializer: unset values omitted; list/dict/number/bool conversions.
- Error-key mapper: `tasks[i].params.x`, `tasks[i].condition`, `targetGroupIds`, `name`.
- Markup pipe: markup rendered, HTML in descriptions escaped, `javascript:` links dropped.

## 9. UI language
English (decided, `doc/DECISIONS.md` D-07): matches the API messages; no i18n in the MVP.
