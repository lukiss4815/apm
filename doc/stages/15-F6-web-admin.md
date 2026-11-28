# F6 – Web: administracja

← [F5](14-F5-web-recenzje.md) · [PROGRESS](../PROGRESS.md) · [WORKFLOW](../WORKFLOW.md) · [B6](16-B6-utwardzenie-ci.md) →

| Wymaga | Gałąź | Wysiłek | Przegląd |
|---|---|---|---|
| F5 | `feat/f6-web-admin` | medium | `/code-review` |

Kryteria akceptacji: `agent-docs/implementation-stages.md` → etap **F6**.

## Co robi

Grupy hostów, katalog modułów (włącz/wyłącz, import), dziennik audytu – tylko dla Admina.

## Przed

Wspólna lista: [WORKFLOW §3](../WORKFLOW.md#3-lista-przed-każdym-etapem). Dodatkowo:

- [ ] Backend z B5 działa.

## Prompt (nowa sesja, tryb planowania)

```text
Implement stage F6 – Web admin of APM.

Read first: AGENTS.md, implementation-stages.md (stage F6), frontend.md §5 and §7, workflow.md §4,
§5 and §7, api.md §5 and §7.

Scope: only ./web. Work on the current branch feat/f6-web-admin (check with `git branch --show-current`; stop if it differs).
Routes /admin/host-groups (list incl. archived, create, edit description, archive;
name immutable), /admin/modules (catalog incl. disabled, enable/disable, Import modules with result
and 409/503 messages), /admin/audit (paged audit log with filters playbookId, versionId, actorId,
action, from, to). Admin-only routes guarded; actions follow allowedActions.

Verify against the backend as admin and as author (author is redirected away); lint, test, build pass.
Report PASS/FAIL. Stop on contradictions.

If documentation is contradictory, stop and describe the problem. Finish with the AGENTS.md §4.8 report.
```

## Dowód i follow-upy

Po implementacji: **G1** → (**G2**, aż wszystko PASS) → poniższe → **G6** → **G5** (prompty w [WORKFLOW §6](../WORKFLOW.md#6-prompty-ogólne), `<ID>` = `F6`).

Brak dodatkowych follow-upów dla tego etapu.

## Po

Wspólna lista: [WORKFLOW §4](../WORKFLOW.md#4-lista-po-każdym-etapie). Dodatkowo:

- [ ] `author` nie otworzy `/admin/*` (przekierowanie), nawet wpisując adres ręcznie.
- [ ] Nazwy grupy nie da się edytować; archiwizacja działa; import pokazuje wynik i komunikaty 409/503.
- [ ] Filtry i stronicowanie audytu działają.

## Weryfikacja ręczna (Ty)

Funkcje `Get-ApmToken`, `Show-Jwt`, `Invoke-Apm`: [WORKFLOW §7](../WORKFLOW.md#7-weryfikacja-ręczna-powershell).

`admin`: utwórz grupę `backup`, zmień opis, zarchiwizuj; wyłącz `ansible.builtin.debug`, uruchom
import (wynik 21), sprawdź, że `debug` dalej wyłączony; włącz go z powrotem. Audyt: filtr po akcji
i dacie. `author`: wpisz `http://localhost:4200/admin/audit` → przekierowanie.

## Wynik (wypełnij przed scaleniem)

- **Sesje:** 
- **PR:** #
- **Data scalenia:** 
- **Odstępstwa od planu / nowe decyzje (AD-…, D-…):** 
- **Weryfikacja ręczna – co sprawdziłem i wynik:** 
- **Otwarte sprawy (→ `PROGRESS.md`):**
