# Postęp projektu

**Jedyne miejsce, w którym zapisujemy stan.** Aktualizujesz go sam, ręcznie, w dwóch momentach
(`WORKFLOW.md` §2): na starcie etapu (ten etap → ◐, poprzedni → ☑ z numerem PR i datą) oraz gdy
odkładasz problem na później (tabela „Otwarte sprawy”).

> **Teraz:** F4 – Web: walidacja i wysłanie · **Następny:** B5;
> **Ostatnia aktualizacja:** 2026-12-26 (F3c – PR #53)

Legenda: ☐ do zrobienia · ◐ w toku · ☑ scalone do `main` · ⏸ wstrzymane · — odłożone (poza zakresem)

## Etapy

Kolejność jest liniowa (jedna osoba, D-03). „Wymaga” = co musi być scalone przed startem.

| # | Etap | Plik | Wymaga | Gałąź | Status | PR | Scalono | Uwagi |
|---|---|---|---|---|---|---|---|---|
| 0 | P0 Przygotowanie | [00-P0](stages/00-P0-przygotowanie.md) | – | `main` | ☑ | – | 2026-11-28 | commit startowy, bez PR |
| 1 | B0 Środowisko i szkielet | [01-B0](stages/01-B0-srodowisko.md) | P0 | `feat/b0-environment` | ☑ | #1 | 2026-11-28 | |
| 2 | B1 Persystencja i tożsamość | [02-B1](stages/02-B1-persystencja.md) | B0 | `feat/b1-persistence-identity` | ☑ | #3 | 2026-11-28 | poprzedzony #2 (D-11) |
| 3 | F0 Narzędzia web | [03-F0](stages/03-F0-web-narzedzia.md) | B0 | `feat/f0-web-tooling` | ☑ | #5 | 2026-11-29 | poprzedzony #4 (poprawka mocka Prism) |
| 4 | B2 Grupy hostów i katalog modułów | [04-B2](stages/04-B2-grupy-moduly.md) | B1 | `feat/b2-host-groups-modules` | ☑ | #7 | 2026-11-29 | poprzedzony #6 (D-12) |
| 5 | F1 Web: logowanie i powłoka | [05-F1](stages/05-F1-web-auth.md) | F0, B1 | `feat/f1-web-auth-shell` | ☑ | #22 | 2026-11-29 | poprzedzony audytem (#8, #9) |
| 6 | B3 Playbooki, szkice, YAML | [06-B3](stages/06-B3-playbooki-yaml.md) | B2 | `feat/b3-playbooks-drafts-yaml` | ☑ | #25 | 2026-12-01 | poprzedzony #24 (D-14) i #26 (no-tabs) |
| 7 | F2 Web: listy i widoki playbooków | [07-F2](stages/07-F2-web-playbooki.md) | F1, B3 | `feat/f2-web-playbooks` | ☑ | #28 | 2026-12-03 | poprzedzony #27 (D-15) |
| 8 | B4 Walidacja i wysłanie do recenzji | [08-B4](stages/08-B4-walidacja.md) | B3 | `feat/b4-validation-submit` | ☑ | #41 | 2026-12-13 | poprzedzony #29 (D-16) i #30 (D-17); w gałęzi #38 i #39 |
| 9 | F3a Edytor – struktura | [09-F3a](stages/09-F3a-edytor-struktura.md) | F2 | `feat/f3a-editor-structure` | ☑ | #51 | 2026-12-26 | |
| 10 | F3b Edytor – formularze modułów | [10-F3b](stages/10-F3b-edytor-formularze.md) | F3a, B2 | `feat/f3b-editor-forms` | ☑ | #52 | 2026-12-26 | |
| 11 | F3c Edytor – podgląd, zapis, błędy | [11-F3c](stages/11-F3c-edytor-zapis.md) | F3b, B3 | `feat/f3c-editor-save` | ☑ | #53 | 2026-12-26 | |
| 12 | F4 Web: walidacja i wysłanie | [12-F4](stages/12-F4-web-walidacja.md) | F3c, B4 | `feat/f4-web-validation` | ◐ | | | |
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
| 3 | B0 | `apm-mobile` nie ma `post.logout.redirect.uris` – zdecydować w M1 (razem z #22: tokeny offline na mobile) | M1 | otwarte |
| 4 | B0 | Testy reguł zależności nie wykrywają nieużywanej zabronionej referencji (pakietu, projektu, frameworka) – mocniejsze sprawdzenie przez `*.deps.json` lub csproj | B6 | otwarte |
| 5 | B0 | ~~Obraz tooling budowany na sztywno dla `linux-x64` – brak wsparcia arm64 / Apple Silicon~~ | backlog | przeniesione do `BACKLOG.md` #12 (audyt 2026-11-29) |
| 6 | B0 | Przechodnie zależności Pythona dla Ansible nie są przypięte (tylko `ansible-core` i `ansible-lint`) | B6 | otwarte |
| 7 | B0 | ~~Procesy Ansible dziedziczą całe środowisko kontenera – ograniczyć je do jawnej listy dozwolonych zmiennych, gdy walidacja uruchamia dane użytkownika~~ | B4 | zamknięte (B4a) – `ToolProcessEnvironment.Build` usuwa każdą odziedziczoną zmienną (także dla sondy wersji); `ProcessRunnerTests.The_process_environment_is_exactly_the_tool_environment_plus_path` (prawdziwy proces w obrazie tooling) i `ToolProcessEnvironmentTests` |
| 8 | B1 | Dodać redocly lint dla `openapi.yaml` do CI (job contract) i plik `redocly.yaml` wyciszający ostrzeżenia stylistyczne. Znane i zaakceptowane: 2 ostrzeżenia `no-invalid-media-type-examples` (`condition: null` i `review: null` w przykładzie `getVersion`) – skutek wzorca `type: object` + `allOf` + `nullable` w OpenAPI 3.0 | B6 | otwarte |
| 9 | B1 | ~~F0: sprawdzić, że ng-openapi-gen generuje typ `T \| null` dla `latestApprovedVersion`, `condition`, `review` i `actor`~~ | F0 | zamknięte (F0) – ng-openapi-gen 1.1.0 generuje `(T & {}) \| null` dla 4 referencji nullable i `T \| null` dla skalarów |
| 10 | B1 | ~~Błędy triggerów bazy (SQLSTATE 23514) nie są jeszcze mapowane na HTTP 409 – zrobić razem z endpointami zapisu~~ | B3 | zamknięte (B3b) – jednostka pracy tłumaczy błędy wyzwalaczy (też przy `COMMIT`), przypadki użycia mapują je na 409 po funkcji **i** komunikacie (gałęzie spoza tabeli api.md §6.2 → 500), ostrzeżenie w logu; `CHECK` → 500; `TriggerRaceTests`, `UnitOfWorkTests` |
| 11 | B1 | Logi w formacie JSON (`AddJsonConsole`, AD-13) nie są włączone | B6 | otwarte |
| 12 | B1 | ~~Przy treści > 1 MB przeglądarka może zobaczyć zerwane połączenie zamiast 413 – obsłużyć błąd sieci w edytorze~~ | F3c | zamknięte (F3c) – komunikaty 413 i statusu 0 w interceptorze, dopisek o rozmiarze w podsumowaniu edytora, stan lokalny zostaje. Status 0 = wynik nieznany (nigdy „nie zapisano”), 413 = nie zapisano (frontend.md §6). W Chrome na backendzie ta sama treść > 1 MB dała raz 413, a raz `ERR_CONNECTION_RESET` – oba przypadki obsłużone; testy w `editor-save.spec.ts` i `error.interceptor.spec.ts` |
| 13 | F0 | Google Fonts (Roboto, Material Symbols Outlined) ładowane z `fonts.googleapis.com` / `fonts.gstatic.com` w `web/src/index.html` (dodane przez `ng add @angular/material`) – przenieść na fonty hostowane lokalnie, aby PWA działała offline | F7 | otwarte |
| 14 | B2 | ~~Klucze `choiceDescriptions` tracą kolejność w `jsonb` (obiekt) – lista `choices` zachowuje kolejność z `ansible-doc`; formularz modułu musi brać kolejność opcji wyboru z `choices`, nie z `choiceDescriptions`~~ | F3b | zamknięte (F3b) – `OptionField` iteruje po `choices`, `choiceDescriptions` tylko jako podpowiedź; test `file.state: options in the order of choices, not of choiceDescriptions` w `task-form.spec.ts` (prawdziwa odpowiedź API, przez `MatSelect`) i sprawdzenie w Chrome na backendzie |
| 15 | B2 | ~~`deniedOptions` są usuwane tylko z opcji najwyższego poziomu, nie z `suboptions` (żaden z 21 modułów MVP ich nie ma) – walidacja poziomu 1 po stronie serwera musi obejmować także opcje zagnieżdżone~~ | B3 | zamknięte (B3a) – opcja z `suboptions` odrzucana w całości, zabronione nazwy sprawdzane rekurencyjnie (pełny klucz, np. `tasks[0].params.<opt>[1].<denied>`); `Level1ValidatorTests` |
| 16 | audyt | ~~Brak testu, że timeout zabija **całe drzewo** procesów: `ProcessRunnerTests` uruchamia jeden proces bez potomków (`ansible-integration.md` §7.2 wymaga testu z procesami potomnymi)~~ | B4 | zamknięte (B4a) – `ProcessRunnerTests.A_timeout_kills_the_whole_process_tree_and_leaves_no_process_or_zombie` (proces z dzieckiem i wnukiem, w obrazie tooling) |
| 17 | audyt | ~~Usługa tooling ma domyślny limit treści Kestrel 30 MB – dla `POST /v1/validate` ustawić ≤ 1 MB (kontrakt §7.1)~~ | B4 | zamknięte (B4a, wg D-16: `yaml` ≤ 1 MiB → 400, treść ≤ 4 MB → 413, bo kodowanie JSON 1 MiB YAML jest większe niż 1 MiB) – `ValidateEndpoint.MaxRequestBodyBytes`; `ValidateHttpTests.Yaml_over_1_mib_is_400_problem`, `Exactly_1_mib_of_yaml_in_a_body_over_1_mib_is_accepted_by_the_limits`, `A_body_over_4_mb_is_413_problem`; po stronie API test YAML 1 048 576 B w `AnsibleToolingClientTests` |
| 18 | audyt | Brak dokumentu `/openapi/v1.json` (`Microsoft.AspNetCore.OpenApi`, OpenAPI 3.0) i kontroli `oasdiff breaking` w CI – do B6 operationId sprawdza `EndpointNameTests` (decyzja z B2, opisane w api.md §2/§10) | B6 | otwarte |
| 19 | audyt | ~~`apm-web` nie prosi o `offline_access` (scope `openid profile email`, D-13); usunięcie `offline_access` z opcjonalnych zakresów `apm-web` w `realm-apm.json`~~ | F1 | zamknięte (audyt, część 2): realm bez `offline_access` dla `apm-web` (pilnuje job CI `config`); po resecie Keycloak odrzuca żądanie `apm-web` z `scope=openid offline_access` (`error=invalid_scope`), a z `openid profile email` wydaje zwykły refresh token (`typ: Refresh`); scope klienta web jest w prompcie F1 i D-13 |
| 20 | audyt | ~~Brak testów CORS: preflight z `http://localhost:4200` (nagłówek `Authorization`), nagłówki eksponowane, obcy origin bez `Access-Control-Allow-Origin`, nagłówki CORS także na odpowiedziach błędów (401, 4xx z handlera wyjątków)~~ | audyt, część 2 | zamknięte (audyt, część 2) – `CorsTests` (13 testów), `SetPreflightMaxAge` 10 min |
| 21 | audyt | ~~CI nie buduje obrazów (oba Dockerfile) i nie uruchamia testów tooling wymagających Ansible (`APM_ANSIBLE_TESTS`) – job `tooling`: `docker build --target tests` + `docker run --network none`~~ | audyt, część 2 | zamknięte (audyt, część 2) – job CI `tooling` (testy w obrazie, higiena obrazu runtime, obraz API) i `config` |
| 22 | audyt | `apm-mobile` ma nadal `offline_access` jako zakres opcjonalny (dostaje token offline, 30 dni) – zdecydować, czy mobile używa tokenów offline (bezpieczne przechowywanie, `authentication.md` §5), razem z #3; potem usunąć zakres albo wpisać wyjątek do `.github/scripts/check-realm.mjs` | M1 | otwarte |
| 23 | F1 | ~~Interceptor błędów przy każdym 404 z API przechodzi na stronę *Not found* (frontend.md §7) – także przy żądaniach pobocznych (np. podrzędna lista w widoku). Potrzebna rezygnacja per żądanie, np. `HttpContextToken` (`SKIP_NOT_FOUND_PAGE`) sprawdzany w `error.interceptor.ts`, + test; dopisać w frontend.md §7~~ | F2 | zamknięte (F2) – `SKIP_NOT_FOUND_PAGE` (`HttpContextToken`, domyślnie `false`) w `error.interceptor.ts`: 404 takiego żądania jest tylko przekazywany dalej (bez strony *Not found* i komunikatu); używają go `listVersions` w widoku playbooka i każde pobranie YAML (`VersionYamlService`), główne zasoby tras (`getPlaybook`, `getVersion`) nie; opis w frontend.md §7 (D-15); testy w `error.interceptor.spec.ts` (`SKIP_NOT_FOUND_PAGE`) |
| 24 | Dependabot (#23) | Podbicie Keycloaka (np. 26.8.2 → 26.9.0) wymaga ponownego eksportu wbudowanych zakresów do `realm-apm.json` w tym samym PR (`authentication.md` §2) – Dependabot tego nie zrobi; ograniczyć Keycloaka do patch albo uzupełniać jego PR ręcznie | B6 | otwarte |
| 25 | Dependabot (#23) | ~~Łatki .NET przychodzą jako osobne PR-y (obraz `aspnet`/`sdk`, NuGet, `global.json`) i każdy osobno nie przejdzie `check-pins` – łączyć ręcznie albo rozważyć grupowanie wielu ekosystemów~~ | B6 | zamknięte (B4, #38) – lekcja: comiesięczny serwis .NET = jeden ręczny PR (SDK + obrazy + pakiety Microsoft razem), PR-y Dependabota zamknięte jako zastąpione – zrobione w #38 (zastąpił #34, #35, #37); opis w WORKFLOW §8 |
| 26 | B3a | ~~`ansible-lint` 26.11.0 wypisuje na stderr traceback (`ERROR Error trying to append skipped rules` … `RuntimeError: Error in matching skip comment to a task`) także dla czystych plików (golden `install-nginx.yml`: exit 0, 0 wyników SARIF) – odfiltrować go albo nie zapisywać stderr lint w `validation_runs.output` (ansible-integration.md §6.3, §7.2)~~ | B4 | zamknięte (B4a, D-16) – stdout i stderr lint osobno; SARIF z pełnego stdout, stderr tylko w logu Debug, nigdy w odpowiedzi ani w `output` (`ValidationToolRunner`); `ValidateEndpointTests.Lint_stderr_is_never_returned_and_logged_only_at_debug`, złoty plik bez błędów w `ValidateHttpTests` |
| 27 | B3a | ~~Automatyczny test w obrazie tooling: wygenerowane playbooki z trudnymi przypadkami (yes/on/null, liczby float, U+2028, bloki `|`, `!unsafe` z `lookup`) wczytywane przez `DataLoader` Ansible i porównywane z wejściem – „prawda z PyYAML” w CI zamiast ręcznej próby z B3a~~ | B4 | zamknięte (B4a) – `DataLoaderRoundTripTests.Generated_playbook_loads_as_its_input` (obraz tooling, job CI `tooling`) na plikach `backend/tests/Fixtures/generated/`, zgodnych z generatorem dzięki `GeneratedFixturesTests.Fixture_equals_the_generator_output_and_the_input`; test znalazł zachowanie opisane w D-17 |
| 28 | B3b | EF Core loguje oczekiwane wyścigi wyzwalaczy (409) na poziomie Error razem z nieudanym SQL, obok naszego ostrzeżenia – dostosować poziomy/filtry logów, aby oczekiwane konflikty nie były błędami | B6 | otwarte |
| 29 | B3b | Testy integracyjne wrażliwe na obciążenie: przy działającym równolegle stosie Compose Npgsql łapie timeout połączenia z bazą testową (CorsTests) – podnieść timeout albo opisać w WORKFLOW | B6 | otwarte |
| 30 | F2 | ~~Budżet initial: F2 ma ≈659 kB (F1 ≈581 kB, ostrzeżenie 700 kB). esbuild umieszcza w `main` cały plik biblioteki, którą `main` już importuje, więc leniwe użycie części Material/CDK/common powiększa `main` (pomiar na F1: `DatePipe` +13,6 kB, `MatSelect` +11,7 kB, `MatPaginator` +31,7 kB; frontend.md §2). Na starcie F3a ponownie sprawdzić budżet z liczbami F2 i zdecydować, zanim edytor doda kolejne części Material: uzasadniona zmiana budżetu (nowy wiersz AD) albo lżejsze komponenty~~ | F3c | zamknięte (F3c) – 661,66 kB < 680 kB, wiersz AD niepotrzebny (D-18: budżet 700 kB / 1 MB bez zmian, szacunek F3a ≈ +2–8 kB, każda część F3 raportuje rozmiar przed i po; jeśli F3a doda > 10 kB albo po F3c ≥ 680 kB → wiersz AD przed F4; frontend.md §2). **Wynik F3a (2026-12-26):** 659,93 → 661,48 kB (+1,55 kB), w `main` brak kodu z `features/` i `shared/`; zostaje do pomiaru po F3c. **Wynik F3b (2026-12-26):** 661,48 → 661,50 kB (+0,02 kB), w `main` nadal brak kodu z `features/` i `shared/`. **Wynik F3c (2026-12-26):** 661,50 → 661,66 kB (+0,16 kB, głównie interceptor), w `main` nadal brak kodu z `features/` i `shared/`; całe F3: +1,73 kB |
| 31 | F2 | `prettier --check .` w `./web` nie przechodzi dla `angular.json`, `README.md`, `tsconfig.app.json` i `tsconfig.spec.json` (już na `main` od F0); CI nie uruchamia prettiera – sformatować te pliki albo je zignorować, potem dodać sprawdzenie prettier do joba `web` | B6 | otwarte |
| 32 | B4 | Obrona w głąb w tooling (z `/security-review` B4a): procesy narzędzi działają z tym samym UID co usługa i dzielą `/work` oraz `HOME=/tmp/home` – gdyby playbook kiedyś uzyskał wykonanie kodu, mógłby zmieniać katalogi robocze innych żądań albo zostawić pliki w `/tmp/home/.ansible` dla kolejnych walidacji. Osobny `HOME` na żądanie w katalogu roboczym (izolacja między żądaniami); najpierw zmierzyć spowolnienie lint (zimna pamięć podręczna ansible-lint przy każdym żądaniu) | B6 | otwarte |
| 33 | B4 | Zaakceptowany wyścig walidacji (`/code-review` B4b #4): przy dwóch walidacjach jednego szkicu w toku wygrywa ta, która zapisze się później (`created_at` brane przy zapisie, ansible-integration.md §6.3, D-16(6)) – jeśli to starsza treść, szkic pokazuje `Outdated` mimo aktualnego `Passed` i autor musi walidować ponownie. Nic błędnego się nie zapisuje (wysłanie i tak sprawdza hash). Zmiana (np. nie zapisywać przebiegów, gdy treść szkicu zmieniła się w trakcie wywołania tooling) wymaga najpierw decyzji specyfikacji (G4) – dziś byłaby sprzeczna z §6.3 | B6 (decyzja: zostawić czy zmienić specyfikację) | otwarte |
| 34 | CI | Job CI `backend` raz nie przeszedł, bo obraz `postgres:18.7` nie został pobrany, a log nie podał przyczyny – pobierać obraz w osobnym kroku z ponowieniem (retry) przed testami | B6 | otwarte |
| 35 | F3b | ~~Test `app.config.spec.ts` („Back refused by the editor…”, z F3a) jest na granicy domyślnego limitu 5 s: na obciążonej maszynie pełne `npm test` kończy się timeoutem (5,1–5,5 s), także na `main` bez zmian F3b; ok. 3 s to leniwe wczytanie listy playbooków~~ | F3b | zamknięte (F3b) – jawny limit 20 s tylko dla tego testu, asercje bez zmian; pełne `npm test` 467/467 |

## Dziennik

Jedna linia na zdarzenie, najnowsze na górze: start etapu, scalenie, ważny problem, zmiana
dokumentacji, decyzja (z numerem `D-nn`).
- 2026-12-26 – Start F4 (gałąź `feat/f4-web-validation`); rozmiar initial przed etapem: 661,66 kB.
- 2026-12-26 – Weryfikacja ręczna F3c na backendzie – PASS; PR #53. Następny etap: F4.
- 2026-12-26 – F3c zaimplementowany, czeka na weryfikację ręczną i PR: `/code-review` 3 uwagi *important*, poprawione z testami (23c6284); headless Chrome na backendzie 65/65; 48 mutacji kodu wykrytych przez testy; initial 661,66 kB (+0,16 kB). Zamknięte #12 i #30, testy 578/578.
- 2026-12-26 – Start F3c (gałąź `feat/f3c-editor-save`); rozmiar initial przed etapem: 661,50 kB (#30).
- 2026-12-26 – Weryfikacja ręczna F3b na backendzie – PASS; PR #52. Następny etap: F3c.
- 2026-12-26 – F3b zaimplementowany, czeka na weryfikację ręczną i PR: `/code-review` 4 uwagi *important*, poprawione z testami (4d20306); `/security-review` bez uwag; headless Chrome na backendzie 56/56; initial 661,50 kB (+0,02 kB). Zamknięte #14 i #35 (limit czasu testu z F3a), testy 467/467.
- 2026-12-26 – Start F3b (gałąź `feat/f3b-editor-forms`); rozmiar initial przed etapem: 661,48 kB (#30).
- 2026-12-26 – Weryfikacja ręczna F3a na backendzie – PASS; `/security-review` bez uwag; initial 661,48 kB (+1,55 kB, #30 zostaje do F3c). F3a gotowy do PR.
- 2026-12-26 – `/code-review` F3a: 3 uwagi *important* na styku edytora z logowaniem, wylogowaniem i historią przeglądarki – poprawione z testami (000db11), opis w frontend.md §3 i §6 oraz authentication.md §5; ograniczenie wygasłej sesji przekazane do F3c.
- 2026-12-26 – Start F3a (gałąź `feat/f3a-editor-structure`); rozmiar initial przed etapem: 659,93 kB (#30).
- 2026-12-26 – G9 dla F3 (F3a–F3c): 1 blokada, 7 poważnych, 9 drobnych uwag + otwarte #12, #14, #30 – wszystkie przyjęte → D-18 (PR `docs/f3-spec`, tylko dokumentacja, `agent-docs/reference/` bez zmian); nowe #34.
- 2026-12-26 – #49 scalony: Keycloak 26.8.4 (wydanie bezpieczeństwa, zastąpił #44).
- 2026-12-26 – #48 scalony (Dependabot): grupa npm-minor-patch (18 aktualizacji).
- 2026-12-26 – #47 scalony: YamlDotNet 18.1.2 (CVE-2026-142212).
- 2026-12-26 – #46 scalony (Dependabot): domutils 4.1.2 w `/web`.
- 2026-12-13 – Weryfikacja ręczna B4 na 82ea99e – PASS (Failed/`no-changed-when` → 409 `validation_required`; Passed → `InReview`; tooling zatrzymany → 503 bez zapisu, pobieranie i `/health/ready` działają; złoty Passed → Outdated → Passed; 429 z `Retry-After` 60); poprawiony krok 503 w 08-B4 (osobny nowy szkic). Zamknięte #7, #16, #17, #25, #26, #27; nowe #33. B4 gotowy do PR.
- 2026-12-13 – `main` scalony do B4 (82ea99e), bez konfliktów; ponowna weryfikacja z włączonym audytem NuGet: build 0 ostrzeżeń, testy hosta 1481 (0 błędów, 39 pominiętych), obraz tooling 199 (0 błędów, 2 pominięte), compose *healthy*, próba z tokenami Keycloak PASS.
- 2026-12-13 – #39 scalony (Dependabot): CliWrap 3.12.0, YamlDotNet 18.1.1, xunit.v3 4.0.4.
- 2026-12-13 – #38 scalony: serwis .NET 10.0.16 (CVE-2026-128145 / GHSA-jhxf-6qff-p2jg, DoS, NuGet Audit NU1903 blokował restore) – SDK 10.0.405, obrazy `sdk:10.0.405`/`aspnet:10.0.16`, 9 pakietów Microsoft 10.0.16, przechodni `Microsoft.Bcl.Cryptography` przypięty do 10.0.16; zastąpił Dependabot #34, #35, #37 (#25).
- 2026-12-04 – D-17: `!unsafe` a rozpoznawanie typów YAML 1.1 (PR #30, bba7c6d, tag `contract-v1.7`) – znalezione przez test #27 w B4a: ansible-core 2.22 rozpoznaje wartość skalara `!unsafe` jak zwykły (`!unsafe "0644"` → 420, `"yes"` → `True`, `"="` → plik się nie wczytuje); ciągi bez znaczników szablonu, które zostałyby odczytane jako inny typ, w cudzysłowach bez `!unsafe`; plik golden `mode: "0644"`; wynik Ansible zapisany w `yaml11-unsafe-resolution.json`. Scalone do B4 (round trip #27 przechodzi).
- 2026-12-03 – D-16: doprecyzowanie specyfikacji B4 po G9 (PR #29, tag `contract-v1.6`): 19 uwag, 18 przyjętych, B5 odrzucone (błędy triggerów rozróżniane po funkcji i komunikacie); SARIF z pełnego stdout lint, stderr tylko do logu (#26), limity tooling `yaml` 1 MiB / body 4 MB (#17), blokada i ponowny odczyt przy zapisie walidacji, jedno `created_at` na zapytanie, 429 po sprawdzeniu roli, złoty plik sprawdzony z prawdziwą konfiguracją lint.
- 2026-12-03 – F2 scalony (PR #28, ce48bab; poprzedzony #27 – D-15, tag `contract-v1.5`): 175 testów, weryfikacja ręczna na mocku i na B3; zamknięte #23, nowe #30 i #31. Start B4.
- 2026-12-01 – D-15: doprecyzowanie specyfikacji F2 (PR #27, tag `contract-v1.5`): widok wersji bez historii przebiegów (→ F4), YAML z `downloadVersionYaml` (Approved dopiero po „Show YAML” = pobranie), akcje F2, pobranie jako `Blob`, kryteria mock/B3, przykłady `getPlaybook`/`listVersions`/`Content-Disposition` w `openapi.yaml` (klient bez zmian), opis `SKIP_NOT_FOUND_PAGE` (#23 otwarte – kod w F2), trasa `versions`.
- 2026-12-01 – B3 scalony (PR #25, c9cd3ae; poprzedzony #24 – D-14, tag `contract-v1.4`, oraz #26 – `no-tabs` jako ostrzeżenie): 832 testy, próba na prawdziwym Ansible; zamknięte #10 i #15, nowe #26–#29. Start F2.
- 2026-11-29 – F1 scalony (PR #22), start B3.
- 2026-11-29 – audyt po 4 etapach: PR #8 (D-13, contract-v1.3), PR #9 (CI: backend, web, tooling, config); start F1.
- 2026-11-29 – Audyt, część 2 (gałąź `chore/audit-fixes-2`): CI – joby `tooling` (testy w obrazie, higiena, obraz API) i `config` (kopie, realm, compose), concurrency, timeouty, cache NuGet, SDK z `global.json`, lint `maxWarnings 0`, `npm audit`, NuGet Audit jawnie; Dependabot; obrazy przypięte do wersji patch (postgres 18.7, python 3.13.18, .NET 10.0.404/10.0.15); `api` read-only bez capabilities; realm: `offline_access` usunięty z `apm-web`, `apm-dev-cli` i domyślnych zakresów opcjonalnych realmu (`apm-mobile` → #22, M1); testy CORS, walidacji Tooling przy starcie, sondy wersji i `/health` tooling; sprawdzenie roli Admin w imporcie. Zamknięte #19, #20, #21. Po `/code-review`: URL w błędzie startu bez danych logowania i query, `TimeoutSeconds` 1–600, kontrola zgodności przypiętych wersji (`check-pins.mjs`) + Dependabot `dotnet-sdk`, `rollForward: latestFeature`, NuGet Audit od `moderate` (NU1900 ostrzeżeniem, w Dockerfile wyłączony), czytelniejsze błędy sondy wersji i kontroli realmu.
- 2026-11-29 – PR #8 scalony (część 1 audytu), tag `contract-v1.3`.
- 2026-11-29 – Audyt repozytorium po B2 (12 ważnych, 38 drobnych uwag). Część 1 – dokumentacja, kontrakt, PROGRESS (gałąź `docs/audit-fixes`, G4, D-13: nazwane przykłady `/me` dla mocka, ponowienie po 401 w aplikacji, bez `offline_access`, zmiany kontraktu tylko przez G4); otwarte sprawy #16–#21, #5 → BACKLOG #12. Część 2 (kod, CI, compose, realm) – osobna gałąź.
- 2026-11-29 – B2 scalony (PR #7, 9b1e317): import 21 / 2.22.0; nowe sprawy #14, #15.
- 2026-11-29 – D-12: doprecyzowanie specyfikacji przed B2 po kontroli G9 (PR #6, tag `contract-v1.2`).
- 2026-11-29 – F0 scalony (#5, poprzedzony #4: poprawka mocka Prism), start B2.
- 2026-11-28 – B1 scalony (#3), start F0.
- 2026-11-28 – D-11: 13 poprawek specyfikacji po G9 przed B1 (PR #2, tag `contract-v1.1`).
- 2026-11-28 – B0 scalone (PR #1, 4e31d3e): 5/5 kryteriów, 10 testów, CI wymagane na main. Start B1.
- 2026-11-28 – Start B0 (gałąź `feat/b0-environment`); w tym commicie także `.vscode/` i poprawiony plik etapu P0.
- 2026-11-28 – P0 zakończone: repo `lukiss4815/apm`, tag `contract-v1`, ruleset `protect-main`, squash-only; VS Code + PowerShell 7.7 + Claude Code CLI; stary stack Dockera (projekt Compose `apm`) usunięty, porty wolne.
- 2026-11-28 – Nowe repozytorium: dokumentacja v2 (bez Entra ID, D-01), start od P0 (D-02).
- 
