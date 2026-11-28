# F0 – Narzędzia web (nowy projekt Angular)

← [B1](02-B1-persystencja.md) · [PROGRESS](../PROGRESS.md) · [WORKFLOW](../WORKFLOW.md) · [B2](04-B2-grupy-moduly.md) →

| Wymaga | Gałąź | Wysiłek | Przegląd |
|---|---|---|---|
| B0 (CI i mock w Compose) | `feat/f0-web-tooling` | medium | `/code-review` |

Kryteria akceptacji: `agent-docs/implementation-stages.md` → etap **F0**.

## Co robi

Tworzy projekt Angular 22 w `./web` (`ng new`), dodaje Angular Material, ESLint, generowanie
klienta API z kontraktu, środowiska `local` i `mock`, skrypty oraz job `web` w CI. Bez ekranów i
logowania.

## Przed

Wspólna lista: [WORKFLOW §3](../WORKFLOW.md#3-lista-przed-każdym-etapem). Dodatkowo:

- [ ] `node --version` ≥ 22.12 (zalecane 24 LTS).
- [ ] `docker compose --profile mock up -d api-mock` startuje (serwis jest w Compose od B0).

## Prompt (nowa sesja, tryb planowania)

```text
Implement stage F0 – Web tooling of APM.

Read first: AGENTS.md, agent-docs/implementation-stages.md (§4, stage F0), agent-docs/frontend.md
(all), agent-docs/api.md §10.

Scope: only ./web plus a new `web` job in .github/workflows/ci.yml. No screens, no auth yet.
Work on the current branch feat/f0-web-tooling (check with `git branch --show-current`; stop if it differs).

Deliver:
- A new Angular 22 project in ./web created with the Angular CLI 22 (`npx @angular/cli@22 new`):
  standalone, routing, SCSS, no SSR, npm, no git init (the repository exists), CLI defaults kept
  (zoneless, Vitest). Run `npx @angular/cli@22 new --help` first and use non-interactive flags only.
  Keep the root .gitignore/.editorconfig/.gitattributes authoritative; web/.gitignore may stay.
- Angular Material + CDK with a basic theme.
- ng-openapi-gen generating the client from agent-docs/reference/openapi.yaml into
  src/app/api/generated/ via `npm run api:generate` (never from a running backend). Generated files
  are committed and never edited by hand.
- Environments `local` (API http://localhost:5080, Keycloak http://localhost:8080/realms/apm, client
  apm-web) and `mock` (API http://localhost:4010) using fileReplacements; `ng serve -c mock` works.
- Scripts: start, build, test (single run, no watch), lint (ESLint via the angular-eslint schematic),
  api:generate.
- CI job `web` (working directory web): npm ci, npm run api:generate followed by
  `git diff --exit-code -- src/app/api/generated` (the committed client must match the contract),
  lint, test, build. Node version pinned in one place (e.g. web/.nvmrc or engines) and used by CI.
  Record the "generated client is committed and checked in CI" choice as a new AD row.

Verify: npm run api:generate, npm run lint, npm test, npm run build all pass;
`docker compose --profile mock up -d api-mock` starts and a request with `Authorization: Bearer mock`
to http://localhost:4010/api/v1/me returns the example. Report PASS/FAIL with output.
If documentation is contradictory or a criterion cannot be met, stop and describe the problem.
Finish with the AGENTS.md §4.8 report.
```

## Dowód i follow-upy

Po implementacji: **G1** → (**G2**, aż wszystko PASS) → poniższe → **G6** → **G5** (prompty w [WORKFLOW §6](../WORKFLOW.md#6-prompty-ogólne), `<ID>` = `F0`).

```text
Summarise what will be committed: how many files come from ng new, how many from ng-openapi-gen,
and confirm that nothing from node_modules, dist or .angular is included (show git status --short).
```

## Po

Wspólna lista: [WORKFLOW §4](../WORKFLOW.md#4-lista-po-każdym-etapie). Dodatkowo:

- [ ] `npm run api:generate` odtwarza klienta; `git diff` po nim pusty.
- [ ] `ng serve -c mock` startuje; mock odpowiada na `/api/v1/me` z `Authorization: Bearer mock`.
- [ ] `npm run lint`, `npm test`, `npm run build` zielone.
- [ ] Job `web` w CI zielony.
- [ ] W commicie nie ma `node_modules/`, `dist/`, `.angular/`.
- [ ] **Po scaleniu:** dodaj `web` do wymaganych status checków `main`.

## Weryfikacja ręczna (Ty)

Funkcje `Get-ApmToken`, `Show-Jwt`, `Invoke-Apm`: [WORKFLOW §7](../WORKFLOW.md#7-weryfikacja-ręczna-powershell).

```powershell
cd web
npm ci
npm run api:generate; git diff --stat -- src/app/api/generated   # pusto
npm run lint; npm test; npm run build
cd ..
docker compose --profile mock up -d api-mock
curl.exe -s -H "Authorization: Bearer mock" http://localhost:4010/api/v1/me
curl.exe -s -i http://localhost:4010/api/v1/me                    # 401 bez nagłówka
cd web; npx ng serve -c mock                                      # http://localhost:4200, Ctrl+C
```

## Wynik (wypełnij przed scaleniem)

- **Sesje:** 
- **PR:** #
- **Data scalenia:** 
- **Odstępstwa od planu / nowe decyzje (AD-…, D-…):** 
- **Weryfikacja ręczna – co sprawdziłem i wynik:** 
- **Otwarte sprawy (→ `PROGRESS.md`):**
