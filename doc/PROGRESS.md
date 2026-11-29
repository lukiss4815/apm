# Postęp projektu

**Jedyne miejsce, w którym zapisujemy stan.** Aktualizujesz go sam, ręcznie, w dwóch momentach
(`WORKFLOW.md` §2): na starcie etapu (ten etap → ◐, poprzedni → ☑ z numerem PR i datą) oraz gdy
odkładasz problem na później (tabela „Otwarte sprawy”).

> **Teraz:** B2 – Grupy hostów i katalog modułów · **Następny:** F1;
> **Ostatnia aktualizacja:** 2026-11-28

Legenda: ☐ do zrobienia · ◐ w toku · ☑ scalone do `main` · ⏸ wstrzymane · — odłożone (poza zakresem)

## Etapy

Kolejność jest liniowa (jedna osoba, D-03). „Wymaga” = co musi być scalone przed startem.

| # | Etap | Plik | Wymaga | Gałąź | Status | PR | Scalono | Uwagi |
|---|---|---|---|---|---|---|---|---|
| 0 | P0 Przygotowanie | [00-P0](stages/00-P0-przygotowanie.md) | – | `main` | ☑ | – | 2026-11-28 | commit startowy, bez PR |
| 1 | B0 Środowisko i szkielet | [01-B0](stages/01-B0-srodowisko.md) | P0 | `feat/b0-environment` | ☑ | #1 | 2026-11-28 | |
| 2 | B1 Persystencja i tożsamość | [02-B1](stages/02-B1-persystencja.md) | B0 | `feat/b1-persistence-identity` | ☑ | #1 | 2026-11-28 | |
| 3 | F0 Narzędzia web | [03-F0](stages/03-F0-web-narzedzia.md) | B0 | `feat/f0-web-tooling` ☑, #5, 2026-11-29;
| 4 | B2 Grupy hostów i katalog modułów | [04-B2](stages/04-B2-grupy-moduly.md) | B1 | `feat/b2-host-groups-modules` | ◐ | | | |
| 5 | F1 Web: logowanie i powłoka | [05-F1](stages/05-F1-web-auth.md) | F0, B1 | `feat/f1-web-auth-shell` | ☐ | | | |
| 6 | B3 Playbooki, szkice, YAML | [06-B3](stages/06-B3-playbooki-yaml.md) | B2 | `feat/b3-playbooks-drafts-yaml` | ☐ | | | |
| 7 | F2 Web: listy i widoki playbooków | [07-F2](stages/07-F2-web-playbooki.md) | F1, B3 | `feat/f2-web-playbooks` | ☐ | | | |
| 8 | B4 Walidacja i wysłanie do recenzji | [08-B4](stages/08-B4-walidacja.md) | B3 | `feat/b4-validation-submit` | ☐ | | | |
| 9 | F3a Edytor – struktura | [09-F3a](stages/09-F3a-edytor-struktura.md) | F2 | `feat/f3a-editor-structure` | ☐ | | | |
| 10 | F3b Edytor – formularze modułów | [10-F3b](stages/10-F3b-edytor-formularze.md) | F3a, B2 | `feat/f3b-editor-forms` | ☐ | | | |
| 11 | F3c Edytor – podgląd, zapis, błędy | [11-F3c](stages/11-F3c-edytor-zapis.md) | F3b, B3 | `feat/f3c-editor-save` | ☐ | | | |
| 12 | F4 Web: walidacja i wysłanie | [12-F4](stages/12-F4-web-walidacja.md) | F3c, B4 | `feat/f4-web-validation` | ☐ | | | |
| 13 | B5 Recenzja, kolejka, audyt, E2E | [13-B5](stages/13-B5-recenzja-audyt.md) | B4 | `feat/b5-review-audit` | ☐ | | | |
| 14 | F5 Web: recenzje | [14-F5](stages/14-F5-web-recenzje.md) | F4, B5 | `feat/f5-web-reviews` | ☐ | | | |
| 15 | F6 Web: administracja | [15-F6](stages/15-F6-web-admin.md) | F5 | `feat/f6-web-admin` | ☐ | | | |
| 16 | B6 Utwardzenie i CI | [16-B6](stages/16-B6-utwardzenie-ci.md) | B5, F6 | `feat/b6-hardening-ci` | ☐ | | | |
| 17 | M1 Mobile: start, logowanie, kolejka | [17-M1](stages/17-M1-mobile-kolejka.md) | B5 | `feat/m1-mobile-queue` | ☐ | | | |
| 18 | M2 Mobile: recenzja | [18-M2](stages/18-M2-mobile-recenzja.md) | M1 | `feat/m2-mobile-review` | ☐ | | | |
| 19 | F7 PWA (opcjonalny) | [19-F7](stages/19-F7-pwa.md) | F6 | `feat/f7-pwa` | ☐ | | | opcjonalny |
| 20 | FINAL Kontrola całości | [20-FINAL](stages/20-FINAL-kontrola.md) | wszystko | `chore/final-check` | ☐ | | | tag `v1.0.0` |
| – | B7 Zewnętrzni dostawcy tożsamości | – | – | – | — | – | – | odłożone, D-01 |

## Otwarte sprawy

Rzeczy, które wyszły w trakcie etapu i nie zostały naprawione od razu. Nic nie zostaje „tylko w
głowie”. Gdy sprawa jest zamknięta – przekreśl ją (`~~…~~`) i dopisz, gdzie została rozwiązana.

| # | Z etapu | Opis | Kiedy załatwić | Stan |
|---|---|---|---|---|
| 1 | P0 | Archiwizacja starego repo `ansible-playbook-manager` – kolega ma tam niescalone gałęzie F0/B1 | po rozmowie z kolegą | otwarte |
| 2 | B0 | ~~Token z jednym odbiorcą ma `aud` jako napis, nie tablicę – walidacja JWT w B1 musi przyjąć oba kształty~~ | B1 | zamknięte w B1 – testy: lokalny token z aud jako napis i token Keycloak z aud jako tablica |
| 3 | B0 | `apm-mobile` nie ma `post.logout.redirect.uris` – zdecydować w M1 | M1 | otwarte |
| 4 | B0 | Testy reguł zależności nie wykrywają nieużywanej zabronionej referencji (pakietu, projektu, frameworka) – mocniejsze sprawdzenie przez `*.deps.json` lub csproj | B6 | otwarte |
| 5 | B0 | Obraz tooling budowany na sztywno dla `linux-x64` – brak wsparcia arm64 / Apple Silicon | backlog | otwarte |
| 6 | B0 | Przechodnie zależności Pythona dla Ansible nie są przypięte (tylko `ansible-core` i `ansible-lint`) | B6 | otwarte |
| 7 | B0 | Procesy Ansible dziedziczą całe środowisko kontenera – ograniczyć je do jawnej listy dozwolonych zmiennych, gdy walidacja uruchamia dane użytkownika | B4 | otwarte |
| 8 | B1 | Dodać redocly lint dla `openapi.yaml` do CI (job contract) i plik `redocly.yaml` wyciszający ostrzeżenia stylistyczne. Znane i zaakceptowane: 2 ostrzeżenia `no-invalid-media-type-examples` (`condition: null` i `review: null` w przykładzie `getVersion`) – skutek wzorca `type: object` + `allOf` + `nullable` w OpenAPI 3.0 | B6 | otwarte |
| 9 | B1 | ~~F0: sprawdzić, że ng-openapi-gen generuje typ `T \| null` dla `latestApprovedVersion`, `condition`, `review` i `actor`~~ | F0 | zamknięte (F0) – ng-openapi-gen 1.1.0 generuje `(T & {}) \| null` dla 4 referencji nullable i `T \| null` dla skalarów |
| 10 | B1 | Błędy triggerów bazy (SQLSTATE 23514) nie są jeszcze mapowane na HTTP 409 – zrobić razem z endpointami zapisu | B3 | otwarte |
| 11 | B1 | Logi w formacie JSON (`AddJsonConsole`, AD-13) nie są włączone | B6 | otwarte |
| 12 | B1 | Przy treści > 1 MB przeglądarka może zobaczyć zerwane połączenie zamiast 413 – obsłużyć błąd sieci w edytorze | F3c | otwarte |
| 13 | F0 | Google Fonts (Roboto, Material Symbols Outlined) ładowane z `fonts.googleapis.com` / `fonts.gstatic.com` w `web/src/index.html` (dodane przez `ng add @angular/material`) – przenieść na fonty hostowane lokalnie, aby PWA działała offline | F7 | otwarte |
| 14 | B2 | Klucze `choiceDescriptions` tracą kolejność w `jsonb` (obiekt) – lista `choices` zachowuje kolejność z `ansible-doc`; formularz modułu musi brać kolejność opcji wyboru z `choices`, nie z `choiceDescriptions` | F3b | otwarte |
| 15 | B2 | `deniedOptions` są usuwane tylko z opcji najwyższego poziomu, nie z `suboptions` (żaden z 21 modułów MVP ich nie ma) – walidacja poziomu 1 po stronie serwera musi obejmować także opcje zagnieżdżone | B3 | otwarte |

## Dziennik

Jedna linia na zdarzenie, najnowsze na górze: start etapu, scalenie, ważny problem, zmiana
dokumentacji, decyzja (z numerem `D-nn`).

- 2026-11-28 – B0 scalone (PR #1, 4e31d3e): 5/5 kryteriów, 10 testów, CI wymagane na main. Start B1.
- 2026-11-28 – Start B0 (gałąź `feat/b0-environment`); w tym commicie także `.vscode/` i poprawiony plik etapu P0.
- 2026-11-28 – P0 zakończone: repo `lukiss4815/apm`, tag `contract-v1`, ruleset `protect-main`, squash-only; VS Code + PowerShell 7.7 + Claude Code CLI; stary stack Dockera (projekt Compose `apm`) usunięty, porty wolne.
- 2026-11-28 – Nowe repozytorium: dokumentacja v2 (bez Entra ID, D-01), start od P0 (D-02).
-   2026-11-28 – B1 scalony (#3), start F0  
- 2026-11-29 – F0 scalony (#5, poprzedzony #4: poprawka mocka), start B2.
