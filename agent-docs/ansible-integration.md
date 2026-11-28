# Ansible Integration

> **Read this when:** you work on the module catalog, the dynamic task form, parameter validation, YAML generation, validation (syntax-check / ansible-lint) or the Ansible tooling service.
> **Reference files:** [reference/modules.json](reference/modules.json) (module catalog config) · [reference/ansible-lint.yml](reference/ansible-lint.yml) (lint config) · [reference/examples/](reference/examples/) (golden generator test).
> **Related:** [architecture.md](architecture.md) (AD-3, AD-4, AD-5) · [api.md](api.md) · [frontend.md](frontend.md) (form rendering)

All facts marked **(verified)** were tested with ansible-core 2.22.0 and ansible-lint 26.11.0.

## 1. Principles

1. **APM never executes playbooks.** Ansible is used for two things only: reading module documentation (`ansible-doc`) and static validation (`ansible-playbook --syntax-check`, `ansible-lint`).
2. **All Ansible processes run in the isolated tooling service** (§7), never in the API container.
3. **Literal values only.** Every user-provided string is emitted with the YAML tag `!unsafe`, so Ansible never treats it as a Jinja template. Users cannot use variables, filters, lookups or loops in the MVP. Conditions are structured (§5.4).
4. **The backend owns YAML.** One deterministic generator produces the preview, the validated text, the frozen submitted text and the download.
5. **Validation is static.** A passing validation does not mean the playbook will work on real hosts; the review is the human check.

## 2. Supported versions

| Component | Version | Where pinned |
|---|---|---|
| Python | 3.13 (base image `python:3.13-slim`) | tooling Dockerfile |
| ansible-core | 2.22.0 | `backend/src/Apm.AnsibleTooling/requirements.txt` (`==`) |
| ansible-lint | 26.11.0 | same file |

Versions are exact pins. The versions actually used are stored with each import (`module_definitions.ansible_version`) and each validation run (`validation_runs.tool_version`).

### Upgrade procedure
1. Change the pins in one PR; rebuild the tooling image.
2. Run `Apm.AnsibleTooling.Tests` (inside the image) and the generator golden test (§5.7).
3. Deploy, then an Admin runs *Import modules* (`POST /api/v1/modules/import`).
4. Expect level-1 errors in existing **drafts** if options were removed or renamed; authors fix them. Submitted and approved versions are unaffected (their YAML is frozen).
5. Re-check `reference/modules.json` constraints against the new module sources (§3.3).

## 3. Module catalog

### 3.1 Supported modules (MVP)
21 modules from `ansible.builtin` – configured in `backend/config/modules.json` (copy of [reference/modules.json](reference/modules.json)):

| Group | Modules |
|---|---|
| Packages | `package`, `apt`, `dnf`, `pip` |
| Files | `copy`, `file`, `lineinfile`, `blockinfile`, `get_url` |
| Services | `service`, `systemd_service` |
| Users & system | `user`, `group`, `cron`, `hostname`, `reboot`, `wait_for` |
| Commands | `command`, `shell` |
| Source / diagnostics | `git`, `debug` |

Excluded on purpose: `template` and `unarchive` (need files next to the playbook), `uri` (secrets in headers/bodies are too likely), `include_*` / `import_*`, `set_fact`, `assert` and anything that only makes sense with variables.

### 3.2 `modules.json`
```json
{ "fqcn": "ansible.builtin.copy",
  "basicOptions": ["content", "src", "dest", "owner", "group", "mode"],
  "deniedOptions": [],
  "constraints": { "mutuallyExclusive": [["content", "src"]], "requiredOneOf": [["content", "src"]] } }
```
- `basicOptions` – shown at the top of the form, in this order. Also defines the emission order of params (§5.3).
- `deniedOptions` – never shown, always rejected. MVP list and reason:

| Option | Reason |
|---|---|
| `command.free_form`, `shell.free_form` | Pseudo-option for `- command: <text>`; APM always uses `cmd` |
| `debug.var` | Its value is evaluated as a Jinja expression even without braces |
| `user.password`, `user.ssh_key_passphrase`, `get_url.url_password` | Secrets must not be stored in APM or exported in plain YAML |
| `get_url.headers` | Typically carries `Authorization` tokens – the same reason `uri` is excluded |

URL values (`get_url.url`, `git.repo`) must not contain credentials either – checked by level 1 (§4.3).

- `constraints` – rules between options, copied from each module's `argument_spec` in the ansible-core 2.22 sources (**ansible-doc does not expose them**). Option names are the documented canonical names (e.g. apt's spec says `package`, the documented name is `name`).

### 3.3 Import pipeline (`POST /api/v1/modules/import`, Admin)
1. API reads `modules.json`, calls tooling `POST /v1/module-docs` with the FQCN list.
2. Tooling runs `ansible-doc -j -t module <fqcn…>` and returns the `doc` object per module. **(verified)** Unknown modules only produce a warning and exit code 0 – the tooling compares requested vs returned keys and reports `missing`.
3. API normalizes each module (§3.4), removes denied options and upserts `module_definitions` (`fqcn`, `short_description`, `options_schema` = the normalized options without denied options, `constraints` = the module's `constraints` from `modules.json` or `{}`, `basic_options`, `denied_options`, `ansible_version`, `imported_at`). `is_enabled` is kept on re-import (new modules start enabled).
4. The import is **all-or-nothing** (one transaction). It fails with 409 `module_import_failed` (ProblemDetails `detail` names the problem; nothing is changed) when the configuration does not match the installed Ansible: a module reported in `missing` by the tooling, or a basic/denied/constraint option that does not exist in the imported docs. Tooling down or timed out → 503 `ansible_service_unavailable` / `ansible_service_timeout`.
5. Success returns `ModuleImportResult {imported, ansibleCore}` and writes one audit event `module.imported` (details: `{imported, ansibleCore}`).

### 3.4 Normalization of `ansible-doc` metadata **(verified shapes)**
| ansible-doc | Normalized `ModuleOption` |
|---|---|
| `type` missing (e.g. `package.name`, `package.state`) | `type: "str"` |
| `description`: list of paragraphs (always a list in 2.22, but accept a string) | list of strings |
| `choices` as a **list** | `choices` unchanged |
| `choices` as a **map** value → description (`file.state`, `dnf.use_backend`) | `choices` = keys (in order), `choiceDescriptions` = the map |
| `default` (any JSON type, may be `null`) | unchanged |
| `required`, `aliases`, `elements` | unchanged |
| `suboptions` | normalized recursively (none of the 21 MVP modules has them) |
| `version_added*`, `attributes`, `notes`, `examples` | dropped |

Storage: the normalized option map (denied options removed) is stored in `module_definitions.options_schema` and served unchanged as `ModuleDefinition.options`. `constraints` do not come from ansible-doc and are not part of that map: they are stored in the separate column `module_definitions.constraints` (`{}` when the module has none) and served as `ModuleDefinition.constraints`.

Types present in the 21 modules: `str`, `bool`, `int`, `float`, `path`, `raw`, `list` (elements `str` or `int`), `dict`. Option text may contain Ansible markup (`O(opt)`, `V(value)`, `C(code)`, `I()`, `B()`, `U()`, `L(text,url)`, `M(module)`); the API passes it through, the client renders it safely ([frontend.md](frontend.md)).

## 4. From module definition to form and back

### 4.1 Form mapping (contract between API metadata and the client)
| `ModuleOption` | Control | Value sent in `params` |
|---|---|---|
| `bool` | tri-state select *(not set / yes / no)*; if `required`, a toggle | `true` / `false` |
| `str` with `choices` | select (+ *not set* unless required); `choiceDescriptions` as hints | string from `choices` |
| `str` | text input (multi-line for long-text options, see [frontend.md](frontend.md)) | string |
| `path` | text input, monospace | string |
| `int` / `float` | number input (integer-only for `int`) | JSON number |
| `raw` | text input (hint for `mode`: write `0644`, quoted) | string |
| `list` (`elements: str`/`int`) | chip/tag input | JSON array |
| `dict` | key/value rows | JSON object with string values |
| anything else / `suboptions` | not rendered; shown as "not supported in APM" | – |

Common rules: `required` → required marker + client-side required validator; `default` → shown as placeholder/hint, **not pre-filled** (an unset option means "module default" and is not emitted); `basicOptions` first, the rest under *Advanced options* (alphabetical); `deniedOptions` never appear; `constraints` are shown as hints near the involved fields.

### 4.2 Parameter representation
`playbook_tasks.params` is a JSON object: keys = canonical option names, values = literal JSON values. Nothing else (no Jinja, no aliases). Example: `{"name": ["nginx"], "state": "present", "update_cache": true}`.

### 4.3 Level-1 validation (backend, own code) – runs on save, preview, validate and submit
Errors use keys relative to the request body; **task indexes are 0-based array indexes** (`tasks[2]` = third task). Messages are short English sentences.

| Check | Error key example |
|---|---|
| Playbook name 1–200 chars, no control characters (create/update playbook only – the save and preview bodies carry no name) | `name` |
| 1–10 distinct target groups, existing; archived groups only if already in this Draft | `targetGroupIds` |
| ≤ 200 tasks; `tasks[i].position == i + 1` | `tasks`, `tasks[3].position` |
| Task name 1–200 chars, single line | `tasks[0].name` |
| Module exists and is enabled | `tasks[1].moduleFqcn` |
| Option name exists (canonical name; an alias gives "use `<name>`") | `tasks[1].params.pkg` |
| Option not denied | `tasks[4].params.free_form` |
| Value matches the type table in §4.1; `choices` respected; list elements typed | `tasks[0].params.state` |
| Empty values (`null`, `""`, `[]`, `{}`) are removed before checks; then `required` options present | `tasks[2].params.dest` |
| `constraints` (mutuallyExclusive, requiredOneOf, requiredTogether, requiredIf, requiredBy) | `tasks[2].params.content` |
| Strings: no NUL/control chars except `\n` and `\t` (`\r\n` → `\n`), ≤ 100 000 chars | `tasks[2].params.content` |
| `dict` keys match `^[A-Za-z0-9_.-]{1,128}$` (prevents templating in keys) | `tasks[5].params.<dict option>` |
| URL options (`get_url.url`, `git.repo`) contain no credentials: no userinfo (`user:pass@`) in `http(s)`/`ssh`/`git` URLs | `tasks[1].params.url` |
| Condition: `fact` ∈ {`os_family`, `distribution`, `distribution_major_version`}, `operator` ∈ {`==`, `!=`}, `value` matches `^[A-Za-z0-9._-]{1,64}$`; requires `gatherFacts = true` | `tasks[0].condition` |
| Generated YAML ≤ 1 MB | `tasks` |
| **Submit only:** at least one task and at least one target group (a Draft may be saved and validated without them) | `tasks`, `targetGroupIds` |

Why level 1 is needed although ansible-lint exists **(verified)**: ansible-lint does **not** check arguments of modules that have an action plugin (`has_action: true` in ansible-doc: `command`, `copy`, `debug`, `dnf`, `package`, `reboot`, `service`, `shell`), and it does **not** enforce `mutually_exclusive` even for regular modules (e.g. `lineinfile` `regexp` + `search_string` passed). Level 1 is the only place where these rules are checked with field-level messages.

## 5. YAML generation

`IPlaybookYamlGenerator` in `Apm.Infrastructure`, implemented with YamlDotNet. Input: playbook id, version number, playbook name, ordered target group names, play settings, ordered tasks. Output: `GeneratedPlaybook { string Yaml; string Sha256; IReadOnlyList<TaskLines> Tasks }`.

The play `name` is the **playbook name** (read when the YAML is generated). Renaming a playbook therefore changes the YAML of its Draft and makes its validation `Outdated` (detected by hash, §6.5); the author validates again. Submitted versions are unaffected – their YAML is frozen with the name at submission time.

### 5.1 Structure (one play) – golden example
Input [examples/install-nginx.input.json](reference/examples/install-nginx.input.json) → output [examples/install-nginx.yml](reference/examples/install-nginx.yml) **(verified: syntax-check exit 0, ansible-lint 0 issues, profile `production`)**:

```yaml
# Generated by APM (Ansible Playbook Manager). Do not edit by hand.
# Playbook 00000000-0000-0000-0000-000000000b01, version 3
---
- name: !unsafe "Install nginx"
  hosts: web:database
  become: true
  gather_facts: true
  tasks:
    - name: !unsafe "Install nginx package"
      when: ansible_facts['os_family'] == 'Debian'
      ansible.builtin.apt:
        name:
          - !unsafe "nginx"
        state: !unsafe "present"
        update_cache: true
    - name: !unsafe "Upload {{ site }} configuration"
      ansible.builtin.copy:
        content: !unsafe |
          server {
              listen 80;
              # {{ not a variable }}
          }
        dest: !unsafe "/etc/nginx/conf.d/app.conf"
        mode: !unsafe "0644"
    - name: !unsafe "Check configuration"
      changed_when: false
      ansible.builtin.command:
        cmd: !unsafe "nginx -t"
    - name: !unsafe "Start nginx"
      become: true
      ansible.builtin.service:
        name: !unsafe "nginx"
        state: !unsafe "started"
        enabled: true
```

### 5.2 Rules
| Element | Rule |
|---|---|
| Header | Two comment lines exactly as above (playbook id + version number). No user text, no timestamps, no status. |
| Document | `---` then a sequence with exactly one play. LF line endings, UTF-8 without BOM, ends with a newline. |
| Play keys (order) | `name`, `hosts`, `become`, `gather_facts`, `tasks` – always all five. |
| `hosts` | Target group names in `position` order joined with `:` (union). Names are validated identifiers, emitted plain. |
| Task keys (order) | `name`, `when` (if condition), `become` (if not null), `changed_when` (if not null), then the module FQCN key with params. |
| Params order | Options from `basicOptions` in their order, then the remaining set options alphabetically. |
| Strings (user data) | Tag `!unsafe`. Single-line → double-quoted. Contains `\n` → literal block (`|`, `|-` or `|+` chosen by trailing newlines). If a literal block cannot represent the text (e.g. first line starts with a space), use double-quoted with escapes. |
| Booleans / numbers | Plain `true`/`false`; numbers in invariant culture. |
| Lists | Block sequences, **indented under their key** (`name:` then `  - item`). **(verified)** Non-indented sequences fail ansible-lint `yaml[indentation]`. |
| Dicts | Block mappings; keys plain (validated identifiers), values per the string rule. |
| Empty task list | `tasks: []` (allowed in a Draft preview; submit requires ≥ 1 task). |

YamlDotNet notes: use the low-level `Emitter` (`YamlDotNet.Core`) with events (`Scalar` with tag `!unsafe` and `ScalarStyle.DoubleQuoted` / `ScalarStyle.Literal`), and enable indented sequences in the emitter settings. Write the two header lines to the `TextWriter` before emitting. Verify the exact API names in the YamlDotNet version you install; if the emitter output differs from the golden file only in formatting that ansible-lint accepts, update the golden file in the same PR and explain why.

### 5.3 Determinism and hashing
- Same input → byte-identical output (no dictionary iteration order dependence, no culture-dependent formatting).
- `Sha256` = lowercase hex SHA-256 of the UTF-8 bytes of `Yaml`. PostgreSQL computes the same value with `apm_sha256_hex(text)`.
- On submit, the API regenerates the YAML; it must equal (by hash) the YAML of the latest successful validation, otherwise 409 `validation_required`.

### 5.4 Conditions (`when`)
Structured only: `{fact, operator, value}` → `ansible_facts['<fact>'] <operator> '<value>'`. All three parts are allow-listed (§4.3), so no user text can become Jinja. Requires `gather_facts: true`.

### 5.5 `become` and `changed_when`
- Play `become` is always emitted. Task `become` is emitted only when set (overrides the play).
- `changed_when` accepts only literal `true`/`false` (no expressions). It exists mainly for `command`/`shell`: ansible-lint reports `no-changed-when` **(verified, blocking)** unless `changed_when`, `creates` or `removes` is set.

### 5.6 Line map
After emitting, parse the YAML with YamlDotNet's parser and record for each task item of `tasks` its start and end line (1-based) and the line of each param key. Used to map tool issues to tasks/fields (§6.4).

### 5.7 Golden test (required)
`Apm.Infrastructure.Tests` loads `examples/install-nginx.input.json`, runs the generator and compares with `examples/install-nginx.yml` byte by byte. `Apm.AnsibleTooling.Tests` runs syntax-check and lint on the same file inside the tooling image (must pass with zero issues).

## 6. Validation pipeline

```mermaid
flowchart LR
    A["POST /versions/{id}/validations"] --> L1{"Level 1<br/>(API)"}
    L1 -- errors --> E400["400 validation_failed<br/>(no run stored)"]
    L1 -- ok --> G["Generate YAML + SHA-256"]
    G --> T2["Level 2: syntax-check<br/>(tooling)"]
    T2 -- "exit 4" --> R1["store syntax-check run: failed<br/>(lint not run)"]
    T2 -- "exit 0" --> T3["Level 3: ansible-lint<br/>(tooling)"]
    T3 --> R2["store both runs<br/>exit 0 → success, exit 2 → failed"]
    R1 --> S["return ValidationResult"]
    R2 --> S
```

### 6.1 Level 2 – `ansible-playbook --syntax-check`
- Command: `ansible-playbook --syntax-check -i inventory.ini playbook.yml`; `inventory.ini` contains the target groups as empty sections (`[web]`) to reduce host-pattern warnings.
- Exit codes **(verified)**: `0` = ok, `4` = parse/structure error. Anything else = tool failure.
- Error format in 2.22 **(verified)**: a line `[ERROR]: <message>` and `Origin: <path>:<line>:<column>`. Parse those into issues (`level: error`). Warnings on stderr (e.g. "provided hosts list is empty") are ignored.
- Catches: YAML errors, unknown modules/keywords, malformed task structure. Does **not** check module arguments.

### 6.2 Level 3 – `ansible-lint`
- Command: `ansible-lint -f sarif --nocolor playbook.yml` in a directory containing `.ansible-lint` = [reference/ansible-lint.yml](reference/ansible-lint.yml).
- Config **(verified)**: `offline: true`; no `profile` (default rules); `skip_list`: `jinja[invalid]`, `jinja[spacing]`, `name[template]`, `yaml[line-length]` – false positives on literal `{{ }}` text and long literal lines; `warn_list`: `name[casing]`, `command-instead-of-module`, `command-instead-of-shell`.
- Exit codes **(verified)**: `0` = no blocking issues (warnings possible), `2` = violations. Anything else = tool failure.
- Parse SARIF: `runs[0].results[]` → `ruleId`, `message.text`, `level` (`error` / `warning`; **(verified)** warn_list rules come as `warning`), `locations[0].physicalLocation.region.startLine/startColumn`. Do not use the JSON (`-f json`) severity field to decide blocking: it is not reliable (a `load-failure` came as `minor` but failed the run).
- Typical blocking findings **(verified)**: `args[module]` (bad choice / unknown option, regular modules only), `no-changed-when`, `risky-file-permissions` (`copy`/`file`/`get_url` without `mode`), `yaml[indentation]`.

### 6.3 Storing results
One `validation_runs` row per executed tool: `tool`, `tool_version`, `success`, `issues` (normalized list), `output` (sanitized, ≤ 256 KB), `yaml_sha256`, `duration_ms`, `created_by` = current user (must be the Draft author). Audit `version.validated` (details: success per tool, hash).

Storage is **all-or-nothing per request**, in one transaction after the tooling call returns:
- syntax-check failed (exit 4) → store the syntax-check run only (lint was not run);
- syntax-check passed → store both runs;
- tooling failure, timeout, crash or overload → store **nothing**, no audit event, return 503 (`ansible_service_unavailable` / `ansible_service_timeout`).

So a stored passing syntax-check run always has a lint run with the same hash next to it.

### 6.4 Mapping issues to tasks and fields
`ValidationIssue { taskPosition, field, rule, message, severity }`:
- `taskPosition` = the task whose line range contains the issue line; `null` for play-level issues.
- `field` = the param whose key is on the issue line; otherwise best-effort from the message (`value of (\S+) must be`, `Unsupported parameters for .*: (.+)`, `missing required arguments: (.+)`); otherwise `null`.
- `severity` = `error` for SARIF `error` and for all syntax-check issues; `warning` for SARIF `warning`/`note`.

### 6.5 `ValidationState` (computed, never stored)
For a version with current YAML hash `h` (generated now for a Draft, frozen for others):
Let `S` = the latest `syntax-check` run and `L` = the latest `ansible-lint` run. Evaluate in this order (the rules cover every case):
1. `NotRun` – no runs at all (`checkedAt = null`).
2. `Passed` – `S` and `L` both have `yaml_sha256 = h` and `success = true`.
3. `Failed` – `S.yaml_sha256 = h` and (`S.success = false`, or `L.yaml_sha256 = h` and `L.success = false`).
4. `Outdated` – anything else (the latest runs are for another YAML).

`checkedAt` = `created_at` of the latest run (of either tool) – for `Passed`/`Failed` that is a run with hash `h`.

## 7. Ansible tooling service

Project `backend/src/Apm.AnsibleTooling` (ASP.NET Core minimal API, published self-contained for `linux-x64` with `InvariantGlobalization=true`), image based on `python:3.13-slim` with the pinned Python packages. It is the only component that runs Ansible.

### 7.1 Internal HTTP API (DTOs in `Apm.AnsibleTooling.Contracts`)
| Endpoint | Request | Response |
|---|---|---|
| `GET /health` | – | `200 {"status":"ok","ansibleCore":"2.22.0","ansibleLint":"26.11.0"}` (versions read once at startup) |
| `POST /v1/module-docs` | `{"modules": ["ansible.builtin.copy", …]}` (≤ 100, FQCN regex) | `{"ansibleCore": "...", "docs": {"<fqcn>": {…doc…}}, "missing": ["…"]}` |
| `POST /v1/validate` | `{"yaml": "...", "groups": ["web", "database"]}` (≤ 1 MB, group regex) | `{"ansibleCore", "ansibleLint", "syntaxCheck": ToolResult, "lint": ToolResult \| null}` |

`ToolResult = { success, exitCode, timedOut, durationMs, output, issues: [{ line, column, rule, message, level }] }`. Tool failures (unexpected exit code, crash) → HTTP 500 with ProblemDetails; timeouts → `timedOut: true` and HTTP 504. The API maps both to 503 `ansible_service_unavailable` / `ansible_service_timeout`.

**How `/health` gets the versions:**
- At startup, before the host is built, the service runs one process through CliWrap, with the same rules as §7.2: argument list, timeout, the environment listed there.
  ```
  python3 -I -c "import importlib.metadata as m, json; print(json.dumps({'core': m.version('ansible-core'), 'lint': m.version('ansible-lint')}))"
  ```
  This reads the installed distributions of `ansible-core` and `ansible-lint`. It needs no network access; `ansible-lint --version` may attempt an online update check. `-I` runs Python isolated (ignores `PYTHON*` env vars and the current directory).
- The result is held in a singleton and returned unchanged by every `GET /health`. The versions are not re-read per request.
- **Fail fast:** if the probe exits non-zero, times out or returns empty/invalid JSON, startup throws and the process exits. The container then never becomes healthy, so `/health` never reports guessed or hard-coded versions.

The tooling service has no authentication of its own: it is reachable only on the internal Docker network `tooling` (no published port). It re-validates all inputs (FQCN and group-name regexes, size limits) because it trusts no caller.

### 7.2 Process execution (CliWrap)
- Arguments are passed as an argument list (`WithArguments(string[])`), never through a shell.
- `WithValidation(CommandResultValidation.None)` – exit codes are interpreted by the service (§6).
- `ExecuteBufferedAsync` with a `CancellationTokenSource` timeout (default 30 s per process, `Tooling__ProcessTimeoutSeconds`). Cancellation must kill the process tree – add a test that cancels a long-running command and asserts no child process remains.
- Environment: `HOME=/tmp/home`, `ANSIBLE_CONFIG=/etc/apm/ansible.cfg`, `ANSIBLE_NOCOLOR=1`, `ANSIBLE_FORCE_COLOR=0`, `PY_COLORS=0`, `LANG=C.UTF-8`. The container itself has no secrets in its environment.
- Each request gets its own directory `/work/<guid>/` (tmpfs) with `playbook.yml`, `inventory.ini`, `.ansible-lint`; deleted in `finally`.
- Output: stdout+stderr captured, truncated to 256 KB, and **sanitized** – absolute work paths replaced by `playbook.yml`, so container paths never reach users.
- Concurrency: at most 2 validations at a time (`SemaphoreSlim`); wait up to 10 s, then HTTP 503 (API → 503 `ansible_service_unavailable` with `Retry-After`).
- Performance reference **(verified on a dev machine)**: `ansible-doc` for 2 modules ≈ 0.5 s, syntax-check ≈ 0.5 s, ansible-lint ≈ 2–3 s – a validation request takes a few seconds, so it is synchronous.

### 7.3 Container isolation (see [docker.md](docker.md))
Non-root user created in the image (a uid without a passwd entry breaks Ansible's user lookup), `read_only: true`, tmpfs for `/tmp` and `/work`, `cap_drop: [ALL]`, `no-new-privileges`, `pids_limit`, memory/CPU limits, attached only to the internal network `tooling` (no internet, no database, no Keycloak).

## 8. Security findings that shaped these rules (verified)

| Finding | Consequence in APM |
|---|---|
| `--syntax-check` executes `lookup('pipe', …)` placed in the play **name** or **hosts** | Play name is `!unsafe`; `hosts` is built only from validated group names; tooling is isolated |
| `ansible-lint` executes such a lookup in `hosts` | Same |
| `when: lookup(...)` executes even without `{{ }}` (it is an expression) | No free-form `when`; structured conditions with allow-listed parts |
| `!unsafe` blocks templating in names, `hosts`, vars and module params; ansible-lint accepts it; `!unsafe |` keeps `{{` literally at runtime | All user strings `!unsafe`, multi-line as literal blocks |
| `ansible_connection: local` in play vars would run tasks on the controller; `copy src` reads controller files | APM emits no `vars`, no connection settings; reviewers see `src` paths explicitly |
| Credentials end up in exported YAML through headers or URLs | `get_url.headers` denied; level 1 rejects userinfo in URL options |
| `command`/`shell` `free_form` and `debug.var` bypass the literal-value model | Denied options |
| ansible-lint skips argument checks for action-plugin modules and ignores `mutually_exclusive` | Level-1 validation with `constraints` from `modules.json` |

## 9. Limitations of the MVP (state them in the UI help)
No variables, facts other than the three condition facts, loops, handlers/notify, blocks, tags, roles, `include`/`import`, Vault, multiple plays, `delegate_to`, or modules outside the catalog. Values are literal. These are product limits, not Ansible limits.
