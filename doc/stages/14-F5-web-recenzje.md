# F5 – Web: recenzje

← [B5](13-B5-recenzja-audyt.md) · [PROGRESS](../PROGRESS.md) · [WORKFLOW](../WORKFLOW.md) · [F6](15-F6-web-admin.md) →

| Wymaga | Gałąź | Wysiłek | Przegląd |
|---|---|---|---|
| F4, B5 | `feat/f5-web-reviews` | medium | `/code-review` |

Kryteria akceptacji: `agent-docs/implementation-stages.md` → etap **F5**.

## Co robi

Kolejka recenzji i strona recenzji (YAML, zadania, walidacja, decyzja).

## Przed

Wspólna lista: [WORKFLOW §3](../WORKFLOW.md#3-lista-przed-każdym-etapem). Dodatkowo:

- [ ] Backend z B5 działa; w kolejce jest co najmniej jedna wersja `author` i jedna `lead`.

## Prompt (nowa sesja, tryb planowania)

```text
Implement stage F5 – Web reviews of APM.

Read first: AGENTS.md, implementation-stages.md (stage F5), frontend.md §5 and §7, workflow.md §2 and §4.

Scope: only ./web. Work on the current branch feat/f5-web-reviews (check with `git branch --show-current`; stop if it differs).
Routes /reviews (pending list, oldest first) and /reviews/:versionId (YAML, tasks,
validation runs, decision form; comment required for reject). Approve/Reject shown only when Review is
in allowedActions – never hide or show it by own logic. After a decision reload the queue.
409 version_not_in_review → "Someone else already reviewed this version", reload.

Verify against the B5 backend with users author, reviewer and lead: lead does not see the review form
on their own version; approve and reject work; lint, test, build pass. Report PASS/FAIL.
Stop on contradictions.

If documentation is contradictory, stop and describe the problem. Finish with the AGENTS.md §4.8 report.
```

## Dowód i follow-upy

Po implementacji: **G1** → (**G2**, aż wszystko PASS) → poniższe → **G6** → **G5** (prompty w [WORKFLOW §6](../WORKFLOW.md#6-prompty-ogólne), `<ID>` = `F5`).

Brak dodatkowych follow-upów dla tego etapu.

## Po

Wspólna lista: [WORKFLOW §4](../WORKFLOW.md#4-lista-po-każdym-etapie). Dodatkowo:

- [ ] `lead` nie widzi formularza na własnej wersji; może zatwierdzić wersję `author`.
- [ ] Odrzucenie wymaga komentarza; kolejka odświeża się po decyzji.
- [ ] Dwie karty: decyzja w drugiej → komunikat „Someone else already reviewed this version”.

## Weryfikacja ręczna (Ty)

Funkcje `Get-ApmToken`, `Show-Jwt`, `Invoke-Apm`: [WORKFLOW §7](../WORKFLOW.md#7-weryfikacja-ręczna-powershell).

Zaloguj `lead` → `/reviews` → wersja `author` → Approve. Własna wersja `lead` – brak formularza.
`reviewer` → Reject bez komentarza (zablokowane) → z komentarzem (OK).

## Wynik (wypełnij przed scaleniem)

- **Sesje:** 1 sesja agenta (2026-12-27): plan (jedna poprawka autora), implementacja, `/code-review`, trzy poprawki.
- **PR:** #57
- **Data scalenia:** 2026-12-28
- **Odstępstwa od planu / nowe decyzje (AD-…, D-…):** bez nowych wierszy AD/D, bez nowych zależności, bez zmian w
  `agent-docs/reference/` i `backend/`.
  - Reguły, których dokumenty nie podawały, zatwierdzone w planie i dopisane do frontend.md §1, §5, §7, §8:
    YAML wersji, która stała się Approved, dopiero po „Show YAML”; nieznany wynik decyzji to nigdy „nie zapisano”,
    tylko ponowny odczyt wersji; reguły komentarza jak w backendzie; komentarz zostaje po każdym błędzie;
    `/reviews` bez roli Reviewer wyjaśnia 403; link „Review” na `/versions/:id`.
  - Po decyzji otwiera się `/reviews` (świeżo wczytane), nie zostaje strona wersji (decyzja autora).
  - `/code-review` na poziomie *high* zamiast *medium* (decyzja autora: decyzji nie da się cofnąć).
  - Podwójne kliknięcie Approve zatwierdzało też dialog, jeśli jego przycisk był pod kursorem (sprawdzone w Chrome).
    Dialog decyzji ignoruje teraz kliknięcia przez pierwsze 500 ms.
  - #37 zamknięte w osobnym commicie (strażnik wyjścia z edytora).
  - Trzy uwagi z `/code-review` (wszystkie *important*), poprawione z testami:
    1. Wolne Approve zapisane przed późniejszym Reject było pokazywane jak sukces, a komentarz odrzucenia ginął.
    2. Wyjście ze strony podczas ponownego odczytu ukrywało wynik decyzji.
    3. „Load YAML” działało, gdy wynik decyzji był nieznany, i mogło zapisać pobranie bez ostrzeżenia.
- **Sprawdzenia agenta:** lint, 822 testy (przed etapem 732) i build – PASS; `version-page.spec.ts` bez zmian;
  initial 661,66 → 663,51 kB (+1,85 kB), w `main` brak kodu z `features/` i `shared/`; 30 mutacji kodu, każda
  wykryta przez test (jedna dopiero po zaostrzeniu testu).
  - Headless Chrome na backendzie B5 (`author`, `reviewer`, `lead`): 41/41 – role i kolejka, własna wersja bez
    formularza, odrzucenie bez komentarza i z komentarzem, dwie karty, zgubiona odpowiedź, wolne Approve, podwójne
    kliknięcie, #37; audyt: brak `version.downloaded` do „Show YAML”, potem dokładnie jedno.
  - Tylko w testach: 400, 401, 403, 404, 413 i 5xx przy decyzji.
  - Playbooki `F5 check …` są zarchiwizowane. Do testu ręcznego czekają (InReview): `F5 check manual approve`
    i `F5 check manual reject` (autor `author`) oraz `F5 check manual own` (autor `lead`).
- **Weryfikacja ręczna – co sprawdziłem i wynik:** na działającym stosie, autor, 2026-12-27 i 2026-12-28, PASS:
  - odrzucenie bez komentarza zablokowane; odrzucenie z komentarzem przez `reviewer`;
  - własna wersja `lead` bez formularza, z wyjaśnieniem;
  - zatwierdzenie wersji `author` przez `lead` (audyt: dokładnie jedno `version.approved`);
  - recenzja własnej wersji przez `lead` przez API → 403 `self_review_forbidden`.
  - Komunikat w drugiej karcie sprawdził agent w Chrome; nie potwierdzony ręcznie.
- **Otwarte sprawy (→ `PROGRESS.md`):**
