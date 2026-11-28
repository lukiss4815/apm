# B1 – Persystencja i tożsamość

← [B0](01-B0-srodowisko.md) · [PROGRESS](../PROGRESS.md) · [WORKFLOW](../WORKFLOW.md) · [F0](03-F0-web-narzedzia.md) →

| Wymaga | Gałąź | Wysiłek | Przegląd |
|---|---|---|---|
| B0 | `feat/b1-persistence-identity` | high | `/code-review` + `/security-review` |

Kryteria akceptacji: `agent-docs/implementation-stages.md` → etap **B1**.

## Co robi

Encje domenowe, model EF Core, migracja początkowa ze wszystkimi funkcjami i triggerami,
migracje przy starcie w Development (AD-12), walidacja tokenów Keycloak, zakładanie lokalnego
użytkownika (`users` + `user_identities`), `GET /api/v1/me`, ProblemDetails z `code` i `traceId` dla
każdego błędu. **Najdroższy do poprawiania później** – czytasz migrację sam.

## Przed

Wspólna lista: [WORKFLOW §3](../WORKFLOW.md#3-lista-przed-każdym-etapem). Dodatkowo:

- [ ] Uruchomiony **G9** dla B1, sprzeczności rozwiązane.
- [ ] Środowisko z B0 wstaje *healthy*.

## Prompt (nowa sesja, tryb planowania)

```text
Implement stage B1 – Persistence and identity of APM.

Read first: AGENTS.md, agent-docs/implementation-stages.md (stage B1), and: database.md (all),
reference/schema.sql (all), authentication.md §3, §4 and §8, architecture.md §2.2 and §4,
backend-architecture.md §5–11 and §17, api.md §3 and §6 including §6.1.

Scope: only the B1 deliverables. No host-group, module, playbook or version endpoints yet.
Work on the current branch feat/b1-persistence-identity (check with `git branch --show-current`; stop if it differs).

Pay special attention to:
- The migrated schema must be equivalent to reference/schema.sql (tables, columns, constraints incl.
  deferrability, indexes, triggers, functions). Put functions and triggers in an embedded SQL resource
  copied from schema.sql and apply it with migrationBuilder.Sql in the initial migration; drop them in
  Down. Do NOT declare the two deferrable unique constraints in the EF model (database.md §7).
- No HasDefaultValueSql on id columns; Guid keys come from the application.
- xmin mapped as uint row version on PlaybookVersion.
- Identity: (issuer, subject) in user_identities, never email; provisioning is idempotent and safe
  under concurrent first requests (handle the unique-constraint race by reloading).
- users.roles is refreshed from the validated token before application logic runs.
- Migrations run on startup only when Environment=Development AND
  Database__ApplyMigrationsOnStartup=true (AD-12).
- Every error source returns ProblemDetails with code and traceId as listed in api.md §6.1
  (JWT challenge, authorization failure, model binding, Kestrel 413, unhandled exception).
- Logging: built-in ILogger only, never tokens or Authorization headers.

Work like this:
1. Plan first: entities, configurations, migration approach, middleware order, test projects, and how
   each acceptance criterion will be proven.
2. Implement.
3. Write the schema equivalence test and ALL database behaviour scenarios from database.md §8
   (Testcontainers postgres:18, run against both the migrated database and schema.sql).
4. Verify every B1 acceptance criterion by running it, including a real token from the compose
   Keycloak against GET /api/v1/me. Report PASS/FAIL per criterion with command and output.
If documentation is contradictory or a criterion cannot be met, stop and describe the problem.
Finish with the AGENTS.md §4.8 report.
```

## Dowód i follow-upy

Po implementacji: **G1** → (**G2**, aż wszystko PASS) → poniższe → **G6** → **G5** (prompty w [WORKFLOW §6](../WORKFLOW.md#6-prompty-ogólne), `<ID>` = `B1`).

```text
List every scenario row of database.md §8 and the name of the test that covers it. Mark any row
without a test.
```

```text
Show me the output of the schema equivalence test and explain how it compares constraints,
deferrability, indexes and triggers. Then deliberately break one trigger in a scratch copy of the
migration SQL (do not commit) and show that the test fails. Restore it and show the test passes again.
```

```text
Call GET /api/v1/me twice in parallel for a brand-new user (integration test) and prove exactly one
users row and one user_identities row exist afterwards.
```

## Po

Wspólna lista: [WORKFLOW §4](../WORKFLOW.md#4-lista-po-każdym-etapie). Dodatkowo:

- [ ] Test równoważności schematu przechodzi i **pada**, gdy trigger jest celowo zepsuty (follow-up 2).
- [ ] Każdy wiersz `database.md` §8 ma nazwany test.
- [ ] Sam otworzyłem migrację i SQL triggerów i porównałem z `schema.sql`.
- [ ] Brak `HasDefaultValueSql` na id; ograniczenia odraczalne nie są w modelu EF.
- [ ] Migracje przy starcie tylko w Development z flagą.
- [ ] `/me` z prawdziwym tokenem → 200; jeden wiersz `users` + jeden `user_identities` (`iss`, `sub` z tokenu).
- [ ] Zmiana roli w Keycloak widoczna w `/me` po nowym tokenie.
- [ ] 401 / 400 / 403 / 413 mają `code` i `traceId`.
- [ ] `/security-review` zrobiony.

## Weryfikacja ręczna (Ty)

Funkcje `Get-ApmToken`, `Show-Jwt`, `Invoke-Apm`: [WORKFLOW §7](../WORKFLOW.md#7-weryfikacja-ręczna-powershell).

```powershell
docker compose up -d --build
curl.exe -s -i http://localhost:5080/api/v1/me                    # 401, ProblemDetails, code=unauthorized, traceId
Invoke-Apm author /api/v1/me                                      # 200, roles: Author
docker compose exec postgres psql -U apm -d apm -c "select u.display_name, u.roles, i.issuer, i.subject from users u join user_identities i on i.user_id = u.id"
docker compose exec postgres psql -U apm -d apm -c "\dt"
docker compose exec postgres psql -U apm -d apm -c "select tgname from pg_trigger where not tgisinternal order by 1"
```
Zmiana roli: konsola Keycloak → realm `apm` → *Users* → `author` → *Role mapping* → dodaj `Reviewer`
→ `Invoke-Apm author /api/v1/me` pokazuje obie role → cofnij zmianę.

## Wynik (wypełnij przed scaleniem)

- **Sesje:** 
- **PR:** #
- **Data scalenia:** 
- **Odstępstwa od planu / nowe decyzje (AD-…, D-…):** 
- **Weryfikacja ręczna – co sprawdziłem i wynik:** 
- **Otwarte sprawy (→ `PROGRESS.md`):**
