# F4 – Web: panel walidacji i wysłanie

← [F3c](11-F3c-edytor-zapis.md) · [PROGRESS](../PROGRESS.md) · [WORKFLOW](../WORKFLOW.md) · [B5](13-B5-recenzja-audyt.md) →

| Wymaga | Gałąź | Wysiłek | Przegląd |
|---|---|---|---|
| F3c, B4 | `feat/f4-web-validation` | medium | `/code-review` |

Kryteria akceptacji: `agent-docs/implementation-stages.md` → etap **F4**.

## Co robi

Przycisk Validate, panel wyników (oba przebiegi, błędy vs ostrzeżenia), klik w problem zaznacza
zadanie i pole, odznaka `ValidationState`, wysłanie do recenzji z potwierdzeniem.

## Przed

Wspólna lista: [WORKFLOW §3](../WORKFLOW.md#3-lista-przed-każdym-etapem). Dodatkowo:

- [ ] Backend z B4 działa; tooling *healthy*.

## Prompt (nowa sesja, tryb planowania)

```text
Implement stage F4 – Validation panel and submit of APM.

Read first: AGENTS.md, implementation-stages.md (stage F4), frontend.md §6 and §7,
ansible-integration.md §6.4–6.5, api.md §4 and §5.

Scope: only ./web. Work on the current branch feat/f4-web-validation (check with `git branch --show-current`; stop if it differs).
In the editor: Validate button (disabled while there are unsaved changes) calling validateVersion;
panel showing both runs, issues grouped by taskPosition (1-based – note error keys are 0-based),
errors vs warnings, click on an issue selects the task and field; ValidationState badge
(NotRun / Passed / Failed / Outdated). Submit shown only when Submit is in allowedActions, with a
confirm dialog that says the version becomes immutable. Handle 429 (Retry-After) and 503 messages.
Unit test for the 1-based/0-based mapping.

Verify against the B4 backend: a command task without changedWhen shows no-changed-when on that task;
after fixing, Passed enables Submit; lint, test, build pass. Report PASS/FAIL. Stop on contradictions.

If documentation is contradictory, stop and describe the problem. Finish with the AGENTS.md §4.8 report.
```

## Dowód i follow-upy

Po implementacji: **G1** → (**G2**, aż wszystko PASS) → poniższe → **G6** → **G5** (prompty w [WORKFLOW §6](../WORKFLOW.md#6-prompty-ogólne), `<ID>` = `F4`).

Brak dodatkowych follow-upów dla tego etapu.

## Po

Wspólna lista: [WORKFLOW §4](../WORKFLOW.md#4-lista-po-każdym-etapie). Dodatkowo:

- [ ] Validate wyłączony przy niezapisanych zmianach.
- [ ] Klik w problem zaznacza właściwe zadanie i pole (1-based `taskPosition` vs 0-based klucze).
- [ ] Submit tylko z `allowedActions`; dialog wspomina o niezmienności.
- [ ] Zatrzymany tooling → czytelny komunikat 503, bez zawieszenia UI.

## Weryfikacja ręczna (Ty)

Funkcje `Get-ApmToken`, `Show-Jwt`, `Invoke-Apm`: [WORKFLOW §7](../WORKFLOW.md#7-weryfikacja-ręczna-powershell).

Zadanie `command` bez `changedWhen` → Validate → problem przy zadaniu → klik → zaznaczone
zadanie. Popraw → zapisz → Validate → Passed → Submit → potwierdź. `docker compose stop
ansible-tooling` → Validate → komunikat → `docker compose start ansible-tooling`.

## Wynik (wypełnij przed scaleniem)

- **Sesje:** 
- **PR:** #
- **Data scalenia:** 
- **Odstępstwa od planu / nowe decyzje (AD-…, D-…):** 
- **Weryfikacja ręczna – co sprawdziłem i wynik:** 
- **Otwarte sprawy (→ `PROGRESS.md`):**
