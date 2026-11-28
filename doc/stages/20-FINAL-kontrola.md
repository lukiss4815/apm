# FINAL – Kontrola całości

← [F7](19-F7-pwa.md) · [PROGRESS](../PROGRESS.md) · [WORKFLOW](../WORKFLOW.md)

| Wymaga | Gałąź | Wysiłek | Przegląd |
|---|---|---|---|
| wszystkie etapy | `chore/final-check` | high | – |

## Co robi

Raport końcowy na `main`: czyste środowisko, wszystkie testy, scenariusz §8, lista kryteriów,
rozjazdy dokumentacji z kodem. Agent tylko raportuje; poprawki idą osobnymi PR-ami. Na końcu tag
`v1.0.0`.

## Przed

Wspólna lista: [WORKFLOW §3](../WORKFLOW.md#3-lista-przed-każdym-etapem). Dodatkowo:

- [ ] Wszystkie etapy ☑ w `PROGRESS.md` (F7 może być —).

## Prompt (zwykły tryb – agent tylko raportuje)

```text
Do a final release check of APM on the current branch (equal to main). Read AGENTS.md and
agent-docs/implementation-stages.md.
1. From a clean state run `docker compose down -v && docker compose up -d --build` and confirm
   all services are healthy.
2. Run all backend, tooling, web and mobile tests.
3. Walk through the workflow.md §8 scenario against the running system with the five test users
   (API calls are fine) and report each step.
4. List every acceptance criterion of every stage and mark it PASS (with evidence) or NOT VERIFIED.
5. List anything in agent-docs/ that no longer matches the code.
Do not change code; report only.
```

## Po

- [ ] Każde kryterium każdego etapu PASS albo wyjaśnione.
- [ ] Lista rozjazdów dokumentacji pusta albo poprawiona osobnymi PR-ami.
- [ ] Tag wydania:
  ```powershell
  git switch main; git pull
  git tag v1.0.0
  git push origin v1.0.0
  ```

## Weryfikacja ręczna (Ty)

Funkcje `Get-ApmToken`, `Show-Jwt`, `Invoke-Apm`: [WORKFLOW §7](../WORKFLOW.md#7-weryfikacja-ręczna-powershell).

Zrób zrzuty ekranu do sprawozdania: lista playbooków, edytor z podglądem, panel walidacji,
recenzja w web, recenzja na telefonie, dziennik audytu, zielone CI.

## Wynik (wypełnij przed scaleniem)

- **Sesje:** 
- **PR:** #
- **Data scalenia:** 
- **Odstępstwa od planu / nowe decyzje (AD-…, D-…):** 
- **Weryfikacja ręczna – co sprawdziłem i wynik:** 
- **Otwarte sprawy (→ `PROGRESS.md`):**
