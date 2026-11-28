# F3c – Edytor szkicu: podgląd, zapis, błędy

← [F3b](10-F3b-edytor-formularze.md) · [PROGRESS](../PROGRESS.md) · [WORKFLOW](../WORKFLOW.md) · [F4](12-F4-web-walidacja.md) →

| Wymaga | Gałąź | Wysiłek | Przegląd |
|---|---|---|---|
| F3b, B3 | `feat/f3c-editor-save` | high | `/code-review` |

Kryteria akceptacji: `agent-docs/implementation-stages.md` → etap **F3**.

## Co robi

Podgląd YAML na żywo, zapis z `rowVersion`, błędy serwera przy właściwych polach, dialog
konfliktu, odrzucenie szkicu.

## Przed

Wspólna lista: [WORKFLOW §3](../WORKFLOW.md#3-lista-przed-każdym-etapem). Dodatkowo:

- [ ] Backend z B3 działa.

## Prompt (nowa sesja, tryb planowania)

```text
Implement part F3c of stage F3 (Draft editor) of APM: preview, save, error mapping, conflict dialog.

Read first: AGENTS.md, frontend.md §6 and §7, api.md §3, §4 and §6.

Scope: only ./web, inside the existing editor (F3a and F3b are merged).
Work on the current branch feat/f3c-editor-save (check with `git branch --show-current`; stop if it differs).
- Live preview: on every change, 300 ms debounce, switchMap to previewVersionYaml, show YAML in the
  shared viewer with a copy button, show returned `errors` inline. Handle 429 on preview quietly
  (keep the last preview, retry after Retry-After).
- Save: send the full state with rowVersion via updateDraft. Map 400 error keys to controls
  (tasks[i].params.x → task i, control x; tasks[i].condition; targetGroupIds; tasks) and show a summary.
- 409 concurrency_conflict → dialog: reload latest (local changes lost) or keep editing.
- Discard via deleteDraft when allowed.
Tests: error-key mapper (frontend.md §8). Verify against the B3 backend: a save with a wrong param
shows the error on that field; two browser tabs produce the conflict dialog. Lint, test, build pass.
Report PASS/FAIL. Stop on contradictions.

If documentation is contradictory, stop and describe the problem. Finish with the AGENTS.md §4.8 report.
```

## Dowód i follow-upy

Po implementacji: **G1** → (**G2**, aż wszystko PASS) → poniższe → **G6** → **G5** (prompty w [WORKFLOW §6](../WORKFLOW.md#6-prompty-ogólne), `<ID>` = `F3c`).

Brak dodatkowych follow-upów dla tego etapu.

## Po

Wspólna lista: [WORKFLOW §4](../WORKFLOW.md#4-lista-po-każdym-etapie). Dodatkowo:

- [ ] Podgląd odświeża się ~300 ms po wpisaniu; starsze żądania anulowane (DevTools → *canceled*).
- [ ] Zły parametr → błąd przy tym konkretnym polu po zapisie.
- [ ] Dwie karty edytujące ten sam szkic → dialog konfliktu przy drugim zapisie.
- [ ] Odrzucenie szkicu działa tylko, gdy `Delete` jest w `allowedActions`.
- [ ] Spełnione całe kryterium F3 z `implementation-stages.md` §4.

## Weryfikacja ręczna (Ty)

Funkcje `Get-ApmToken`, `Show-Jwt`, `Invoke-Apm`: [WORKFLOW §7](../WORKFLOW.md#7-weryfikacja-ręczna-powershell).

Dwie karty z tym samym `/versions/<id>/edit`: zapisz w pierwszej, potem w drugiej → dialog.
Wpisz w `file.mode` coś niepoprawnego (albo usuń wymagany parametr) → zapisz → błąd przy polu.
DevTools → *Network*: szybkie pisanie daje anulowane żądania `preview`.

## Wynik (wypełnij przed scaleniem)

- **Sesje:** 
- **PR:** #
- **Data scalenia:** 
- **Odstępstwa od planu / nowe decyzje (AD-…, D-…):** 
- **Weryfikacja ręczna – co sprawdziłem i wynik:** 
- **Otwarte sprawy (→ `PROGRESS.md`):**
