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

- **Sesje:** 
- **PR:** #
- **Data scalenia:** 
- **Odstępstwa od planu / nowe decyzje (AD-…, D-…):** 
- **Weryfikacja ręczna – co sprawdziłem i wynik:** 
- **Otwarte sprawy (→ `PROGRESS.md`):**
