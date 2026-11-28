# M1 – Mobile: projekt, logowanie, kolejka

← [B6](16-B6-utwardzenie-ci.md) · [PROGRESS](../PROGRESS.md) · [WORKFLOW](../WORKFLOW.md) · [M2](18-M2-mobile-recenzja.md) →

| Wymaga | Gałąź | Wysiłek | Przegląd |
|---|---|---|---|
| B5 | `feat/m1-mobile-queue` | medium | `/code-review` + `/security-review` |

Kryteria akceptacji: `agent-docs/implementation-stages.md` → etap **M1**.

## Co robi

Nowy projekt Expo (React Native, TypeScript) w `./mobile`, logowanie Keycloak z PKCE, bezpieczne
przechowywanie tokenów, typy API z kontraktu, lista oczekujących recenzji, job `mobile` w CI.

## Przed

Wspólna lista: [WORKFLOW §3](../WORKFLOW.md#3-lista-przed-każdym-etapem). Dodatkowo:

- [ ] Android Studio + emulator działa (`adb devices` pokazuje urządzenie).
- [ ] `adb reverse tcp:8080 tcp:8080` i `adb reverse tcp:5080 tcp:5080` (po każdym starcie emulatora).
- [ ] W kolejce jest wersja `InReview` autora `author`.

## Prompt (nowa sesja, tryb planowania)

```text
Implement stage M1 – Mobile setup, login and pending queue of APM.

Read first: AGENTS.md, implementation-stages.md (§5, stage M1), mobile.md (all), authentication.md §2
and §5, api.md §6.

Scope: only ./mobile (new Expo TypeScript project, created with create-expo-app and the TypeScript
template, current Expo SDK – record the SDK version as an AD row) and a new `mobile` job in
.github/workflows/ci.yml (npm ci, type check, tests). Do not touch ./backend or ./web, except adding
the Expo development redirect URI to the development realm if needed (say so explicitly – the realm
is re-imported only after `docker compose down -v`).
Work on the current branch feat/m1-mobile-queue (check with `git branch --show-current`; stop if it differs).

Deliver: Expo app with scheme `apm`; expo-auth-session login (code + PKCE, client apm-mobile, redirect
apm://auth/callback), tokens in expo-secure-store (never AsyncStorage), refresh on 401 once then
login; API types generated from agent-docs/reference/openapi.yaml with openapi-typescript; one fetch
wrapper adding the bearer token and parsing ProblemDetails; React Navigation stack
Login → Pending; Pending screen listing GET /reviews/pending. Unit tests for the fetch wrapper.

Verify on the Android emulator with the user reviewer: login works, the queue shows a submitted version.
Report PASS/FAIL with what you ran. Stop on contradictions.

If documentation is contradictory, stop and describe the problem. Finish with the AGENTS.md §4.8 report.
```

## Dowód i follow-upy

Po implementacji: **G1** → (**G2**, aż wszystko PASS) → poniższe → **G6** → **G5** (prompty w [WORKFLOW §6](../WORKFLOW.md#6-prompty-ogólne), `<ID>` = `M1`).

```text
Search ./mobile for AsyncStorage and for any place a token is logged or put into a URL. Report each hit.
```

## Po

Wspólna lista: [WORKFLOW §4](../WORKFLOW.md#4-lista-po-każdym-etapie). Dodatkowo:

- [ ] `reviewer` loguje się na emulatorze; kolejka pokazuje wysłaną wersję.
- [ ] Tokeny w secure store, nie w AsyncStorage.
- [ ] Job `mobile` w CI zielony.
- [ ] Jeśli zmieniono realm: zmiana tylko w realmie deweloperskim, opisana w PR.
- [ ] `/security-review` zrobiony.

## Weryfikacja ręczna (Ty)

Funkcje `Get-ApmToken`, `Show-Jwt`, `Invoke-Apm`: [WORKFLOW §7](../WORKFLOW.md#7-weryfikacja-ręczna-powershell).

```powershell
adb devices
adb reverse tcp:8080 tcp:8080; adb reverse tcp:5080 tcp:5080
cd mobile; npm ci; npx expo start          # potem 'a' – Android
```
Zaloguj `reviewer` → lista pokazuje wersję. Zamknij i otwórz aplikację – nadal zalogowany.

## Wynik (wypełnij przed scaleniem)

- **Sesje:** 
- **PR:** #
- **Data scalenia:** 
- **Odstępstwa od planu / nowe decyzje (AD-…, D-…):** 
- **Weryfikacja ręczna – co sprawdziłem i wynik:** 
- **Otwarte sprawy (→ `PROGRESS.md`):**
