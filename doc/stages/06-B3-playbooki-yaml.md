# B3 – Playbooki, szkice, YAML

← [F1](05-F1-web-auth.md) · [PROGRESS](../PROGRESS.md) · [WORKFLOW](../WORKFLOW.md) · [F2](07-F2-web-playbooki.md) →

| Wymaga | Gałąź | Wysiłek | Przegląd |
|---|---|---|---|
| B2, PR `docs/b3-spec-fixes` (D-14) | `feat/b3-playbooks-drafts-yaml` | high | `/code-review` + `/security-review` |

Kryteria akceptacji: `agent-docs/implementation-stages.md` → etap **B3a** i **B3b**.

## Co robi

Serce aplikacji: endpointy playbooków, lista wersji, tworzenie szkicu (reguły kopiowania), zapis
szkicu (pełna zamiana, `rowVersion`, walidacja poziomu 1), podgląd, pobieranie, deterministyczny
generator YAML z `!unsafe` i mapą linii, `allowedActions`. 12 operacji API.

Etap jest podzielony (D-14) na **dwie sesje na tej samej gałęzi, jeden PR**:
- **B3a** – generator YAML + walidator poziomu 1 + test golden, czysty kod bez bazy;
- **B3b** – 12 endpointów, repozytoria, jednostka pracy, `allowedActions`, audyt (używa kodu z B3a).

## Przed

Wspólna lista: [WORKFLOW §3](../WORKFLOW.md#3-lista-przed-każdym-etapem). Dodatkowo:

- [ ] PR `docs/b3-spec-fixes` (D-14) scalony, gałąź etapu zrebase'owana na `main`.
- [ ] Uruchomiony **G9** dla B3.
- [ ] Przed B3b: katalog modułów zaimportowany **ponownie** po D-14 (nowe `requiredBy` w
      `systemd_service`): `Invoke-Apm admin /api/v1/modules/import POST` → `imported: 21`.

## Prompt B3a (nowa sesja, tryb planowania)

```text
Implement stage B3a – YAML generator and level-1 validator of APM (the first half of stage B3).

Read first: AGENTS.md, agent-docs/implementation-stages.md (stage B3, part B3a), and:
ansible-integration.md §3.2, §3.4, §4 and §5, architecture.md §2.1–2.2, backend-architecture.md §10,
reference/modules.json, reference/examples/ (both files).

Scope: only B3a – pure code, no repositories, endpoints, migrations or database access.
Work on the current branch feat/b3-playbooks-drafts-yaml (check with `git branch --show-current`; stop if it differs).

Deliver:
- IPlaybookYamlGenerator (Application port) with GeneratedPlaybook and TaskLines (ansible-integration.md
  §5.6), and YamlPlaybookGenerator (Infrastructure) with the YamlDotNet low-level Emitter. Add YamlDotNet
  to Directory.Packages.props (pinned).
- The level-1 validator (Application): input = request content, the module definitions and host groups
  it refers to, the current Draft's group and task ids, and the operation (create/update playbook, save,
  preview, validate, submit); output = errors keyed as in api.md §6, the normalized params
  (ansible-integration.md §4.2) and, for preview, only the elements without errors.

Pay special attention to:
- Every user string tagged !unsafe; the string rule of §5.2 exactly (double-quoted vs literal block,
  chomping); `when` plain without a tag; `hosts: []` for zero groups; params order from the task's
  basicOptions; LF, UTF-8 without BOM, final newline, SHA-256. The YamlDotNet notes of §5.2:
  WithNewLine("\n") (the default is CRLF on Windows), WithBestWidth(int.MaxValue), header lines written
  with "\n", implicit document end. Check the settings against the installed YamlDotNet version.
- Golden test byte-for-byte against reference/examples/install-nginx.yml, basicOptions taken from
  reference/modules.json. It must pass on Windows and in CI.
- Every row of ansible-integration.md §4.3 with its exact error key (0-based task indexes); level 1 owns
  all length/pattern/enum/range limits (api.md §3 step 2 does only JSON syntax, types, required).
- Open item #15 (doc/PROGRESS.md): an option with suboptions is rejected as a whole
  (tasks[i].params.<opt>), plus a recursive denied-name check with the full key – unit tests with a
  synthetic module definition (no imported option has suboptions or type dict).
- Preview omits every element with a level-1 error (§5.2, Preview row); generation from stored data
  never throws (§5 introduction).

Work like this: plan first, implement, verify every B3a acceptance criterion by running it, and
report PASS/FAIL per criterion with command and output.
If documentation is contradictory or a criterion cannot be met, stop and describe the problem.
Finish with the AGENTS.md §4.8 report. Do not start B3b.
```

## Prompt B3b (nowa sesja, tryb planowania)

```text
Implement stage B3b – Playbook and version endpoints of APM (the second half of stage B3).

Read first: AGENTS.md, agent-docs/implementation-stages.md (stage B3, part B3b), and: workflow.md (all),
api.md (all), database.md §4 and §6, backend-architecture.md §8 and §17, architecture.md §2.2,
ansible-integration.md §4.2, §5 (introduction and Preview row) and §6.5,
reference/openapi.yaml (paths /playbooks and /versions except validations, submit and reviews).

The generator and level-1 validator already exist on this branch (B3a) – reuse them, do not rewrite them.

Scope: only B3b. Operations: listPlaybooks, createPlaybook, getPlaybook, updatePlaybook,
archivePlaybook, listVersions, createDraft, getVersion, updateDraft, deleteDraft,
previewVersionYaml, downloadVersionYaml. No validation runs, submit or reviews yet.
Work on the current branch feat/b3-playbooks-drafts-yaml (check with `git branch --show-current`; stop if it differs).

Pay special attention to:
- Order of checks (api.md §3): step 2 is only JSON syntax, JSON types and required properties; all
  limits are level 1. A stale rowVersion → 409 concurrency_conflict BEFORE level 1
  (backend-architecture.md §17); 409 precedence playbook_archived > version_not_draft >
  first_version_not_deletable > concurrency_conflict. Preview returns 200 with `errors`; save returns 400.
- Save: full replace of tasks (unknown/foreign/repeated task id → 400 tasks[i].id) and target groups
  as a diff (database.md §6: kept groups keep their row, pvtg_group_active fires on INSERT); store the
  normalized params; always set playbook_versions.updated_at and mark it modified (xmin must change);
  set playbooks.updated_at; reordering works thanks to the deferrable constraints.
- Operations that check the playbook's state lock its row (SELECT … FOR UPDATE, database.md §6).
- Create Draft copies the latest version (any status), skips archived groups (positions renumbered),
  sets parent_version_id, number = max + 1; 409 draft_already_exists / playbook_archived; a lost race
  (23505 on playbook_versions_one_draft_uq / playbook_versions_number_uq) → draft_already_exists.
- Unit of work (architecture.md §2.2, api.md §6.2): DbUpdateConcurrencyException → 409
  concurrency_conflict; trigger errors (23514 without constraint name) → 409 per the table of api.md
  §6.2, warning log; CHECK violations → 500 internal_error, error log; errors raised at commit time
  translated the same way. This is open item #10 (doc/PROGRESS.md). Test with a DbCommandInterceptor
  that archives the selected group on a separate connection right before the target-group INSERT of
  createPlaybook.
- Download: frozen YAML for submitted versions, fresh YAML for Drafts (never fails), Content-Disposition
  slug rule of api.md §8 (current name, truncate to 60, trim trailing "-"), X-Content-Sha256, audit
  version.downloaded only for Approved.
- allowedActions per api.md §5, only Edit, Delete, Download (versions) and Update, Archive, CreateDraft
  (playbooks). Validate and Submit come in B4, Review in B5. Editing needs the Author role.
- Audit events from workflow.md §7 for every operation in this stage, same transaction; an
  updatePlaybook that changes nothing writes no event.
- Keep the CORS exposed headers (Content-Disposition, X-Content-Sha256, Location, Retry-After – already
  configured since B1, authentication.md §3); the web app reads them.
- EndpointNameTests: one row per new operation.

Work like this: plan first, implement, verify every B3b acceptance criterion by running it, and
report PASS/FAIL per criterion with command and output; re-run the B3a tests too.
If documentation is contradictory or a criterion cannot be met, stop and describe the problem.
Finish with the AGENTS.md §4.8 report.
```

## Dowód i follow-upy

Po każdej sesji: **G1** → (**G2**, aż wszystko PASS); po B3b dodatkowo poniższe → **G6** → **G5**
(prompty w [WORKFLOW §6](../WORKFLOW.md#6-prompty-ogólne), `<ID>` = `B3a` / `B3b`).

```text
Generate YAML for a playbook whose names and params contain {{ lookup('pipe','id') }}, a multi-line
value with trailing newlines, a value starting with a space, and (with a synthetic module definition)
a dict param. Show the YAML and explain why every user value stays literal.
```

```text
List every row of ansible-integration.md §4.3 and the test that asserts its error key.
```

## Po

Wspólna lista: [WORKFLOW §4](../WORKFLOW.md#4-lista-po-każdym-etapie). Dodatkowo:

- [ ] Test golden zgodny bajt w bajt z `install-nginx.yml` – także na Windows (LF, nie CRLF).
- [ ] Sam przeczytałem jeden wygenerowany YAML: każda wartość użytkownika `!unsafe`, LF, końcowy znak nowej linii.
- [ ] Follow-up z wstrzyknięciem: `{{ lookup('pipe','id') }}` zostaje dosłowne wszędzie.
- [ ] Każdy wiersz `ansible-integration.md` §4.3 ma test z kluczem błędu.
- [ ] Nieaktualny `rowVersion` → 409 przed walidacją poziomu 1 (także przy pustej nazwie zadania);
      400 wygrywa z 409 tylko przy zepsutym JSON, złym typie JSON lub braku wymaganego pola; zapis samego
      zadania podbija `rowVersion`.
- [ ] Zamiana kolejności dwóch zadań zapisuje się bez błędu ograniczeń.
- [ ] Drugi szkic → 409 `draft_already_exists`; zarchiwizowane grupy nie są kopiowane.
- [ ] Wymuszone naruszenie triggera → 409 (nie 500), w logu ostrzeżenie.
- [ ] `allowedActions` bez `Validate`/`Submit`/`Review` (przyjdą w B4/B5).
- [ ] Pobieranie: nazwa pliku ze sluga, `X-Content-Sha256` = hash pliku.
- [ ] Przeglądarka może czytać `Content-Disposition` / `X-Content-Sha256` (CORS exposed headers).
- [ ] `/security-review` zrobiony.

## Weryfikacja ręczna (Ty)

Funkcje `Get-ApmToken`, `Show-Jwt`, `Invoke-Apm`: [WORKFLOW §7](../WORKFLOW.md#7-weryfikacja-ręczna-powershell).

```powershell
# przygotowanie: grupa web, nowy playbook, jego szkic
$web = (Invoke-Apm admin /api/v1/host-groups | Where-Object name -eq 'web').id
$pb  = Invoke-Apm author /api/v1/playbooks POST @{ name = "Test $(Get-Date -Format HHmmss)"; targetGroupIds = @($web) }
$vid = $pb.draftVersionId
$v   = Invoke-Apm author "/api/v1/versions/$vid"
```
```powershell
$task = @{ position = 1; name = "Check {{ lookup('pipe','id') }}"; moduleFqcn = 'ansible.builtin.command'; params = @{ cmd = 'nginx -t' }; changedWhen = $false }
$body = @{ targetGroupIds = @($web); become = $true; gatherFacts = $true; tasks = @($task); rowVersion = $v.rowVersion }
Invoke-Apm author "/api/v1/versions/$vid" PUT $body                     # 200
Invoke-Apm author "/api/v1/versions/$vid" PUT $body                     # 409 concurrency_conflict (stary rowVersion)
(Invoke-Apm author "/api/v1/versions/$vid/preview" POST @{ targetGroupIds = @($web); become = $true; gatherFacts = $true; tasks = @($task) }).yaml
# podgląd z pustą nazwą zadania i bez grup: 200, errors z kluczami tasks[0].name i targetGroupIds, YAML z hosts: []
Invoke-Apm author "/api/v1/versions/$vid/preview" POST @{ targetGroupIds = @(); become = $false; gatherFacts = $true; tasks = @(@{ position = 1; name = ''; moduleFqcn = 'ansible.builtin.command'; params = @{ cmd = 'id' } }) }
$t = Get-ApmToken author
curl.exe -s -D headers.txt -o playbook.yml -H "Authorization: Bearer $t" "http://localhost:5080/api/v1/versions/$vid/yaml"
Get-Content headers.txt | Select-String "Content-Disposition|X-Content-Sha256"
(Get-FileHash playbook.yml -Algorithm SHA256).Hash.ToLower()            # = X-Content-Sha256
Get-Content playbook.yml -Raw                                           # !unsafe przy nazwie z {{ }}
Remove-Item headers.txt, playbook.yml
Invoke-Apm author "/api/v1/playbooks/$($pb.id)/versions" POST           # 409 draft_already_exists
```

## Wynik (wypełnij przed scaleniem)

- **Sesje:** G9 (kontrola sprzeczności przed B3 → D-14) · B3a: 1 (plan + generator YAML i walidator poziomu 1, `/code-review`, `/security-review`, poprawki, próba na prawdziwym Ansible) · B3b: 1 (plan + 12 endpointów, `/code-review`, `/security-review`, poprawki z testami, G2, sprawdzenie na stosie Compose), Opus 5.5
- **PR:** #25 (poprzedzony #24 – D-14, tag `contract-v1.4`, oraz #26 – `no-tabs` w `warn_list`)
- **Data scalenia:** 2026-12-01
- **Odstępstwa od planu / nowe decyzje (AD-…, D-…):** etap podzielony na B3a (kod bez bazy) i B3b (endpointy) na jednej gałęzi, jeden PR (D-14); reguły poziomu 1 doprecyzowane w B3a: dane uwierzytelniające w URL dla każdego schematu (ssh/git bez hasła, pozostałe bez userinfo, tabulatory i końce linii usuwane jak w `urlsplit`), znaki sterujące i U+2028/U+2029 w nazwach, długości w punktach kodowych, niesparowane surogaty (`ansible-integration.md` §4.3); YAML 1.1: zwykłe ciągi, które PyYAML odczytałby jako inny typ, w cudzysłowie, liczby niecałkowite zawsze w postaci float (`1.0e-05`), klucze słowników w porządku bajtowym; `when` z części z list dozwolonych, w razie niezgodności `when: false` (§5.2, §5.4); B3b: ścisłe typy JSON dla wszystkich endpointów (tekst zamiast liczby → 400, `api.md` §3); sortowanie po nazwie `lower(name) COLLATE "C"`, potem `id` (§7); `search` ze znakami sterującymi → 400 (też `/modules`, kod B2); `float` = skończona liczba JSON (§4.3); naruszenie `CHECK` → 500 + błąd w logu; mapowanie błędów wyzwalaczy po funkcji i komunikacie (gałąź roli → 500); `DbUpdateConcurrencyException` → 409 tylko dla wersji; stany InReview/Approved/Rejected w testach integracyjnych tworzone SQL-em (wyzwalacze nadal pilnują reguł); reguły projektu przeniesione z notatek agenta do dokumentów (`implementation-stages.md` §2, `WORKFLOW.md` §4, `backend-architecture.md` §20.4, `database.md` §8, `architecture.md` §2.3, `ansible-integration.md` §5.2)
- **Weryfikacja ręczna – co sprawdziłem i wynik:** na działającym stosie: create 201, allowedActions (v1 bez Delete), PUT 200, stary rowVersion → 409 concurrency_conflict, YAML z !unsafe dla lookup, author2 403, draft_already_exists, archiwizacja 204, playbook_archived; wcześniej przeczytany install-nginx.yml
- **Otwarte sprawy (→ `PROGRESS.md`):** zamknięte #10 (B3b) i #15 (B3a); nowe #26 (traceback `ansible-lint` na stderr, B4), #27 (test `DataLoader` w obrazie tooling, B4), #28 (EF Core loguje oczekiwane wyścigi wyzwalaczy jako Error, B6), #29 (testy integracyjne wrażliwe na obciążenie – timeout połączenia Npgsql przy działającym Compose, B6)
