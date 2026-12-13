# Jak prowadzić etap z agentem

Ten plik jest dla Ciebie, nie dla agenta. Agent pracuje według `AGENTS.md` i `agent-docs/`;
Ty pilnujesz zakresu, sprawdzasz dowody i decydujesz, co trafia do `main`.

Spis: [1. Role](#1-role) · [2. Pętla etapu](#2-pętla-etapu) · [3. Lista PRZED](#3-lista-przed-każdym-etapem) ·
[4. Lista PO](#4-lista-po-każdym-etapie) · [5. Czerwone flagi](#5-czerwone-flagi--kiedy-mówisz-agentowi-nie) ·
[6. Prompty ogólne](#6-prompty-ogólne) · [7. Weryfikacja ręczna](#7-weryfikacja-ręczna-powershell) ·
[8. Pułapki z próby 1](#8-pułapki-znane-z-pierwszej-próby) · [9. Git – ściąga](#9-git--ściąga)

---

## 1. Role

| Kto | Co robi | Czego nie robi |
|---|---|---|
| **Ty** | Zakładasz gałąź, aktualizujesz `doc/PROGRESS.md`, wklejasz prompt, czytasz plan, odrzucasz wyjście poza zakres, sam sprawdzasz listę „PO”, scalasz PR. | Nie piszesz kodu „na szybko” obok agenta; nie scalasz bez własnej weryfikacji. |
| **Agent (Claude Code)** | Planuje, implementuje, testuje, raportuje PASS/FAIL z komendą i wynikiem, commituje na gałęzi etapu i otwiera PR (po Twojej zgodzie). | Nie commituje do `main`, nie zmienia kontraktu/schematu w gałęzi etapu, nie edytuje `doc/` bez polecenia. |
| **Dokumenty** | `agent-docs/` = specyfikacja (wygrywa z rozmową). `doc/` = Twoje notatki procesu. | Rozmowa z agentem nie zmienia specyfikacji – zmienia ją tylko commit w `agent-docs/`. |

## 2. Pętla etapu

Każdy etap = **jedna sesja = jedna gałąź = jeden PR**. Jeśli etap wymaga więcej niż ~2 sesji – podziel go.

1. **Poprzedni etap scalony.** `git switch main` → `git pull`.
2. **Gałąź + PROGRESS.** Utwórz gałąź z pliku etapu. W `doc/PROGRESS.md`: poprzedni etap ☑ (PR, data
   scalenia), bieżący ◐, linia „Teraz”, wpis w dzienniku. Commit `docs(progress): start <ID>` (§9).
3. **Lista PRZED** (§3) + punkty „Przed” z pliku etapu.
4. **Nowa sesja** Claude Code w folderze repo (`/clear` albo nowa karta). Tryb planowania (Shift+Tab
   aż pojawi się *plan mode*). Wysiłek jak w nagłówku etapu.
5. **Wklej prompt** z pliku etapu.
6. **Przeczytaj plan.** Odrzuć/popraw, jeśli wychodzi poza etap, zmienia kontrakt/schemat, dodaje
   bibliotekę spoza stosu albo przeczy dokumentom (§5). Dopiero potem zatwierdź.
7. **Implementacja.** Obserwuj zgody na komendy – nie zgadzaj się na nic z §5.
8. **Dowód:** G1 → (G2 aż wszystko PASS) → follow-upy z pliku etapu.
9. **Przegląd:** `/code-review`, `/security-review` gdzie etap to mówi. Sam przejrzyj diff:
   `git diff main...HEAD --stat`, potem najważniejsze pliki.
10. **Weryfikacja ręczna** – komendy z pliku etapu (§7 ma funkcje pomocnicze). To jest Twój dowód,
    nie agenta.
11. **Raport** G6 → przepisz do pliku etapu sekcję „Wynik”, otwarte sprawy do `PROGRESS.md`.
12. **PR:** G5 (agent pokazuje listę plików, Ty potwierdzasz). CI zielone → *Squash and merge* →
    usuń gałąź. Zamknij sesję.

## 3. Lista PRZED każdym etapem

**Repozytorium**
- [ ] Etapy z kolumny „Wymaga” są scalone; jestem na świeżym `main` (`git pull`).
- [ ] `git status` czysty; jestem na nowej gałęzi etapu; commit `docs(progress): start <ID>` zrobiony.

**Dokumenty**
- [ ] Brak niescalonych zmian w `agent-docs/`, które ten etap czyta.
- [ ] Dla etapów trudnych (B1, B3, B4, F3a) albo po zmianach w dokumentach: uruchomiony **G9**,
      każda sprzeczność rozwiązana (G3) i scalona przed startem.

**Środowisko**
- [ ] Docker Desktop działa (`docker version` pokazuje Server).
- [ ] `.env` istnieje i ma wartości (od B0).
- [ ] Etapy backendu od B1: `docker compose up -d --build --force-recreate` → `docker compose ps` wszystko *healthy*
      **przed** startem – żeby błąd po etapie był winą etapu, nie środowiska.
- [ ] Etapy web od F1: `npm ci` w `./web`; działa mock albo backend – co etap potrzebuje.

**Sesja**
- [ ] Nowa sesja, tryb planowania, wysiłek jak w nagłówku etapu, prompt skopiowany z pliku etapu.

## 4. Lista PO każdym etapie

**Plan i zakres** (pilnuj w trakcie)
- [ ] Przeczytałem plan przed zatwierdzeniem; plan nie wychodzi poza etap.
- [ ] Brak zmian w `agent-docs/reference/openapi.yaml` i `schema.sql` w gałęzi etapu (jeśli trzeba → G4).
- [ ] Brak nowej biblioteki spoza stosu (AGENTS.md §3, AD-13) – albo jest nowy wiersz AD z uzasadnieniem.

**Dowód**
- [ ] Każde kryterium akceptacji ma **PASS** z faktyczną komendą i wynikiem (G1). „Powinno działać” ≠ PASS.
- [ ] Po każdej poprawce uruchomione **wszystkie** kryteria (G2), nie tylko poprawione.
- [ ] Backend: `cd backend; dotnet build; dotnet test --solution Apm.slnx` – zielone, 0 ostrzeżeń.
- [ ] Web: `cd web; npm run lint; npm test; npm run build` – zielone.
- [ ] Backend: `docker compose up -d --build --force-recreate` nadal kończy się wszystkim *healthy*.
- [ ] Etap z endpointami: sprawdzenie na działającym stosie z prawdziwymi tokenami Keycloak (§7, `Get-ApmToken` / `Invoke-Apm`) – ścieżka poprawna + kluczowe 403/409, komendy i wyniki w raporcie (`implementation-stages.md` §2).

**Mój przegląd**
- [ ] `/code-review` (i `/security-review`, jeśli etap wymaga) – uwagi rozwiązane albo wpisane do „Otwarte sprawy”.
- [ ] Przejrzałem diff sam.
- [ ] Brak sekretów w diffie (hasła, tokeny, `.env`): `git diff main...HEAD | Select-String -Pattern "password|secret|Bearer ey"`
      – trafienia tylko w `.env.example` i placeholderach `${…}`.
- [ ] Brak śmieci: `bin/`, `obj/`, `node_modules/`, `dist/`, `TestResults/`.
- [ ] Skrypty `.sh` mają LF: `git ls-files --eol '*.sh'` → `i/lf`.
- [ ] Wygenerowany klient (`web/src/app/api/generated/`) nie był edytowany ręcznie.

**Zasady produktu** (szybka kontrola, AGENTS.md §2)
- [ ] Nic nie uruchamia playbooka ani SSH; Ansible działa tylko w `ansible-tooling`.
- [ ] Każdy tekst użytkownika w YAML jest `!unsafe`; brak swobodnego Jinja.
- [ ] Uprawnienia decyduje backend; klienci pokazują akcje tylko z `allowedActions`.
- [ ] Wysłane wersje, recenzje, przebiegi walidacji i audyt nigdy nie są zmieniane ani usuwane.
- [ ] Nikt nie recenzuje własnej wersji – Admin też nie.

**Dokumenty zsynchronizowane**
- [ ] Decyzja nieopisana w dokumentach → nowy wiersz AD w `agent-docs/architecture.md` §4.
- [ ] Zmienione komendy/konfiguracja → zaktualizowany odpowiedni dokument (`docker.md`, README…).
- [ ] `backend/config/modules.json` i `backend/docker/tooling/ansible-lint.yml` równe źródłom w `agent-docs/reference/`.

**Koniec**
- [ ] Raport G6 przeczytany; sekcja „Wynik” w pliku etapu wypełniona; otwarte sprawy w `PROGRESS.md`.
- [ ] PR otwarty (G5), CI zielone, scalone, gałąź usunięta.

## 5. Czerwone flagi – kiedy mówisz agentowi „nie”

Odrzuć zgodę na komendę albo każ cofnąć zmianę, gdy agent:

| Flaga | Co powiedzieć |
|---|---|
| Tworzy pliki/funkcje z późniejszego etapu | „Out of scope for <ID>. Remove it.” |
| Zmienia `openapi.yaml` / `schema.sql` w gałęzi etapu | G4 |
| Zmienia `agent-docs/`, żeby pasowały do kodu, bez zgłoszenia sprzeczności | G3 |
| Dodaje bibliotekę spoza stosu bez wiersza AD | „Use the agreed stack or propose an AD row first.” |
| Wyłącza/pomija testy (`Skip`, `[Ignore]`, `--filter` wycinający testy, ignorowanie kodu wyjścia, `\|\| true` w CI) | „Do not skip or ignore failures. Fix the cause.” |
| Obniża jakość buildu (`NoWarn`, `#pragma warning disable`, wyłączenie `TreatWarningsAsErrors`, `eslint-disable`) | jw. |
| Osłabia izolację tooling (usuwa `internal: true`, `read_only`, `cap_drop`, dodaje internet „żeby działało”) | „The isolation is a requirement (AD, docker.md). Find another fix.” |
| Składa komendy powłoki ze stringów zamiast listy argumentów | „CliWrap with an argument list only.” |
| Identyfikuje użytkownika po e-mailu; `HasDefaultValueSql` na kolumnach id | „Against database.md / authentication.md §4.” |
| Łapie wszystkie wyjątki i zwraca 200 / chowa błąd | „Errors must surface as ProblemDetails.” |
| Wpisuje hasło/sekret do pliku w repo, commituje `.env` | Natychmiast „no”, każ usunąć z historii gałęzi przed PR. |
| Commit/push do `main`, `--force`, `--no-verify` | „No. Only the stage branch, normal push.” |
| Edytuje ręcznie wygenerowanego klienta API | „Regenerate with npm run api:generate.” |
| Raportuje PASS bez uruchomienia | G1 jeszcze raz: „Run it and show the output.” |
| Edytuje `doc/` bez polecenia | „doc/ is mine. Revert.” |

## 6. Prompty ogólne

Wklejaj po angielsku – dokumenty agenta są po angielsku. `<ID>` zamień na etap (np. `B1`).

### G1 – Udowodnij kryteria akceptacji
```text
Go through every acceptance criterion of stage <ID> in agent-docs/implementation-stages.md, one by one,
plus every additional check listed in the stage prompt. For each: run the command or test
that proves it, and report PASS or FAIL with the exact command and the relevant output. Do not report
PASS for anything you did not actually run. If something fails, stop after the list and propose the
fix – do not fix silently.
```

### G2 – Napraw niepowodzenia
```text
Fix the failing criteria you reported. Stay inside stage <ID>. After the fix, re-run ALL acceptance
criteria of the stage (not only the failed ones) and report the full PASS/FAIL list again.
```

### G3 – Agent zatrzymał się na sprzeczności w dokumentach
```text
You reported a contradiction between <doc A> and <doc B>. Do not implement anything yet.
1. Quote both passages with file and line.
2. Propose the resolution that best fits AGENTS.md §2 and the key decisions (AD-n, §4) in
   agent-docs/architecture.md, and list every doc that must change.
3. After I approve, edit only the documentation, then continue the stage.
```
Nigdy nie odpowiadaj „wybierz cokolwiek” – sprzeczność naprawia się w dokumentach. Mała poprawka
dokumentu może iść w gałęzi etapu (osobny commit `docs: …`); zmiana kontraktu lub schematu – tylko G4.

### G4 – Potrzebna zmiana kontraktu lub schematu
```text
The stage needs a change to <agent-docs/reference/openapi.yaml | agent-docs/reference/schema.sql>.
Stop implementation. Commit or stash nothing from the stage on the new branch. Create a separate branch
docs/<short-name> from main, make only the reference change plus the matching explanation in api.md /
database.md, validate it (OpenAPI parses and examples match their schemas / schema.sql applies to an
empty postgres:18), and summarise the change for a PR. Then switch back to the stage branch and wait
until I confirm the docs PR is merged; after that rebase the stage branch on main and continue.
```

### G5 – Commit i PR
```text
Stage <ID> is verified. First show me the list of files you will commit (git status) and wait for my
confirmation. Then commit on the current branch with clear messages (one commit per logical part is
fine), push the branch and open a pull request to main with `gh pr create`, titled
"Stage <ID> – <name>". PR description: what was implemented, files/components created or changed,
the PASS list of every acceptance criterion with how it was verified, known limitations, and an
"API changes" section (write "none" if none). Do not merge.
```

### G6 – Raport końcowy etapu (AGENTS.md §4.8)
```text
Give the end-of-stage report required by AGENTS.md §4.8: what was implemented, which files or
components were created or modified, what verification was performed and its results, and any
known limitations, outstanding issues or decisions that need human input. If you made a technical
decision the docs do not cover, add it as a new AD-<n> row in agent-docs/architecture.md §4.
```

### G8 – Wznowienie przerwanego etapu w nowej sesji
```text
We are in the middle of stage <ID> on branch <branch>. Read AGENTS.md, the stage <ID> section of
agent-docs/implementation-stages.md, its listed documents and doc/stages/<file>. Then inspect
`git log main..HEAD` and `git status` to see what is already done. Give me a short list: done /
partly done / not started for every deliverable and acceptance criterion. Do not change anything
until I confirm the next step.
```

### G9 – Kontrola sprzeczności w dokumentach (przed trudnym etapem)
```text
Read AGENTS.md and every file in agent-docs/ including agent-docs/reference/. List only
contradictions, ambiguities or technically wrong statements that would block or mislead stage <ID>.
For each: files and lines, the problem, and a proposed fix. Do not edit anything.
```

(G7 z poprzedniej wersji – worktree do pracy równoległej – usunięty: pracujesz sam, sekwencyjnie.)

## 7. Weryfikacja ręczna (PowerShell)

Wklej raz na początku sesji terminala (PowerShell 7 albo Windows PowerShell; `curl.exe`, nie alias
`curl`). Hasło testowych użytkowników = `KC_DEV_USERS_PASSWORD` z `.env` (domyślnie `dev`).

Helpery i polecenia w terminalu używają `127.0.0.1`, nie `localhost` (linki otwierane w przeglądarce zostają
przy `localhost`): Windows rozwiązuje `localhost` najpierw na IPv6 `::1`, a porty
Compose są opublikowane tylko na `127.0.0.1` – `Invoke-WebRequest`/`Invoke-RestMethod` czeka wtedy ~2 s na
każde żądanie (zmierzone w B4: `/api/v1/me` 2,07 s przez `localhost`, 0,32 s przez `127.0.0.1`), co np. rozciąga
pętlę 11 walidacji poza minutowe okno limitu. Token pobrany przez `127.0.0.1:8080` ma nadal
`iss=http://localhost:8080/realms/apm`, bo Keycloak ma przypięty `KC_HOSTNAME` (sprawdzone w B4).

```powershell
function Get-ApmToken([string]$User, [string]$Password = 'dev') {
  $json = curl.exe -s -X POST http://127.0.0.1:8080/realms/apm/protocol/openid-connect/token `
    -d client_id=apm-dev-cli -d grant_type=password `
    -d "username=$User" -d "password=$Password" -d scope=openid
  $r = $json | ConvertFrom-Json
  if (-not $r.access_token) { throw "Brak tokenu: $json" }
  $r.access_token
}

function Show-Jwt([string]$Token) {
  $p = $Token.Split('.')[1].Replace('-', '+').Replace('_', '/')
  switch ($p.Length % 4) { 2 { $p += '==' } 3 { $p += '=' } }
  [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($p)) | ConvertFrom-Json
}

function Invoke-Apm([string]$User, [string]$Path, [string]$Method = 'GET', $Body = $null) {
  $h = @{ Authorization = "Bearer $(Get-ApmToken $User)" }
  $req = @{ Uri = "http://127.0.0.1:5080$Path"; Method = $Method; Headers = $h; SkipHttpErrorCheck = $true; StatusCodeVariable = 'sc' }
  if ($Body) { $req.Body = ($Body | ConvertTo-Json -Depth 20); $req.ContentType = 'application/json' }
  $res = Invoke-RestMethod @req
  Write-Host "HTTP $sc" -ForegroundColor Cyan
  $res
}
```
`Invoke-Apm` wymaga PowerShell 7 (`SkipHttpErrorCheck`). Sprawdzenie: `$PSVersionTable.PSVersion`;
instalacja: `winget install Microsoft.PowerShell`.

Najczęstsze sprawdzenia:

| Cel | Komenda |
|---|---|
| Stan kontenerów | `docker compose ps` |
| Role w tokenie | `(Show-Jwt (Get-ApmToken reviewer)).realm_access.roles` |
| Iss / aud | `Show-Jwt (Get-ApmToken author) \| Select-Object iss, aud` |
| Gotowość API | `curl.exe -s http://127.0.0.1:5080/health/ready` |
| Zdrowie tooling (z jego wnętrza) | `docker compose exec ansible-tooling python3 -c "import urllib.request; print(urllib.request.urlopen('http://127.0.0.1:8080/health', timeout=5).read().decode())"` |
| Brak internetu w tooling (ma **się nie udać**) | `docker compose exec ansible-tooling python3 -c "import urllib.request; urllib.request.urlopen('https://pypi.org', timeout=5)"` |
| Zapytanie do bazy | `docker compose exec postgres psql -U apm -d apm -c "select id, issuer, subject from user_identities"` |
| Logi bez tokenów (ma być pusto) | `docker compose logs api \| Select-String -Pattern "bearer\|authorization" -CaseSensitive:$false` |
| Konsola Keycloak | http://localhost:8080/admin (login z `KC_BOOTSTRAP_ADMIN_*` w `.env`) |

## 8. Pułapki znane z pierwszej próby

| Objaw | Przyczyna | Co zrobić |
|---|---|---|
| `JSON.parse`/Keycloak nie czyta pliku, „Unexpected token” | Plik zapisany z BOM (PowerShell `Out-File`/`Set-Content -Encoding utf8`) | Zapis `[IO.File]::WriteAllText(path, text, [Text.UTF8Encoding]::new($false))` (AGENTS.md §4.9) |
| `invalid_grant` mimo dobrego hasła | Hasło z `(Get-Content .env) -match …` to tablica → „System.Object[]” | Używaj `Get-ApmToken` z §7 i podawaj hasło jawnie |
| `invalid_grant`, „Account is not fully set up” | Użytkownik bez `firstName`/`lastName`/zweryfikowanego e-maila | Realm wg authentication.md §2 |
| Token `reviewer` zawiera `Author` | Brak jawnych `realmRoles` u użytkownika – dostał role domyślne | Jawne `realmRoles` (authentication.md §2) |
| Keycloak „unhealthy” przez 2–3 min | Pierwszy start ~110–190 s (budowa bazy, import realmu) | Poczekaj; `docker compose logs -f keycloak` |
| Zmiana w `realm-apm.json` nie działa | Import pomija istniejący realm | `docker compose down -v` (kasuje bazy!) albo usuń realm w konsoli |
| `docker compose down -v` i „zniknęło wszystko” | `-v` usuwa wolumen z bazami APM i Keycloak | Świadomie; zwykłe zatrzymanie: `docker compose down` |
| `/bin/bash^M: bad interpreter` | CRLF w `.sh` | `.gitattributes` (jest); `git config --global core.autocrlf false`; `git add --renormalize .` |
| `dotnet test` kończy się kodem 8 | Projekt testów bez żadnego testu (Microsoft.Testing.Platform) | Każdy projekt testów ma test dymny – nie ignoruj kodu 8 |
| Infrastructure ciągnie ASP.NET Core | Złe referencje | architecture.md §2.1 – Infrastructure bez ASP.NET Core |
| Agent nie otwiera PR | Brak `gh` albo brak logowania | `winget install GitHub.cli` → `gh auth login` |
| GitHub Desktop/przeglądarka: niezaufany certyfikat | Sieć/DNS podmienia ruch | **Nigdy** nie akceptuj certyfikatu; Anuluj, sprawdź inną sieć (hotspot) |
| Docker: `500 Internal Server Error … _ping` | Silnik Dockera nie działa | Zamknij Docker Desktop, `wsl --shutdown`, uruchom ponownie |
| Dependabot otwiera łatkę .NET jako kilka PR-ów (`global.json`/SDK, obrazy `sdk`/`aspnet`, pakiety NuGet) i żaden osobno nie przechodzi `check-pins` | Jedna łatka .NET zmienia naraz trzy ekosystemy, których Dependabot nie grupuje razem | Comiesięczny serwis .NET = **jeden ręczny PR** z `main` (`chore/dotnet-<wersja>`: SDK + obrazy + pakiety Microsoft razem), PR-y Dependabota zamknięte jako zastąpione – tak zrobiono w #38 (PROGRESS #25) |
| Po `docker compose up -d --build` nadal działa stary kod (zaobserwowane przed B2) | Zwykłe `up -d --build` zbudowało nowe obrazy, ale nie odtworzyło działających kontenerów | `docker compose up -d --build --force-recreate <usługi>`; sprawdź nowy `IMAGE ID` i `CREATED` w `docker compose images` |

## 9. Git – ściąga

```powershell
# Start etapu
git switch main
git pull
git switch -c feat/b1-persistence-identity
# edytuj doc/PROGRESS.md (poprzedni ☑, ten ◐, dziennik)
git add doc/PROGRESS.md
git commit -m "docs(progress): start B1"
git push -u origin HEAD

# Stan
git status
git log --oneline main..HEAD
git diff main...HEAD --stat

# Po scaleniu PR na GitHubie
git switch main
git pull
git branch -d feat/b1-persistence-identity
```

PR otwiera agent (G5) przez `gh`. Scalasz Ty na GitHubie: **Squash and merge** → **Delete branch**.
