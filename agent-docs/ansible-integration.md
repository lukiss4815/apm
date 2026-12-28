# Ansible Integration

> **Read this when:** you work on the module catalog, the dynamic task form, parameter validation, YAML generation, validation (syntax-check / ansible-lint) or the Ansible tooling service.
> **Reference files:** [reference/modules.json](reference/modules.json) (module catalog config) · [reference/ansible-lint.yml](reference/ansible-lint.yml) (lint config) · [reference/examples/](reference/examples/) (golden generator test).
> **Related:** [architecture.md](architecture.md) (AD-3, AD-4, AD-5) · [api.md](api.md) · [frontend.md](frontend.md) (form rendering)

All facts marked **(verified)** were tested with ansible-core 2.22.0 and ansible-lint 26.11.0.

## 1. Principles

1. **APM never executes playbooks.** Ansible is used for two things only: reading module documentation (`ansible-doc`) and static validation (`ansible-playbook --syntax-check`, `ansible-lint`).
2. **All Ansible processes run in the isolated tooling service** (§7), never in the API container.
3. **Literal values only.** Every user-provided string is emitted with the YAML tag `!unsafe`, so Ansible never treats it as a Jinja template – with one exception (D-17): a string that Ansible's YAML 1.1 resolvers would read as another type (`"0644"`, `"yes"`, `""`) and that consists only of `[A-Za-z0-9 \t._:+~<=-]` (plus at most one trailing `\n`) is double-quoted **without** the tag, because ansible-core 2.22 re-resolves an `!unsafe` scalar as if it were plain (§5.2, §8); such text cannot contain a template marker. Users cannot use variables, filters, lookups or loops in the MVP. Conditions are structured (§5.4).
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
1. Change the pins and `ansibleCore` in `modules.json` (both copies, docker.md §2) in one PR; rebuild the tooling image. Until both match, the import fails with 409 `module_import_failed` (§3.3).
2. Run `Apm.AnsibleTooling.Tests` (inside the image, docker.md §6) and the generator golden test (§5.7). Regenerate the recorded ansible-doc fixture of the API tests (`backend/tests/Fixtures/README.md`); the in-image test fails while it differs from the live output.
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
Top level: `ansibleCore` (the ansible-core version the configuration was checked against, e.g. `"2.22.0"`) and `modules` (one entry per module). `ansibleCore` must equal the version reported by the tooling service, otherwise the import fails (§3.3). One module entry:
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

- `constraints` – rules between options, copied from each module's `argument_spec` in the ansible-core 2.22 sources (**ansible-doc does not expose them**). Option names are the documented canonical names (e.g. apt's spec says `package`, the documented name is `name`). Exception: `copy` has no such rules in its `argument_spec`; its `mutuallyExclusive`/`requiredOneOf` for `content`/`src` come from the checks of the `copy` action plugin (`src and content are mutually exclusive`, `src (or content) is required`). **(verified)** against the 2.22.0 sources: every rule of `modules.json` matches, including `systemd_service` `requiredBy` (`state`, `enabled`, `masked` each require `name`). A change to `constraints` takes effect only after the next *Import modules* (`POST /api/v1/modules/import`), because the catalog stores them per module.

### 3.3 Import pipeline (`POST /api/v1/modules/import`, Admin)
1. API reads `modules.json` (`Modules:ConfigPath`, docker.md §6) and checks it **before** calling the tooling: the file exists and parses, `ansibleCore` is set, `modules` is not empty, every FQCN matches `^[a-z0-9_]+\.[a-z0-9_]+\.[a-z0-9_]+$` (the `module_definitions_fqcn_format` regex of `schema.sql`), no FQCN appears twice, and no option is both basic and denied. The complete list of pre-checks (`ModuleCatalogConfigValidator` and the config reader), each → 409 `module_import_failed` with a `detail` naming the problem (never the file path):
   - the file is missing or unreadable; it is not valid JSON, has values of the wrong type, or is the JSON `null` document;
   - `ansibleCore` is not set; `modules` is empty or has **more than 100** entries (the limit of one `/v1/module-docs` request, §7.1);
   - an entry is `null`; an FQCN does not match the regex above; an FQCN appears twice;
   - `basicOptions` / `deniedOptions` contain a blank name, or list the same option twice; an option is both basic and denied;
   - `constraints` is malformed: an unknown key (allowed: `mutuallyExclusive`, `requiredOneOf`, `requiredTogether`, `requiredIf`, `requiredBy`); a group list that is empty or contains an empty or non-string group; a `requiredIf` rule without exactly `option`, `value` and a non-empty `requires` list; a `requiredBy` that is empty or does not map option names to non-empty lists.

   A missing, empty, unparsable or invalid configuration → 409 `module_import_failed`; the tooling is not called.
2. API calls tooling `POST /v1/module-docs` with the FQCN list. Tooling runs `ansible-doc -j -t module <fqcn…>` and returns only the `doc` object per module (§7.1). **(verified)** Unknown modules only produce a warning on stderr and exit code 0 – a module is `missing` when its key is absent from the output.
3. API checks the tooling result against the configuration: the reported `ansibleCore` equals `modules.json` `ansibleCore`; no module is `missing`; every basic, denied and constraint option exists in the imported docs (canonical names only, aliases do not count). Any mismatch → 409 `module_import_failed`.
4. API normalizes each module (§3.4), removes denied options and upserts `module_definitions` (`fqcn`, `short_description`, `options_schema` = the normalized options without denied options, `constraints` = the module's `constraints` from `modules.json` or `{}`, `basic_options`, `denied_options`, `ansible_version`, `imported_at`). `is_enabled` is kept on re-import (new modules start enabled). Modules that are in the database but no longer in `modules.json` are not deleted (tasks may reference them): each one that is still enabled is set `is_enabled = false` in the same transaction and gets one `module.disabled` audit event (one that is already disabled is left unchanged, without an event).
5. The import is **all-or-nothing**: steps 4–6 run in one transaction, which first takes a transaction-scoped PostgreSQL advisory lock (`pg_advisory_xact_lock` with one constant key for the module import), so concurrent imports run one after the other. Every failure changes nothing. A unique violation (SQLSTATE `23505`) that still occurs during the import → 409 `module_import_failed`. ProblemDetails `detail` names the problem. Tooling down, overloaded or failed → 503 `ansible_service_unavailable`; timed out → 503 `ansible_service_timeout`.
6. Success returns `ModuleImportResult {imported, ansibleCore}` – `imported` = number of modules in `modules.json` (modules disabled in step 4 are not counted) – and writes one audit event `module.imported` (details: `{imported, ansibleCore}`), plus the `module.disabled` events of step 4.

### 3.4 Normalization of `ansible-doc` metadata **(verified shapes)**
Normalization is a **whitelist**: each option keeps exactly the properties of the `ModuleOption` schema (`type`, `elements`, `required`, `default`, `choices`, `choiceDescriptions`, `aliases`, `description`, `suboptions`), normalized as below. Every other key is dropped, including keys a future ansible-core adds.

From the module's `doc` object only `short_description` and `options` are used; every other `doc` key (`description`, `attributes`, `notes`, `requirements`, `seealso`, `author`, `has_action`, `version_added`, …) is ignored. `examples`, `metadata` and `return` are siblings of `doc` in the ansible-doc output and never leave the tooling service (§7.1).

| Option key in ansible-doc | Normalized `ModuleOption` |
|---|---|
| `type` missing (e.g. `package.name`, `package.state`, `package.use`) | `type: "str"` |
| `description`: list of paragraphs (always a list in 2.22, but accept a string) | list of strings |
| `choices` as a **list** | `choices` unchanged |
| `choices` as a **map** value → description (`file.state`, `dnf.use_backend`) | `choices` = keys (in order), `choiceDescriptions` = the map |
| `default` (any JSON type, may be `null`, e.g. `apt.policy_rc_d`) | unchanged; an explicit `null` stays present (absent ≠ `null`, api.md §1) |
| `required`, `aliases`, `elements` | unchanged |
| `suboptions` | normalized recursively (none of the 21 MVP modules has them) |
| `version_added`, `version_added_collection` (the other option keys in 2.22), any unknown key | dropped (not in the whitelist) |

Storage: the normalized option map (denied options removed) is stored in `module_definitions.options_schema` and served unchanged as `ModuleDefinition.options`. `constraints` do not come from ansible-doc and are not part of that map: they are stored in the separate column `module_definitions.constraints` (`{}` when the module has none) and served as `ModuleDefinition.constraints`.

Types present in the imported catalog of the 21 modules **(verified in the database after the import)**: `str`, `bool`, `int`, `float` (only `user.expires`), `path`, `raw` (`mode`, `directory_mode`, `git.umask`), `list` (always with `elements: str`). The only `dict` option of the 21 modules is `get_url.headers`, which is denied and therefore removed, so no imported option has type `dict` and none has `suboptions`; level-1 rules for `dict` values and `suboptions` are tested with synthetic module definitions. Option descriptions **and** `short_description` may contain Ansible markup (`O(opt)` – also `O(opt=value)`, `V(value)`, `RV(value)`, `E(ENV_VAR)`, `C(code)`, `I()`, `B()`, `U()`, `L(text,url)`, `M(module)`; e.g. dnf: `Manages packages with the I(dnf) package manager`; **(verified)** the 21 modules use `E()` 10× and `RV()` 2×); the API passes it through unchanged (also in `ModuleSummary.shortDescription`), the client renders it safely and shows unknown markers as plain text ([frontend.md §6](frontend.md#6-draft-editor)). Map-shaped `choices` keep their order only in the `choices` list: `choiceDescriptions` is a `jsonb` object, whose key order PostgreSQL does not keep – the client takes the order from `choices` (`doc/PROGRESS.md` #14).

## 4. From module definition to form and back

### 4.1 Form mapping (contract between API metadata and the client)
| `ModuleOption` | Control | Value sent in `params` |
|---|---|---|
| `bool` | tri-state select *(not set / yes / no)*; if `required`, a toggle | `true` / `false` |
| `str` with `choices` | select (+ *not set* unless required); `choiceDescriptions` as hints | string from `choices` |
| `str` | text input (multi-line for long-text options, see [frontend.md](frontend.md)) | string |
| `path` | text input, monospace | string |
| `int` / `float` | number entry (integer-only for `int`) – a text input with `inputmode` and the client's own parsing, not `<input type="number">` ([frontend.md §6](frontend.md#6-draft-editor)) | JSON number |
| `raw` | text input (hint for `mode`/`directory_mode`: "octal as text, e.g. 0644, or symbolic, e.g. u=rw,g=r,o=r – no quotes"; typed quotes would become part of the value, which level 1 accepts as a string and only Ansible rejects at runtime) | string |
| `list` (`elements: str`; every list of the 21 modules) | chip/tag input | JSON array of values of the `elements` type |
| `dict` | key/value rows | JSON object with string values |
| anything else / an option with `suboptions` | not rendered; shown as "not supported in APM" | – (level 1 rejects any value, §4.3) |

Common rules: `required` → required marker + client-side required validator; `default` → shown as placeholder/hint, **not pre-filled** (an unset option means "module default" and is not emitted); `basicOptions` first, the rest under *Advanced options* (alphabetical); `deniedOptions` never appear; `constraints` are shown as hints near the involved fields.

### 4.2 Parameter representation
`playbook_tasks.params` is a JSON object: keys = canonical option names, values = literal JSON values. Nothing else (no Jinja, no aliases). Example: `{"name": ["nginx"], "state": "present", "update_cache": true}`.

**What a save stores** is the request's `params` after the two normalizations of level 1 (§4.3), not the raw request: empty values (`null`, `""`, `[]`, `{}`) are removed, and `\r\n` is replaced by `\n` in every string (option values, list elements, dict values). Task and playbook names are stored as sent (they are rejected, not normalized, when invalid). `getVersion` therefore returns the normalized params, and the YAML hash of a Draft is always computed from them.

### 4.3 Level-1 validation (backend, own code) – runs on save, preview, validate and submit
Errors use keys relative to the request body; **task indexes are 0-based array indexes** (`tasks[2]` = third task). Validate and submit have no body: their keys refer to the stored Draft in the shape of `VersionUpdate`, with the tasks in `position` order (`tasks[i]` = the task at position i + 1), so the editor maps them like save errors. Messages are short English sentences.

**Level 1 owns every content rule**, including the length, pattern, enum and range limits written in the request schemas of `openapi.yaml` (`minLength`, `maxLength`, `pattern`, `enum`, `minimum`, `minItems`, `maxItems`). Model binding (api.md §3 step 2) checks only JSON syntax, JSON types and required properties – so a stale `rowVersion` (409) wins over every rule below, and preview reports all of them in its 200 body. Save, validate and submit return level-1 errors as 400 `validation_failed`; preview returns them in `errors` (api.md §4). Level 1 must catch everything a database `CHECK` constraint would reject: a `CHECK` violation reaching the API is a bug and becomes 500 (api.md §6.2).

| Check | Error key example |
|---|---|
| Playbook name 1–200 chars, not blank after trimming spaces (the database checks `length(trim(name)) > 0`), no control characters and no Unicode line/paragraph separator (U+2028, U+2029 – line breaks for YAML); description ≤ 2000 chars, no control characters except `\n`, `\r` and `\t` (create/update playbook only – the save and preview bodies carry no name) | `name`, `description` |
| Target groups distinct and existing; archived groups only if already in this Draft. Count: create playbook and save 1–10; preview 0–10 (0 is reported as an error with the same key, the YAML gets `hosts: []`); validate and submit ≥ 1 | `targetGroupIds` |
| ≤ 200 tasks; `tasks[i].position == i + 1` | `tasks`, `tasks[3].position` |
| Task `id` (save only; preview ignores ids): absent for a new task, otherwise the id of a task of **this** Draft, used at most once in the request. An unknown id, an id of another version or a repeated id is an error. | `tasks[2].id` |
| Task name 1–200 chars, not blank after trimming spaces, single line: no control characters at all and no U+2028/U+2029 (the playbook name rule; covers `\n`, `\r`, `\t`, NUL and NEL U+0085) | `tasks[0].name` |
| Module exists and is enabled | `tasks[1].moduleFqcn` |
| Option name exists (canonical name; an alias gives "use `<name>`") | `tasks[1].params.pkg` |
| Option not denied – checked **recursively**: a `deniedOptions` name is also rejected as a key at any nesting level of a value (inside objects and inside objects in lists), with its full key | `tasks[4].params.free_form`, `tasks[0].params.<opt>.<denied>`, `tasks[0].params.<opt>[1].<denied>` |
| Option with `suboptions` (not supported in APM, §4.1): any value is rejected as a whole | `tasks[3].params.<opt>` |
| Value matches the type table in §4.1 (`int`: a JSON integer within 64 bits; `float`: a finite JSON number – one outside the double range, e.g. `1e400`, is an error; `str`/`path`/`raw`: a JSON string; `list`: an array whose elements match `elements`); `choices` respected (for a list: every element) | `tasks[0].params.state` |
| Empty values (`null`, `""`, `[]`, `{}`) are removed before checks; then `required` options present | `tasks[2].params.dest` |
| `constraints` (mutuallyExclusive, requiredOneOf, requiredTogether, requiredIf, requiredBy) | `tasks[2].params.content` |
| Strings: `\r\n` → `\n` first; then no NUL/control chars except `\n` and `\t` (a lone `\r` is a control character), ≤ 100 000 chars | `tasks[2].params.content` |
| `dict` keys match `^[A-Za-z0-9_.-]{1,128}$` (prevents templating in keys) | `tasks[5].params.<dict option>` |
| URL options (`get_url.url`, `git.repo`) contain no credentials (scheme compared case-insensitively): `ssh`/`git` URLs have no password (`user:pass@` is rejected, `ssh://git@host` is allowed – the SSH user is not a secret); URLs of **every other scheme** (`http`, `https`, `ftp`, `file`, …) have no userinfo at all (`https://token@host`, `ftp://user@host` are rejected – tokens are often sent as the user part). Every ASCII tab and line break is removed before the check, as Python's `urlsplit` (used by `get_url`) does – `ht<TAB>tps://user:pass@host` is still a credential. The scp-like form `git@host:path` has no scheme and is not checked. | `tasks[1].params.url` |
| Condition: `fact` ∈ {`os_family`, `distribution`, `distribution_major_version`}, `operator` ∈ {`==`, `!=`}, `value` matches `^[A-Za-z0-9._-]{1,64}$`; requires `gatherFacts = true` | `tasks[0].condition` |
| Generated YAML ≤ 1 048 576 bytes (1 MiB) in UTF-8 – the same unit and limit the tooling service checks for the `yaml` field of `/v1/validate` (§7.1) | `tasks` |
| **Submit only:** at least one task (the ≥ 1 target group rule of validate and submit is in the target-group row) | `tasks` |

The two normalizations (empty values removed, `\r\n` → `\n`) also define what a save stores (§4.2).

Rules for every user string (playbook name and description, task names, option values, list elements, dict values; also the host group description, which is checked earlier – [api.md §4](api.md)): lengths are counted in Unicode code points – the unit of PostgreSQL `length()` and of JSON Schema `maxLength` – not UTF-16 code units; an unpaired UTF-16 surrogate (invalid Unicode, which PostgreSQL cannot store) is an error with the key of the field. Pattern checks never accept a trailing `\n` (.NET `$` matches before it, PostgreSQL `~` does not).

Testing the table (B3a): every row has a unit test of the validator that asserts its error key. Rows that only apply to an operation B3 does not expose (validate, submit) are tested through the validator's operation parameter; the `dict` and `suboptions` rows use a synthetic module definition (§3.4: no imported option has them).

Why level 1 is needed although ansible-lint exists **(verified)**: ansible-lint does **not** check arguments of modules that have an action plugin (`has_action: true` in ansible-doc: `command`, `copy`, `debug`, `dnf`, `package`, `reboot`, `service`, `shell`), and it does **not** enforce `mutually_exclusive` even for regular modules (e.g. `lineinfile` `regexp` + `search_string` passed). Level 1 is the only place where these rules are checked with field-level messages.

## 5. YAML generation

`IPlaybookYamlGenerator` is an Application port ([architecture.md §2.1](architecture.md#21-dependency-rules-enforced-by-project-references)); `YamlPlaybookGenerator` in `Apm.Infrastructure` implements it with YamlDotNet. Input: playbook id, version number, playbook name, ordered target group names, play settings, ordered tasks; **each task carries the `basicOptions` of its module** (they decide the params order, §5.2). Output: `GeneratedPlaybook { string Yaml; string Sha256; IReadOnlyList<TaskLines> Tasks }` (`TaskLines`: §5.6).

**Generation from stored data never throws.** getVersion (for `validation`), the save response, download, validate and submit generate from the database. Stored values passed level 1 when they were saved, and the schema guarantees the parts emitted without `!unsafe` (condition `CHECK`s, FQCN foreign key and format, group-name format), so a Draft that became invalid later – its module was disabled, a re-import removed an option – still generates its stored content unchanged; level 1 reports the problem on the next save or validate. Unvalidated request data never reaches the generator: preview runs level 1 first and passes only the elements without errors (§5.2, *Preview*).

The play `name` is the **playbook name** (read when the YAML is generated). Renaming a playbook therefore changes the YAML of its Draft and makes its validation `Outdated` (detected by hash, §6.5); the author validates again. Submitted versions are unaffected – their YAML is frozen with the name at submission time.

### 5.1 Structure (one play) – golden example
Input [examples/install-nginx.input.json](reference/examples/install-nginx.input.json) → output [examples/install-nginx.yml](reference/examples/install-nginx.yml) **(verified in the tooling image with the real configuration of §6.2 – `.ansible-lint` = [reference/ansible-lint.yml](reference/ansible-lint.yml), no `profile`: syntax-check exit 0, ansible-lint exit 0 with 0 SARIF results; also 0 with `--profile production`)**:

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
        mode: "0644"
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
| `hosts` | Target group names in `position` order joined with `:` (union). Names are validated identifiers, emitted plain – except when PyYAML would resolve the plain text as another type (see *Plain strings*), e.g. a single group `yes` → `hosts: "yes"`; a joined pattern such as `yes:no` is a string and stays plain. **Zero groups → `hosts: []`** (empty flow sequence). **(verified)** `ansible-playbook --syntax-check` rejects it (`Hosts list cannot be empty`), which is why validate and submit require ≥ 1 group (§4.3); preview and a Draft without groups still generate. |
| Task keys (order) | `name`, `when` (if condition), `become` (if not null), `changed_when` (if not null), then the module FQCN key with params. `when` is a plain scalar **without** a tag – it is an expression built only from allow-listed parts (§5.4). |
| Params order | Options from the task's `basicOptions` in their order, then the remaining set options alphabetically (ordinal). |
| Strings (user data) | **Exception first (D-17):** **(verified)** ansible-core 2.22 re-resolves the value of every `!unsafe` scalar as if it were plain, whatever its style (double-quoted, `\|`, `\|-`, `\|+`): `!unsafe "0644"` is read as the int 420, `"yes"` as `True`, `""` as `null`, and `!unsafe "="`, `"<<"` or `\|` + `yes\n` make the whole file unloadable. So one classifier (`Yaml11Resolution`) checks the **exact** value with PyYAML's semantics – the resolvers of *Plain strings* below, `re.match` with `$` (which also matches before **one** trailing `\n`: `0644\n` → int, `yes\n\n` → string), the empty string → null. A value it would resolve as a non-string **and** that consists only of `[A-Za-z0-9 \t._:+~<=-]` (plus at most one trailing `\n`; no `{`, `}`, `%`, `#`, so no template marker is possible) is emitted **double-quoted without a tag** (`mode: "0644"`, `"yes"`, `""`, `"yes\n"`); any other value keeps `!unsafe`, even if it would resolve as another type. The resolution of each covered value is captured from Ansible in `backend/tests/Fixtures/yaml11-unsafe-resolution.json` (kept current by an in-image test) and checked against the classifier. Applies to names, param values, list elements and dict values. **Every other user string:** tag `!unsafe`. **Double-quoted** when the text has no `\n`, and also for multi-line text that a plain literal block would change or need an indentation indicator for: it starts with a space, a tab or a line break; a line ends with a space or a tab; a line consists only of spaces/tabs; or it contains another YAML line break – CR, NEL (U+0085), LS (U+2028), PS (U+2029) – which a literal block would write raw (YAML parsers count it as a line, the line map of §5.6 does not); in double quotes they are escaped (`\r`, `\N`, `\L`, `\P`). Every other multi-line text → **literal block**, chomping by trailing newlines: none `\|-`, exactly one `\|`, two or more `\|+`. Non-ASCII characters are written as UTF-8, not escaped (YamlDotNet escapes only characters outside the BMP, as `\UXXXXXXXX`). |
| Booleans / numbers | Plain `true`/`false`. `int` values as decimal integers; `float` values that are integral (and below 2^63 in magnitude) as decimal integers. Every other number in a form that **YAML 1.1** (PyYAML, which Ansible uses) resolves as a float – it must match `^[-+]?([0-9][0-9_]*)?\.[0-9.]*([eE][-+][0-9]+)?$`: start from `double.ToString("R", CultureInfo.InvariantCulture)`, give the mantissa a `.` when it has none (`1` → `1.0`) and write the exponent as `e` with an explicit sign (`1E-05` → `1.0e-05`, `1E+30` → `1.0e+30`). `1E-05` itself would be read as a **string** by YAML 1.1. Values are read from the stored JSON, so the text is the same for every generation of the same Draft. |
| Lists | Block sequences, **indented under their key** (`name:` then `  - item`). **(verified)** Non-indented sequences fail ansible-lint `yaml[indentation]`. |
| Plain strings | Untagged scalars that must be read as strings – keys, `hosts`, the `when` expression – are plain unless PyYAML's YAML 1.1 implicit resolvers would read the plain text as **bool, null, int, float, timestamp, merge (`<<`) or value (`=`)**; then they are double-quoted without a tag (`"yes"`, `"on"`, `"null"`, `"1"`, `"2024-01-31"`). The checks are the resolver regexes of PyYAML (`yaml/resolver.py`), in the same classifier as the D-17 exception for user strings. |
| Dicts | Block mappings; keys plain (validated identifiers; see *Plain strings*), values per the string rule. Keys of dict values and of any nested object are emitted in **ordinal (byte) order**, not in stored order: PostgreSQL `jsonb` reorders object keys (by length, then bytes) and a request may send them in any order, so sorting keeps the text – and the SHA-256 that decides `Outdated`/`validation_required` (§5.3, §6.5) – the same for the same content however it was stored. |
| Empty task list | `tasks: []` (allowed in a Draft preview; submit requires ≥ 1 task). |
| Preview | Built from the unsaved request after level 1; every element with a level-1 error is **omitted**: a task whose `moduleFqcn` is invalid, unknown or disabled (the whole task); an invalid task name (the `name` key); an unknown or denied option, an option with `suboptions`, a value of the wrong type or outside `choices`, or a string that breaks the string rule (that param); an invalid `dict` entry (that entry); an invalid condition, incl. one without `gatherFacts` (the `when` key); an unknown target group or an archived one not already in the Draft (that group; duplicates once). Errors that belong to no single element (`position`, task count, missing `required` options, `constraints`, YAML size) omit nothing. Tasks keep their array order. |

YamlDotNet notes – use the low-level `Emitter` (`YamlDotNet.Core`) with events and check these settings against the version you install (they were read from the YamlDotNet sources):
- `Scalar` events with tag `!unsafe` (and `isPlainImplicit`/`isQuotedImplicit` false, so the tag is written) and `ScalarStyle.DoubleQuoted` / `ScalarStyle.Literal`; `hosts: []` and `tasks: []` as flow sequences.
- `EmitterSettings`: indented sequences (`WithIndentedSequences()`); **`WithNewLine("\n")`** – the default is `Environment.NewLine`, i.e. CRLF on Windows, where the golden test also runs; **`WithBestWidth(int.MaxValue)`** – double-quoted scalars are folded at the best width (current versions default to `int.MaxValue`, older ones to 80).
- Write the two header lines to the `TextWriter` with explicit `"\n"` (not `WriteLine`, which uses `Environment.NewLine`) before emitting. The document start is explicit (`---`), the document end implicit (no `...`).
- Apply the string rule above yourself: YamlDotNet would emit a literal block with an indentation indicator (`|2`) for text that starts with a space or a line break – **(verified)** Ansible accepts `!unsafe |2-`, but APM uses double quotes there for readable, predictable output – and switches to double-quoted on its own only for trailing spaces and whitespace-only lines.

If the emitter output differs from the golden file only in formatting that ansible-lint accepts, update the golden file in the same PR and explain why.

**Testing untagged output:** a YamlDotNet round trip proves nothing about how Ansible reads the file. Every untagged scalar the generator writes (keys, `hosts`, numbers, booleans, `when`, and the user strings of the D-17 exception) is tested against the PyYAML YAML 1.1 resolver rules above – for the user strings against the resolution captured from Ansible (`yaml11-unsafe-resolution.json`) – and a value that could be misread fails closed (quoted, or `when: false`) instead of being emitted plain. The end-to-end check – the generated file loaded by Ansible's `DataLoader` in the tooling image and compared with the input – was delivered in B4 (#27): `Apm.AnsibleTooling.Tests` `DataLoaderRoundTripTests` loads the hard cases of `backend/tests/Fixtures/generated/` (kept in sync with the generator by `Apm.Infrastructure.Tests` `GeneratedFixturesTests`), compares them strictly by type and value, checks that only the expected strings are trusted as templates and that no trusted string contains `{{`, `{%` or `{#`, and that templating runs no lookup. It found the 2.22 behaviour behind D-17.

### 5.3 Determinism and hashing
- Same input → byte-identical output (no dictionary iteration order dependence, no culture-dependent formatting).
- `Sha256` = lowercase hex SHA-256 of the UTF-8 bytes of `Yaml`. PostgreSQL computes the same value with `apm_sha256_hex(text)`.
- On submit, the API regenerates the YAML and computes `ValidationState` for its hash; it must be `Passed` (§6.5), otherwise 409 `validation_required`. (The submit trigger checks the same rule: the latest run of each tool succeeded on exactly this hash.)

### 5.4 Conditions (`when`)
Structured only: `{fact, operator, value}` → `ansible_facts['<fact>'] <operator> '<value>'`. All three parts are allow-listed (§4.3), so no user text can become Jinja. Requires `gather_facts: true`. `when` is the only user-derived scalar without `!unsafe`, so the generator checks the three parts against the same allow-lists again (defence in depth); a condition that fails the check – unreachable, the schema `CHECK`s prevent storing one – is emitted as `when: false` (the task never runs, no user text is written, generation does not throw).

### 5.5 `become` and `changed_when`
- Play `become` is always emitted. Task `become` is emitted only when set (overrides the play).
- `changed_when` accepts only literal `true`/`false` (no expressions). It exists mainly for `command`/`shell`: ansible-lint reports `no-changed-when` **(verified, blocking)** unless `changed_when`, `creates` or `removes` is set.

### 5.6 Line map
After emitting, parse the YAML with YamlDotNet's parser and record for each task item of `tasks` its start and end line (1-based) and the line of each param key. Used to map tool issues to tasks/fields (§6.4).

`TaskLines { int Position; int StartLine; int EndLine; IReadOnlyDictionary<string, int> ParamLines }` – `Position` = the task's 1-based position, `StartLine` = the line of its `- name:`, `EndLine` = its last line (for a literal block, its last content line), `ParamLines` = option name → line of its key.

### 5.7 Golden test (required)
`Apm.Infrastructure.Tests` loads `examples/install-nginx.input.json`, takes each task's `basicOptions` from `reference/modules.json` (the input file has none), runs the generator and compares with `examples/install-nginx.yml` byte by byte. `Apm.AnsibleTooling.Tests` runs syntax-check and lint with the real configuration on the same file inside the tooling image (must pass with zero issues; delivered in B4).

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
- Error format in 2.22 **(verified)**: a line `[ERROR]: <message>` and `Origin: <path>:<line>:<column>`. Parse those into issues (`level: error`, `rule: "syntax-check"` – syntax-check has no rule ids). Warnings on stderr (e.g. "provided hosts list is empty") are ignored.
- Catches: YAML errors, unknown modules/keywords, malformed task structure. Does **not** check module arguments.

### 6.2 Level 3 – `ansible-lint`
- Command: `ansible-lint -f sarif --nocolor playbook.yml` in a directory containing `.ansible-lint` = [reference/ansible-lint.yml](reference/ansible-lint.yml).
- Config **(verified)**: `offline: true`; no `profile` (default rules); `skip_list`: `jinja[invalid]`, `jinja[spacing]`, `name[template]`, `yaml[line-length]` – false positives on literal `{{ }}` text and long literal lines; `warn_list`: `name[casing]`, `command-instead-of-module`, `command-instead-of-shell`, `no-tabs` – tabs are legitimate content (e.g. a Makefile in `copy.content`) and level 1 allows `\t` (§4.3), but `no-tabs` **(verified)** flags any tab in a task value (it checks the parsed value, so an escaped `\t` is flagged too) and would otherwise block the Draft.
- Exit codes **(verified)**: `0` = no blocking issues (warnings possible), `2` = violations. Anything else = tool failure.
- Parse SARIF from the **full lint stdout** (captured separately from stderr and never truncated, §7.2): `runs[0].results[]` → `ruleId`, `message.text`, `level` (`error` / `warning`; **(verified)** warn_list rules come as `warning`), `locations[0].physicalLocation.region.startLine/startColumn`. Do not use the JSON (`-f json`) severity field to decide blocking: it is not reliable (a `load-failure` came as `minor` but failed the run).
- **Issue message:** `message.text` alone often only names the task (`Task/Handler: <task name>`), so the tooling service adds what the rule wants: `shortDescription.text` of the entry with the same id in `runs[0].tool.driver.rules[]`. **(verified)** ansible-lint lists each rule once, and this text is the message of the **first** finding of the rule. For most rules it is constant; for some it depends on the task (`command-instead-of-module`: "curl used in place of get_url or uri module"; `args[module]`: the argument error itself), so it can be wrong for a later finding. Composition (`SarifParser`; both texts trimmed, first match wins):
  1. no such rule, or its text is missing, blank or not a string → `message.text`;
  2. `message.text` missing or blank → the rule text;
  3. a **later** finding of a rule that is not in `RulesWithConstantMessage` → `message.text`;
  4. one text contains the other (ignoring case) → the longer one, once;
  5. otherwise `<rule text> (<message.text>)`, e.g. `Commands should not change things if nothing needs doing. (Task/Handler: Run it)`.

  `RulesWithConstantMessage` lists rules whose message is constant (checked in the ansible-lint 26.11.0 sources; an in-image test compares two findings of each). **Known limit:** later findings of every other rule keep only `message.text`. Stored runs are not changed: runs from before this rule keep their old messages.
- Typical blocking findings **(verified)**: `args[module]` (bad choice / unknown option, regular modules only), `no-changed-when`, `risky-file-permissions` (`copy`/`file`/`get_url` without `mode`), `yaml[indentation]`.

### 6.3 Storing results
One `validation_runs` row per executed tool: `tool`, `tool_version`, `success`, `issues` (normalized list), `output` (sanitized, ≤ 256 KB – what it contains per tool: §7.2), `yaml_sha256`, `duration_ms`, `created_by` = current user (must be the Draft author), `created_at`. Audit `version.validated` (details: success per tool, hash).

`created_at`: **one value per validate request** (from `TimeProvider`, taken once when the runs are stored), shared by the runs of that request. "Latest run" (§6.5, the submit trigger) is ordered by `created_at` only, without a tie-break, so runs of different requests must have different timestamps – tests with a fake clock advance it between validations ([database.md §6](database.md#6-ef-core-mapping-rules)). **Known limit:** when two validations of one Draft overlap, the one stored later is the latest, even if it checked the older content: the Draft then shows `Outdated` although its current content passed, and the author validates again. Nothing wrong is stored, and submit compares the hash. The response `ValidationResult.runs` contains the runs stored by this request (one or two); the history is `listValidations`.

Storage is **all-or-nothing per request**, in one transaction after the tooling call returns. The transaction first locks the playbook row and re-reads the version ([database.md §6](database.md#6-ef-core-mapping-rules)): the Draft was deleted meanwhile → 404 `not_found`, it is no longer a Draft → 409 `version_not_draft`, the playbook was archived → 409 `playbook_archived` – in each case nothing is stored. Then:
- syntax-check failed (exit 4) → store the syntax-check run only (lint was not run);
- syntax-check passed → store both runs;
- tooling failure, timeout, crash or overload → store **nothing**, no audit event, return 503 (`ansible_service_unavailable` / `ansible_service_timeout`).

So a stored passing syntax-check run always has a lint run with the same hash next to it.

### 6.4 Mapping issues to tasks and fields
`ValidationIssue { taskPosition, field, rule, message, severity }`:
- `taskPosition` = the task whose line range contains the issue line; `null` for play-level issues.
- `field` = the param whose key is on the issue line; otherwise, for an issue inside a task, best-effort from the message (`value of (\S+) must be`, `Unsupported parameters for .*?: (.+)`, `missing required arguments: (.+)`); otherwise `null`. The `Unsupported parameters` pattern is **lazy** (`.*?`): Ansible appends `Supported parameters include: …`, which a greedy `.*: ` would capture instead of the bad option. Of a captured list (`pkg_name, foo. Supported parameters include: …`) only the first name is taken, and only when it is a plain option name (`[A-Za-z0-9_]+`, optionally quoted), so `field` never carries message text. For ansible-lint these texts come from the rule text (§6.2), which stands first in the message, so the patterns find it before the task name – and only for the first `args[module]` finding of a run.
- `rule` = the SARIF `ruleId`; `"syntax-check"` for every syntax-check issue. A SARIF result with a missing or empty `ruleId` gets the rule `"ansible-lint"` in the tooling service, so the API never receives an empty rule ([architecture.md AD-18](architecture.md#4-key-architectural-decisions)).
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
| `POST /v1/module-docs` | `{"modules": ["ansible.builtin.copy", …]}` (1–100 distinct FQCNs, each matching `^[a-z0-9_]+\.[a-z0-9_]+\.[a-z0-9_]+$`) | `{"ansibleCore": "...", "docs": {"<fqcn>": {…doc…}}, "missing": ["…"]}` – `docs` holds only the `doc` object of each module (not `examples`, `metadata`, `return`); `missing` = requested FQCNs whose key is absent from the ansible-doc output |
| `POST /v1/validate` | `{"yaml": "...", "groups": ["web", "database"]}` – `yaml` ≤ 1 048 576 bytes in UTF-8 (the level-1 limit, §4.3; checked by the service → 400); `groups` 1–10 distinct names, each matching the group regex (`host_groups_name_format` of `schema.sql`) – re-checked by the service as defence in depth (→ 400); request body ≤ 4 MB (Kestrel `MaxRequestBodySize` of the tooling service → 413), because the JSON encoding of 1 MiB of YAML is larger than 1 MiB (escaped `\n` and `"`, non-ASCII as `\uXXXX`). **The API's JSON escaping must stay below 4× the YAML size**, otherwise YAML that passes level 1 can exceed the body limit: the API serializes this request with `JavaScriptEncoder.UnsafeRelaxedJsonEscaping` (service-to-service JSON, never embedded in HTML), whose worst case is 3× (a character outside the BMP: 4 UTF-8 bytes → a 12-byte escaped surrogate pair); the default encoder writes HTML-sensitive ASCII (`<`, `>`, `&`, `'`, `+`, `` ` ``) as 6-byte `\u00XX` – 6× (B4b review). Tested in `AnsibleToolingClientTests` with YAML of exactly 1 048 576 bytes | `{"ansibleCore", "ansibleLint", "syntaxCheck": ToolResult, "lint": ToolResult \| null}` |

`ToolResult = { success, exitCode, timedOut, durationMs, output, issues: [{ line, column, rule, message, level }] }`.

Errors of the tooling service (ProblemDetails):

| Endpoint | Invalid request | Body too large | Tool failure (unexpected exit code, crash, unparsable output, output cap exceeded) | Timeout | Overloaded |
|---|---|---|---|---|---|
| `POST /v1/validate` | 400 | 413 (body > 4 MB) | 500 | 504 (body: ProblemDetails, `application/problem+json`, with the fields of the timed-out tool's `ToolResult` – `success`, `exitCode`, `timedOut: true`, `durationMs`, `output`, `issues` – as extensions) | 503 (§7.2) |
| `POST /v1/module-docs` | 400 | 413 (Kestrel default limit) | 500 | 504 | – (no concurrency limit) |

The API maps 500 and 503 to 503 `ansible_service_unavailable`, 504 (and its own HTTP timeout, api.md §9) to 503 `ansible_service_timeout`. A tooling 400 or 413 means the API sent something it should have rejected itself (level 1 limits the YAML to the same 1 MiB, §4.3; the import checks the configured FQCNs first, §3.3) – it is logged as an error and returned as 500 `internal_error`.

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
- All tool processes go through `ProcessRunner` (`Apm.AnsibleTooling/Processes`): `ExecuteAsync` (not `ExecuteBufferedAsync`) with **capped pipes** (`CappedOutputBuffer`, so a process never blocks on a full pipe and memory stays bounded) and a `CancellationTokenSource` timeout (default 30 s per process, `Tooling__ProcessTimeoutSeconds`). Capture caps: ansible-doc stdout and ansible-lint stdout 4 MB each (exceeding it is a tool failure, never a partial parse); syntax-check stdout+stderr 4 MB (exceeding it truncates). The 256 KB limit of stored output is applied after sanitizing (see the output rules below). The startup version probe (§7.1) is the only process outside `ProcessRunner`. Cancellation must kill the whole process tree – tested since B4 (#16): a timeout cancels a long-running command **with child and grandchild processes**, and none of them remains, not even as a zombie.
- Environment: **exactly** `HOME` (per request, see below), `ANSIBLE_CONFIG=/etc/apm/ansible.cfg`, `ANSIBLE_NOCOLOR=1`, `ANSIBLE_FORCE_COLOR=0`, `PY_COLORS=0`, `LANG=C.UTF-8`, plus `PATH` (to find `python3`, `ansible-doc`, …) – **nothing inherited** from the container environment (`ASPNETCORE_*`, `DOTNET_*`, `Tooling__*`, …). CliWrap's `WithEnvironmentVariables` only adds/overrides on top of the inherited environment, so every other inherited variable must be removed explicitly (set to `null`). `ProcessRunner` and the startup version probe build this environment for every process (`ToolProcessEnvironment.Build`); since B4 a test in the tooling image checks that a tool process receives exactly these variables (#7). The container itself has no secrets in its environment.
- Each request gets its own directory `/work/<guid>/` (tmpfs), deleted in `finally`: for a validation with `playbook.yml`, `inventory.ini`, `.ansible-lint` and `home/`, for `/v1/module-docs` only with `home/`.
- **`HOME` is `/work/<guid>/home`** (#32), shared only by the processes of one request. `~/.ansible` is a default search path for plugins and collections and, with `offline: true`, the cache directory of ansible-lint, so nothing a process leaves there can reach a later request. ansible-lint does not lint files of `home/`: it gets `playbook.yml` explicitly and only follows files that the playbook refers to (tested in the image). The startup version probe serves no request and gets `HOME=/nonexistent`; `python3 -I` does not use it.
- **Still shared**, because all tool processes run with the UID of the service: `/tmp` (incl. `local_tmp` `/tmp/ansible-local`), and – only while requests overlap – the directories of the other requests in `/work` and the processes in `/proc`. The separate `HOME` stops files from surviving a request; it is not a security boundary between two running requests.
- **Sanitizing** = absolute work paths replaced by `playbook.yml`, so container paths never reach users. It always runs on the complete captured text, **before** truncating to 256 KB, so truncation can never leave a cut-off path behind.
- Output of **syntax-check**: stdout+stderr captured together, sanitized, then truncated to 256 KB; issues are parsed from it (§6.1).
- Output of **ansible-lint**: stdout and stderr are captured **separately**. stdout carries the SARIF document: it is parsed **in full** (never truncated; over the 4 MB cap → tool failure, 500), and the stored `output` of the lint run is that stdout, sanitized, then truncated to 256 KB. stderr is only logged at Debug level and is never stored or returned: ansible-lint 26.11.0 writes noise there even for clean files – **(verified)** warnings and deprecation notices for the golden file, and a traceback (`Error in matching skip comment to a task`) observed in B3a (open item #26, delivered in B4).
- Output of **ansible-doc** (`/v1/module-docs`) is handled differently, because it is parsed as JSON: stdout only, **not truncated**, with a hard cap of 4 MB – exceeding it → 500 ProblemDetails (never a partial parse). stderr is ignored (it carries warnings such as `[WARNING]: … was not found`) and logged at Debug level. **(verified)** stdout for the 21 MVP modules is ≈ 322 KB; the `doc` objects alone ≈ 166 KB.
- Concurrency: at most 2 **validations** at a time (`SemaphoreSlim`; `/v1/module-docs` is not limited); wait up to 10 s, then HTTP 503 (API → 503 `ansible_service_unavailable` with `Retry-After`).
- Performance reference **(verified on a dev machine)**: `ansible-doc` for 2 modules ≈ 0.5 s, syntax-check ≈ 0.5 s, ansible-lint ≈ 2–3 s – a validation request takes a few seconds, so it is synchronous.

### 7.3 Container isolation (see [docker.md](docker.md))
Non-root user created in the image (a uid without a passwd entry breaks Ansible's user lookup), `read_only: true`, tmpfs for `/tmp` and `/work`, `cap_drop: [ALL]`, `no-new-privileges`, `pids_limit`, memory/CPU limits, attached only to the internal network `tooling` (no internet, no database, no Keycloak).

## 8. Security findings that shaped these rules (verified)

| Finding | Consequence in APM |
|---|---|
| `--syntax-check` executes `lookup('pipe', …)` placed in the play **name** or **hosts** | Play name is `!unsafe`; `hosts` is built only from validated group names; tooling is isolated |
| `ansible-lint` executes such a lookup in `hosts` | Same |
| `when: lookup(...)` executes even without `{{ }}` (it is an expression) | No free-form `when`; structured conditions with allow-listed parts |
| `!unsafe` blocks templating in names, `hosts`, vars and module params; ansible-lint accepts it; `!unsafe |` keeps `{{` literally at runtime | All user strings `!unsafe`, multi-line as literal blocks (except the D-17 strings below) |
| ansible-core 2.22 re-resolves an `!unsafe` scalar as if it were plain, whatever its style: `!unsafe "0644"` → 420, `"yes"` → `True`, `""` → `null`; `!unsafe "="`, `"<<"` and `\|` + `yes\n` make the file unloadable (found by the `DataLoader` round trip, #27) | D-17: a value the YAML 1.1 resolvers would read as another type is double-quoted **without** `!unsafe` – only when it consists of `[A-Za-z0-9 \t._:+~<=-]` (plus one trailing `\n`), so it cannot contain a template marker; every other value keeps `!unsafe` (§5.2) |
| `ansible_connection: local` in play vars would run tasks on the controller; `copy src` reads controller files | APM emits no `vars`, no connection settings; reviewers see `src` paths explicitly |
| Credentials end up in exported YAML through headers or URLs | `get_url.headers` denied; level 1 rejects userinfo in URL options |
| `command`/`shell` `free_form` and `debug.var` bypass the literal-value model | Denied options |
| ansible-lint skips argument checks for action-plugin modules and ignores `mutually_exclusive` | Level-1 validation with `constraints` from `modules.json` |

## 9. Limitations of the MVP (state them in the UI help)
No variables, facts other than the three condition facts, loops, handlers/notify, blocks, tags, roles, `include`/`import`, Vault, multiple plays, `delegate_to`, or modules outside the catalog. Values are literal. These are product limits, not Ansible limits.
