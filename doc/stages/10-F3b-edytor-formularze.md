# F3b – Edytor szkicu: dynamiczne formularze modułów

← [F3a](09-F3a-edytor-struktura.md) · [PROGRESS](../PROGRESS.md) · [WORKFLOW](../WORKFLOW.md) · [F3c](11-F3c-edytor-zapis.md) →

| Wymaga | Gałąź | Wysiłek | Przegląd |
|---|---|---|---|
| F3a, B2 | `feat/f3b-editor-forms` | high | `/code-review` + `/security-review` |

Kryteria akceptacji: `agent-docs/implementation-stages.md` → etap **F3**.

## Co robi

Formularz zadania budowany z `GET /modules/{fqcn}` według tabeli mapowania, edytor warunku,
`become`/`changedWhen` zadania, bezpieczne renderowanie znaczników Ansible w opisach opcji (parser tokenów + komponent).

## Przed

Wspólna lista: [WORKFLOW §3](../WORKFLOW.md#3-lista-przed-każdym-etapem). Dodatkowo:

- [ ] Backend z zaimportowanym katalogiem (21 modułów) działa – agent nagra z niego fixtures.

## Prompt (nowa sesja, tryb planowania)

```text
Implement part F3b of stage F3 (Draft editor) of APM: the dynamic task form.

Read first: AGENTS.md, frontend.md §2, §3, §6 and §8, ansible-integration.md §3.4 and §4.1–4.2,
api.md §2 (getModule), workflow.md §5, reference/modules.json, openapi.yaml schemas
ModuleDefinition / ModuleOption / ModuleConstraints.

Scope: only ./web, the task form inside the existing editor (F3a is merged), and only the parts that
frontend.md §6 assigns to F3b. Work on the current branch feat/f3b-editor-forms (check with `git branch --show-current`; stop if it differs).
Build the form from GET /modules/{fqcn} (cached per FQCN, SKIP_NOT_FOUND_PAGE) following the mapping table exactly:
bool tri-state, choices as select in the order of `choices` (choiceDescriptions only looked up as hints,
never iterated – open item #14), str/path/raw text (multi-line for copy.content, blockinfile.block,
debug.msg), int/float as a text input with inputmode and own parsing (not <input type="number">;
an int outside Number.isSafeInteger is unconvertible, never rounded – stricter than the backend's
64-bit rule on purpose),
list as chips, dict as key/value rows, unsupported types shown as "not supported in APM".
basicOptions first, the rest under "Advanced options" alphabetically; default shown as hint, never
pre-filled; unset controls omitted from params; constraints as hints; mode hint without quotes.
Text that cannot be converted to its JSON type: error on the field, blocks Save, omitted from params;
other client validators do not block Save. Disabled module: warning on the task. Stored option that no
longer exists: read-only row with Remove, kept until removed.
Condition editor (fact, operator, value with pattern): disabled when gatherFacts is off, the condition
is kept (serialize with getRawValue()), "Clear condition" stays enabled.
Task become (inherit/yes/no) and changedWhen (not set/true/false) with a hint for command/shell.
Ansible markup: a parser in shared/ returning tokens and a component rendering them with
interpolation (no [innerHTML]); markers per frontend.md §6 incl. E() and RV(), RV before V, word
boundary before a marker, unknown markers as plain text; links http/https only, rel="noopener".
Switch the module picker's shortDescription to the renderer. The UI states that {{ }} is shown
literally and is not a variable.

Tests (frontend.md §8): form builds for all 21 modules from saved fixtures of GET /modules/{fqcn}
(record them from the running backend into a test fixtures folder), choice order of
ansible.builtin.file state, params serializer ("abc" in an int option → error on the field and Save
blocked; 9007199254740993 in an int option → error on the field and Save blocked, not rounded;
empty → option omitted without an error; condition kept while disabled; unknown stored option
kept), markup renderer incl. HTML shown as text, E()/RV(), TMP(S) as text and dropped javascript: links.
Bundle (frontend.md §2): report the initial size before and after.
The mock returns the copy definition for every module: verify the forms against the backend.
Lint, test, build pass. Report PASS/FAIL. Stop on contradictions.

If documentation is contradictory, stop and describe the problem. Finish with the AGENTS.md §4.8 report.
```

## Dowód i follow-upy

Po implementacji: **G1** → (**G2**, aż wszystko PASS) → poniższe → **G6** → **G5** (prompty w [WORKFLOW §6](../WORKFLOW.md#6-prompty-ogólne), `<ID>` = `F3b`).

```text
Show the markup renderer tests and run them. Add a case with <img src=x onerror=alert(1)> inside an
option description and prove it is rendered as text.
```

## Po

Wspólna lista: [WORKFLOW §4](../WORKFLOW.md#4-lista-po-każdym-etapie). Dodatkowo:

- [x] Formularz renderuje się dla wszystkich 21 modułów (test na fixtures).
- [x] Wartości domyślne jako podpowiedź, nie wstępnie wypełnione; puste pola nie są wysyłane.
- [x] `file.state`: opcje w kolejności `absent, directory, file, hard, link, touch` – zamykam #14 w `PROGRESS.md`.
- [x] `abc` w polu liczbowym → błąd przy polu, Save zablokowany; `9007199254740993` w polu `int` → błąd przy polu, bez zaokrąglenia; puste pole liczbowe → bez błędu, opcja pominięta.
- [x] Opisy opcji: znaczniki renderowane (też `E()`, `RV()`), HTML escapowany, linki `javascript:` usunięte, nieznane znaczniki jako tekst.
- [x] Edytor warunku wyłączony, gdy `gather_facts` wyłączone; warunek zostaje, „Clear condition” działa.
- [x] Podpowiedź `mode` bez cudzysłowów.
- [x] Rozmiar initial przed/po w raporcie.
- [x] `/security-review` zrobiony (renderer i opisy).

## Weryfikacja ręczna (Ty)

Funkcje `Get-ApmToken`, `Show-Jwt`, `Invoke-Apm`: [WORKFLOW §7](../WORKFLOW.md#7-weryfikacja-ręczna-powershell).

W edytorze (na backendzie, nie na mocku) dodaj po jednym zadaniu `apt`, `copy`, `file`, `service`,
`command`; sprawdź selecty `state` (kolejność w `file`), pola wieloliniowe `copy.content`, sekcję
„Advanced options”, podpowiedzi ograniczeń w `copy`; wpisz `abc` w `wait_for.port` – błąd przy polu;
ustaw warunek, wyłącz `gather_facts` – warunek zablokowany, ale widoczny, „Clear condition” go usuwa.

## Wynik (wypełnij przed scaleniem)

- **Sesje:** 1 sesja agenta (2026-12-26): plan, implementacja, `/code-review`, cztery poprawki, `/security-review`.
- **PR:** #52
- **Data scalenia:** 2026-12-26
- **Odstępstwa od planu / nowe decyzje (AD-…, D-…):** bez nowych wierszy AD/D i bez nowych zależności.
  - Reguły, których dokumenty nie podawały, zatwierdzone w planie i dopisane do frontend.md §6: wartość zapisana,
    której kontrolka nie odda dokładnie, zostaje jako wiersz tylko do odczytu z Remove; zapisana liczba całkowita
    poza ±(2^53 − 1) blokuje Save; powtórzony klucz `dict` blokuje Save; niepełny warunek wysyła brakujące części
    jako `""`, a sam operator oznacza brak warunku.
  - Lista to własny komponent z tagami, nie `MatChipGrid` (nowa część Material; zapisuje wartości z opóźnieniem).
  - Save jest w F3b nadal wyłączony (włącza go F3c). „Save zablokowany” = `saveBlockers()` i komunikat z numerami zadań.
  - Zmieniona jedna istniejąca asercja: `add-task-dialog.spec.ts` oczekuje teraz wyrenderowanego `V(remote)`.
  - Cztery uwagi z `/code-review` (wszystkie *important*), poprawione, każda z testem, który bez poprawki nie przechodzi:
    1. Linki w opisach używały `URL.parse`, którego nie ma w Safari 17 → `new URL` w `try/catch`.
    2. Zapisana, zaokrąglona liczba całkowita w opcji `float` przestawała blokować Save po otwarciu zadania.
    3. Wpisana w opcji `float` liczba całkowita poza ±(2^53 − 1) była po cichu zaokrąglana → błąd przy polu
       (reguła dopisana do frontend.md §6).
    4. Tekst wpisany w liście bez Enter ginął bez pytania przy wyjściu → od pierwszego znaku należy do stanu formularza.
- **Weryfikacja ręczna – co sprawdziłem i wynik:** na backendzie, autor, 2026-12-26, wszystkie kroki PASS:
  - formularze modułów; kolejność `state` w `file`; „Advanced options” w `apt`; `abc` w `wait_for.port`;
  - warunek przy wyłączonym `gather_facts`; wylogowanie z niezapisanymi zmianami.
  - Agent: lint, 467 testów i build – PASS; 21 mutacji kodu, każda
    wykryta przez test; headless Chrome na backendzie 56/56: 21 modułów, niepełny warunek przez
    `POST /versions/{id}/preview`, zapisany szkic otwarty bez zmian i po zmianie tam i z powrotem.
  - Tylko w testach, nie w Chrome: moduł wyłączony i opcja, która już nie istnieje.
- **Otwarte sprawy (→ `PROGRESS.md`):** brak nowych. #14 i #35 (jawny limit 20 s dla testu z F3a, asercje bez zmian) zamknięte;
  #30 zostaje do F3c.
