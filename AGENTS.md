# APM – Agent Instructions

This file defines the persistent project context, development principles and technical constraints for the APM project.

These instructions apply to all implementation stages. Stage-specific prompts and the documents in `agent-docs/` provide additional requirements for individual tasks. Read only the documents your task needs (see §5).

The `doc/` directory is for the human developer (progress tracking, stage checklists, prompts). Do not read it unless a document or the task points to a file there (for example `doc/DECISIONS.md`), and never edit it unless the task explicitly asks for it.

---

## 1. Project Objective

You are working on an application called APM (Ansible Playbook Manager).

APM is an application designed to simplify the creation, validation and review of Ansible playbooks.

Writing Ansible playbooks manually in YAML can be error-prone, particularly for users unfamiliar with YAML syntax or Ansible modules. Additionally, automation changes may reach production environments without an adequate review process.

APM addresses these problems by providing:

- A graphical interface for creating Ansible playbooks through dynamically generated forms based on official Ansible module documentation.
- Live YAML generation and validation.
- A review and approval workflow with version history and audit information.
- Access to approved playbooks as downloadable YAML files.
- Access to the platform through web and mobile applications.

**Fundamental project boundary:**

APM generates, validates and manages Ansible playbooks. It does not execute playbooks against actual servers or manage infrastructure. It must not require SSH credentials or access to users' infrastructure.

Backend stages (API, database, local environment) come first. Frontend and mobile work happens only in tasks that explicitly request it (`agent-docs/implementation-stages.md`).

---

## 2. Development Principles

### 2.1 Follow the agreed architecture

- Treat the project's documentation as the source of truth for architectural and functional requirements.
- Follow the architecture and technology choices already established.
- Do not silently change agreed design decisions.
- If a requirement is ambiguous, contradictory or technically problematic, identify the issue before making assumptions that could affect the architecture.

### 2.2 Keep the implementation practical

- Prefer simple, maintainable solutions over unnecessary abstractions.
- Avoid overengineering and premature optimization.
- Do not introduce additional frameworks, libraries or architectural patterns without a clear justification.
- Keep responsibilities separated where it provides real value, without introducing unnecessary layers or complexity.

### 2.3 Respect the current implementation scope

- Implement only the functionality requested by the current stage.
- Do not independently proceed to future stages.
- Do not implement frontend, mobile or deployment functionality unless explicitly requested by the current task.
- Avoid implementing post-MVP features unless explicitly included in the current task.

### 2.4 Maintain consistency

- Follow established naming conventions, coding standards and repository structure.
- Reuse existing implementations and abstractions where appropriate.
- Avoid duplicating functionality.
- Keep configuration externalized and environment-specific.
- Never commit production credentials, secrets or sensitive configuration.

### 2.5 Security and data integrity

- Apply secure development practices from the beginning.
- Validate and authorize operations on the backend; never rely exclusively on client-side restrictions.
- Enforce business rules and data integrity at the appropriate application and database levels.
- Treat user-provided input and external process output as untrusted.
- Never expose credentials, tokens or sensitive configuration in logs or API responses.

### 2.6 Non-negotiable rules

These rules protect the core of the product. Do not change them without an explicit decision by the team.

1. **No execution.** Nothing in APM runs a playbook, opens SSH connections or stores infrastructure credentials. Ansible is used only for `ansible-doc`, `--syntax-check` and `ansible-lint`.
2. **Isolated Ansible tooling.** Ansible processes run only in the separate tooling service (no database access, no secrets, no internet), never in the API process.
3. **Literal values.** Every user-provided string in generated YAML is tagged `!unsafe` – except a string that Ansible's YAML 1.1 resolvers would read as another type (e.g. `"0644"`, `"yes"`, `""`) and that consists only of `[A-Za-z0-9 \t._:+~<=-]` (plus at most one trailing `\n`): it is double-quoted without the tag, because ansible-core re-resolves `!unsafe` scalars as plain and such text cannot contain a template marker (D-17, ansible-integration.md §5.2). Conditions are structured (`fact`/`operator`/`value`); free-form Jinja is never accepted.
4. **Backend is the source of truth.** Business rules and permissions live in the backend; clients render `allowedActions` returned by the API.
5. **Contract first.** `agent-docs/reference/openapi.yaml` defines the API (and `reference/schema.sql` the database). A change to either is made first, in a **separate documentation PR** (branch `docs/<short-name>`, `doc/WORKFLOW.md` G4) that is merged before the stage continues; a stage PR never changes `agent-docs/reference/`. If a stage needs such a change, stop and report it.
6. **Immutable history.** Submitted versions, reviews, validation runs and audit events are never modified or deleted.
7. **Separation of duties.** The reviewer of a version is never its author – this applies to Admin too.

---

## 3. Technology Stack

The following technologies and architectural choices are established project requirements.

| Area | Technology |
|---|---|
| Backend API | ASP.NET Core / .NET 10 |
| Database | PostgreSQL 18 |
| ORM | Entity Framework Core with Npgsql |
| Authentication and identity | Keycloak 26 (OIDC) |
| API communication | REST / JSON |
| API documentation | OpenAPI (contract in `agent-docs/reference/openapi.yaml`) |
| Ansible integration | ansible-core 2.22 and ansible-lint 26 (exact pins in `agent-docs/ansible-integration.md`) |
| Ansible process execution | CliWrap (inside the Ansible tooling service) |
| YAML generation | YamlDotNet |
| Web frontend | Angular 22 + Angular Material |
| Mobile application | React Native (Expo) |
| Containerization | Docker |
| Local orchestration | Docker Compose |
| CI | GitHub Actions |

### 3.1 Backend architecture

- Use a pragmatic Clean Architecture approach with separate Domain, Application, Infrastructure and API projects, plus a separately deployed Ansible tooling service (`agent-docs/architecture.md`).
- The API acts as a resource server. It validates access tokens issued by Keycloak and does not implement its own authentication or issue tokens.
- Use Entity Framework Core for application database access.
- Use PostgreSQL as the persistent application database.
- The backend is the central interface through which all clients interact with APM.

### 3.2 Solution and repository structure

- The entire APM solution is maintained in a single Git repository (monorepo).
- Each major application component is maintained as a separate project within the repository:
    - **Backend** – ASP.NET Core Web API and supporting backend projects (incl. the Ansible tooling service, EF Core migrations and the backend Dockerfiles) in `./backend`.
    - **Web frontend** – browser-based application consuming the backend API, in `./web`.
    - **Mobile application** – mobile client consuming the same backend API, in `./mobile`.
- Components should maintain clear boundaries and independent responsibilities.
- Each component is responsible for its own implementation, dependencies, configuration and tests.
- Shared contracts, libraries and code should only be introduced where there is a clear benefit. Avoid unnecessary coupling between components.
- Repository-level configuration and documentation (`docker-compose.yml`, `.env.example`, `docker/` with the PostgreSQL init script and the Keycloak realm import, `AGENTS.md`, `agent-docs/`) are maintained centrally.

### 3.3 Authentication

- Keycloak is the central identity provider.
- Application roles are managed through Keycloak realm roles: `Author`, `Reviewer` and `Admin`.
- External identity providers (e.g. Microsoft Entra ID) are **out of the current scope** (`doc/DECISIONS.md` D-01). If added later, they are configured in Keycloak only; the API trusts Keycloak tokens and nothing else.

### 3.4 Ansible integration

- Use official Ansible documentation exposed through `ansible-doc` as the source of module definitions.
- Use `ansible-core` for playbook syntax validation and `ansible-lint` for additional validation.
- Generate YAML on the backend using YamlDotNet.
- Execute Ansible-related processes through CliWrap in the isolated tooling service, with timeouts and sanitized output handling.

### 3.5 Database and containerization

- The development environment is containerized and orchestrated with Docker Compose.
- One PostgreSQL instance with separate databases (and users) for the APM application and Keycloak.
- Containers communicate through Docker networking (service names), not localhost addresses.

---

## 4. Persistent Agent Working Rules

These rules apply whenever working on the project:

1. **Inspect before modifying.** Examine the existing repository and relevant files before making changes. Do not assume that the repository is empty or that previously implemented functionality can be replaced.
2. **Read relevant documentation.** Before implementation, read the documents referenced by the current task (§5). Do not rely solely on the implementation prompt.
3. **Respect stage boundaries.** Implement only the requested stage and its acceptance criteria.
4. **Preserve existing work.** Avoid unnecessary rewrites, deletions or changes to unrelated components.
5. **Explain important decisions.** When a technical decision is not explicitly covered by the documentation, use reasonable engineering judgment and document decisions that materially affect the architecture.
6. **Verify changes.** Run the relevant builds, checks and tests available for the current stage. Do not claim that something works unless it has been verified.
7. **Keep documentation synchronized.** Update relevant documentation when implementation changes introduce or modify technical decisions, configuration or usage instructions. Schema changes update `reference/schema.sql` and API changes update `reference/openapi.yaml` – always in a separate documentation PR merged first (§2.6 rule 5), never in the stage PR.
8. **Report completion clearly.** At the end of each task, summarize:
    - What was implemented.
    - Which files or components were created or modified.
    - What verification was performed and its results.
    - Any known limitations, outstanding issues or decisions requiring human input.

9. **Files and encoding.** Write every text file as UTF-8 **without BOM** with LF line endings (`.gitattributes` and `.editorconfig` enforce this; only `*.bat`, `*.cmd`, `*.ps1` use CRLF). In PowerShell use `[IO.File]::WriteAllText(path, text, [Text.UTF8Encoding]::new($false))`, not `Out-File` / `Set-Content -Encoding utf8`.
10. **Git.** Work only on the branch of the current stage. Never commit or push to `main`, never force-push, never rewrite history. Never commit `.env`, build output (`bin/`, `obj/`, `dist/`, `node_modules/`) or test results. Before any commit, show the list of files and wait for confirmation.

If a task cannot be completed within its defined scope, explain why rather than silently expanding the scope or implementing an unrequested workaround.

---

## 5. Documentation Map

| Document | Read when you… |
|---|---|
| `agent-docs/project-overview.md` | need the product purpose, scope and non-goals |
| `agent-docs/architecture.md` | create projects, add dependencies, decide where code belongs; key decisions (AD-n, §4) |
| `agent-docs/backend-architecture.md` | write backend code: layering, repositories/unit of work, authorization, validation, logging, async, concurrency, testing conventions |
| `agent-docs/database.md` + `reference/schema.sql` | touch entities, EF Core mappings, migrations, constraints |
| `agent-docs/authentication.md` | touch login, tokens, roles, Keycloak |
| `agent-docs/ansible-integration.md` + `reference/modules.json` | work on modules, forms, level-1 validation, YAML generation, syntax-check/lint, tooling service |
| `agent-docs/api.md` + `reference/openapi.yaml` | implement or call endpoints, errors, paging, downloads |
| `agent-docs/workflow.md` | implement state changes, permissions, `allowedActions`, audit events |
| `agent-docs/docker.md` | change containers, ports, environment, start/reset procedures |
| `agent-docs/implementation-stages.md` | start a stage, check acceptance criteria |
| `agent-docs/frontend.md` | work in `./web` |
| `agent-docs/mobile.md` | work in `./mobile` |

| `doc/DECISIONS.md` | need the reason behind a product or process decision (read only) |

When two documents disagree, stop and report the conflict instead of choosing one.
