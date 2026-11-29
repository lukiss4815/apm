# B3 – Playbooki, szkice, YAML

← [F1](05-F1-web-auth.md) · [PROGRESS](../PROGRESS.md) · [WORKFLOW](../WORKFLOW.md) · [F2](07-F2-web-playbooki.md) →

| Wymaga | Gałąź | Wysiłek | Przegląd |
|---|---|---|---|
| B2 | `feat/b3-playbooks-drafts-yaml` | high | `/code-review` + `/security-review` |

Kryteria akceptacji: `agent-docs/implementation-stages.md` → etap **B3**.

## Co robi

Serce aplikacji: endpointy playbooków, lista wersji, tworzenie szkicu (reguły kopiowania), zapis
szkicu (pełna zamiana, `rowVersion`, walidacja poziomu 1), podgląd, pobieranie, deterministyczny
generator YAML z `!unsafe` i mapą linii, `allowedActions`. 12 operacji API.

Jeśli sesja robi się długa – podziel na **B3a** (generator + walidator + test golden) i **B3b**
(endpointy), dwie sesje na tej samej gałęzi.

## Przed

Wspólna lista: [WORKFLOW §3](../WORKFLOW.md#3-lista-przed-każdym-etapem). Dodatkowo:

- [ ] Uruchomiony **G9** dla B3. Decyzja: jedna sesja czy B3a/B3b (zapisz w „Wynik”).
- [ ] Katalog modułów zaimportowany (21).

## Prompt (nowa sesja, tryb planowania)

```text
Implement stage B3 – Playbooks, drafts, YAML of APM.

Read first: AGENTS.md, agent-docs/implementation-stages.md (stage B3), and: workflow.md (all),
ansible-integration.md §4 and §5, api.md (all), database.md §6, backend-architecture.md §17,
reference/examples/ (both files),
reference/openapi.yaml (paths /playbooks and /versions except validations, submit and reviews).

Scope: only B3. Operations: listPlaybooks, createPlaybook, getPlaybook, updatePlaybook,
archivePlaybook, listVersions, createDraft, getVersion, updateDraft, deleteDraft,
previewVersionYaml, downloadVersionYaml. No validation runs, submit or reviews yet.
Work on the current branch feat/b3-playbooks-drafts-yaml (check with `git branch --show-current`; stop if it differs).

Pay special attention to:
- YamlPlaybookGenerator with the YamlDotNet low-level Emitter: every user string tagged !unsafe,
  rules of ansible-integration.md §5.2 exactly, deterministic, LF, UTF-8 without BOM, SHA-256,
  line map (§5.6). Golden test byte-for-byte against reference/examples/install-nginx.yml.
- Level-1 validation: every row of ansible-integration.md §4.3 with the exact error keys (0-based task
  indexes). Preview returns 200 with `errors`; save returns 400.
- Save: stale rowVersion → 409 concurrency_conflict BEFORE level 1 (backend-architecture.md §17);
  full replace of tasks/groups; always set playbook_versions.updated_at; set playbooks.updated_at
  (database.md §6); reordering works thanks to the deferrable constraints.
- Create Draft copies the latest version (any status), skips archived groups, sets parent_version_id;
  409 draft_already_exists / playbook_archived.
- Download: frozen YAML for submitted versions, fresh YAML for Drafts, Content-Disposition slug rule,
  X-Content-Sha256, audit version.downloaded only for Approved.
- allowedActions per api.md §5 (Edit, Validate, Delete, Download; Update, Archive, CreateDraft).
- Audit events from workflow.md §7 for every operation in this stage, same transaction.
- Keep the CORS exposed headers (Content-Disposition, X-Content-Sha256, Location, Retry-After – already
  configured since B1, authentication.md §3); the web app reads them.
- Open item #10 (doc/PROGRESS.md): database trigger errors (SQLSTATE 23514) from the new write
  endpoints are mapped to 409 with the closest code and logged at warning level (architecture.md
  §2.2) – never 500. Test it with a forced trigger violation.
- Open item #15: the import removes deniedOptions only from top-level options; level-1 validation
  must reject denied options at every nesting level (suboptions) too – unit test with a synthetic
  module definition (none of the 21 MVP modules has suboptions).

Work like this: plan first, implement, verify every B3 acceptance criterion by running it, and
report PASS/FAIL per criterion with command and output.
If documentation is contradictory or a criterion cannot be met, stop and describe the problem.
Finish with the AGENTS.md §4.8 report.
```

### Opcja podziału

**B3a – tylko generator (pierwsza sesja):**
```text
Implement the first half of stage B3 of APM: only the YAML generator and level-1 validator, no
endpoints. Read AGENTS.md, implementation-stages.md (B3), ansible-integration.md §4 and §5,
reference/examples/. Work on the current branch feat/b3-playbooks-drafts-yaml (check with `git branch --show-current`; stop if it differs). Deliver
IPlaybookYamlGenerator (Application port) and YamlPlaybookGenerator (Infrastructure) with line map and
SHA-256, the level-1 validator with one test per row of ansible-integration.md §4.3, and the golden
test that must match install-nginx.yml byte for byte. Plan first, then implement, then run the tests
and report results. Stop on contradictions.
```
**B3b – endpointy (druga sesja):** prompt całego etapu + na końcu:
`The generator and level-1 validator already exist on this branch (B3a) – reuse them, do not rewrite them.`

## Dowód i follow-upy

Po implementacji: **G1** → (**G2**, aż wszystko PASS) → poniższe → **G6** → **G5** (prompty w [WORKFLOW §6](../WORKFLOW.md#6-prompty-ogólne), `<ID>` = `B3`).

```text
Generate YAML for a playbook whose names and params contain {{ lookup('pipe','id') }}, a multi-line
value with trailing newlines, a value starting with a space, and a dict param. Show the YAML and
explain why every user value stays literal.
```

```text
List every row of ansible-integration.md §4.3 and the test that asserts its error key.
```

## Po

Wspólna lista: [WORKFLOW §4](../WORKFLOW.md#4-lista-po-każdym-etapie). Dodatkowo:

- [ ] Test golden zgodny bajt w bajt z `install-nginx.yml`.
- [ ] Sam przeczytałem jeden wygenerowany YAML: każda wartość użytkownika `!unsafe`, LF, końcowy znak nowej linii.
- [ ] Follow-up z wstrzyknięciem: `{{ lookup('pipe','id') }}` zostaje dosłowne wszędzie.
- [ ] Każdy wiersz `ansible-integration.md` §4.3 ma test z kluczem błędu.
- [ ] Nieaktualny `rowVersion` → 409 przed jakimkolwiek 400; zapis samego zadania podbija `rowVersion`.
- [ ] Zamiana kolejności dwóch zadań zapisuje się bez błędu ograniczeń.
- [ ] Drugi szkic → 409 `draft_already_exists`; zarchiwizowane grupy nie są kopiowane.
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
$t = Get-ApmToken author
curl.exe -s -D headers.txt -o playbook.yml -H "Authorization: Bearer $t" "http://localhost:5080/api/v1/versions/$vid/yaml"
Get-Content headers.txt | Select-String "Content-Disposition|X-Content-Sha256"
(Get-FileHash playbook.yml -Algorithm SHA256).Hash.ToLower()            # = X-Content-Sha256
Get-Content playbook.yml -Raw                                           # !unsafe przy nazwie z {{ }}
Remove-Item headers.txt, playbook.yml
Invoke-Apm author "/api/v1/playbooks/$($pb.id)/versions" POST           # 409 draft_already_exists
```

## Wynik (wypełnij przed scaleniem)

- **Sesje:** 
- **PR:** #
- **Data scalenia:** 
- **Odstępstwa od planu / nowe decyzje (AD-…, D-…):** 
- **Weryfikacja ręczna – co sprawdziłem i wynik:** 
- **Otwarte sprawy (→ `PROGRESS.md`):**
