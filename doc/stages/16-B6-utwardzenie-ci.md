# B6 – Utwardzenie i CI

← [F6](15-F6-web-admin.md) · [PROGRESS](../PROGRESS.md) · [WORKFLOW](../WORKFLOW.md) · [M1](17-M1-mobile-kolejka.md) →

| Wymaga | Gałąź | Wysiłek | Przegląd |
|---|---|---|---|
| B5, F6 | `feat/b6-hardening-ci` | medium | `/code-review` + `/security-review` |

Kryteria akceptacji: `agent-docs/implementation-stages.md` → etap **B6**.

## Co robi

Pełny pipeline GitHub Actions (backend, obraz tooling + testy, kontrola kontraktu, kontrola kopii;
job `web` już jest od F0), przegląd logowania i sekretów, odtwarzalne środowisko.

## Przed

Wspólna lista: [WORKFLOW §3](../WORKFLOW.md#3-lista-przed-każdym-etapem). Dodatkowo:

- [ ] Wszystkie etapy backendu i web do F6 scalone.

## Prompt (nowa sesja, tryb planowania)

```text
Implement stage B6 – Hardening and CI of APM.

Read first: AGENTS.md (§2.5), agent-docs/implementation-stages.md (stage B6), api.md §10,
architecture.md §5, docker.md §2 and §6.

Scope: only B6. Work on the current branch feat/b6-hardening-ci (check with `git branch --show-current`; stop if it differs).

Deliver in .github/workflows/ci.yml (extend the existing `backend` and `web` jobs, do not remove them):
- backend: restore, build, test (Testcontainers works on GitHub-hosted Linux runners);
- tooling: build the tooling image and run Apm.AnsibleTooling.Tests inside it;
- contract: generate the OpenAPI document at build time (Microsoft.Extensions.ApiDescription.Server)
  and run `oasdiff breaking agent-docs/reference/openapi.yaml <generated>`; document any accepted
  false positive next to the step;
- copy check: backend/config/modules.json and backend/docker/tooling/ansible-lint.yml must equal their
  agent-docs/reference/ sources;
- pin third-party actions to a major version at least and set `permissions: contents: read`.
Review logging (no tokens, no Authorization headers, no full bodies) and secrets (.env ignored, no
secrets in realm file, Dockerfiles or appsettings).

Verify every B6 criterion: CI green on the PR; a deliberately removed required response property
makes the contract check fail (show it on a throwaway commit, then revert); grep the logs of a full
scenario for tokens; `docker compose down -v && docker compose up -d --build` works. Report PASS/FAIL.
If documentation is contradictory or a criterion cannot be met, stop and describe the problem.
Finish with the AGENTS.md §4.8 report.
```

## Dowód i follow-upy

Po implementacji: **G1** → (**G2**, aż wszystko PASS) → poniższe → **G6** → **G5** (prompty w [WORKFLOW §6](../WORKFLOW.md#6-prompty-ogólne), `<ID>` = `B6`).

Brak dodatkowych follow-upów dla tego etapu.

## Po

Wspólna lista: [WORKFLOW §4](../WORKFLOW.md#4-lista-po-każdym-etapie). Dodatkowo:

- [ ] CI zielone ze wszystkimi jobami: backend, tooling, contract, copy check, web.
- [ ] Commit-próba z usuniętą wymaganą właściwością → kontrola kontraktu pada; cofnięty.
- [ ] Logi pełnego scenariusza bez tokenów i nagłówków `Authorization`.
- [ ] `docker compose down -v; docker compose up -d --build` → działający system.
- [ ] **Po scaleniu:** wszystkie joby jako wymagane status checki `main`.
- [ ] `/security-review` zrobiony.

## Weryfikacja ręczna (Ty)

Funkcje `Get-ApmToken`, `Show-Jwt`, `Invoke-Apm`: [WORKFLOW §7](../WORKFLOW.md#7-weryfikacja-ręczna-powershell).

```powershell
docker compose down -v; docker compose up -d --build
# przejdź scenariusz z B5 (albo w web), potem:
docker compose logs api | Select-String -Pattern "bearer|authorization|eyJ" -CaseSensitive:$false   # pusto
git ls-files | Select-String "\.env$"                                                                 # pusto
gh pr checks                                                                                           # wszystkie pass
```

## Wynik (wypełnij przed scaleniem)

- **Sesje:** 
- **PR:** #
- **Data scalenia:** 
- **Odstępstwa od planu / nowe decyzje (AD-…, D-…):** 
- **Weryfikacja ręczna – co sprawdziłem i wynik:** 
- **Otwarte sprawy (→ `PROGRESS.md`):**
