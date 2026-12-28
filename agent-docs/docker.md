# Local Environment (Docker Compose)

> **Read this when:** you change containers, ports, environment variables, healthchecks, Dockerfiles, database initialization or the start/reset procedure.
> **Related:** [architecture.md](architecture.md) · [authentication.md §2](authentication.md#2-keycloak-realm-apm-required-configuration) (realm import) · [ansible-integration.md §7](ansible-integration.md#7-ansible-tooling-service) (tooling isolation) · [backend-architecture.md](backend-architecture.md)

This setup is for **local development only**. Production deployment is out of the MVP scope (see §9).

## 1. Services

```mermaid
flowchart LR
    subgraph host["Developer machine"]
        NG["ng serve :4200<br/>(./web, not in compose)"]
    end
    subgraph backend["network: backend"]
        PG[("postgres :5432")]
        KC["keycloak :8080<br/>mgmt :9000"]
        API["api :8080 → host 5080"]
    end
    subgraph tooling["network: tooling (internal: no internet)"]
        TOOL["ansible-tooling :8080<br/>(no host port)"]
    end
    NG -- "http://localhost:5080" --> API
    NG -- "http://localhost:8080" --> KC
    API --> PG
    KC --> PG
    API -- "http://keycloak:8080 (JWKS)" --> KC
    API -- "http://ansible-tooling:8080" --> TOOL
```

| Service | Image / build | Responsibility | Host port | Depends on (healthy) |
|---|---|---|---|---|
| `postgres` | `postgres:18.7` | Databases `apm` and `keycloak` | `127.0.0.1:5432` | – |
| `keycloak` | `quay.io/keycloak/keycloak:26.8.4` | Identity, realm `apm` imported on first start | `127.0.0.1:8080` | postgres |
| `ansible-tooling` | build `backend/docker/tooling.Dockerfile` | Runs ansible-doc / syntax-check / ansible-lint | none | – |
| `api` | build `backend/docker/api.Dockerfile` | APM backend; applies EF migrations on startup (Development only) | `127.0.0.1:5080` | postgres, keycloak (tooling is **not** a dependency, AD-15) |
| `api-mock` (profile `mock`) | `stoplight/prism:5.15.10` (pinned, `--multiprocess=false`) | Mock API from the reference contract | `127.0.0.1:4010` | – |

**Image versions are pinned to patch releases** – `postgres:18.7`, Keycloak `26.8.4`, Prism `5.15.10`, and in the Dockerfiles `mcr.microsoft.com/dotnet/sdk:10.0.405`, `mcr.microsoft.com/dotnet/aspnet:10.0.16` (= the 10.0.x framework packages of `Directory.Packages.props`) and `python:3.13.18-slim`. The SDK version is also in `backend/global.json` (`rollForward: latestFeature` – the minimum for local builds; CI and the images use exactly 10.0.405). The Testcontainers fixtures in `backend/tests` use the same `postgres:18.7` tag. Dependabot (`.github/dependabot.yml`) proposes updates weekly, one file per PR; pins that live in several files must change in the same PR – the postgres tag (compose + both fixtures), the SDK (`global.json` + both Dockerfiles), and the aspnet tag (= the `Microsoft.AspNetCore.*` / `Microsoft.Extensions.*` versions). The CI `config` job (`.github/scripts/check-pins.mjs`) fails until they agree, so such a Dependabot PR is completed by hand. Major upgrades are planned changes, not Dependabot updates: Dependabot ignores majors in every ecosystem, and the `python` base image and npm `typescript` get patch updates only.

The Angular app runs on the host with `ng serve` (fast reload). Ports are bound to `127.0.0.1` so nothing is exposed to the local network. Android emulators reach host ports through `adb reverse tcp:8080 tcp:8080` and `adb reverse tcp:5080 tcp:5080` (see [mobile.md](mobile.md)).

Rule: containers talk to each other by **service name** (`postgres`, `keycloak`, `ansible-tooling`), never `localhost`. The only `localhost` URLs inside containers are the public Keycloak issuer (by design, see authentication.md §3) and the containers' own healthchecks.

The API must remain operational when Ansible Tooling is unavailable. Tooling is required only for operations that explicitly invoke it; it is not a mandatory dependency for ordinary API operation or readiness.

## 2. Repository files

```
.
├── docker-compose.yml
├── .env.example                      # committed; copy to .env (git-ignored)
├── .gitattributes                    # *.sh text eol=lf (Windows checkouts!)
├── agent-docs/
│   └── reference/
│       ├── modules.json              # source of truth for the initial module catalog
│       └── ansible-lint.yml          # source of truth for Ansible Lint configuration
├── docker/
│   ├── postgres/init/01-init.sh      # creates roles + databases on an empty volume
│   └── keycloak/
│       └── realm-apm.json            # realm import (placeholders, no secrets)
├── backend/
│   ├── .dockerignore                 # keeps host bin/ and obj/ (Windows restore assets) out of the image build context
│   ├── config/
│   │   └── modules.json              # build/runtime copy of agent-docs/reference/modules.json
│   └── docker/
│       ├── api.Dockerfile
│       ├── tooling.Dockerfile
│       └── tooling/
│           ├── ansible.cfg
│           └── ansible-lint.yml      # synchronized copy of agent-docs/reference/ansible-lint.yml
└── backend/src/Apm.AnsibleTooling/
    └── requirements.txt              # pinned Python dependencies
```

Shell scripts must have LF line endings. On Windows, Git may convert them to CRLF, and bash then fails with `$'\r': command not found` – hence `.gitattributes`.

The files under `agent-docs/reference/` are the source of truth for `modules.json` and `ansible-lint.yml`. Their copies under `backend/` exist because Docker build contexts are restricted to `./backend`. When either source file changes, update its backend copy in the same change; the CI `config` job fails otherwise.

## 3. `docker-compose.yml`

```yaml
name: apm

services:
  postgres:
    image: postgres:18.7
    environment:
      POSTGRES_USER: postgres
      POSTGRES_PASSWORD: ${POSTGRES_PASSWORD:?set POSTGRES_PASSWORD in .env}
      APM_DB_PASSWORD: ${APM_DB_PASSWORD:?set APM_DB_PASSWORD in .env}
      KEYCLOAK_DB_PASSWORD: ${KEYCLOAK_DB_PASSWORD:?set KEYCLOAK_DB_PASSWORD in .env}
    volumes:
      - pgdata:/var/lib/postgresql          # PostgreSQL 18 images: mount the parent directory
      - ./docker/postgres/init:/docker-entrypoint-initdb.d:ro
    ports:
      - "127.0.0.1:5432:5432"
    healthcheck:
      # TCP, not the Unix socket: during first-time init the temporary server listens only on the socket,
      # so a socket check could pass before docker-entrypoint-initdb.d has finished.
      test: ["CMD-SHELL", "pg_isready -h 127.0.0.1 -U postgres -d postgres"]
      interval: 5s
      timeout: 3s
      retries: 20
    networks: [backend]

  keycloak:
    image: quay.io/keycloak/keycloak:26.8.4
    command: ["start-dev", "--import-realm"]
    environment:
      KC_DB: postgres
      KC_DB_URL: jdbc:postgresql://postgres:5432/keycloak
      KC_DB_USERNAME: keycloak
      KC_DB_PASSWORD: ${KEYCLOAK_DB_PASSWORD:?}
      KC_HOSTNAME: http://localhost:8080
      KC_HOSTNAME_BACKCHANNEL_DYNAMIC: "true"
      KC_HEALTH_ENABLED: "true"
      KC_BOOTSTRAP_ADMIN_USERNAME: ${KC_BOOTSTRAP_ADMIN_USERNAME:-admin}
      KC_BOOTSTRAP_ADMIN_PASSWORD: ${KC_BOOTSTRAP_ADMIN_PASSWORD:?set KC_BOOTSTRAP_ADMIN_PASSWORD in .env}
      KC_DEV_USERS_PASSWORD: ${KC_DEV_USERS_PASSWORD:?set KC_DEV_USERS_PASSWORD in .env}   # used by realm-apm.json placeholders
    volumes:
      - ./docker/keycloak/realm-apm.json:/opt/keycloak/data/import/realm-apm.json:ro
    ports:
      - "127.0.0.1:8080:8080"
    depends_on:
      postgres: { condition: service_healthy }
    healthcheck:
      # /dev/tcp is a Bash feature; invoke Bash explicitly. Match the status line: /health/ready answers 503 when DOWN,
      # and a DOWN body can still contain "UP" for individual checks.
      test: ["CMD", "bash", "-c", "exec 3<>/dev/tcp/127.0.0.1/9000 && printf 'GET /health/ready HTTP/1.1\\r\\nHost: localhost\\r\\nConnection: close\\r\\n\\r\\n' >&3 && grep -q '^HTTP/1.1 200' <&3"]
      interval: 10s
      timeout: 5s
      retries: 30
      start_period: 30s
    networks: [backend]

  ansible-tooling:
    build:
      context: ./backend
      dockerfile: docker/tooling.Dockerfile
      target: runtime   # explicit: the Dockerfile also has a tests stage (§6)
    # Safeguard: an init process as PID 1 reaps any orphaned tool process after a timeout kills a process tree, so
    # zombies can never count against pids_limit (§3, #16).
    init: true
    user: "10001:10001"
    read_only: true
    tmpfs:
      - /tmp:size=64m,mode=1777
      - /work:size=64m,uid=10001,gid=10001,mode=0700
    cap_drop: [ALL]
    security_opt: ["no-new-privileges:true"]
    pids_limit: 128
    mem_limit: 768m
    cpus: 1.0
    environment:
      ASPNETCORE_HTTP_PORTS: "8080"
      Tooling__WorkRoot: /work
      Tooling__ProcessTimeoutSeconds: "30"          # 2 × this + 10 s slot wait (two processes per validation) must stay below the API's Tooling__TimeoutSeconds (75 s, api.md §9)
      Tooling__MaxConcurrentValidations: "2"
    healthcheck:
      test: ["CMD", "python3", "-c", "import urllib.request; urllib.request.urlopen('http://127.0.0.1:8080/health', timeout=3)"]
      interval: 10s
      timeout: 5s
      retries: 10
      start_period: 20s   # the startup version probe runs before the service listens
    networks: [tooling]

  api:
    build:
      context: ./backend
      dockerfile: docker/api.Dockerfile
    # Non-root (USER APP_UID in the image), read-only root filesystem, no capabilities. .NET writes only to /tmp
    # (diagnostics IPC socket, temp files); nothing else needs to be writable (docker.md §3).
    read_only: true
    tmpfs:
      - /tmp:size=64m,mode=1777
    cap_drop: [ALL]
    security_opt: ["no-new-privileges:true"]
    environment:
      ASPNETCORE_ENVIRONMENT: Development
      Database__ApplyMigrationsOnStartup: "true"   # honoured only in Development (AD-12)
      Database__SeedDataOnStartup: "true"          # honoured only in Development (AD-12, database.md §9)
      ConnectionStrings__Apm: Host=postgres;Port=5432;Database=apm;Username=apm;Password=${APM_DB_PASSWORD:?}
      Auth__Issuer: http://localhost:8080/realms/apm
      Auth__MetadataAddress: http://keycloak:8080/realms/apm/.well-known/openid-configuration
      Auth__Audience: apm-api
      Auth__RequireHttpsMetadata: "false"
      Tooling__BaseUrl: http://ansible-tooling:8080
      Cors__AllowedOrigins__0: http://localhost:4200
    ports:
      - "127.0.0.1:5080:8080"
    depends_on:
      postgres: { condition: service_healthy }
      keycloak: { condition: service_healthy }
    healthcheck:
      # Liveness on purpose (docker.md §3): compose waits for postgres/keycloak itself; readiness would mark the API
      # unhealthy while the database is briefly unavailable, although the process is fine.
      test: ["CMD", "curl", "-fsS", "http://127.0.0.1:8080/health/live"]
      interval: 10s
      timeout: 5s
      retries: 10
    networks: [backend, tooling]

  api-mock:
    image: stoplight/prism:5.15.10   # pinned for reproducibility; 5.15.x crashes in multiprocess mode (TypeError isPrimary), hence --multiprocess=false
    profiles: [mock]
    command: ["mock", "-h", "0.0.0.0", "-p", "4010", "--multiprocess=false", "/contract/openapi.yaml"]
    volumes:
      - ./agent-docs/reference/openapi.yaml:/contract/openapi.yaml:ro
    ports:
      - "127.0.0.1:4010:4010"

networks:
  backend: {}
  tooling:
    internal: true      # no route to the internet; only api and ansible-tooling are attached

volumes:
  pgdata: {}
```

(`docker compose config` must parse this file without errors when the required `.env` values are present; the CI `config` job runs `docker compose --env-file .env.example --profile mock config -q`.)

Service settings worth knowing:

- **`api` hardening:** non-root (`USER $APP_UID` in the image), `read_only: true` with a `tmpfs` only for `/tmp` (the .NET runtime writes its diagnostics IPC socket and temporary files there; the API writes nothing else – no data-protection keys, no files), `cap_drop: [ALL]`, `no-new-privileges`. Expected at startup: three DataProtection warnings (`EphemeralXmlRepository[50]`, `XmlKeyManager[59]`, `XmlKeyManager[35]`) – ASP.NET Core loads a key ring although APM protects nothing (bearer tokens only, no cookies or antiforgery), and with no writable home directory it keeps the keys in memory. Harmless; they matter only if a feature that uses DataProtection is ever added.
- **`api` healthcheck uses `/health/live` on purpose.** Compose already starts the API only after `postgres` and `keycloak` are healthy, and nothing depends on `api` being healthy. Readiness (`/health/ready`, database) would mark the container unhealthy whenever the database is briefly unavailable although the process is fine; `/health/ready` stays the endpoint for checking the database (§7.3).
- **`ansible-tooling`** has `start_period: 20s`: the service reads the Ansible versions with a Python process before it listens (ansible-integration.md §7.1).
- **`ansible-tooling` runs with `init: true`:** Docker's init process (`docker-init`) is PID 1 and the service its child. A timeout kills the whole tool process tree (ansible-integration.md §7.2). Observed in B4 (the #16 test, with and without `--init`): no process of the killed tree remains, not even as a zombie. `init: true` is kept as a safeguard: an init process as PID 1 reaps any orphan regardless of how the .NET runtime handles child processes, so zombies can never accumulate against `pids_limit`. The tooling tests run with `docker run --init` to match (§6).
- **Development-only choices** (not hardened on purpose, §9): the API image contains `curl` only for its healthcheck; `api-mock` (Prism) runs as the image's default user on the default network without hardening or healthcheck – it serves only the contract examples on `127.0.0.1:4010`.

The `tooling` network is internal. Only the API and Ansible Tooling are attached to it. Do not attach Ansible Tooling to the `backend` network.

The API does not declare a health-based startup dependency on Ansible Tooling. Tooling availability is checked when an operation actually needs it.

## 4. Environment variables and secrets

`.env.example` (committed – development values only):

```dotenv
# PostgreSQL superuser and application users (development only)
POSTGRES_PASSWORD=change-me-postgres
APM_DB_PASSWORD=change-me-apm
KEYCLOAK_DB_PASSWORD=change-me-keycloak

# Keycloak
KC_BOOTSTRAP_ADMIN_USERNAME=admin
KC_BOOTSTRAP_ADMIN_PASSWORD=change-me-keycloak-admin
KC_DEV_USERS_PASSWORD=dev
```

- `.env` is git-ignored; real values never go into the repository, the realm file, Dockerfiles or logs.
- Application settings use the .NET convention `Section__Key` (e.g. `Auth__Issuer` → `Auth:Issuer`).
- The `ansible-tooling` container receives **no** secrets.

## 5. Initialization

- **PostgreSQL** runs `docker/postgres/init/01-init.sh` only when the data volume is empty:
  ```bash
  #!/bin/bash
  # Runs once, on an empty data volume (docker-entrypoint-initdb.d).
  set -euo pipefail
  psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname postgres \
       -v apm_pw="$APM_DB_PASSWORD" -v kc_pw="$KEYCLOAK_DB_PASSWORD" <<'EOSQL'
  CREATE ROLE apm LOGIN PASSWORD :'apm_pw';
  CREATE DATABASE apm OWNER apm;
  REVOKE ALL ON DATABASE apm FROM PUBLIC;
  CREATE ROLE keycloak LOGIN PASSWORD :'kc_pw';
  CREATE DATABASE keycloak OWNER keycloak;
  REVOKE ALL ON DATABASE keycloak FROM PUBLIC;
  EOSQL
  ```

  (Tested: passwords containing quotes are handled; user `apm` can create tables in `apm`.) Changing this script has no effect on an existing volume – reset (§7).

- **APM schema:** in this Development setup the API applies pending EF Core migrations on startup (`ASPNETCORE_ENVIRONMENT=Development` + `Database__ApplyMigrationsOnStartup=true`, AD-12), before it reports ready. Outside Development the flag is ignored and migrations are a deliberate deployment step (EF migration bundle, see `database.md` §7).
- **APM initial data:** with `Database__SeedDataOnStartup=true` (Development only, AD-12) the API seeds according to `database.md` §9: the host groups `web`, `database`, `monitoring` synchronously after migrations; then, in the background, the initial module catalog from `backend/config/modules.json` – only when the catalog is empty, retried up to 6 times 10 s apart while `ansible-tooling` is still starting. A failed import is logged and does not stop the API. This is a one-time bootstrap operation, not an automatic overwrite mechanism.
- **Keycloak** imports `realm-apm.json` on the first start; an existing realm is skipped (changes made in the admin console persist in the `keycloak` database until a reset).
- **Modules:** after the initial catalog import, an Admin uses *Import modules* for subsequent deliberate refreshes. The API must not overwrite the catalog on every startup.

## 6. Dockerfiles (outline)

`backend/docker/api.Dockerfile`
```dockerfile
FROM mcr.microsoft.com/dotnet/sdk:10.0.405 AS build
WORKDIR /src
COPY . .
# NuGet Audit runs in CI and local builds, not here: a newly published advisory must not stop the environment from starting.
RUN dotnet publish src/Apm.Api/Apm.Api.csproj -c Release -p:NuGetAudit=false -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0.16
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .
# modules.json is read at runtime from Modules:ConfigPath (default config/modules.json); publish does not include it.
COPY --from=build /src/config/modules.json /app/config/modules.json
USER $APP_UID
ENTRYPOINT ["dotnet", "Apm.Api.dll"]
```

`backend/docker/tooling.Dockerfile`
```dockerfile
# Stages: build → tests-build → base → tests | runtime.
# Compose builds `runtime` explicitly (target: runtime); `tests` runs Apm.AnsibleTooling.Tests inside the tooling image
# (docker.md §6). Only the stages a target needs are built, so a runtime build never publishes the tests.
FROM mcr.microsoft.com/dotnet/sdk:10.0.405 AS build
WORKDIR /src
COPY . .
# NuGet Audit runs in CI and local builds, not here (see api.Dockerfile).
RUN dotnet publish src/Apm.AnsibleTooling/Apm.AnsibleTooling.csproj -c Release -p:NuGetAudit=false \
    -r linux-x64 --self-contained true -p:InvariantGlobalization=true -o /app

FROM build AS tests-build
RUN dotnet publish tests/Apm.AnsibleTooling.Tests/Apm.AnsibleTooling.Tests.csproj -c Release -p:NuGetAudit=false \
    -r linux-x64 --self-contained true -p:InvariantGlobalization=true -o /tests

FROM python:3.13.18-slim AS base
ENV PIP_NO_CACHE_DIR=1 PIP_DISABLE_PIP_VERSION_CHECK=1 DOTNET_EnableDiagnostics=0
RUN apt-get update && apt-get install -y --no-install-recommends libstdc++6 && rm -rf /var/lib/apt/lists/*
COPY src/Apm.AnsibleTooling/requirements.txt /tmp/requirements.txt
# ansible-core==2.22.0, ansible-lint==26.11.0
RUN pip install -r /tmp/requirements.txt && rm /tmp/requirements.txt
# The tooling user must exist in /etc/passwd (Ansible looks the user up).
RUN useradd --uid 10001 --no-create-home --home-dir /nonexistent --shell /usr/sbin/nologin apm
COPY docker/tooling/ansible.cfg /etc/apm/ansible.cfg
COPY docker/tooling/ansible-lint.yml /etc/apm/ansible-lint.yml

# Tooling tests against the real Ansible installation. APM_ANSIBLE_TESTS=1 enables the tests that need ansible;
# the content root variable lets WebApplicationFactory host the service from the published test directory.
FROM base AS tests
COPY --from=tests-build /tests /tests
ENV APM_ANSIBLE_TESTS=1 ASPNETCORE_TEST_CONTENTROOT_APM_ANSIBLETOOLING=/tests
USER 10001:10001
WORKDIR /tests
ENTRYPOINT ["/tests/Apm.AnsibleTooling.Tests"]

FROM base AS runtime
COPY --from=build /app /app
USER 10001:10001
WORKDIR /app
ENTRYPOINT ["/app/Apm.AnsibleTooling"]
```

Running the tooling tests inside the image (since B2; the CI `tooling` job does exactly this on every PR, plus a runtime-image hygiene check: no `/tests`, no `*Tests*.dll`). The `tests` stage is built only on request; compose builds `runtime` (`target: runtime`), which contains no test binaries. Run from the repository root in Git Bash (`MSYS_NO_PATHCONV=1` keeps Git Bash from rewriting the container paths):

```bash
docker build -f backend/docker/tooling.Dockerfile --target tests -t apm-tooling-tests backend
MSYS_NO_PATHCONV=1 docker run --rm --init --network none --user 10001:10001 \
  --tmpfs /tmp apm-tooling-tests
```

On the host (and in the CI `backend` job) the tests that need Ansible are skipped; they run only where `APM_ANSIBLE_TESTS=1` (set by the `tests` stage) – locally with the commands above, in CI in the `tooling` job.

Notes:

- The tooling user **must exist in `/etc/passwd`** (Ansible looks the user up).
- The tooling user has no home directory (`/nonexistent`), and Compose sets no `HOME`: the service gives every request its own `HOME` inside its work directory `/work/<guid>/` ([ansible-integration.md §7.2](ansible-integration.md#72-process-execution-cliwrap)). The `/work` tmpfs (64 MB) therefore also holds these directories; they stay practically empty (**verified**: 0 KB after syntax-check and lint, only empty `~/.ansible` directories), so the size is unchanged.
- `ansible.cfg` sets `local_tmp = /tmp/ansible-local` and nothing else that matters for static checks.
- `ansible-lint.yml` must remain synchronized with `agent-docs/reference/ansible-lint.yml`.
- `modules.json` must remain synchronized with `agent-docs/reference/modules.json`. The API reads it at runtime from `Modules:ConfigPath` (default `config/modules.json`, relative to the app directory), so the API image copies it to `/app/config/` – `dotnet publish` alone would not include it. The CI `config` job fails when either backend copy differs from its `agent-docs/reference/` source.
- `dotnet publish` runs with `-p:NuGetAudit=false` in both Dockerfiles: the audit runs in CI and in local `dotnet build` (backend-architecture.md §18.3), and a newly published advisory must not stop the environment from starting.
- For faster builds, copy `*.csproj` files and run `dotnet restore` before `COPY . .` – optional optimization.
- The Python image (`python:3.13.18-slim`) ships Python 3.13 as required by `ansible-core` 2.22.
- `requirements.txt` pins `ansible-core==2.22.0` and `ansible-lint==26.11.0`.

The API image must not include Ansible, Ansible Lint or CliWrap-based process execution. Only `Apm.AnsibleTooling` runs Ansible command-line processes.

## 7. Everyday commands

| Goal | Command |
|---|---|
| First start | `cp .env.example .env` → edit values → `docker compose up -d --build --force-recreate` (the API migrates the database on startup) |
| Status | `docker compose ps` |
| Logs | `docker compose logs -f api` (or `keycloak`, `ansible-tooling`) |
| Rebuild after backend changes | `docker compose up -d --build --force-recreate api ansible-tooling` (`--force-recreate`: a plain `--build` can leave a container on the old image) |
| Stop (keep data) | `docker compose stop` / `docker compose down` |
| **Reset everything** (DB, realm) | `docker compose down -v` then `docker compose up -d --build --force-recreate` |
| Mock API for frontend work | `docker compose --profile mock up -d api-mock` → `http://localhost:4010` |
| Smoke test | Get a token (authentication.md §2) → `curl -H "Authorization: Bearer $T" http://localhost:5080/api/v1/me` |

### 7.1 Database migrations

Nothing to do in the normal flow: `docker compose up -d --build --force-recreate` starts the API, which applies pending migrations (AD-12) and then runs the idempotent development seeding (host groups; then, in the background, the module import if the catalog is empty, with bounded retries while the tooling service starts – `database.md` §9).

Optional – applying or creating migrations from the host (needs the .NET 10 SDK; `dotnet-ef` is pinned in `backend/.config/dotnet-tools.json`, install it once with `dotnet tool restore` in `backend/`). The container connection string uses `Host=postgres`, which the host cannot resolve, so pass a host connection string:

```bash
cd backend
ConnectionStrings__Apm="Host=localhost;Port=5432;Database=apm;Username=apm;Password=<APM_DB_PASSWORD>" \
dotnet ef database update \
  --project src/Apm.Infrastructure/Apm.Infrastructure.csproj \
  --startup-project src/Apm.Api/Apm.Api.csproj
```

### 7.2 Reset only the APM database

This procedure removes APM application data but preserves the Keycloak database, realm and development users.

```bash
docker compose exec postgres psql -U postgres -d postgres \
  -c "DROP DATABASE IF EXISTS apm WITH (FORCE);"

docker compose exec postgres psql -U postgres -d postgres \
  -c "CREATE DATABASE apm OWNER apm;"

docker compose exec postgres psql -U postgres -d postgres \
  -c "REVOKE ALL ON DATABASE apm FROM PUBLIC;"
```

Then restart the API; it re-applies all migrations to the empty database:

```bash
docker compose restart api
```

### 7.3 Reset the complete environment

```bash
docker compose down -v
docker compose up -d --build --force-recreate
```

This removes both databases, including all APM data and the Keycloak realm/users. It is destructive.

Useful URLs: Keycloak admin `http://localhost:8080/admin` · API health `http://localhost:5080/health/ready` · API OpenAPI `http://localhost:5080/openapi/v1.json` (from stage B6; until then there is no generated document – operationIds are checked by `EndpointNameTests`, api.md §2) · web `http://localhost:4200`.

## 8. Troubleshooting

| Symptom | Cause / fix |
|---|---|
| API returns 401 for every token, log says issuer invalid | `Auth__Issuer` must be exactly the `iss` of the token (`http://localhost:8080/realms/apm`); check `KC_HOSTNAME` |
| API cannot fetch signing keys | `Auth__MetadataAddress` must use `keycloak:8080`; `KC_HOSTNAME_BACKCHANNEL_DYNAMIC=true` must be set |
| Realm changes in `realm-apm.json` ignored | Realm already exists → reset Keycloak database/volume or apply the change in the admin console |
| Init script changes ignored | Volume not empty → reset (§7) |
| `$'\r': command not found` | CRLF line endings in a `.sh` file → `.gitattributes`, re-checkout |
| Tooling: "No such user" / `getpwuid` errors | Container user not in `/etc/passwd` → use the Dockerfile above |
| Tooling cannot write to its home directory | The home directory is `/work/<guid>/home`: verify the `/work` tmpfs mount, its UID/GID `10001` ownership and free space |
| Tooling unavailable or times out | Check the tooling container health, API-to-tooling URL and internal network membership. Ordinary API operations should remain available. |
| API readiness fails | Check API initialization, PostgreSQL connectivity and the migration log lines at API startup (`docker compose logs api`). Tooling availability is not a readiness requirement. |
| Port 5432 / 8080 already in use | Stop the local service or change the host part of the port mapping |

## 9. Not for production

The following are deliberately development-only: `start-dev`, HTTP without TLS, `RequireHttpsMetadata=false`, the `apm-dev-cli` client and test users, `.env` secrets.

A future `deployment.md` would cover TLS termination, `kc.sh start` with a fixed hostname, production secret storage, migration bundles and backups.