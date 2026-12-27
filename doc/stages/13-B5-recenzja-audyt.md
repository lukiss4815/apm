# B5 – Recenzja, kolejka, audyt, test E2E

← [F4](12-F4-web-walidacja.md) · [PROGRESS](../PROGRESS.md) · [WORKFLOW](../WORKFLOW.md) · [F5](14-F5-web-recenzje.md) →

| Wymaga | Gałąź | Wysiłek | Przegląd |
|---|---|---|---|
| B4 | `feat/b5-review-audit` | high | `/code-review` + `/security-review` |

Kryteria akceptacji: `agent-docs/implementation-stages.md` → etap **B5**.

## Co robi

Zatwierdzanie/odrzucanie, kolejka recenzenta, dziennik audytu z regułami dostępu, komplet
`allowedActions` i cały scenariusz workflow jako jeden test integracyjny. 3 operacje API.

## Przed

Wspólna lista: [WORKFLOW §3](../WORKFLOW.md#3-lista-przed-każdym-etapem). Dodatkowo:

- [ ] Środowisko *healthy*.

## Prompt (nowa sesja, tryb planowania)

```text
Implement stage B5 – Review, pending list, audit and end-to-end of APM.

Read first: AGENTS.md, agent-docs/implementation-stages.md (stage B5), and: workflow.md (all),
api.md §3–7, database.md §6 (review insert rule), reference/openapi.yaml (reviews and audit paths).

Scope: only B5. Operations: createReview, listPendingReviews, listAuditEvents. Complete allowedActions
with Review (the other actions exist since B3/B4) and check all of them for all resources.
Work on the current branch feat/b5-review-audit (check with `git branch --show-current`; stop if it differs).

Pay special attention to:
- Reviewer role required and reviewer ≠ version author – also for Admin (403 self_review_forbidden).
  Reject needs a non-blank comment (400). Second review → 409 version_not_in_review.
- Insert only the Review row and save; the database trigger sets the status; then reload the version
  (database.md §6). Do not update the tracked version in the same save.
- Location of the created review points to the reviewed version.
- Pending reviews: InReview, oldest first, the caller's own versions excluded.
- Audit endpoint: Admin sees everything with all filters; others must pass playbookId (403 otherwise);
  paged, newest first, ties by id.
- Every operation writes exactly the audit events listed for it in workflow.md §2 and §7.

Work like this: plan first, implement, then write the workflow.md §8 scenario as ONE integration test
using the five test users, and verify every B5 acceptance criterion. Report PASS/FAIL per criterion
with command and output.
If documentation is contradictory or a criterion cannot be met, stop and describe the problem.
Finish with the AGENTS.md §4.8 report.
```

## Dowód i follow-upy

Po implementacji: **G1** → (**G2**, aż wszystko PASS) → poniższe → **G6** → **G5** (prompty w [WORKFLOW §6](../WORKFLOW.md#6-prompty-ogólne), `<ID>` = `B5`).

```text
Make a table of every operation of the API (27) and the audit events it writes, and show the test that
asserts each one.
```

## Po

Wspólna lista: [WORKFLOW §4](../WORKFLOW.md#4-lista-po-każdym-etapie). Dodatkowo:

- [ ] Scenariusz `workflow.md` §8 przechodzi jako jeden test integracyjny z 5 użytkownikami.
- [ ] Recenzja własnej wersji → 403 `self_review_forbidden`, także dla `admin`.
- [ ] Odrzucenie bez komentarza → 400; druga recenzja → 409 `version_not_in_review`.
- [ ] Tabela 27 operacji i ich zdarzeń audytu, każde pokryte testem.
- [ ] Nie-Admin `/audit-events` bez `playbookId` → 403.
- [ ] Sam przeszedłem scenariusz §8 ręcznie (API albo web).
- [ ] `/security-review` zrobiony.

## Weryfikacja ręczna (Ty)

Funkcje `Get-ApmToken`, `Show-Jwt`, `Invoke-Apm`: [WORKFLOW §7](../WORKFLOW.md#7-weryfikacja-ręczna-powershell).

Przygotuj wersję `InReview` jak w B4 (autor `author`), zapamiętaj `$vid`, potem:
```powershell
Invoke-Apm reviewer /api/v1/reviews/pending | Select-Object versionId, playbookName, submittedAt   # jest $vid
Invoke-Apm author   "/api/v1/versions/$vid/reviews" POST @{ decision = 'Approved' }           # 403
Invoke-Apm reviewer "/api/v1/versions/$vid/reviews" POST @{ decision = 'Rejected' }           # 400 – brak komentarza
Invoke-Apm reviewer "/api/v1/versions/$vid/reviews" POST @{ decision = 'Rejected'; comment = 'Missing handler' }
Invoke-Apm lead     "/api/v1/versions/$vid/reviews" POST @{ decision = 'Approved' }           # 409 version_not_in_review
Invoke-Apm author   "/api/v1/audit-events"                                                     # 403
(Invoke-Apm author  "/api/v1/audit-events?playbookId=$($pb.id)").items | Select-Object action, occurredAt
```
Self-review admina: `admin` tworzy playbook, waliduje, wysyła, próbuje zatwierdzić → 403.

## Wynik (wypełnij przed scaleniem)

- **Sesje:** 
- **PR:** #56
- **Data scalenia:** 2026-12-27
- **Odstępstwa od planu / nowe decyzje (AD-…, D-…):** bez nowych AD i D, bez zmian w `agent-docs/reference/`,
  migracjach, logowaniu i zależnościach. G9 przed startem: 12 uwag, dokumenty poprawione w tej gałęzi:
  - workflow.md §8: `author` nie ma roli Reviewer, więc dostaje `forbidden`; `self_review_forbidden` sprawdzają
    `lead` i `admin`; pięciu użytkowników; walidacja przed wysłaniem v3; archiwizuje właściciel;
  - api.md §3, §4, §7: kolejność błędów recenzji, reguły komentarza, filtry audytu (`from` włącznie, `to`
    wyłącznie, `from` > `to` → 400, nieznany `playbookId` → pusta strona);
  - kryteria B5 w implementation-stages.md i pole `occurredAt` w weryfikacji ręcznej powyżej.
- **Sprawdzenia agenta:** build 0 ostrzeżeń; testy 1721 (0 błędów, 39 pominiętych; przed etapem 1442); model EF
  bez zmian wymagających migracji.
  - Działający stos, prawdziwe tokeny Keycloak i prawdziwy tooling: 55/55 – cały §8, kolejność błędów, trzy razy
    po trzy recenzje naraz (201 + 409 + 409, jedno zdarzenie), filtry audytu. Playbooki `B5 check …` są
    zarchiwizowane.
  - 32 mutacje kodu: 31 wykrytych przez testy; jedna przeżyła i wskazała zbędne obcinanie czasu w `createReview`
    (usunięte). Przy okazji poprawiony test zależny od kolejności (wspólny zegar).
  - `/code-review` (high) i `/security-review`: bez uwag.
- **Weryfikacja ręczna – co sprawdziłem i wynik:** na działającym stosie, autor (wpis poprawiony w F5):
  - 2026-12-27, PASS: kolejka recenzji; recenzja przez `author` → 403; odrzucenie bez komentarza → 400;
    odrzucenie → 201; druga recenzja → 409; audyt bez `playbookId` → 403;
  - pozostałe kroki zrobione ręcznie razem z testem F5 (2026-12-27 i 2026-12-28), PASS: nowy szkic v2 playbooka
    `F4 test`; zatwierdzenie przez `lead`; audyt z `playbookId`; recenzja własnej wersji przez `lead` → 403.
  - Recenzję własnej wersji przez `admin` sprawdził agent.
- **Otwarte sprawy (→ `PROGRESS.md`):** nowe #39 (daty z `+00:00` zamiast `Z`). Znane ograniczenie bez zmian:
  gałąź roli w `trg_reviews_check` daje 500 (api.md §6.2) – możliwa tylko przy równoległych żądaniach tego samego
  użytkownika z tokenami o różnych rolach.
