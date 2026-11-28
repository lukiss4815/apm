# B0 – Środowisko i szkielet

← [P0](00-P0-przygotowanie.md) · [PROGRESS](../PROGRESS.md) · [WORKFLOW](../WORKFLOW.md) · [B1](02-B1-persystencja.md) →

| Wymaga | Gałąź | Wysiłek | Przegląd |
|---|---|---|---|
| P0 | `feat/b0-environment` | high | `/code-review` |

Kryteria akceptacji: `agent-docs/implementation-stages.md` → etap **B0**.

## Co robi

Pusta solucja backendu ze wszystkimi projektami, oba Dockerfile, Docker Compose z PostgreSQL,
Keycloak (realm + użytkownicy testowi), API i usługą Ansible tooling, minimalny CI. Zero logiki
biznesowej. Po tym etapie `docker compose up -d --build` stawia całe środowisko.

Główne pliki: `backend/Apm.slnx`, `backend/global.json`, `backend/Directory.Build.props`,
`backend/Directory.Packages.props`, `backend/src/*`, `backend/tests/*`, `backend/docker/*.Dockerfile`,
`backend/docker/tooling/{ansible.cfg,ansible-lint.yml}`, `backend/config/modules.json`,
`backend/src/Apm.AnsibleTooling/requirements.txt`, `docker-compose.yml`, `.env.example`,
`docker/postgres/init/01-init.sh`, `docker/keycloak/realm-apm.json`, `.github/workflows/ci.yml`.

## Przed

Wspólna lista: [WORKFLOW §3](../WORKFLOW.md#3-lista-przed-każdym-etapem). Dodatkowo:

- [ ] Porty 5432, 8080, 5080 wolne (kontrola z P0).
- [ ] Docker Desktop działa; `docker run --rm hello-world` przechodzi.

## Prompt (nowa sesja, tryb planowania)

```text
Implement stage B0 – Environment and skeleton of APM.

Read first: AGENTS.md, agent-docs/implementation-stages.md (stage B0), and: architecture.md §2 and §4,
backend-architecture.md §3, docker.md (all), authentication.md §2, ansible-integration.md §2 and §7.3.

Scope: only the B0 deliverables. Do not start B1 (no entities, no migrations, no auth middleware).
Work on the current branch feat/b0-environment (check with `git branch --show-current`; stop if it differs).

Deliver exactly:
- backend/Apm.slnx with all projects and project references from architecture.md §2 / §2.1
  (projects mostly empty), backend/global.json (test runner per architecture.md §2.3),
  Directory.Build.props (net10.0, Nullable, TreatWarningsAsErrors, ImplicitUsings) and
  Directory.Packages.props with pinned versions. Apm.Infrastructure has no ASP.NET Core reference.
- One smoke test in every test project, so `dotnet test --solution Apm.slnx` never ends with
  "zero tests" (exit code 8 is a failure and must not be ignored).
- backend/docker/api.Dockerfile and backend/docker/tooling.Dockerfile as outlined in docker.md §6,
  including copying config/modules.json into the API image.
- backend/docker/tooling/ansible.cfg, backend/docker/tooling/ansible-lint.yml (copy of
  agent-docs/reference/ansible-lint.yml), backend/config/modules.json (copy of
  agent-docs/reference/modules.json), backend/src/Apm.AnsibleTooling/requirements.txt with
  ansible-core==2.22.0 and ansible-lint==26.11.0.
- docker-compose.yml and .env.example as in docker.md §3–4; docker/postgres/init/01-init.sh as in §5.
- docker/keycloak/realm-apm.json exactly per authentication.md §2: realm apm, roles
  Author/Reviewer/Admin, default-roles-apm with Author, clients apm-web, apm-mobile, apm-dev-cli,
  all 16 built-in client scopes plus apm-api (audience mapper, default scope of all three clients),
  five test users with firstName, lastName, verified email and EXPLICIT realmRoles (reviewer gets
  only Reviewer). Passwords via ${KC_DEV_USERS_PASSWORD}, no literal secrets.
- API: GET /health/live and GET /health/ready (database check only – tooling is not a readiness
  dependency, AD-15).
- Tooling service: GET /health returning status and the real ansible-core and ansible-lint versions,
  read once at startup.
- .github/workflows/ci.yml with one job `backend`: dotnet restore, build, test for backend/, running on
  pull requests to main and on pushes to main.

Work like this:
1. Plan first: list every file you will create and how you will verify each acceptance criterion.
2. Implement. All text files UTF-8 without BOM, LF (AGENTS.md §4.9). Never create or edit .env.
3. When .env.example exists, stop and ask me to create .env. Continue after I confirm.
4. Verify every B0 acceptance criterion by actually running it: `docker compose down -v` then
   `docker compose up -d --build` (wait until Keycloak is healthy – the first start can take ~3 min),
   token checks with apm-dev-cli for author AND reviewer, tooling /health from the api container,
   the no-internet check, dotnet build and dotnet test. Report PASS/FAIL per criterion with command
   and output.

Additional checks: no file you created starts with a UTF-8 BOM; every *.sh is LF
(`git ls-files --eol`).
If documentation is contradictory or a criterion cannot be met, stop and describe the problem.
Finish with the AGENTS.md §4.8 report.
```

## Dowód i follow-upy

Po implementacji: **G1** → (**G2**, aż wszystko PASS) → poniższe → **G6** → **G5** (prompty w [WORKFLOW §6](../WORKFLOW.md#6-prompty-ogólne), `<ID>` = `B0`).

```text
Show me the decoded payload of the author token and of the reviewer token (realm_access.roles, iss,
aud only). Confirm the reviewer token does not contain Author.
```

```text
Run `docker compose down -v` and then `docker compose up -d --build` again from scratch and show
`docker compose ps` once everything is healthy. Everything must become healthy without any manual step.
```

```text
List every decision you made that the docs do not cover (package versions, base images, healthcheck
timings, file layout). For each say whether it needs a new AD row in architecture.md §4.
```

## Po

Wspólna lista: [WORKFLOW §4](../WORKFLOW.md#4-lista-po-każdym-etapie). Dodatkowo:

- [ ] `.env` utworzony przez Ciebie z `.env.example`, własne hasła (nie commitowany).
- [ ] `docker compose down -v; docker compose up -d --build` → wszystko *healthy* bez ręcznych kroków.
- [ ] Token `author`: `iss=http://localhost:8080/realms/apm`, `aud` ∋ `apm-api`, role ∋ `Author`.
- [ ] Token `reviewer`: role ∋ `Reviewer`, **bez** `Author`.
- [ ] Tooling `/health`: ansible-core 2.22.0, ansible-lint 26.11.0.
- [ ] Tooling nie ma internetu.
- [ ] Konsola Keycloak działa; realm `apm` ma 5 użytkowników testowych.
- [ ] `dotnet build` 0 ostrzeżeń, `dotnet test --solution Apm.slnx` zielone, każdy projekt testów ma test.
- [ ] CI (`backend`) uruchomił się na PR i jest zielony.
- [ ] **Po scaleniu:** w regułach `main` dodaj wymagany status check `backend` (*Require status checks to pass*).

## Weryfikacja ręczna (Ty)

Funkcje `Get-ApmToken`, `Show-Jwt`, `Invoke-Apm`: [WORKFLOW §7](../WORKFLOW.md#7-weryfikacja-ręczna-powershell).

```powershell
docker compose ps
(Show-Jwt (Get-ApmToken author)) | Select-Object iss, aud, @{n='roles';e={$_.realm_access.roles}}
(Show-Jwt (Get-ApmToken reviewer)).realm_access.roles      # bez Author
docker compose exec api curl -s http://ansible-tooling:8080/health
docker compose exec ansible-tooling python3 -c "import urllib.request; urllib.request.urlopen('https://pypi.org', timeout=5)"   # ma się NIE udać
curl.exe -s http://localhost:5080/health/ready
cd backend; dotnet build; dotnet test --solution Apm.slnx; cd ..
git ls-files --eol '*.sh'                                  # i/lf
```
Jeśli `docker compose exec api curl` zgłosi brak `curl` w obrazie – to nie błąd etapu, jeśli
agent udowodnił kryterium 3 inną drogą z kontenera `api`; zapisz to w „Wynik”.

## Wynik (wypełnij przed scaleniem)

- **Sesje:** 1 (Opus 5.5, high effort); prompty #3–#7 w dzienniku promptów sprawozdania
- **PR:** numer w doc/PROGRESS.md
- **Data scalenia:** 2026-11-28
- **Odstępstwa od planu / nowe decyzje (AD-…, D-…):** dodany backend/.dockerignore (opisany w docker.md); zakresy SAML celowo poza domyślnymi (authentication.md §2); po /code-review: healthcheck Postgresa przez TCP, healthcheck Keycloaka po statusie HTTP 200 (docker.md §3), /health/ready zwraca 503 przy błędnym connection stringu, walidacja Tooling:ProcessTimeoutSeconds > 0; bit wykonywalności 01-init.sh
- **Weryfikacja ręczna – co sprawdziłem i wynik:** docker compose ps – 4× healthy; token author (iss, aud apm-api, rola Author); token reviewer tylko Reviewer; tooling /health 2.22.0 / 26.11.0 z kontenera api; brak internetu w tooling; /health/ready 200; dotnet build 0 ostrzeżeń + testy zielone; konsola Keycloak – 5 użytkowników
- **Otwarte sprawy (→ `PROGRESS.md`):** 2–7
