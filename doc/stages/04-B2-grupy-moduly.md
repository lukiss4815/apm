# B2 – Grupy hostów i katalog modułów

← [F0](03-F0-web-narzedzia.md) · [PROGRESS](../PROGRESS.md) · [WORKFLOW](../WORKFLOW.md) · [F1](05-F1-web-auth.md) →

| Wymaga | Gałąź | Wysiłek | Przegląd |
|---|---|---|---|
| B1 | `feat/b2-host-groups-modules` | high | `/code-review` |

Kryteria akceptacji: `agent-docs/implementation-stages.md` → etap **B2**.

## Co robi

CRUD grup hostów (archiwizacja zamiast usuwania), endpoint tooling `POST /v1/module-docs`, import
modułów „wszystko albo nic” z normalizacją, lista/szczegóły/włączanie modułów, seeding w Development,
zdarzenia audytu. 8 operacji API.

## Przed

Wspólna lista: [WORKFLOW §3](../WORKFLOW.md#3-lista-przed-każdym-etapem). Dodatkowo:

- [ ] Tooling *healthy* (`docker compose ps`).

## Prompt (nowa sesja, tryb planowania)

```text
Implement stage B2 – Host groups and module catalog of APM.

Read first: AGENTS.md, agent-docs/implementation-stages.md (stage B2), and: ansible-integration.md
§2, §3, §4.1 and §7, api.md (all), workflow.md §4, §5 and §7, database.md §3 and §9, docker.md §5–6,
reference/modules.json, reference/openapi.yaml (paths /host-groups and /modules and the schemas they use).

Scope: only B2. Operations: listHostGroups, createHostGroup, updateHostGroup, archiveHostGroup,
listModules, getModule, updateModuleSettings, importModules – exactly as in openapi.yaml.
Work on the current branch feat/b2-host-groups-modules (check with `git branch --show-current`; stop if it differs).

Pay special attention to:
- Controllers with operationId set as endpoint name (api.md §2); path ids use :guid constraints.
- Tooling POST /v1/module-docs runs `ansible-doc -j -t module <fqcn…>` via CliWrap with an argument
  list (never a shell), timeout, sanitized output; reports `missing` modules (ansible-integration §3.3).
- Import is all-or-nothing in one transaction; config mismatches → 409 module_import_failed and the
  catalog is unchanged; tooling down → 503. Success → {imported, ansibleCore} + one audit event.
- Normalization exactly per ansible-integration.md §3.4; denied options removed; constraints attached.
- is_enabled survives re-import. The API reads modules.json from Modules:ConfigPath.
- Host group names immutable; 'all', 'ungrouped', 'localhost' rejected; archived group update/archive
  → 409 host_group_archived; allowedActions on HostGroup.
- Development seeding only when Development AND Database__SeedDataOnStartup=true (AD-12, database.md §9);
  set Database__SeedDataOnStartup: "true" for the api service in docker-compose.yml as part of B2; the
  integration-test host leaves it off. Host groups web ("Web servers"), database ("Database servers"),
  monitoring ("Monitoring servers") synchronously after migrations, only missing names inserted,
  host_group.created per inserted group with actor_id NULL. Module import in the background through
  the same import use case, only if the catalog is empty, at most 6 attempts 10 s apart while tooling
  starts; failure logged, not fatal; module.imported with actor_id NULL. Idempotent across restarts.
- Verification (implementation-stages.md B2): a recorded ansible-doc 2.22.0 fixture (doc objects only)
  committed with the tests; API integration tests use a stub tooling client serving it; the real
  POST /v1/module-docs is tested in Apm.AnsibleTooling.Tests inside the tooling image; plus the manual
  compose import below.

Work like this: plan first, implement, then verify every B2 acceptance criterion by running it
(the real import against the compose tooling container must return imported: 21). Report PASS/FAIL
per criterion with command and output.

Additional checks: restarting the API does not duplicate seeded groups; a disabled module stays
disabled after a re-import.
If documentation is contradictory or a criterion cannot be met, stop and describe the problem.
Finish with the AGENTS.md §4.8 report.
```

## Dowód i follow-upy

Po implementacji: **G1** → (**G2**, aż wszystko PASS) → poniższe → **G6** → **G5** (prompty w [WORKFLOW §6](../WORKFLOW.md#6-prompty-ogólne), `<ID>` = `B2`).

```text
Show the GET /api/v1/modules/ansible.builtin.file response for the `state` option and the
GET /api/v1/modules/ansible.builtin.copy constraints. Compare the response shape against the
ModuleDefinition schema in openapi.yaml.
```

```text
Show the exact argument list passed to CliWrap for ansible-doc and prove with a test that a module
name containing spaces or shell characters is rejected before any process starts.
```

## Po

Wspólna lista: [WORKFLOW §4](../WORKFLOW.md#4-lista-po-każdym-etapie). Dodatkowo:

- [ ] Prawdziwy import → `imported: 21`, `ansibleCore: "2.22.0"`.
- [ ] `file.state` ma `choices` i `choiceDescriptions`; `command` nie ma `free_form`; `copy` ma `constraints`.
- [ ] Zły config → 409 `module_import_failed`; katalog bez zmian (test).
- [ ] Ponowny import zachowuje wyłączone moduły.
- [ ] Nie-Admin → 403; grupa `all` → 400; duplikat → 409 `host_group_name_taken`.
- [ ] Seeding: `web`, `database`, `monitoring`; restart API bez duplikatów.

## Weryfikacja ręczna (Ty)

Funkcje `Get-ApmToken`, `Show-Jwt`, `Invoke-Apm`: [WORKFLOW §7](../WORKFLOW.md#7-weryfikacja-ręczna-powershell).

```powershell
Invoke-Apm admin /api/v1/modules/import POST                                  # imported: 21
(Invoke-Apm admin /api/v1/modules/ansible.builtin.file).options.state         # choices + choiceDescriptions
(Invoke-Apm admin /api/v1/modules/ansible.builtin.command).options.PSObject.Properties.Name   # bez free_form
(Invoke-Apm admin /api/v1/modules/ansible.builtin.copy).constraints
Invoke-Apm admin /api/v1/modules/ansible.builtin.debug PATCH @{ isEnabled = $false }
Invoke-Apm admin /api/v1/modules/import POST
(Invoke-Apm admin /api/v1/modules/ansible.builtin.debug).isEnabled            # False
Invoke-Apm admin /api/v1/modules/ansible.builtin.debug PATCH @{ isEnabled = $true }
Invoke-Apm author /api/v1/host-groups POST @{ name = 'x1' }                   # 403
Invoke-Apm admin  /api/v1/host-groups POST @{ name = 'all' }                  # 400
Invoke-Apm admin  /api/v1/host-groups POST @{ name = 'web' }                  # 409 host_group_name_taken
docker compose restart api; Start-Sleep 15
(Invoke-Apm admin /api/v1/host-groups).name                                   # web, database, monitoring – bez duplikatów
docker compose exec postgres psql -U apm -d apm -c "select action, occurred_at from audit_events order by occurred_at desc limit 5"
```

## Wynik (wypełnij przed scaleniem)

- **Sesje:** 
- **PR:** #
- **Data scalenia:** 
- **Odstępstwa od planu / nowe decyzje (AD-…, D-…):** 
- **Weryfikacja ręczna – co sprawdziłem i wynik:** 
- **Otwarte sprawy (→ `PROGRESS.md`):**
