# P0 – Przygotowanie (nowe repozytorium)

[PROGRESS](../PROGRESS.md) · [WORKFLOW](../WORKFLOW.md) · [B0](01-B0-srodowisko.md) →

| Wymaga | Gałąź | Wysiłek | Przegląd |
|---|---|---|---|
| – | `main` (jedyny commit bezpośrednio do `main`) | low | – |

## Co robi

Zakładasz nowe, puste repozytorium, wrzucasz do niego dokumentację v2, tagujesz kontrakt i
sprawdzasz, czy komputer jest gotowy. Kodu jeszcze nie ma. Prawie wszystko robisz sam – agent tylko
sprawdza środowisko.

## Przed

- [ ] Zainstalowane: Docker Desktop (backend WSL2), .NET 10 SDK, Node.js 24 LTS (min. 22.12), Git, GitHub CLI, PowerShell 7.
  ```powershell
  'Docker.DockerDesktop','Microsoft.DotNet.SDK.10','OpenJS.NodeJS.LTS','Git.Git','GitHub.cli','Microsoft.PowerShell' |
    ForEach-Object { winget install --id $_ -e --accept-source-agreements --accept-package-agreements }
  ```
- [ ] `git config --global core.autocrlf false`
- [ ] `git config --global user.name "Łukasz Zarębski"` i `git config --global user.email "<adres z GitHuba>"`
- [ ] `gh auth login` (GitHub.com → HTTPS → przeglądarka) i `gh auth status` pokazuje zalogowanie.
- [ ] Stare repozytorium: wszystko, czego potrzebujesz, jest w paczce v2 (dokumenty) – kod nie jest przenoszony (D-02).

### Kroki (Ty)

1. **Nowe repo na GitHubie:** *New repository* → nazwa np. `apm` → **bez** README, `.gitignore` i licencji
   (są w paczce) → *Create*.
   - Publiczne repo: ochrona gałęzi działa za darmo.
   - Prywatne repo: ochrona gałęzi wymaga GitHub Pro (darmowe np. w GitHub Student Developer Pack).
     Bez niej pilnuje Cię tylko zasada AGENTS.md §4.10 i Twoja dyscyplina.
2. **Klon i pliki:**
   ```powershell
   cd $HOME\Documents\GitHub
   gh repo clone <twój-login>/apm
   cd apm
   # rozpakuj zawartość paczki apm-docs-v2.zip do tego folderu (AGENTS.md ma być w katalogu głównym)
   Get-ChildItem -Force            # .gitattributes, .gitignore, .editorconfig, AGENTS.md, CLAUDE.md, agent-docs, doc …
   Test-Path .env                  # musi być False
   ```
3. **Pierwszy commit (jedyny wprost do `main`):**
   ```powershell
   git add .
   git status                      # sprawdź listę – żadnego .env
   git commit -m "docs: agent documentation v2 (no external IdP, D-01)"
   git push -u origin main
   git tag contract-v1
   git push origin contract-v1
   ```
4. **Kontrola końców linii:** `git ls-files --eol | Select-String "w/crlf"` – pusto (poza `*.ps1/*.bat/*.cmd`, jeśli są).
5. **Ochrona `main`** (jeśli dostępna): *Settings → Rules → Rulesets → New branch ruleset* → target
   `main` → *Restrict deletions*, *Block force pushes*, *Require a pull request before merging*
   (0 wymaganych zatwierdzeń – pracujesz sam). Wymagany status CI dodasz po B0.
   *Settings → General → Pull Requests*: zostaw tylko **Allow squash merging**, włącz
   **Automatically delete head branches**.
6. **Stare repo:** daj znać koledze, że stare repo zostaje tylko do wglądu; potem *Settings → Archive this repository*.
7. **VS Code i GitHub Desktop:**
   - VS Code: *File → Open Folder* → folder repo → *Trust*. Terminal: *Terminal → New Terminal* (PowerShell, ścieżka kończy się na `\apm`).
   - *Ctrl+Shift+P → Preferences: Open Workspace Settings (JSON)* i *Extensions: Configure Recommended Extensions (Workspace Folder)* – treść w `.vscode/settings.json` i `.vscode/extensions.json` (są w repo od startu B0). Zainstaluj polecane rozszerzenia (*Extensions → filtr @recommended*).
   - GitHub Desktop: *File → Add local repository* → folder repo. Służy tylko do podglądu zmian – commity robi agent albo terminal. Ostrzeżenie o niezaufanym certyfikacie → *Cancel*, nigdy nie akceptuj.
8. **Claude Code:** w terminalu VS Code uruchom `claude`. Sprawdź, czy agent
   czyta zasady: zapytaj `What does rule 10 in AGENTS.md §4 say?` – ma streścić zasady Gita.
9. **Kontrola środowiska** – prompt poniżej (w zwykłym trybie, nie planowania).

## Prompt (zwykły tryb, nie planowania)

```text
Check that this machine is ready to build APM. Run and report the output of: docker version,
docker compose version, dotnet --list-sdks, node --version, npm --version, git --version,
gh --version, gh auth status, git config --get core.autocrlf, $PSVersionTable.PSVersion.
Compare with the requirements in AGENTS.md §3 and agent-docs/docker.md (Docker Compose, .NET 10 SDK,
Node.js LTS for Angular 22, core.autocrlf=false). Also check that ports 5432, 8080, 5080, 4010 and
4200 are free (Get-NetTCPConnection -State Listen). List anything missing or wrong, with the exact
fix. Do not install or change anything yourself.
```

## Po

- [ ] Repo na GitHubie ma pliki z paczki; tag `contract-v1` jest widoczny w *Tags*.
- [ ] Brak `.env` w repo; `git ls-files --eol` bez `w/crlf` dla plików tekstowych.
- [ ] Kontrola środowiska: nic nie brakuje, `core.autocrlf` = `false`, porty wolne.
- [ ] `gh auth status` – zalogowany.
- [ ] Ochrona `main` ustawiona (albo świadomie pominięta przy prywatnym repo bez Pro).
- [ ] VS Code: repo otwarte, ustawienia workspace i polecane rozszerzenia; GitHub Desktop: repo dodane (tylko podgląd).
- [ ] `doc/PROGRESS.md`: P0 ☑ zrobisz na starcie B0 (WORKFLOW §2 krok 2).

## Wynik (wypełnij przed scaleniem)

- **Sesje:** kontrola środowiska promptem z tego pliku (liczba sesji nie została zapisana); uzupełnione z dziennika w audycie 2026-11-29
- **PR:** – (commit startowy `1501c0c` bezpośrednio do `main`, jedyny taki)
- **Data scalenia:** 2026-11-28
- **Odstępstwa od planu / nowe decyzje (AD-…, D-…):** D-01, D-02 (nowe repo, dokumentacja v2 bez Entra ID); `.vscode/` i poprawiony plik etapu P0 trafiły do commitu startu B0
- **Weryfikacja ręczna – co sprawdziłem i wynik:** repo `lukiss4815/apm`, tag `contract-v1`, ruleset `protect-main`, tylko squash; VS Code + PowerShell 7.7 + Claude Code CLI; stary stack Dockera (projekt Compose `apm`) usunięty, porty wolne
- **Otwarte sprawy (→ `PROGRESS.md`):** #1 (archiwizacja starego repo)
