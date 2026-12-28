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

- **Sesje:** 1 sesja agenta (2026-12-28): plan, implementacja, `/code-review`, jedna poprawka.
- **PR:** #58
- **Data scalenia:** 2026-12-28
- **Odstępstwa od planu / nowe decyzje (AD-…, D-…):** bez nowych wierszy AD/D, bez nowych zależności, bez zmian w
  `agent-docs/reference/` i `backend/`.
  - Uwagi G9 zatwierdzone razem z planem i dopisane do frontend.md §1, §5, §7, §8 oraz api.md §1, §7: moduły nie mają
    `allowedActions` (wyjątek w §1); reguły ekranów administracji; nieznany wynik importu to nigdy „nie zaimportowano”;
    409 `host_group_name_taken` przy polu nazwy; `page` powyżej 2147483647 → 400.
  - Import działa poza stroną: wyjście z niej go nie przerywa, wynik pokazuje komunikat, a potem strona.
  - Link „Audit log” na stronie playbooka i wersji (tylko Admin), bo filtrów po id nikt nie wpisuje ręcznie.
  - Usunięty nieużywany `shared/placeholder-page/placeholder-page.ts` (zgoda autora).
  - `/code-review` na poziomie *high* zamiast *medium* (w prompcie etapu). Jedna uwaga *important*, poprawiona
    z testami: starsze zdarzenia odrzuconego szkicu miały link „Open” do nieistniejącej strony.
- **Sprawdzenia agenta:** lint, 975 testów (przed etapem 822) i build – PASS; initial 663,51 → 657,85 kB (−5,66 kB),
  w `main` brak kodu z `features/` i `shared/`; 10 mutacji kodu, każda wykryta przez test.
  - Headless Chrome na backendzie (`author`, `admin`): 55/55 – przekierowanie `author` z `/admin/*`; grupy: utworzenie,
    zajęta nazwa, opis, archiwizacja, nazwa zarchiwizowanej grupy, zgubiona odpowiedź; moduły: wyłączenie `debug`,
    import (21), `debug` dalej wyłączony, wyjście w trakcie importu, prawdziwe 503 (zatrzymany `ansible-tooling`);
    audyt: filtry, daty, stronicowanie, Wstecz, odświeżenie, strona za ostatnią, zdarzenia systemowe.
  - Tylko symulowane w Chrome: 409, 500 i zgubiona odpowiedź importu.
  - Pierwsze uruchomienie testów przed zmianami dało 820/822, drugie bez żadnych zmian 822/822. Nazw tych dwóch testów
    nie zapisano; w kolejnych uruchomieniach nie wróciły.
  - Po sprawdzeniach: 21 z 21 modułów włączonych (jak przed etapem), grupy `f6_check_…` zarchiwizowane, grupy `backup`
    nie ma (nazwa wolna do testu ręcznego).
- **Weryfikacja ręczna – co sprawdziłem i wynik:** ręcznie, na działającym stosie, 2026-12-28, PASS:
  - potwierdzone w dzienniku audytu: grupa `backup` utworzona, opis zmieniony, zarchiwizowana; `debug` wyłączony,
    import 21 modułów, `debug` włączony z powrotem;
  - potwierdzone przez autora, bez śladu w dzienniku: nazwa zarchiwizowanej grupy jest odrzucana; nazwy nie da się
    edytować; `debug` po imporcie był dalej wyłączony; filtry audytu po akcji i dacie; stronicowanie po odświeżeniu
    strony; `author` po wpisaniu `/admin/audit` trafia na `/forbidden`.
  - Komunikaty importu 409 i 503 sprawdził agent, nie ręcznie.
- **Otwarte sprawy (→ `PROGRESS.md`):** #40, #41.
