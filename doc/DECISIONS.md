# Rejestr decyzji

Decyzje dotyczące zakresu produktu i sposobu pracy. Decyzje techniczne architektury są w
`agent-docs/architecture.md` §4 (AD-n) – tu tylko się do nich odwołujemy.

Zasady:
- Nowa decyzja = nowy wiersz `D-nn` na końcu. Starych nie kasujemy; zmieniona decyzja dostaje
  status `zastąpiona przez D-nn`.
- Jeśli decyzja zmienia to, co robi agent, w tym samym commicie poprawiamy odpowiedni plik w
  `agent-docs/`.

| ID | Data | Decyzja | Dlaczego | Status |
|---|---|---|---|---|
| D-01 | 2026-11-28 | **Zewnętrzni dostawcy tożsamości (Microsoft Entra ID, AD/LDAP) są poza zakresem.** Logowanie wyłącznie kontami Keycloak. Bez skryptów, zmiennych `ENTRA_*` i etapu B7. | Upraszcza start; architektura (API ufa tylko tokenom Keycloak, tożsamość po `(issuer, subject)`) pozwala dodać to później bez zmian w API i klientach. | obowiązuje |
| D-02 | 2026-11-28 | **Nowe repozytorium, budowa od etapu P0.** Dokumentacja przeniesiona z poprzedniego repo (wersja z `main`), kod budowany od nowa. Stare repo tylko do wglądu. | Czysty start z jednym procesem i jednym miejscem śledzenia postępu. | obowiązuje |
| D-03 | 2026-11-28 | **Projekt prowadzi jedna osoba (Łukasz)** – backend, web i mobile, etap po etapie, sekwencyjnie. | Jedna osoba = brak konfliktów w plikach wspólnych i jeden stan prawdy. | obowiązuje |
| D-04 | 2026-11-28 | **Migracje bazy uruchamia API przy starcie, tylko w Development i z flagą** `Database__ApplyMigrationsOnStartup=true` (AD-12). Poza Development – jawny krok. | Jedno `docker compose up` stawia całe środowisko. | obowiązuje |
| D-05 | 2026-11-28 | **Triggery w bazie zostają** jako druga linia obrony reguł workflow (AD-7). Docelowy schemat: `agent-docs/reference/schema.sql`. | Niezmienność historii i rozdział ról chronione nawet przy błędzie w kodzie. | obowiązuje |
| D-06 | 2026-11-28 | **Admin nie jest superużytkownikiem workflow:** nie recenzuje własnych wersji, nie edytuje cudzych szkiców, nie omija walidacji (`workflow.md` §4). | Rozdział obowiązków to sens aplikacji. | obowiązuje |
| D-07 | 2026-11-28 | **Język interfejsu: angielski.** | Zgodny z komunikatami API; bez i18n w MVP. | obowiązuje |
| D-08 | 2026-11-28 | **Mobile: React Native (Expo).** PWA tylko jako opcjonalny etap F7. | Zadeklarowany stack projektu. | obowiązuje |
| D-09 | 2026-11-28 | **Grupy hostów to tylko nazwy grup z inventory Ansible.** APM nie zarządza hostami; zatwierdzenie obejmuje treść playbooka i nazwy grup, a skład grup określa inventory użytkownika w chwili uruchomienia. | Granica produktu: APM nie zarządza infrastrukturą. | obowiązuje |
| D-10 | 2026-11-28 | **Proces:** jeden etap = jedna sesja agenta = jedna gałąź = jeden PR; człowiek sam sprawdza listę „po” przed scaleniem; stan tylko w `doc/PROGRESS.md`. | Kontrola nad kodem generowanym przez agenta. | obowiązuje |
| D-11 | 2026-11-28 | **Doprecyzowanie specyfikacji przed B1 po kontroli G9 (13 punktów):** nazwy i unikalność w `schema.sql` jako indeksy, wartości domyślne w modelu EF, wspólny zapis 401/403, `RoleClaimType`, kody 405/415, kolumna `constraints`. | Bez tych ustaleń test równoważności schematu i testy kształtu błędów z B1 nie mogły przejść albo przechodziły z niewłaściwego powodu. | obowiązuje |
| D-12 | 2026-11-29 | **Doprecyzowanie specyfikacji przed B2 (15 punktów + 1 poza B2):** `module-docs` parsuje sam stdout bez obcinania (limit 4 MB, stderr na Debug, w odpowiedzi tylko obiekty `doc`), limit 256 KB i 2 sloty tylko dla walidacji, błędy tooling 500/504; seeding za flagą `Database__SeedDataOnStartup` tylko w Development (rozszerzenie AD-12) – grupy synchronicznie po migracjach, import modułów w tle (6 × 10 s), audyt z `actor_id = NULL`; import: sprawdzenie configu (regex FQCN, puste/nieczytelne → 409) przed tooling, `ansibleCore` z `modules.json` musi się zgadzać z tooling, moduły usunięte z configu wyłączane (`module.disabled`), `imported` liczy tylko skonfigurowane, serializacja przez `pg_advisory_xact_lock`, pozostałe `23505` → 409 `module_import_failed`; `23505` na `host_groups_name_uq` → 409 `host_group_name_taken`; `getModule` dla wyłączonego modułu → 200 dla każdej roli; `constraints` wymagane w `ModuleDefinition`; normalizacja jako whitelist właściwości `ModuleOption`; brak GET pod `Location` grupy (27 operacji bez zmian); PATCH bez zmiany bez audytu; nieznane pola ignorowane; listy po `fqcn`/`name` rosnąco; plan weryfikacji B2 (fixture `ansible-doc` 2.22.0 + stub tooling, prawdziwy test w obrazie tooling, jedno sprawdzenie ręczne); uzupełniona lista lektur B2. Poza B2: szczegóły `version.rejected` = `{reviewId}` także w `workflow.md` §2. | Kontrola dokumentacji przed B2 wykazała m.in., że reguła obcinania wyjścia do 256 KB zepsułaby JSON z `ansible-doc` (≈ 322 KB), a seeding zależny tylko od środowiska uruchamiałby się w każdym teście integracyjnym. | obowiązuje |
