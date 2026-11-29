# B4 – Walidacja i wysłanie do recenzji

← [F2](07-F2-web-playbooki.md) · [PROGRESS](../PROGRESS.md) · [WORKFLOW](../WORKFLOW.md) · [F3a](09-F3a-edytor-struktura.md) →

| Wymaga | Gałąź | Wysiłek | Przegląd |
|---|---|---|---|
| B3 | `feat/b4-validation-submit` | high | `/code-review` + `/security-review` |

Kryteria akceptacji: `agent-docs/implementation-stages.md` → etap **B4**.

## Co robi

Tooling `POST /v1/validate` (syntax-check + ansible-lint w izolowanym kontenerze), endpoint walidacji,
historia walidacji, `ValidationState`, wysłanie do recenzji, limity żądań, mapowanie błędów tooling.
3 operacje API.

## Przed

Wspólna lista: [WORKFLOW §3](../WORKFLOW.md#3-lista-przed-każdym-etapem). Dodatkowo:

- [ ] Uruchomiony **G9** dla B4.
- [ ] Tooling *healthy*.

## Prompt (nowa sesja, tryb planowania)

```text
Implement stage B4 – Validation and submit of APM.

Read first: AGENTS.md, agent-docs/implementation-stages.md (stage B4), and: ansible-integration.md
§5.3 and §6–8, workflow.md §2 and §6, api.md §3, §4 and §9, docker.md §3 (ansible-tooling service),
reference/ansible-lint.yml, reference/openapi.yaml (validations and submit paths).

Scope: only B4. Operations: listValidations, validateVersion, submitVersion. No reviews yet.
Work on the current branch feat/b4-validation-submit (check with `git branch --show-current`; stop if it differs).

Pay special attention to:
- Tooling: per-request directory /work/<guid>/ with playbook.yml, inventory.ini (groups as empty
  sections) and .ansible-lint; deleted in finally. Reuse the existing ProcessRunner and
  CappedOutputBuffer (Apm.AnsibleTooling/Processes, from B2) – do not write a second process runner.
  CliWrap with argument lists only, timeout 30 s, cancellation kills the whole process tree, output
  capped at 256 KB and sanitized (no container paths), max 2 concurrent validations (10 s wait → 503).
- Open item #7 (doc/PROGRESS.md): the process environment is EXACTLY the variables of
  ansible-integration.md §7.2 plus PATH; nothing inherited from the container (today ProcessRunner
  only adds variables on top of the inherited environment – unset every other one). Test it.
- Open item #16: a test that starts a long-running command WITH child processes, lets the timeout
  fire and asserts that no process of the tree remains (also acceptance criterion 5).
- Open item #17: request body limit of the tooling service ≤ 1 MB for POST /v1/validate (Kestrel
  default is 30 MB) → 413 ProblemDetails. Defence in depth: the API never sends more (level 1
  limits the generated YAML to 1 MB), so a tooling 413 is a bug and is handled like a tooling 400.
- Exit codes: syntax-check 0 / 4, ansible-lint 0 / 2, anything else = tool failure. Parse SARIF, not
  the JSON severity. Map issues to taskPosition (1-based) and field via the line map.
- Storage all-or-nothing per request (ansible-integration §6.3); tooling failure/timeout stores
  nothing and returns 503 with Retry-After.
- ValidationState exactly per §6.5 (ordered rules); never stored.
- Submit: level 1 (incl. ≥1 task and ≥1 target group), Passed for the regenerated YAML (hash),
  no archived target group, freeze generated_yaml + submitted_at, audit version.submitted. The
  database trigger re-checks the hash – the generator must be deterministic.
- Rate limits from api.md §9 partitioned by user, 429 with code rate_limited and Retry-After.
- allowedActions Validate and Submit per api.md §5 (B3 delivered Edit, Delete, Download, Update,
  Archive, CreateDraft); level 1 of validate also requires ≥ 1 target group (D-14).

Work like this: plan first, implement, verify every B4 acceptance criterion by running it (real
tooling container, real golden playbook). Report PASS/FAIL per criterion with command and output.

Additional check: with the tooling container stopped, browsing, downloading and /health/ready still
work.
If documentation is contradictory or a criterion cannot be met, stop and describe the problem.
Finish with the AGENTS.md §4.8 report.
```

## Dowód i follow-upy

Po implementacji: **G1** → (**G2**, aż wszystko PASS) → poniższe → **G6** → **G5** (prompty w [WORKFLOW §6](../WORKFLOW.md#6-prompty-ogólne), `<ID>` = `B4`).

```text
Security test: create a Draft whose playbook name, task names and params contain
{{ lookup('pipe','id') }} and "x' or lookup('pipe','id')". Validate it. Show that the tooling output
contains no command result, that the YAML is literal, and that the tooling container still cannot
reach the internet.
```

```text
Prove the process-tree kill: run the tooling test that starts a long-running command with child
processes, cancels it, and asserts no process remains. Show the output.
```

## Po

Wspólna lista: [WORKFLOW §4](../WORKFLOW.md#4-lista-po-każdym-etapie). Dodatkowo:

- [ ] Złoty playbook → `Passed`; zmiana jednej wartości → `Outdated`; ponowna walidacja → `Passed`.
- [ ] `command` bez `changedWhen` → `Failed`, `no-changed-when` przy właściwym zadaniu.
- [ ] `name[casing]` to tylko ostrzeżenie; wysłanie nadal możliwe.
- [ ] Wysłanie bez Passed → 409 `validation_required`; z Passed → `InReview`, hash zamrożonego YAML = hash walidowanego.
- [ ] Tooling zatrzymany → 503 `ansible_service_unavailable`, **brak** zapisanej walidacji, przeglądanie/pobieranie działa, `/health/ready` OK.
- [ ] Długi proces zabity po timeoucie; brak procesów potomnych.
- [ ] Brak ścieżek `/work/...` w odpowiedziach.
- [ ] Follow-up bezpieczeństwa czysty.
- [ ] 11. walidacja w minucie → 429 z `Retry-After`.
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
$task = @{ position = 1; name = 'Check config'; moduleFqcn = 'ansible.builtin.command'; params = @{ cmd = 'nginx -t' } }
$v = Invoke-Apm author "/api/v1/versions/$vid" PUT @{ targetGroupIds = @($web); become = $true; gatherFacts = $false; tasks = @($task); rowVersion = $v.rowVersion }
Invoke-Apm author "/api/v1/versions/$vid/validations" POST          # Failed, no-changed-when, taskPosition 1
Invoke-Apm author "/api/v1/versions/$vid/submit" POST               # 409 validation_required
$v = Invoke-Apm author "/api/v1/versions/$vid"
$task.changedWhen = $false
$v = Invoke-Apm author "/api/v1/versions/$vid" PUT @{ targetGroupIds = @($web); become = $true; gatherFacts = $false; tasks = @($task); rowVersion = $v.rowVersion }
Invoke-Apm author "/api/v1/versions/$vid/validations" POST          # Passed
Invoke-Apm author "/api/v1/versions/$vid/submit" POST               # InReview

docker compose stop ansible-tooling
Invoke-Apm author "/api/v1/versions/$vid/validations" POST          # 503 ansible_service_unavailable
curl.exe -s http://localhost:5080/health/ready                       # nadal OK
docker compose start ansible-tooling

# limit: nowy szkic, świeże okno minutowe
Start-Sleep 61
$vid2 = (Invoke-Apm author /api/v1/playbooks POST @{ name = "Rate $(Get-Date -Format HHmmss)"; targetGroupIds = @($web) }).draftVersionId
1..11 | ForEach-Object { Invoke-Apm author "/api/v1/versions/$vid2/validations" POST | Out-Null }   # 11. wywołanie: HTTP 429
```
Uwaga: `Invoke-Apm` drukuje kod HTTP; jeśli `PUT` zwraca zaktualizowaną wersję, `$v` ma nowy
`rowVersion` – jeśli nie, pobierz wersję ponownie przed kolejnym zapisem.

## Wynik (wypełnij przed scaleniem)

- **Sesje:** 
- **PR:** #
- **Data scalenia:** 
- **Odstępstwa od planu / nowe decyzje (AD-…, D-…):** 
- **Weryfikacja ręczna – co sprawdziłem i wynik:** 
- **Otwarte sprawy (→ `PROGRESS.md`):**
