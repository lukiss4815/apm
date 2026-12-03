# F2 – Web: listy i widoki playbooków

← [B3](06-B3-playbooki-yaml.md) · [PROGRESS](../PROGRESS.md) · [WORKFLOW](../WORKFLOW.md) · [B4](08-B4-walidacja.md) →

| Wymaga | Gałąź | Wysiłek | Przegląd |
|---|---|---|---|
| F1, B3 | `feat/f2-web-playbooks` | medium | `/code-review` |

Kryteria akceptacji: `agent-docs/implementation-stages.md` → etap **F2**.

## Co robi

Lista playbooków (stronicowanie, wyszukiwanie, filtr statusu, sortowanie), strona playbooka z
historią wersji i akcjami z `allowedActions`, widok wersji tylko do odczytu, pobieranie.

## Przed

Wspólna lista: [WORKFLOW §3](../WORKFLOW.md#3-lista-przed-każdym-etapem). Dodatkowo:

- [ ] Backend z B3 działa; mock też (`docker compose --profile mock up -d api-mock`).

## Prompt (nowa sesja, tryb planowania)

```text
Implement stage F2 – Web playbook lists and views of APM.

Read first: AGENTS.md, implementation-stages.md (stage F2), frontend.md §1, §3, §5 and §7, api.md §5,
§7 and §8.

Scope: only ./web and only F2: routes /playbooks, /playbooks/:id, /versions/:id (read-only).
Work on the current branch feat/f2-web-playbooks (check with `git branch --show-current`; stop if it differs).
Use only the generated API client. Show actions only when they appear in allowedActions of the detail
resource. "New playbook" button visible for users with the Author role (from /me) and creating a
playbook via createPlaybook (name, description, target groups).

Deliver: list with search, status filter, sort, paging (server-side); playbook page with header,
latest approved version with download, version history, CreateDraft/Archive/Update actions from
allowedActions; version view with tasks, YAML (shared yaml-viewer), validation runs, review;
download using the filename from Content-Disposition. Component tests for the list query parameters
and for action visibility driven by allowedActions.

Verify against the mock (ng serve -c mock) and against the backend from B3 (ng serve), npm run lint,
npm test, npm run build. Report PASS/FAIL.

If documentation is contradictory, stop and describe the problem. Finish with the AGENTS.md §4.8 report.
```

## Dowód i follow-upy

Po implementacji: **G1** → (**G2**, aż wszystko PASS) → poniższe → **G6** → **G5** (prompty w [WORKFLOW §6](../WORKFLOW.md#6-prompty-ogólne), `<ID>` = `F2`).

```text
Search the feature code for any check of status or role that decides whether an action button is
shown. List each one; every action must come from allowedActions only.
```

## Po

Wspólna lista: [WORKFLOW §4](../WORKFLOW.md#4-lista-po-każdym-etapie). Dodatkowo:

- [ ] Stronicowanie, wyszukiwanie, filtr i sortowanie działają na mocku **i** na backendzie.
- [ ] Akcje na stronach pochodzą tylko z `allowedActions`.
- [ ] Pobrany plik ma właściwą nazwę.
- [ ] `reviewer` (bez Author) nie widzi „New playbook”.

## Weryfikacja ręczna (Ty)

Funkcje `Get-ApmToken`, `Show-Jwt`, `Invoke-Apm`: [WORKFLOW §7](../WORKFLOW.md#7-weryfikacja-ręczna-powershell).

Utwórz 3–4 playbooki (`Invoke-Apm author /api/v1/playbooks POST …` jak w B3), potem w
przeglądarce: szukaj po nazwie, zmień sortowanie i stronę (adres URL ma parametry), otwórz
playbook, pobierz YAML, otwórz wersję. Zaloguj `reviewer` – brak przycisku „New playbook”.

## Wynik (wypełnij przed scaleniem)

- **Sesje:** G9 (kontrola sprzeczności przed F2 → D-15, PR #27, tag `contract-v1.5`) · F2: 1 (plan z poprawkami, implementacja, sprawdzenie na mocku i na B3 przez API z tokenem Keycloak, analiza rozmiaru paczki, audyt warunków akcji, `/code-review`, `/security-review`, poprawki 1–7 z testami, dwie poprawki UI, G2), Opus 5.5
- **PR:** #28 (poprzedzony #27 – D-15, tag `contract-v1.5`)
- **Data scalenia:** 2026-12-03
- **Odstępstwa od planu / nowe decyzje (AD-…, D-…):** prompt dostosowany po D-15 (widok wersji bez historii przebiegów walidacji → F4, YAML z `downloadVersionYaml`, Approved dopiero po „Show YAML” = pobranie, pobranie jako `Blob`, nazwa pliku z `Content-Disposition` z zapasową `playbook-v<n>.yml`); poprawki planu: przełącznik „Show archived” (`includeArchived`) w URL i znacznik Archived, stan listy tylko w parametrach URL (wartości domyślne pominięte, niepoprawne → domyślne), limity z kontraktu w formularzach i filtrach, treść użytkownika tylko przez interpolację tekstu; po „Show YAML” przycisk Download zapisuje wczytaną kopię bez drugiego żądania (jedno działanie = jedno `version.downloaded`, zdanie w `frontend.md` §5); YAML pokazywany i auto-wczytywany tylko przy `Download` ∈ `allowedActions` (wynik audytu warunków akcji); `SKIP_NOT_FOUND_PAGE` w `error.interceptor.ts` (z testem) i parsowanie błędów z treścią `Blob` jako JSON (zachowany `traceId`); poprawki po `/code-review` 1–7: (1) ponowne to samo wyszukiwanie po resecie URL, (2) błąd ≠ 404 → komunikat i Retry zamiast wiecznego „Loading…”, (3) anulowanie żądań poprzedniego id, (4) kopia YAML ponownie używana tylko dla wersji wysłanych – Draft zawsze pobiera od nowa, (5) komunikat o nieudanym „Show YAML”, (6) stan zajętości pobierania osobno dla każdego wiersza, (7) strona poza zakresem → ostatnia strona z `replaceUrl: true`; testy: reset TestBed w `finally` (jeden błąd nie psuje kolejnych testów); poprawki UI: „Edit” → „Edit details” (F3 doda edycję wersji), czytelne etykiety stanu walidacji („Not run”); paczka startowa 581 → 659 kB – analiza metafile esbuild: brak kodu `features/`/`shared/` w `main`, wzrost wynika z umieszczania całych plików bibliotek w `main` (DatePipe +13,6, MatSelect +11,7, MatPaginator +31,7 kB); budżet bez zmian, notatka w `frontend.md` §2 i reguła raportowania rozmiaru przed/po dodaniu komponentu Material
- **Weryfikacja ręczna – co sprawdziłem i wynik:** wszystko PASS. Mock: lista, filtry w URL, strona playbooka, akcje, pobranie `install-nginx-v2.yml`, widok wersji, „New playbook” jako admin. B3 jako `author`: wyszukiwanie, status, „Show archived”, sortowanie, stronicowanie, strona poza zakresem, powtórne wyszukiwanie, „New playbook” z nazwą `Test {{ lookup('pipe','id') }};` pokazaną dosłownie, YAML z `!unsafe`, nazwa pobranego pliku, Edit, Archive, Retry przy zatrzymanym `api`, strona Not found dla playbooka i wersji, `reviewer` bez akcji. Wcześniej przez API (token z `apm-dev-cli`): stronicowanie, wyszukiwanie, filtry, sortowanie, `Content-Disposition` i `X-Content-Sha256` zgodny z SHA-256 treści
- **Otwarte sprawy (→ `PROGRESS.md`):** zamknięte #23 (`SKIP_NOT_FOUND_PAGE`); nowe #30 (budżet paczki startowej do ponownej oceny na starcie F3a – zmiana budżetu z nowym AD albo lżejsze komponenty), #31 (`prettier --check .` nie przechodzi dla 4 plików konfiguracyjnych `./web`, CI bez sprawdzenia prettier, B6)
