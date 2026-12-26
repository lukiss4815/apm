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

**Bundle budget** (`angular.json`, `production`): initial **warning 700 kB**, error 1 MB (raw size). Reason: `angular-auth-oidc-client` (≈140 kB) and the Material shell (toolbar, button, menu, snack-bar + CDK overlay, ≈165 kB) must be eager; F2 is ≈659 kB initial (F1: ≈581 kB, F0: ≈220 kB). The remaining ≈40 kB are headroom, not room for features: every feature stays lazy (§3). A warning is a stop-and-check point, not proof of an eager import (lazy code also grows `main`, see below): confirm with `ng build --stats-json` that no app code of `features/` or `shared/` is in `main`, then decide. Import Material components as standalone directives (`MatButton`, `MatMenu`, …), not whole NgModules.

*Lazy code still grows `main`.* esbuild assigns code to chunks per **file**: a library file that `main` already imports (e.g. `@angular/common`, CDK overlay/a11y/scrolling, Material button) is placed in `main` as a whole, including the parts only lazy routes use. So using a Material/CDK/common part in a lazy feature can grow the initial bundle without any eager import of app code. Measured on F1 (one lazy route with a single component, `main` 573.2 kB): `DatePipe` +13.6 kB, `MatSelect` +11.7 kB, `MatPaginator` +31.7 kB. The F2 growth (+78 kB initial) is this effect; no app code of `features/` or `shared/` is in `main` (checked with `ng build --stats-json`). **Rule:** a stage that adds a Material component reports the initial size before and after in its report.

*Budget for F3 (D-18, `doc/PROGRESS.md` #30).* The budget stays 700 kB / 1 MB. Each F3 part (F3a, F3b, F3c) reports the initial size before and after and confirms with `--stats-json` that no `features/`/`shared/` code is in `main`. What costs initial size is not the size of a lazy component but the exports it uses **for the first time** from files `main` already contains (`@angular/core`, `@angular/common`, CDK overlay/a11y/scrolling): CDK drag & drop itself lands in the editor chunk, because everything it needs from shared files is already in `main` (estimate ≈ +0.5–3 kB initial). So the editor reuses the Material parts F2 already uses (`MatSelect`, `MatSlideToggle`, `MatFormField`/`MatInput`, `MatDialog`, `MatTooltip`), uses **no new `@angular/common` pipes** (`keyvalue`, `json`, `number`, `async`, … – use `computed` signals; `DatePipe` alone was +13.6 kB) and no `MatList`. **Stop rule:** if F3a adds more than 10 kB initial, or the initial size is ≥ 680 kB after F3c, stop; a new AD row decides the budget before F4.

## 3. Structure
```
web/src/app/
├── api/generated/            # ng-openapi-gen output (do not edit)
├── core/                     # auth config, API base URL, error interceptor, ProblemDetails helpers, guards
├── shared/                   # yaml-viewer, ansible-markup parser + renderer, status chip, confirm dialog
└── features/
    ├── playbooks/            # list, playbook page, version history, version view
    ├── editor/               # draft editor: settings, task list, task form, preview, validation panel
    ├── reviews/              # pending list, review page
    └── admin/                # host groups, modules, audit log
```
Lazy-load each feature via routes. Access guards (`canActivate`/`canMatch`) check authentication (and the Admin role for `admin/`), nothing else. The editor's `canDeactivate` guard only asks about unsaved changes (§6). Permission checks such as `Edit` are made in the component from `allowedActions` (§1), never in a guard. Version URLs use **one** top-level `versions` route: its child `:id` (read-only version view) is lazy-loaded from `features/playbooks`, its child `:id/edit` (draft editor, F3) from `features/editor`. The router runs with `canceledNavigationResolution: 'computed'` (`app.config.ts`): when the `canDeactivate` guard refuses browser Back or Forward, the router returns to the history entry of the editor; the default `'replace'` would overwrite the entry the browser has already moved to.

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
| `/playbooks/:id` | Header (name, owner, target groups, latest approved with download), version history (download per row), actions from `allowedActions`: Update name/description, Archive, Create draft. Until F3c, Create draft and the "Open draft" link open `/versions/:id`; from F3c (when saving works) both open `/versions/:id/edit` | `getPlaybook`, `listVersions`, `updatePlaybook`, `archivePlaybook`, `createDraft`, `downloadVersionYaml` |
| `/versions/:id` | Read-only version: tasks, YAML (see *YAML in read-only views*), validation state (`validation` of the version), review. From F3c: "Edit draft" (opens `/versions/:id/edit`) if `Edit` ∈ `allowedActions`, and "Discard draft" (`deleteDraft`, with a confirm dialog, then `/playbooks/:playbookId`) if `Delete` ∈ `allowedActions` – here too, because an Admin who is not the version author has `Delete` but no `Edit` and never reaches the editor. The validation runs history is added in F4. | `getVersion`, `downloadVersionYaml`, F3c: `deleteDraft` (F4: `listValidations`) |
| `/versions/:id/edit` | Draft editor (§6) | `getVersion`, `listHostGroups`, `listModules`, `getModule`, `updateDraft`, `previewVersionYaml`, `validateVersion`, `submitVersion`, `deleteDraft` |
| `/reviews` | Pending reviews (oldest first) | `listPendingReviews` |
| `/reviews/:versionId` | YAML, tasks, validation, decision form (comment required for reject) | `getVersion`, `createReview` |
| `/admin/host-groups`, `/admin/modules`, `/admin/audit` | Admin screens | host group, module and audit endpoints |

**YAML in read-only views (D-15).** The frozen YAML exists only through `downloadVersionYaml`, and downloading an **Approved** version writes the audit event `version.downloaded` ([api.md §8](api.md#8-downloads)). Therefore:
- Draft, InReview and Rejected versions: the view loads the YAML automatically (no audit event).
- Approved versions: the YAML is loaded only after an explicit "Show YAML" action; that action counts as a download (`version.downloaded`), and the button says so. The download button writes the same event. After "Show YAML" the Download button saves the already loaded copy (no second request), so one user action writes one `version.downloaded`.

**Downloads.** The generated `downloadVersionYaml` requests `responseType: 'blob'` although its type says `string`: the body is a `Blob` (save it as a file, or read it with `Blob.text()` for display). The file name comes from `Content-Disposition` (`filename="…"`); when the header is missing or unusable (e.g. the Prism mock), use `playbook-v<n>.yml`. An error response of the download also has a `Blob` body: parse it as JSON before mapping (§7), so `code`, `detail` and `traceId` are not lost. The contract lists only 401 and 404 for the download – do not add handling for codes it does not document.

## 6. Draft editor
Layout (desktop): left – task list; center – selected task form; right – YAML preview. Top bar – play settings (target groups, `become`, `gather_facts`), Save, Validate, Submit, Discard.

Parts (D-18): **F3a** – route, layout, top bar, task list, add/remove/reorder, editor state, unsaved-changes guard; **F3b** – task form, condition, markup renderer; **F3c** – preview, save, error mapping, conflict dialog, discard, entry links (§5). The task **name** field (required, single line, max 200 characters) and the read-only FQCN above the module form belong to F3a.

- **Access and actions:** the editor needs `Edit` ∈ `allowedActions` of `getVersion`. Without it (not a Draft, another user's Draft, archived playbook, Author role lost, an Admin who is not the version author) the component redirects with `replaceUrl` to `/versions/:id` – the check is in the component, not in a guard (§3). Buttons and actions: **Save** = `Edit`, **Validate** = `Validate`, **Submit** = `Submit`, **Discard** = `Delete` (absent for version 1, so hidden there). F3a renders them from `allowedActions` but disabled; F3c enables Save and Discard, F4 Validate and Submit. Discard asks for confirmation, calls `deleteDraft` and then opens `/playbooks/:playbookId` without the unsaved-changes dialog.
- **Target groups:** load `listHostGroups` with `includeArchived=true` (honoured for every role). Offer only active groups for adding. A group already in the Draft that is archived stays selected and is marked "archived" – it can be removed but not added again (workflow.md §5; submit fails with 409 `host_group_archived` while it is there). Keep the **stored order** (`hosts:` is emitted in this order, ansible-integration.md §5.2) and append new groups at the end – `MatSelect` with multiple selection sorts its value by option order unless given a `sortComparator` (or an equivalent control is used). No reorder UI in the MVP.
- **Task list:** CDK drag & drop plus "move up/down" buttons (keyboard accessible). Add task = choose a module from `listModules` (enabled modules only; search by FQCN/description), enter a name. `shortDescription` may contain Ansible markup: F3a shows it by interpolation (raw text), from F3b through the markup renderer. Every task has a **client key** (created when the form is built or the task is added) that stays the same through reordering; it identifies the task in the snapshots below.
- **Task form** (built from `GET /modules/{fqcn}`, cached per FQCN):
  - controls per [ansible-integration.md §4.1](ansible-integration.md#41-form-mapping-contract-between-api-metadata-and-the-client); `basicOptions` first, the rest under *Advanced options*;
  - multi-line textarea for `copy.content`, `blockinfile.block`, `debug.msg` (client constant);
  - `default` shown as hint, never pre-filled; unset controls are **omitted** from `params` (no `null`, `""`, `[]`);
  - choices: the options of a select come from `choices`, **in that order**; `choiceDescriptions[String(choice)]` is only looked up as the hint – never iterate `choiceDescriptions` (a `jsonb` object, its key order is lost, `doc/PROGRESS.md` #14);
  - `constraints` shown as hints ("Set either content or src");
  - **numbers:** `int`/`float` options use a text input with `inputmode="numeric"` (`int`) or `inputmode="decimal"` (`float`) and the client's own parsing, **not** `<input type="number">` – the browser reports letters in a number input as an empty value (Angular gets `null`), so invalid text could not be told from an unset option and would be omitted silently. Empty (after trimming) → unset, omitted, no error. Text that does not parse as the JSON type → error on the field: `int` = an optional sign and digits whose value is a **safe JavaScript integer** (`Number.isSafeInteger`, |n| ≤ 2^53 − 1 = 9007199254740991) – a larger integer such as `9007199254740993` is treated as unconvertible (error on the field, Save blocked), never rounded, because a JavaScript number cannot hold it exactly and the JSON body would carry another value; `float` = a finite decimal number. The client limit is stricter than level 1 on purpose: the backend rule stays "a JSON integer within 64 bits" (ansible-integration.md §4.3), the client only refuses values it cannot represent;
  - **client validators and Save:** a control holding text that cannot be converted to its JSON type (the number rule above) **blocks Save** with the error on that field, and the serializer omits that option (so the preview omits it too). Every other client validator (required, pattern, length) shows its error but does **not** block Save – level 1 owns the rules and its 400 is mapped to the fields;
  - options of a disabled module: `getModule` returns 200 with `isEnabled: false` (api.md §2) – the form renders and the task shows a warning that the module is disabled (save then reports `tasks[i].moduleFqcn`). A stored param whose option is not in `options` (e.g. removed by a re-import, workflow.md §5) is shown as a read-only row "option `x` no longer exists" with a Remove button; it is kept in `params` until removed (save reports `tasks[i].params.x`);
  - condition editor: fact select, operator select, value input (pattern `^[A-Za-z0-9._-]{1,64}$`); when `gatherFacts` is off it is **disabled with a hint, and an existing condition is kept** – the serializer reads it with `getRawValue()` (a disabled control is missing from `.value`), so save reports `tasks[i].condition`; a "Clear condition" button stays enabled;
  - task `become` (inherit / yes / no), `changedWhen` (not set / true / false) – show a hint for `command`/`shell`.
- **Option descriptions:** render Ansible markup with a parser in `shared/` that returns **tokens** (`text`, `code`, `italic`, `bold`, `link`) and a small component that renders them with interpolation and `@for` – no `[innerHTML]` at all, so HTML in descriptions is text by construction. Markers: `O(x)`/`V(x)`/`C(x)`/`M(fqcn)`/`E(x)`/`RV(x)` → code (`O(name=value)` keeps its text), `I(x)` → italic, `B(x)` → bold, `U(url)`/`L(text,url)` → link with `rel="noopener"` (http/https only; any other scheme → plain text). `RV(` is matched before `V(`, and a marker counts only at a word boundary (not after a letter, digit or `_`, so `TMP(S)` is no marker). Unknown markers stay plain text.
- **Preview** (F3c): on every change, debounce 300 ms, `switchMap` to `previewVersionYaml` (cancels the previous call). The request sets `SKIP_ERROR_NOTIFICATION` and `SKIP_NOT_FOUND_PAGE` (§7): any error shows "Preview unavailable" in the panel and keeps the last YAML. 429: retry once after `Retry-After` (seconds); a newer change cancels that retry. Show `errors` inline (same mapping as save errors). Monospace, read-only, copy button.
- **Unsaved changes:** the **snapshot** is the serialized editor state (the body that save would send, without `rowVersion`). It is taken after the form is built from the loaded version and, after a successful save, it is the state that was **sent** – not the response, which the server normalizes (ansible-integration.md §4.2). *Dirty* = the current serialized state ≠ the snapshot (so reorder-and-back is not dirty, and a `FormArray` move without `markAsDirty` is still detected). `canDeactivate` asks for confirmation when dirty; a `beforeunload` handler covers closing or reloading the tab (and the login redirect after a failed 401 refresh). Discard and "reload the latest version" skip the dialog.
  - *Logout:* the shell first navigates to `/playbooks`, so the guard asks. "Stay" stops the logout (session and changes are kept); in every other case – "leave", a skipped or a failed navigation – the logout goes on.
  - *Login redirect after a failed refresh:* the browser prompt (`beforeunload`) asks. After "stay" the changes are kept, and a later 401 can start the login again ([authentication.md §5](authentication.md#5-token-handling-in-clients)). **Known limit:** the session has expired, so the changes cannot be saved until the user logs in again, and the login reloads the page (the changes are lost). F3c must handle this in its save error.
- **Save** (F3c): sends the full state + `rowVersion` and keeps the sent snapshot with the client key of each task. Allowed while client validators fail, except for the unconvertible values above. Success: apply the new task ids (by array index of the **sent** snapshot → client key) and the new `rowVersion`, without rebuilding the form; the sent snapshot becomes the snapshot, so edits made while the request ran stay dirty. 400 → map each `errors` key through the sent snapshot (index → client key, not the current index) and show a summary:
  - `targetGroupIds` → group selector; `tasks` and `""` → summary;
  - `tasks[i]`, `tasks[i].name`, `tasks[i].moduleFqcn`, `tasks[i].id`, `tasks[i].position` → that task (name field / task header);
  - `tasks[i].params.<opt>`, also with a suffix (`.<key>`, `[n].<key>`) → control `<opt>`, or the task's summary if no such control exists;
  - `tasks[i].condition` → condition editor.

  409 `concurrency_conflict`, **403**, and **any other 409** (`version_not_draft`, `playbook_archived`, `host_group_archived`, …) → the same dialog: reload the latest version (local changes lost) or keep editing and copy values manually; the editor never reloads automatically (§7). 413 and status 0 (§7): the editor adds to its summary that a very large draft (request body over 1 MB) can also cause this; local state is kept (`doc/PROGRESS.md` #12).
- **Validate:** disabled while there are unsaved changes (validation runs on the saved Draft). Show both runs; issues grouped by task (`taskPosition`), errors vs warnings, click → select task/field.
- **Submit:** shown when `Submit` ∈ `allowedActions`; confirm dialog stating that the version becomes immutable.
- **Mock:** the mock only renders the editor. `getModule` always returns the `copy` example (every task looks like `copy`), `updateDraft` returns a schema placeholder (tasks with `moduleFqcn: "string"` – never apply it in mock mode), preview always returns the same YAML, and Prism answers 400 to a body that breaks a schema limit, e.g. an empty task name (api.md §4, §6.1). Forms, preview, save and error mapping are verified against the backend.

## 7. Error handling (interceptor)
| Status | Behaviour |
|---|---|
| 401 | The library does not retry on 401. Once per request and only for API URLs (never Keycloak): `forceRefreshSession()`, then retry the request once; if the refresh or the retry fails with 401 → `authorize()` ([authentication.md §5](authentication.md#5-token-handling-in-clients)) |
| 403 | Snackbar "You are not allowed to do this" (+ `detail`); the caller reloads the resource (its `allowedActions` may have changed) – **except editor save**, which shows its dialog instead (§6) |
| 404 | Not-found page – only for the **main resource of the route** (e.g. `getPlaybook` on `/playbooks/:id`). Secondary requests (a sub-list, a download, the YAML of a version, the editor's preview, `getModule`, `listHostGroups`, `listModules`) opt out with the `HttpContextToken` `SKIP_NOT_FOUND_PAGE` and handle 404 themselves (`doc/PROGRESS.md` #23) |
| 409 | Show `detail`, except for `concurrency_conflict` (the editor dialog); the caller reloads the resource – **except editor save**, where every 409 opens the editor dialog and nothing reloads automatically (§6) |
| 413 | "The request is too large (limit 1 MB)." |
| 429 | "Too many requests, try again in N s" (from `Retry-After`) |
| 503 | "The Ansible service is unavailable, try again in N s" (N from `Retry-After`, 10 s – api.md §9). Generic text: 503 comes from validation **and** module import, with `ansible_service_unavailable` or `ansible_service_timeout` |
| 0 (no response: network error, or the connection closed – a browser may see this instead of 413 for a large body) | "Connection failed. Please try again." |
| other | Generic error with `traceId` for bug reports |

**`SKIP_ERROR_NOTIFICATION`** (`HttpContextToken<boolean>`, default `false`, exported next to `SKIP_NOT_FOUND_PAGE`): a request that sets it gets **no snackbar for any status**; the caller shows the error itself. The 401 refresh-and-retry still runs, and the not-found page is controlled only by `SKIP_NOT_FOUND_PAGE` (set both to opt out of both). Used by the editor preview (§6). Editor save does **not** set it: the interceptor's message (e.g. 413, status 0, the `detail` of a 403/409) is shown, plus the editor's dialog or summary.

The body of an error is ProblemDetails JSON, except for requests with `responseType: 'blob'` (the YAML download, §5): there it is a `Blob` that must be parsed as JSON first.

## 8. Tests (minimum)
- Form factory: for each of the 21 modules, the form builds; required/choices/types map correctly (fixtures: saved `GET /modules/{fqcn}` responses); choices keep the order of `choices` (`ansible.builtin.file` `state`: `absent, directory, file, hard, link, touch`, not the `choiceDescriptions` key order).
- Params serializer: unset values omitted; list/dict/number/bool conversions; `"abc"` in an `int` option → error on the field and Save blocked; `9007199254740993` (2^53 + 1) in an `int` option → error on the field and Save blocked, not rounded; `9007199254740991` → accepted; an empty `int` option → omitted without an error; a condition of a disabled condition editor is kept (`getRawValue()`); a stored unknown option is kept until removed.
- Error-key mapper: `targetGroupIds`, `tasks`, `""`, `tasks[i]`, `tasks[i].name`, `tasks[i].moduleFqcn`, `tasks[i].id`, `tasks[i].position`, `tasks[i].params.x`, `tasks[i].params.x.y` / `tasks[i].params.x[1].y`, `tasks[i].condition`; mapping through the sent snapshot (a task moved after sending still gets its own errors, new ids and `rowVersion`).
- Editor state: reorder (drag & drop and buttons), dirty = serialized state ≠ snapshot (reorder-and-back is clean), target groups keep their order and append new ones, archived groups kept but not addable, redirect without `Edit`.
- Interceptor: `SKIP_ERROR_NOTIFICATION` suppresses the snackbar for every status but keeps the 401 retry; 413 and status 0 texts.
- Markup renderer: markup rendered (incl. `E()`, `RV()`, `O(a=b)`), word boundary (`TMP(S)` stays text), unknown markers as text, HTML in descriptions shown as text (`<img src=x onerror=alert(1)>`), `javascript:` links dropped.

## 9. UI language
English (decided, `doc/DECISIONS.md` D-07): matches the API messages; no i18n in the MVP.
