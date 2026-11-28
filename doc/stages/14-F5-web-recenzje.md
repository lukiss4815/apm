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

- **Sesje:** 
- **PR:** #
- **Data scalenia:** 
- **Odstępstwa od planu / nowe decyzje (AD-…, D-…):** 
- **Weryfikacja ręczna – co sprawdziłem i wynik:** 
- **Otwarte sprawy (→ `PROGRESS.md`):**
