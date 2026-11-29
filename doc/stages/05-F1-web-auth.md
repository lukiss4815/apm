# F1 – Web: logowanie i powłoka

← [B2](04-B2-grupy-moduly.md) · [PROGRESS](../PROGRESS.md) · [WORKFLOW](../WORKFLOW.md) · [B3](06-B3-playbooki-yaml.md) →

| Wymaga | Gałąź | Wysiłek | Przegląd |
|---|---|---|---|
| F0, B1 | `feat/f1-web-auth-shell` | medium | `/code-review` + `/security-review` |

Kryteria akceptacji: `agent-docs/implementation-stages.md` → etap **F1**.

## Co robi

Logowanie Keycloak (code + PKCE), `/me`, nawigacja według roli, obsługa 401/403, interceptor
błędów, układ aplikacji.

## Przed

Wspólna lista: [WORKFLOW §3](../WORKFLOW.md#3-lista-przed-każdym-etapem). Dodatkowo:

- [ ] Backend działa (`docker compose up -d`), `Invoke-Apm author /api/v1/me` → 200.
- [ ] `npm ci` w `./web`.

## Prompt (nowa sesja, tryb planowania)

```text
Implement stage F1 – Web auth and shell of APM.

Read first: AGENTS.md, agent-docs/implementation-stages.md (stage F1), frontend.md (all),
authentication.md §2 (client apm-web), §3 (CORS) and §5, api.md §6 and §9,
reference/openapi.yaml (GET /api/v1/me and its named examples).

Scope: only ./web and only F1. No feature screens beyond placeholders.
Work on the current branch feat/f1-web-auth-shell (check with `git branch --show-current`; stop if it differs).

Deliver:
- angular-auth-oidc-client: authorization code + PKCE, client apm-web, refresh tokens, scope
  'openid profile email' (never offline_access), token sent only to the API base URL (secureRoutes
  = the API base URL WITH a trailing slash – the library matches by prefix), RP-initiated logout.
- 401: the library does NOT retry. The error interceptor, once per request and only for API URLs
  (never Keycloak), calls forceRefreshSession() and retries the request once; if the refresh or the
  retry fails with 401 → authorize().
- In the mock configuration (frontend.md §4): a mock auth service that supplies only the token
  (`Bearer mock`) and a configurable mock user (author by default, admin), plus an interceptor that
  exists only in the mock configuration and adds `Prefer: example=<user>` to GET /api/v1/me ONLY
  (Prism answers 404 for operations without that named example). Roles still come only from /me.
  Both provided only through fileReplacements – never in a production build.
- core/: error interceptor implementing the table in frontend.md §7, ProblemDetails helper,
  auth guard; Admin route guard.
- Shell: toolbar with user name and logout, navigation; Admin menu only when /me roles contain Admin.
  Roles from /me are used for navigation only.
- Unit tests for the interceptor table and the guards.

Verify: login and logout with the test users author, reviewer and admin against the compose Keycloak;
Admin menu only for admin (also in mock mode with the mock user admin, and not with author); a
forced 401 triggers one refresh and one retry, then login; the token request never asks for
offline_access; npm run lint, npm test, npm run build pass. Additional check: the production build output contains no trace of the mock
auth service (search dist/ for its class name). Report PASS/FAIL.

If documentation is contradictory, stop and describe the problem. Finish with the AGENTS.md §4.8 report.
```

## Dowód i follow-upy

Po implementacji: **G1** → (**G2**, aż wszystko PASS) → poniższe → **G6** → **G5** (prompty w [WORKFLOW §6](../WORKFLOW.md#6-prompty-ogólne), `<ID>` = `F1`).

```text
Explain where the tokens are stored in the browser, how secureRoutes is configured, and show a test
proving the Authorization header is NOT added to a request to another origin.
```

## Po

Wspólna lista: [WORKFLOW §4](../WORKFLOW.md#4-lista-po-każdym-etapie). Dodatkowo:

- [ ] Logowanie/wylogowanie działa dla `author`, `reviewer`, `admin`.
- [ ] Menu Admin widoczne tylko dla `admin` (także w mocku: użytkownik mock `admin` → jest, `author` → brak).
- [ ] Żądanie tokenu bez `offline_access` (DevTools → *Network* → `/token` / `/auth`: `scope=openid profile email`).
- [ ] Wymuszony 401 → jedno odświeżenie i jedno ponowienie, potem logowanie.
- [ ] Mock auth tylko w konfiguracji `mock` (brak w `dist/`).
- [ ] Token wysyłany tylko do API (DevTools → Network: brak `Authorization` przy innych żądaniach).
- [ ] `/security-review` zrobiony.

## Weryfikacja ręczna (Ty)

Funkcje `Get-ApmToken`, `Show-Jwt`, `Invoke-Apm`: [WORKFLOW §7](../WORKFLOW.md#7-weryfikacja-ręczna-powershell).

```powershell
docker compose up -d
cd web; npx ng serve            # http://localhost:4200
```
W przeglądarce (okno prywatne, żeby nie mieszać sesji): zaloguj `author` → brak menu Admin →
wyloguj → `admin` → menu Admin jest. DevTools → *Network*: żądanie do `localhost:5080` ma
`Authorization: Bearer …`, żądania do innych adresów – nie.
```powershell
npm run build
Get-ChildItem -Recurse dist | Select-String -Pattern "MockAuth" -List     # pusto (nazwę klasy weź z kodu)
```

## Wynik (wypełnij przed scaleniem)

- **Sesje:** 
- **PR:** #
- **Data scalenia:** 
- **Odstępstwa od planu / nowe decyzje (AD-…, D-…):** 
- **Weryfikacja ręczna – co sprawdziłem i wynik:** 
- **Otwarte sprawy (→ `PROGRESS.md`):**
