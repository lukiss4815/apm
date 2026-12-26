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

- [x] Uruchomiony **G9** dla F3 (dotyczy F3a–F3c) – 2026-12-26, poprawki w D-18 (PR `docs/f3-spec`).
- [x] Zapisany rozmiar initial z `main` przed etapem (`npm run build` w `./web`) – do porównania (#30):
      **659,93 kB** (`main` 651,88 kB + `styles` 8,04 kB; transfer ≈ 151,99 kB) – 2026-12-26, `main` na 99c7fb2.

## Prompt (nowa sesja, tryb planowania)

```text
Implement part F3a of stage F3 (Draft editor) of APM.

Read first: AGENTS.md, implementation-stages.md (stage F3), frontend.md §1, §2, §3, §5, §6 and §7
(the HttpContextTokens), ansible-integration.md §4.1, api.md §4 and §5, workflow.md §4 and §5.

Scope: only ./web. Work on the current branch feat/f3a-editor-structure (check with `git branch --show-current`; stop if it differs).
F3a owns only the parts that frontend.md §6 assigns to F3a:
- Route /versions/:id/edit, lazy from features/editor under the existing top-level `versions` route
  (frontend.md §3). The component loads getVersion and, without `Edit` in allowedActions, redirects
  with replaceUrl to /versions/:id (no guard for this).
- Layout from frontend.md §6. Top bar: target group selector, become, gather_facts, and Save,
  Validate, Submit, Discard rendered from allowedActions (Save = Edit, Discard = Delete) but disabled.
- Target groups: listHostGroups(includeArchived=true); only active groups can be added; archived groups
  already in the Draft stay, marked, removable but not re-addable; stored order kept, new groups appended
  (MatSelect sortComparator or equivalent).
- Left task list with CDK drag & drop plus move up/down buttons (keyboard accessible), add task (module
  picker with search over listModules, shortDescription as plain interpolated text, task name),
  remove task, each task with a stable client key; centre panel placeholder for the task form; right
  panel placeholder for the preview. Existing params of loaded tasks are kept unchanged.
- Typed Reactive Forms holding the whole editor state; a serializer to the VersionUpdate body; the
  snapshot = serialized state after the form is built; dirty = serialized state != snapshot.
  CanDeactivate guard plus beforeunload for unsaved changes.
No dynamic module form (F3b), no preview, save, discard or entry links (F3c): Create draft and
"Open draft" keep opening /versions/:id in this part.

Bundle (frontend.md §2, open item #30): report the initial size before and after and confirm with
`ng build --stats-json` that no features/ or shared/ code is in main. Reuse the Material parts F2 uses,
no MatList, no new @angular/common pipes. If F3a adds more than 10 kB initial, stop and report.

Unit tests: reordering (drag & drop and buttons) keeps client keys, dirty-state guard (reorder and back
is clean), target groups (order kept, new appended, archived kept but not addable), redirect without Edit.

Verify with the mock and the backend: open a Draft, reorder, add and remove tasks; lint, test,
build pass. Report PASS/FAIL. Stop on contradictions.

If documentation is contradictory, stop and describe the problem. Finish with the AGENTS.md §4.8 report.
```

## Dowód i follow-upy

Po implementacji: **G1** → (**G2**, aż wszystko PASS) → poniższe → **G6** → **G5** (prompty w [WORKFLOW §6](../WORKFLOW.md#6-prompty-ogólne), `<ID>` = `F3a`).

```text
Show the initial bundle size before and after F3a and the --stats-json check that main contains no
code from features/ or shared/.
```

## Po

Wspólna lista: [WORKFLOW §4](../WORKFLOW.md#4-lista-po-każdym-etapie). Dodatkowo:

- [ ] Otwieram szkic, dodaję/usuwam/zmieniam kolejność zadań myszą **i** klawiaturą (przyciski).
- [ ] Wyjście z niezapisanymi zmianami pyta o potwierdzenie; przestawienie zadania tam i z powrotem nie liczy się jako zmiana; zamknięcie karty ostrzega (`beforeunload`).
- [ ] Wybór modułu pokazuje tylko włączone moduły.
- [ ] Grupy: kolejność zachowana, nowa grupa na końcu; zarchiwizowana grupa w szkicu widoczna i oznaczona, nie da się jej dodać ponownie.
- [ ] Przyciski Save/Validate/Submit/Discard zgodne z `allowedActions`, wszystkie wyłączone.
- [ ] Bez `Edit` (np. wersja InReview albo Admin, który nie jest autorem) `/versions/<id>/edit` przekierowuje na `/versions/<id>`.
- [ ] Rozmiar initial przed/po w raporcie; F3a dodaje ≤ 10 kB – inaczej decyzja z #30 przed dalszą pracą. Zapisz wynik w #30 (`PROGRESS.md`).

## Weryfikacja ręczna (Ty)

Funkcje `Get-ApmToken`, `Show-Jwt`, `Invoke-Apm`: [WORKFLOW §7](../WORKFLOW.md#7-weryfikacja-ręczna-powershell).

Archiwizacji grupy hostów nie da się cofnąć przez API – **nie archiwizuj grup z seedu** (`web`,
`database`, `monitoring`). Do sprawdzenia grupy zarchiwizowanej utwórz grupę tymczasową
(nazwa wg wzorca `^[a-z][a-z0-9_]{0,62}$`, np. `tmp_archived_<HHmmss>`):

```powershell
# 1. Szkic v1 z grupą web (autor: author)
$web = (Invoke-Apm author /api/v1/host-groups | Where-Object name -eq 'web').id
$pb = Invoke-Apm author /api/v1/playbooks POST @{
  name           = "F3a check $(Get-Date -Format HHmmss)"
  description    = $null
  targetGroupIds = @($web)
}                                                   # HTTP 201
$draftId = $pb.draftVersionId

# 2. Grupa tymczasowa (admin)
$tmp = Invoke-Apm admin /api/v1/host-groups POST @{
  name        = "tmp_archived_$(Get-Date -Format HHmmss)"
  description = 'F3a manual check (temporary)'
}                                                   # HTTP 201

# 3. Dodanie grupy do szkicu: pełny zapis (PUT zastępuje grupy i zadania) z aktualnym rowVersion
$v = Invoke-Apm author "/api/v1/versions/$draftId"   # HTTP 200
$body = @{
  targetGroupIds = @($v.targetGroups | ForEach-Object { $_.id }) + $tmp.id
  become         = $v.become
  gatherFacts    = $v.gatherFacts
  tasks          = @($v.tasks | Where-Object { $_ })  # bez zadań → [] (nie [null])
  rowVersion     = $v.rowVersion
}
$v = Invoke-Apm author "/api/v1/versions/$draftId" PUT $body   # HTTP 200
$v.targetGroups | Format-Table id, name                       # web, potem tmp_archived_…

# 4. Archiwizacja grupy tymczasowej (admin) – szkic zachowuje ją
Invoke-Apm admin "/api/v1/host-groups/$($tmp.id)" DELETE      # HTTP 204

"http://localhost:4200/versions/$draftId/edit"
```

Otwórz ten adres jako `author`: dodaj 3 zadania, przeciągnij, użyj przycisków góra/dół (Tab + Enter),
spróbuj wyjść – dialog. Grupa `tmp_archived_…` jest widoczna i oznaczona jako archived, po jej
usunięciu z wyboru nie da się jej dodać ponownie; kolejność `web`, `tmp_archived_…` zachowana.
Zaloguj się jako `admin` i otwórz ten sam adres – przekierowanie na `/versions/<id>`.

## Wynik (wypełnij przed scaleniem)

- **Sesje:** 
- **PR:** #
- **Data scalenia:** 
- **Odstępstwa od planu / nowe decyzje (AD-…, D-…):** 
- **Weryfikacja ręczna – co sprawdziłem i wynik:** 
- **Otwarte sprawy (→ `PROGRESS.md`):**
