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
reference/schema.sql (all), authentication.md §3, §4 and §8, architecture.md §2.2 and §4 (incl. AD-12),
backend-architecture.md §5–11, §17 and §20.3, api.md §1–3 and §6 including §6.1.

Scope: only the B1 deliverables. No host-group, module, playbook or version endpoints yet.
Work on the current branch feat/b1-persistence-identity (check with `git branch --show-current`; stop if it differs).

Pay special attention to:
- The migrated schema must be equivalent to reference/schema.sql (tables, columns, column defaults
  except id, constraints and indexes by name AND definition incl. deferrability, triggers, functions).
  Every PK, FK, CHECK and index has exactly its schema.sql name (implicit names <table>_pkey and
  <table>_<column>_fkey are the targets): use HasName / HasConstraintName / HasDatabaseName, remove
  EF's ForeignKeyIndexConvention and declare every index explicitly (database.md §5–6).
- Put functions and triggers in an embedded SQL resource copied from schema.sql and apply it with
  migrationBuilder.Sql in the initial migration; Down drops triggers and functions BEFORE the tables.
  Do NOT declare the two deferrable unique constraints in the EF model (database.md §7).
- No HasDefaultValueSql on id columns (Guid keys come from the application), but every other default
  from schema.sql is declared in the EF model. Test SQL always supplies id explicitly.
- xmin mapped as uint row version on PlaybookVersion with an explicit .HasColumnName("xmin").
- System user seeded with id 00000000-0000-0000-0000-000000000001 (database.md §9).
- Identity: (issuer, subject) in user_identities, never email. Provisioning (middleware in Api →
  use case in Application → repository in Infrastructure) is idempotent and safe under concurrent
  first requests: users + user_identities in one SaveChangesAsync; on SQLSTATE 23505 clear the change
  tracker and reload (authentication.md §4.1).
- Profile, users.roles and last_seen_at are written before application logic runs, but only when
  display name, email or roles differ from the token, or last_seen_at is older than 5 minutes.
- TokenValidationParameters.RoleClaimType = "role"; the claims transformation is idempotent.
- Migrations run on startup only when Environment=Development AND
  Database__ApplyMigrationsOnStartup=true (AD-12).
- Every error source returns ProblemDetails with code and traceId as listed in api.md §6.1:
  401 and 403 from ONE IAuthorizationMiddlewareResultHandler (OnChallenge writes no body), model
  binding (camelCase keys, "" for whole-body errors), Kestrel 413 (tested against a real Kestrel
  host), 404/405/415 via UseStatusCodePages, unhandled exception. The 429 wiring belongs to B4.
- Logging: built-in ILogger only, never tokens or Authorization headers.

Work like this:
1. Plan first: entities, configurations, migration approach, middleware order, test projects, and how
   each acceptance criterion will be proven.
2. Implement.
3. Write the schema equivalence test and ALL database behaviour scenarios from database.md §8
   (Testcontainers postgres:18, run against both the migrated database and schema.sql).
4. Verify every B1 acceptance criterion by running it, including the automated JWT tests with a
   locally signed RSA token (valid; wrong issuer, wrong audience, expired, bad signature) and a real
   token from the compose Keycloak against GET /api/v1/me. Report PASS/FAIL per criterion with command and output.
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
Show me the output of the schema equivalence test and explain how it compares column defaults,
constraint and index names and definitions, deferrability and triggers. Then deliberately break one trigger in a scratch copy of the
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
- [ ] 401 / 400 / 403 / 404 / 405 / 413 / 415 mają `code` i `traceId`; endpoint Admin: Author → 403, Admin → 200.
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

- **Sesje:** 2 (G9 + poprawki specyfikacji; implementacja B1), Opus 5.5 high effort; prompty #8–#16 w dzienniku promptów sprawozdania
- **PR:** numer w doc/PROGRESS.md
- **Data scalenia:** 
- **Odstępstwa od planu / nowe decyzje (AD-…, D-…):** przed etapem PR #2 (D-11): 13 poprawek specyfikacji po G9 i 5 błędów nullable w openapi.yaml wykrytych przez redocly, tag contract-v1.1; w etapie: ValueGeneratedNever dla pól z wartością domyślną, konwerter ValidationTool, brak globalnej polityki autoryzacji (404 zamiast 401), lokalny dotnet-ef 10, CORS, /health bez uwierzytelniania, walidacja konfiguracji przy starcie z wyjściem kodem 1, appsettings.Development.json; po /code-review: role wyłącznie z realm_access.roles, token bez iss odrzucany, walidacja przed migracjami, nieznane kody błędów → internal_error, zakładanie użytkownika dla każdego nieanonimowego żądania, architecture.md §2.1 doprecyzowane
- **Weryfikacja ręczna – co sprawdziłem i wynik:** /me bez tokenu → 401 problem+json z code i traceId; /me author i reviewer → 200 z właściwymi rolami (UUIDv7); psql – jeden users i jeden user_identities na osobę, issuer z Keycloaka; użytkownik systemowy …0001; 14 triggerów; 0 kolumn id z wartością domyślną; nieznany adres → 404 not_found; skrypt porównujący SQL migracji ze schema.sql – 0 różnic, funkcje 12/12, triggery 14/14
- **Otwarte sprawy (→ `PROGRESS.md`):** 3–12 (#2 zamknięta)
**Data scalenia:** 2026-11-28
