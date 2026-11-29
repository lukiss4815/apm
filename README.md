# APM – Ansible Playbook Manager

Konfigurator playbooków Ansible z procesem recenzji i zatwierdzania. Playbooki powstają z formularzy
(bez ręcznego pisania YAML), są walidowane przez `ansible-playbook --syntax-check` i `ansible-lint`,
recenzowane przez drugą osobę i pobierane jako zatwierdzone pliki YAML. APM **nie uruchamia**
playbooków.

Stack: ASP.NET Core (.NET 10), PostgreSQL 18, Keycloak 26, Angular 22, React Native (Expo),
Docker Compose, GitHub Actions.

## Gdzie co jest

| Ścieżka | Zawartość |
|---|---|
| `AGENTS.md` | Zasady dla agenta AI (Claude Code czyta je przez `CLAUDE.md`) |
| `agent-docs/` | Specyfikacja: architektura, baza, API, workflow, Docker, etapy |
| `agent-docs/reference/` | Kontrakt API (`openapi.yaml`), docelowy schemat bazy (`schema.sql`), katalog modułów, konfiguracja lint, przykład wzorcowy |
| `doc/PROGRESS.md` | **Stan projektu** – który etap jest zrobiony, w toku, następny |
| `doc/WORKFLOW.md` | Jak prowadzić etap z agentem: pętla, listy kontrolne, prompty ogólne, czego nie akceptować |
| `doc/stages/` | Jeden plik na etap: prompt, follow-upy, lista „przed/po”, ręczna weryfikacja, wynik |
| `doc/DECISIONS.md` | Rejestr decyzji (co, dlaczego, kiedy) |
| `doc/BACKLOG.md` | Pomysły i rzeczy odłożone poza MVP |
| `backend/`, `web/`, `mobile/` | Kod – powstaje etap po etapie |

## Szybki start (po etapie B0)

```powershell
Copy-Item .env.example .env   # uzupełnij hasła
docker compose up -d --build --force-recreate
docker compose ps             # wszystko (healthy)
```

Szczegóły: `agent-docs/docker.md`.
