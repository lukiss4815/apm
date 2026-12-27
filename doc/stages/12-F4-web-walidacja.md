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

- **Sesje:** 1 sesja agenta (2026-12-26): plan (jedna poprawka i jedna zmiana autora), implementacja, `/code-review`,
  dwie poprawki.
- **PR:** #55
- **Data scalenia:** 2026-12-27
- **Odstępstwa od planu / nowe decyzje (AD-…, D-…):** bez nowych wierszy AD/D, bez nowych zależności, kontrakt bez zmian.
  - Reguły, których dokumenty nie podawały, zatwierdzone w planie i dopisane do frontend.md §5–§8:
    walidacja i wysłanie nie mają `rowVersion`, więc edytor sam porównuje szkic przez `getVersion` – po każdej
    walidacji i po potwierdzeniu, tuż przed wysłaniem; obcego `rowVersion` nigdy nie przejmuje; Passed bez `Submit`
    pokazuje powód (zarchiwizowane grupy z nazwy, brak zadań); nieznany wynik wysłania to nigdy „nie wysłano”,
    tylko „Check status”; po wysłaniu otwiera się `/versions/:id`, Wstecz nie wraca do edytora.
  - `/code-review` na poziomie *high* zamiast *medium* (decyzja autora: wysłania nie da się cofnąć).
  - `tsconfig.app.json` pomija katalogi `testing/` – pomocnicze pliki testów nie należą do buildu aplikacji.
  - Tymczasowa grupa nazywa się `f4_check_…`, nie `f4-check-…`: kontrakt nie dopuszcza myślnika.
  - Zmienione istniejące testy: „Validate and Submit wait for F4” zastąpiony ostrzejszym (zapowiedziane w planie);
    pomocnicze funkcje `version-page.spec.ts` odpowiadają na historię przebiegów (zapowiedziane); pomocnicze funkcje
    `editor-page.spec.ts` i `editor-save.spec.ts` pomijają anulowane żądania podglądu (niezapowiedziane: na
    obciążonej maszynie test padał na `Cannot flush a cancelled request`). Asercje bez zmian.
  - Dwie uwagi z `/code-review` (obie *important*), poprawione, każda z testem, który bez poprawki nie przechodzi:
    1. Grupa dodana i zarchiwizowana przy otwartym edytorze znikała z listy, choć strona kazała ją usunąć.
    2. „Reload latest” i sprawdzenie po nieznanym wyniku wysłania nie pytały o wpisany tekst, którego nie da się
       wysłać (np. `abc` w pustym polu liczbowym), i kasowały go.
- **Sprawdzenia agenta:** lint, 732 testy i build – PASS; initial 661,66 kB (bez zmian), w `main` brak kodu z
  `features/` i `shared/`; 70 mutacji kodu, każda wykryta przez test; headless Chrome na backendzie z prawdziwym
  tooling 56/56.
  - Prawdziwe odpowiedzi: `no-changed-when` przy zadaniu, Passed, wysłanie, Wstecz; druga karta; zmiana nazwy;
    409 `validation_required` przy wstrzymanym wysłaniu; zarchiwizowana grupa; szkic bez zadań; zgubiona odpowiedź
    wysłania; 429; 503 przy zatrzymanym tooling (potem uruchomiony, *healthy*).
  - Odpowiedzi symulowane: walidacja 400, 404, 409, 500; wysłanie 400, 403, 409 `version_not_draft`, 500; problem
    z polem pod *Advanced options* (prawdziwe problemy z tych prób miały `field: null`). Tylko w testach: 401 i 429
    przy wysłaniu.
- **Weryfikacja ręczna – co sprawdziłem i wynik:** na backendzie, autor, 2026-12-27, wszystkie kroki PASS:
  - wyłączone przyciski z powodem; `no-changed-when` przy zadaniu i klik w problem; Outdated po zapisie;
  - Passed i Submit; zatrzymany tooling; dialog potwierdzenia; In review z historią przebiegów; Wstecz.
- **Otwarte sprawy (→ `PROGRESS.md`):** nowe #36, #37 i #38.
