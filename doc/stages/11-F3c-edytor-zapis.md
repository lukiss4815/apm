# F3c – Edytor szkicu: podgląd, zapis, błędy

← [F3b](10-F3b-edytor-formularze.md) · [PROGRESS](../PROGRESS.md) · [WORKFLOW](../WORKFLOW.md) · [F4](12-F4-web-walidacja.md) →

| Wymaga | Gałąź | Wysiłek | Przegląd |
|---|---|---|---|
| F3b, B3 | `feat/f3c-editor-save` | high | `/code-review` |

Kryteria akceptacji: `agent-docs/implementation-stages.md` → etap **F3**.

## Co robi

Podgląd YAML na żywo, zapis z `rowVersion`, błędy serwera przy właściwych polach, dialog
konfliktu, odrzucenie szkicu, linki wejścia do edytora.

## Przed

Wspólna lista: [WORKFLOW §3](../WORKFLOW.md#3-lista-przed-każdym-etapem). Dodatkowo:

- [ ] Backend z B3 i B4 działa (limit 429 podglądu jest z B4).

## Prompt (nowa sesja, tryb planowania)

```text
Implement part F3c of stage F3 (Draft editor) of APM: preview, save, error mapping, conflict dialog,
discard and the entry links.

Read first: AGENTS.md, frontend.md §2, §5, §6, §7 and §8, api.md §3, §4, §5, §6 and §9.

Scope: only ./web, inside the existing editor (F3a and F3b are merged), and only the parts that
frontend.md §6 assigns to F3c.
Work on the current branch feat/f3c-editor-save (check with `git branch --show-current`; stop if it differs).
- Interceptor: add the HttpContextToken SKIP_ERROR_NOTIFICATION (no snackbar for any status, the
  401 refresh-and-retry stays) and the 413 and status 0 messages of frontend.md §7.
- Live preview: on every change, 300 ms debounce, switchMap to previewVersionYaml with
  SKIP_ERROR_NOTIFICATION and SKIP_NOT_FOUND_PAGE; show YAML in the shared viewer with a copy button and
  the returned `errors` inline; on any error "Preview unavailable" in the panel, keep the last YAML;
  429: retry once after Retry-After, a newer change cancels the retry.
- Save: send the full state with rowVersion via updateDraft; allowed while client validators fail
  except unconvertible values (F3b). Keep the sent snapshot with the client keys: map 400 error keys,
  new task ids and the new rowVersion through it (not through the current index) – keys per
  frontend.md §6 – and show a summary. After success the sent snapshot is the new snapshot (not the
  response); do not rebuild the form.
- 409 concurrency_conflict, 403 and any other 409 on save → one dialog: reload latest (local changes
  lost) or keep editing; never reload automatically. 413 / status 0 on save: the summary adds that a
  very large draft (over 1 MB) can cause this; local state kept (open item #12).
- Expired session (frontend.md §6 "Unsaved changes", known limit): when the user chose "stay" at the login
  redirect, a save fails with 401. The editor keeps the changes and its summary says that they cannot be
  saved until the next login, which reloads the page (the changes are lost, so copy them first). Add a test.
- Discard via deleteDraft when Delete is allowed (confirm, then /playbooks/:playbookId, no leave dialog).
- Entry links: Create draft and "Open draft" on /playbooks/:id open /versions/:id/edit; on /versions/:id
  add "Edit draft" (Edit) and "Discard draft" (Delete, with confirmation).
The mock returns a placeholder for updateDraft and a fixed preview: verify save and preview against the
backend only.
Tests (frontend.md §8): error-key mapper incl. mapping through the sent snapshot, interceptor token
and 413/0 texts, preview error handling. Verify against the backend: copy with both content and src
shows the error on content; get_url url https://u:p@example.com shows the error on url; two browser
tabs produce the conflict dialog. Bundle (frontend.md §2): report the initial size before and after;
at ≥ 680 kB stop and report (open item #30). Lint, test, build pass. Report PASS/FAIL. Stop on contradictions.

If documentation is contradictory, stop and describe the problem. Finish with the AGENTS.md §4.8 report.
```

## Dowód i follow-upy

Po implementacji: **G1** → (**G2**, aż wszystko PASS) → poniższe → **G6** → **G5** (prompty w [WORKFLOW §6](../WORKFLOW.md#6-prompty-ogólne), `<ID>` = `F3c`).

Brak dodatkowych follow-upów dla tego etapu.

## Po

Wspólna lista: [WORKFLOW §4](../WORKFLOW.md#4-lista-po-każdym-etapie). Dodatkowo:

- [ ] Podgląd odświeża się ~300 ms po wpisaniu; starsze żądania anulowane (DevTools → *canceled*).
- [ ] Błąd podglądu (np. 429) bez snackbara: „Preview unavailable”, ostatni YAML zostaje.
- [ ] Błąd serwera przy konkretnym polu po zapisie (`copy` z `content` i `src` → `content`; `get_url.url` z danymi logowania → `url`).
- [ ] Dwie karty edytujące ten sam szkic → dialog konfliktu przy drugim zapisie; bez automatycznego przeładowania.
- [ ] Odrzucenie szkicu działa tylko, gdy `Delete` jest w `allowedActions` – w edytorze i na `/versions/<id>`.
- [ ] Create draft / Open draft / Edit draft prowadzą do `/versions/<id>/edit`.
- [ ] 413 / brak połączenia: komunikat, stan lokalny zostaje – zamykam #12 w `PROGRESS.md`.
- [ ] Rozmiar initial po F3c w raporcie i w #30 (`PROGRESS.md`); < 680 kB → zamykam #30, inaczej wiersz AD przed F4.
- [ ] Spełnione całe kryterium F3 z `implementation-stages.md` §4.

## Weryfikacja ręczna (Ty)

Funkcje `Get-ApmToken`, `Show-Jwt`, `Invoke-Apm`: [WORKFLOW §7](../WORKFLOW.md#7-weryfikacja-ręczna-powershell).

Dwie karty z tym samym `/versions/<id>/edit`: zapisz w pierwszej, potem w drugiej → dialog.
Zadanie `copy` z ustawionymi `content` **i** `src` → zapisz → błąd przy `content`. Zadanie `get_url`
z `url` `https://u:p@example.com` → zapisz → błąd przy `url`.
DevTools → *Network*: szybkie pisanie daje anulowane żądania `preview`; przy limicie (120/min) brak
snackbara, podgląd wraca po `Retry-After`.
Jako `admin` (nie autor) otwórz `/versions/<id>` szkicu w wersji > 1: „Discard draft” jest, „Edit draft” nie ma.
Wygasła sesja: zmień zadanie, zepsuj oba tokeny fragmentem 2) z `web/README.md` (*Manual check: forced 401*,
bez przeładowania strony) i kliknij Save → przeglądarka pyta o wyjście → zostań. Zmiany zostają, a edytor
pisze, że nie da się ich zapisać do ponownego logowania. Po ponad 5 s kliknij Save jeszcze raz → pytanie wraca.

## Wynik (wypełnij przed scaleniem)

- **Sesje:** 1 sesja agenta (2026-12-26): plan (dwie poprawki autora), implementacja, `/code-review`, trzy poprawki.
- **PR:** #53
- **Data scalenia:** 2026-12-26
- **Odstępstwa od planu / nowe decyzje (AD-…, D-…):** bez nowych wierszy AD/D i bez nowych zależności.
  - Reguły, których dokumenty nie podawały, zatwierdzone w planie i dopisane do frontend.md §6:
    status 0 i 5xx przy zapisie = wynik nieznany (nigdy „nie zapisano”), a następny 409 `concurrency_conflict`
    mówi, że to może być własny wcześniejszy zapis; „Reload latest” podmienia formularz dopiero po nadejściu
    nowej wersji; nowy snapshot = wysłany stan plus nowe id zadań; podgląd staje po 401; 404 przy odrzuceniu
    szkicu = odrzucony; zapisana, zaokrąglona liczba całkowita nie trafia do podglądu.
  - Zmienione istniejące testy (wszystkie zapowiedziane w planie): cel linku Create draft, aktywne Save i Discard,
    test ogólnego komunikatu interceptora używa 502 zamiast 0; pomocnicze funkcje `editor-page.spec.ts`
    odpowiadają też na podgląd.
  - Trzy uwagi z `/code-review` (wszystkie *important*), poprawione, każda z testem, który bez poprawki nie przechodzi:
    1. Błąd odrzucenia szkicu gubił `detail` i `traceId`: wygenerowany `deleteDraft` prosi o tekst → interceptor
       czyta JSON także z tekstu (dotyczy też archiwizacji playbooka i grupy hostów).
    2. Spóźniony 400 przywracał błędy, które nowszy podgląd już usunął.
    3. Wyjście z edytora po cichu przerywało potwierdzone odrzucenie szkicu.
  - Znalezione w Chrome i poprawione z testem: po 401 przy zapisie następna edycja wysyłała jeszcze podgląd,
    który mógł znowu wywołać logowanie.
- **Weryfikacja ręczna – co sprawdziłem i wynik:** na backendzie, autor, 2026-12-26, wszystkie kroki PASS:
  - podgląd; zapis i ponowne wczytanie; błędy przy `copy.content` i `get_url.url`;
  - dialog konfliktu w dwóch kartach, oba wybory; odrzucenie szkicu w edytorze i jako `admin`;
  - linki wejścia; wygasła sesja.
  - Anulowanie żądań podglądu i prawdziwe 429 sprawdził agent w headless Chrome.
  - Agent: lint, 578 testów i build – PASS; 48 mutacji kodu, każda wykryta przez test; headless Chrome na
    backendzie 65/65: podgląd i anulowanie, `copy`, `get_url`, zapis ze zmianami w trakcie, dwie karty, zgubiona
    odpowiedź zapisu, nieudane i udane „Reload latest”, prawdziwe 429, treść > 1 MB, wygasła sesja, odrzucenie
    w edytorze i jako `admin`, linki wejścia.
  - W Chrome z odpowiedzią symulowaną: 403 przy zapisie. Tylko w testach: 5xx i 404 przy zapisie.
- **Otwarte sprawy (→ `PROGRESS.md`):** brak nowych; zamknięte #12 i #30.
