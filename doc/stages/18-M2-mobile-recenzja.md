# M2 – Mobile: szczegóły wersji i decyzja

← [M1](17-M1-mobile-kolejka.md) · [PROGRESS](../PROGRESS.md) · [WORKFLOW](../WORKFLOW.md) · [F7](19-F7-pwa.md) →

| Wymaga | Gałąź | Wysiłek | Przegląd |
|---|---|---|---|
| M1 | `feat/m2-mobile-review` | medium | `/code-review` |

Kryteria akceptacji: `agent-docs/implementation-stages.md` → etap **M2**.

## Co robi

Ekran wersji (zadania, YAML, walidacja) i ekran decyzji (zatwierdź / odrzuć z komentarzem).

## Przed

Wspólna lista: [WORKFLOW §3](../WORKFLOW.md#3-lista-przed-każdym-etapem). Dodatkowo:

- [ ] Emulator + `adb reverse` jak w M1; w kolejce dwie wersje.

## Prompt (nowa sesja, tryb planowania)

```text
Implement stage M2 – Mobile version details and decision of APM.

Read first: AGENTS.md, implementation-stages.md (stage M2), mobile.md §1 and §3, workflow.md §2 and §4.

Scope: only ./mobile and only M2. Work on the current branch feat/m2-mobile-review (check with `git branch --show-current`; stop if it differs).
Screens Version (playbook name, version, author, target groups, task
summary name + module, YAML read-only monospace scrollable, validation summary) and Decision
(Approve, or Reject with a required non-blank comment). Approve/Reject only when Review is in
allowedActions. After a decision reload the pending list. 409 version_not_in_review → "Someone else
already reviewed this version".

Verify on the emulator: a decision made on the phone appears in the web app and in the audit log.
Report PASS/FAIL. Stop on contradictions.

If documentation is contradictory, stop and describe the problem. Finish with the AGENTS.md §4.8 report.
```

## Dowód i follow-upy

Po implementacji: **G1** → (**G2**, aż wszystko PASS) → poniższe → **G6** → **G5** (prompty w [WORKFLOW §6](../WORKFLOW.md#6-prompty-ogólne), `<ID>` = `M2`).

Brak dodatkowych follow-upów dla tego etapu.

## Po

Wspólna lista: [WORKFLOW §4](../WORKFLOW.md#4-lista-po-każdym-etapie). Dodatkowo:

- [ ] Zatwierdzenie i odrzucenie (z komentarzem) działają na telefonie.
- [ ] Decyzja widoczna w web i w dzienniku audytu.
- [ ] Przyciski tylko z `allowedActions`.

## Weryfikacja ręczna (Ty)

Funkcje `Get-ApmToken`, `Show-Jwt`, `Invoke-Apm`: [WORKFLOW §7](../WORKFLOW.md#7-weryfikacja-ręczna-powershell).

Na emulatorze (`reviewer`): zatwierdź jedną wersję, odrzuć drugą z komentarzem. W web
(`admin` → `/admin/audit`) widać `version.approved` / `version.rejected`.

## Wynik (wypełnij przed scaleniem)

- **Sesje:** 
- **PR:** #
- **Data scalenia:** 
- **Odstępstwa od planu / nowe decyzje (AD-…, D-…):** 
- **Weryfikacja ręczna – co sprawdziłem i wynik:** 
- **Otwarte sprawy (→ `PROGRESS.md`):**
