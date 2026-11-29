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

**Wymuszony 401** (zalogowany, DevTools → *Network* otwarte, kod w konsoli). Biblioteka trzyma stan
w `sessionStorage` pod kluczem `0-apm-web`: access token w `authzData`, ID/refresh token w
`authnResult` (szczegóły: `web/README.md` → *Tokens*).

1. Zepsuty access token → jedno odświeżenie i jedno ponowienie, bez logowania:
   ```js
   const k = '0-apm-web', s = JSON.parse(sessionStorage[k]);
   s.authzData = 'broken';
   sessionStorage[k] = JSON.stringify(s);
   ```
   Oczekiwane: `GET /api/v1/me` **401** → `POST …/openid-connect/token` (`grant_type=refresh_token`)
   **200** → `GET /api/v1/me` **200**.
2. Zepsuty access token i refresh token → odświeżenie się nie udaje → logowanie:
   ```js
   const k = '0-apm-web', s = JSON.parse(sessionStorage[k]);
   s.authzData = 'broken';
   s.authnResult.refresh_token = 'broken';
   sessionStorage[k] = JSON.stringify(s);
   ```
   Oczekiwane: `GET /api/v1/me` **401** → `POST …/token` **400** → przekierowanie do logowania
   Keycloak → po zalogowaniu `POST …/token` (`authorization_code`) **200** → `GET /api/v1/me` **200**.

## Wynik (wypełnij przed scaleniem)

- **Sesje:** 1 (plan + implementacja F1, follow-upy, `/code-review`, `/security-review`, poprawki po przeglądzie, G2), Opus 5.5
- **PR:** #
- **Data scalenia:** 
- **Odstępstwa od planu / nowe decyzje (AD-…, D-…):** `angular-auth-oidc-client` przypięty dokładnie (`22.0.3`, `npm install -E`); jedna abstrakcja `AuthService` (guardy, interceptor, powłoka) – Keycloak w `OidcAuthService`, mock w `auth.providers.mock.ts`, podmieniany przez `fileReplacements` (`auth.providers.ts` → `auth.providers.mock.ts`), oba pliki eksportują `provideAppAuth()` i `authHttpInterceptors`; użytkownik mock wybierany `?mockUser=admin` (`sessionStorage`, inne wartości → `author`); stan biblioteki w `sessionStorage` (`0-apm-web`: access token w `authzData`, ID/refresh token w `authnResult`), `ignoreNonceAfterRefresh` i `disableRefreshTokenOfflineAccessScopeWarning` (Keycloak, refresh token bez `offline_access`); interceptor: 400 `validation_failed` bez komunikatu (mapowanie pól, F3), 403/409 – komunikat i błąd przekazany dalej, przeładowanie zasobu robi wywołujący (F2+), 409 `concurrency_conflict` bez komunikatu (dialog F3), 429 bez `Retry-After` → 60 s (własna wartość, api.md jej nie podaje); link *Reviews* tylko z rolą `Reviewer`; po `/code-review`: błędy ponowionego żądania inne niż 401 obsługiwane jak pierwsze, `authorize()` najwyżej raz na stronę (nowy `state`/PKCE nadpisywałby poprzedni), `adminGuard` (`canMatch` działa przed `canActivate` rodzica) najpierw sprawdza sesję, błąd `/me` → zostaje na bieżącym adresie zamiast *Not allowed*; powrót do żądanego adresu po logowaniu – własny inicjalizator zamiast `withAppInitializerAuthCheck()` (`checkAuth`, potem `Location.replaceState`) i `triggerAuthorizationResultEvent: true` (bez tego biblioteka po wymianie kodu sama wywołuje `router.navigateByUrl(postLoginRoute = '/')` i nadpisuje przywrócony adres – błąd znaleziony w przeglądarce, odtworzony testem `login-deep-link.spec.ts` z prawdziwą biblioteką: własny klucz RSA, JWKS, token endpoint), tylko względna ścieżka aplikacji (`/…`, bez `//`, `/\`, schematu, znaków sterujących, maks. 2000 znaków, ten sam origin), inaczej `/playbooks`; budżet initial: ostrzeżenie 700 kB, błąd 1 MB (uzasadnienie w `frontend.md` §2; F0 ≈220 kB → F1 ≈580 kB, z czego biblioteka OIDC ≈140 kB i Material/CDK powłoki ≈165 kB); komponenty Material importowane jako samodzielne dyrektywy; `src/main.ts` sformatowany prettierem
- **Weryfikacja ręczna – co sprawdziłem i wynik:** authorize: scope openid profile email, S256, state, nonce, bez offline_access; author: tylko Playbooks, /admin → Not allowed; reviewer: + Reviews; admin: + menu Admin; logout z id_token_hint i powrotem na localhost:4200; wymuszone 401 (authzData): me 401 → token 200 → me 200; z popsutym refresh token: token 400 → logowanie; mock: Anna Author / ?mockUser=admin → Adam Admin, Bearer mock.
- **Otwarte sprawy (→ `PROGRESS.md`):** nowa #23 (rezygnacja per żądanie z globalnego przejścia na *Not found* przy 404, np. `HttpContextToken` – F2)
