# F7 – PWA (opcjonalny)

← [M2](18-M2-mobile-recenzja.md) · [PROGRESS](../PROGRESS.md) · [WORKFLOW](../WORKFLOW.md) · [FINAL](20-FINAL-kontrola.md) →

| Wymaga | Gałąź | Wysiłek | Przegląd |
|---|---|---|---|
| F6 | `feat/f7-pwa` | low | `/code-review` |

Kryteria akceptacji: `agent-docs/implementation-stages.md` → etap **F7**.

## Co robi

Opcjonalnie: aplikacja web instalowalna jako PWA, bez zapisu offline. Rób tylko, jeśli zostanie czas.

## Przed

Wspólna lista: [WORKFLOW §3](../WORKFLOW.md#3-lista-przed-każdym-etapem). Dodatkowo:

- [ ] Nic ponad wspólną listę.

## Prompt (nowa sesja, tryb planowania)

```text
Implement optional stage F7 – PWA of APM. Read AGENTS.md, implementation-stages.md (stage F7),
frontend.md. Scope: only ./web. Work on the current branch feat/f7-pwa (check with `git branch --show-current`; stop if it differs). Run `ng add @angular/pwa`,
configure the service worker so API calls are never cached (network only for the API origin, no data
groups for /api), keep the app installable. Verify the production build is installable in Chrome and
that no write works offline. Report PASS/FAIL.
```

## Dowód i follow-upy

Po implementacji: **G1** → (**G2**, aż wszystko PASS) → poniższe → **G6** → **G5** (prompty w [WORKFLOW §6](../WORKFLOW.md#6-prompty-ogólne), `<ID>` = `F7`).

Brak dodatkowych follow-upów dla tego etapu.

## Po

Wspólna lista: [WORKFLOW §4](../WORKFLOW.md#4-lista-po-każdym-etapie). Dodatkowo:

- [ ] Build produkcyjny instalowalny; API nigdy z cache; brak zapisów offline.

## Weryfikacja ręczna (Ty)

Funkcje `Get-ApmToken`, `Show-Jwt`, `Invoke-Apm`: [WORKFLOW §7](../WORKFLOW.md#7-weryfikacja-ręczna-powershell).

`npm run build` → serwuj `dist/` (np. `npx http-server dist/web/browser -p 4200`) → Chrome →
ikona instalacji. DevTools → *Application → Service workers → Offline* → zapis szkicu kończy się błędem.

## Wynik (wypełnij przed scaleniem)

- **Sesje:** 
- **PR:** #
- **Data scalenia:** 
- **Odstępstwa od planu / nowe decyzje (AD-…, D-…):** 
- **Weryfikacja ręczna – co sprawdziłem i wynik:** 
- **Otwarte sprawy (→ `PROGRESS.md`):**
