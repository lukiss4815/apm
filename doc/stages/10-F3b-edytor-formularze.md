# F3b – Edytor szkicu: dynamiczne formularze modułów

← [F3a](09-F3a-edytor-struktura.md) · [PROGRESS](../PROGRESS.md) · [WORKFLOW](../WORKFLOW.md) · [F3c](11-F3c-edytor-zapis.md) →

| Wymaga | Gałąź | Wysiłek | Przegląd |
|---|---|---|---|
| F3a, B2 | `feat/f3b-editor-forms` | high | `/code-review` + `/security-review` |

Kryteria akceptacji: `agent-docs/implementation-stages.md` → etap **F3**.

## Co robi

Formularz zadania budowany z `GET /modules/{fqcn}` według tabeli mapowania, edytor warunku,
`become`/`changedWhen` zadania, bezpieczny pipe do znaczników Ansible w opisach opcji.

## Przed

Wspólna lista: [WORKFLOW §3](../WORKFLOW.md#3-lista-przed-każdym-etapem). Dodatkowo:

- [ ] Backend z zaimportowanym katalogiem (21 modułów) działa – agent nagra z niego fixtures.

## Prompt (nowa sesja, tryb planowania)

```text
Implement part F3b of stage F3 (Draft editor) of APM: the dynamic task form.

Read first: AGENTS.md, frontend.md §6 and §8, ansible-integration.md §3.4 and §4.1–4.2,
reference/modules.json, openapi.yaml schemas ModuleDefinition / ModuleOption / ModuleConstraints.

Scope: only ./web, the task form inside the existing editor (F3a is merged).
Work on the current branch feat/f3b-editor-forms (check with `git branch --show-current`; stop if it differs).
Build the form from GET /modules/{fqcn} (cached per FQCN) following the mapping table exactly:
bool tri-state, choices as select, str/path/raw text (multi-line for copy.content, blockinfile.block,
debug.msg), int/float numbers, list as chips, dict as key/value rows, unsupported types shown as
"not supported in APM". basicOptions first, the rest under "Advanced options" alphabetically;
default shown as hint, never pre-filled; unset controls omitted from params; constraints as hints.
Condition editor (fact, operator, value with pattern), disabled when gatherFacts is off.
Task become (inherit/yes/no) and changedWhen (not set/true/false) with a hint for command/shell.
Ansible markup pipe that produces only safe elements (never innerHTML of raw text; http/https links
only, rel="noopener"). The UI states that {{ }} is shown literally and is not a variable.

Tests (frontend.md §8): form builds for all 21 modules from saved fixtures of GET /modules/{fqcn}
(record them from the running B2 backend into a test fixtures folder), params serializer, markup pipe
incl. HTML escaping and dropped javascript: links. Lint, test, build pass. Report PASS/FAIL.
Stop on contradictions.

If documentation is contradictory, stop and describe the problem. Finish with the AGENTS.md §4.8 report.
```

## Dowód i follow-upy

Po implementacji: **G1** → (**G2**, aż wszystko PASS) → poniższe → **G6** → **G5** (prompty w [WORKFLOW §6](../WORKFLOW.md#6-prompty-ogólne), `<ID>` = `F3b`).

```text
Show the markup pipe tests and run them. Add a case with <img src=x onerror=alert(1)> inside an
option description and prove it is rendered as text.
```

## Po

Wspólna lista: [WORKFLOW §4](../WORKFLOW.md#4-lista-po-każdym-etapie). Dodatkowo:

- [ ] Formularz renderuje się dla wszystkich 21 modułów (test na fixtures).
- [ ] Wartości domyślne jako podpowiedź, nie wstępnie wypełnione; puste pola nie są wysyłane.
- [ ] Opisy opcji: znaczniki renderowane, HTML escapowany, linki `javascript:` usunięte.
- [ ] Edytor warunku wyłączony, gdy `gather_facts` wyłączone.
- [ ] `/security-review` zrobiony (pipe i renderowanie opisów).

## Weryfikacja ręczna (Ty)

Funkcje `Get-ApmToken`, `Show-Jwt`, `Invoke-Apm`: [WORKFLOW §7](../WORKFLOW.md#7-weryfikacja-ręczna-powershell).

W edytorze dodaj po jednym zadaniu `apt`, `copy`, `file`, `service`, `command`; sprawdź
selecty `state`, pola wieloliniowe `copy.content`, sekcję „Advanced options”, podpowiedzi
ograniczeń w `copy`; wyłącz `gather_facts` – warunek zablokowany.

## Wynik (wypełnij przed scaleniem)

- **Sesje:** 
- **PR:** #
- **Data scalenia:** 
- **Odstępstwa od planu / nowe decyzje (AD-…, D-…):** 
- **Weryfikacja ręczna – co sprawdziłem i wynik:** 
- **Otwarte sprawy (→ `PROGRESS.md`):**
