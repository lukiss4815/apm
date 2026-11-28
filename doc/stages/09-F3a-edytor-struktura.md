# F3a – Edytor szkicu: struktura

← [B4](08-B4-walidacja.md) · [PROGRESS](../PROGRESS.md) · [WORKFLOW](../WORKFLOW.md) · [F3b](10-F3b-edytor-formularze.md) →

| Wymaga | Gałąź | Wysiłek | Przegląd |
|---|---|---|---|
| F2 | `feat/f3a-editor-structure` | high | `/code-review` |

Kryteria akceptacji: `agent-docs/implementation-stages.md` → etap **F3**.

## Co robi

Pierwsza z trzech części największego etapu frontendu: układ edytora, lista zadań z drag & drop i
przyciskami, dodawanie/usuwanie zadań, stan w typowanych Reactive Forms, ochrona przed utratą zmian.
Bez dynamicznych formularzy (F3b) i bez zapisu (F3c).

## Przed

Wspólna lista: [WORKFLOW §3](../WORKFLOW.md#3-lista-przed-każdym-etapem). Dodatkowo:

- [ ] Uruchomiony **G9** dla F3 (dotyczy F3a–F3c).

## Prompt (nowa sesja, tryb planowania)

```text
Implement part F3a of stage F3 (Draft editor) of APM.

Read first: AGENTS.md, implementation-stages.md (stage F3), frontend.md §1, §5 and §6,
ansible-integration.md §4.1, api.md §4.

Scope: only ./web. Work on the current branch feat/f3a-editor-structure (check with `git branch --show-current`; stop if it differs).
Route /versions/:id/edit with the layout from frontend.md §6: top bar (target group selector, become,
gather_facts, Save, Validate, Submit, Discard as placeholders driven by allowedActions), left task list
with CDK drag & drop plus move up/down buttons (keyboard accessible), add task (module picker with
search over the enabled catalog, task name), remove task, centre panel placeholder for the task form,
right panel placeholder for the preview. Typed Reactive Forms holding the whole editor state.
CanDeactivate guard for unsaved changes. No dynamic module form yet (F3b), no save yet (F3c).
Unit tests for reordering and the dirty-state guard.

Verify with the mock and the backend: open a Draft, reorder, add and remove tasks; lint, test,
build pass. Report PASS/FAIL. Stop on contradictions.

If documentation is contradictory, stop and describe the problem. Finish with the AGENTS.md §4.8 report.
```

## Dowód i follow-upy

Po implementacji: **G1** → (**G2**, aż wszystko PASS) → poniższe → **G6** → **G5** (prompty w [WORKFLOW §6](../WORKFLOW.md#6-prompty-ogólne), `<ID>` = `F3a`).

Brak dodatkowych follow-upów dla tego etapu.

## Po

Wspólna lista: [WORKFLOW §4](../WORKFLOW.md#4-lista-po-każdym-etapie). Dodatkowo:

- [ ] Otwieram szkic, dodaję/usuwam/zmieniam kolejność zadań myszą **i** klawiaturą (przyciski).
- [ ] Wyjście z niezapisanymi zmianami pyta o potwierdzenie.
- [ ] Wybór modułu pokazuje tylko włączone moduły.

## Weryfikacja ręczna (Ty)

Funkcje `Get-ApmToken`, `Show-Jwt`, `Invoke-Apm`: [WORKFLOW §7](../WORKFLOW.md#7-weryfikacja-ręczna-powershell).

Utwórz szkic (`Invoke-Apm author /api/v1/playbooks POST …`), otwórz `/versions/<id>/edit`,
dodaj 3 zadania, przeciągnij, użyj przycisków góra/dół (Tab + Enter), spróbuj wyjść – dialog.

## Wynik (wypełnij przed scaleniem)

- **Sesje:** 
- **PR:** #
- **Data scalenia:** 
- **Odstępstwa od planu / nowe decyzje (AD-…, D-…):** 
- **Weryfikacja ręczna – co sprawdziłem i wynik:** 
- **Otwarte sprawy (→ `PROGRESS.md`):**
