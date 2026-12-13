# Backend Architecture

> **Read this when:** implementing or modifying backend components, application services, dependency boundaries, authentication, authorization, persistence, validation, or backend-wide technical conventions.
> 
> **Precedence:** [architecture.md](architecture.md) owns the solution layout and the key decisions (AD-n, §4); this document owns backend coding conventions. If they disagree, stop and report it.
>
> **Related:** [project-overview.md](project-overview.md) · [architecture.md](architecture.md) · [database.md](database.md) · [api.md](api.md) · [authentication.md](authentication.md) · [workflow.md](workflow.md) · [docker.md](docker.md)

## 1. Purpose and Scope

This document defines the architectural structure, design principles, and technical conventions of the APM backend.

It serves as the primary architectural reference for backend implementation.

The document covers:

- Backend solution structure and project responsibilities.
    
- Application architecture and dependency boundaries.
    
- Authentication and authorization.
    
- Data access and persistence.
    
- Validation and error handling.
    
- Logging.
    
- Dependency Injection.
    
- Security and implementation conventions.
    
- Testing and operational readiness.
    

Detailed database schema, API contracts, authentication configuration, and container configuration are defined in separate documents.

The backend API must remain client-agnostic. It must not depend on a particular frontend implementation and should be reusable by web and mobile clients.

## 2. Technology Stack

|Component|Technology|
|---|---|
|Framework|ASP.NET Core|
|Runtime|.NET 10|
|Language|C#|
|Database|PostgreSQL 18|
|ORM|Entity Framework Core 10|
|Database provider|Npgsql 10.x|
|Authentication provider|Keycloak|
|Authentication protocol|OpenID Connect|
|API communication|REST / HTTPS / JSON|
|Validation|Hand-written: model binding + `[ApiController]` for request shape, level-1 validator in Application (AD-13)|
|Logging|Built-in `ILogger` with the JSON console formatter (AD-13)|
|Dependency Injection|Built-in ASP.NET Core DI|
|Unit testing|xUnit|
|Integration testing|`WebApplicationFactory` + Testcontainers (`postgres:18.7`, the compose tag)|
|Ansible tooling|Separate ASP.NET Core service with ansible-core / ansible-lint, processes via CliWrap ([ansible-integration.md §7](ansible-integration.md#7-ansible-tooling-service))|

Additional technologies may be introduced when justified by actual project requirements.

## 3. Architectural Style

The backend follows a layered architecture of four application projects (Domain, Application, Infrastructure, API) plus the separately deployed Ansible tooling service and its contracts project, all in one solution. The authoritative tree is [architecture.md §2](architecture.md#2-backend-solution-layout-backend).

The architecture separates business logic, application orchestration, infrastructure concerns, and HTTP communication.

### 3.1 Solution Structure

```
backend/
├── Apm.slnx
├── src/
│   ├── Apm.Api/
│   ├── Apm.Application/
│   ├── Apm.Domain/
│   ├── Apm.Infrastructure/
│   ├── Apm.AnsibleTooling/             # separate deployable, the only project that runs Ansible
│   └── Apm.AnsibleTooling.Contracts/   # DTOs shared by Infrastructure and the tooling service
└── tests/
    ├── Apm.Domain.Tests/
    ├── Apm.Application.Tests/
    ├── Apm.Infrastructure.Tests/
    ├── Apm.Api.IntegrationTests/
    └── Apm.AnsibleTooling.Tests/
```

### 3.2 Layer Responsibilities

#### Apm.Api – Presentation Layer

Responsible for HTTP communication and application entry points.

Responsibilities:

- Exposing REST endpoints through ASP.NET Core controllers.
    
- Handling HTTP requests and responses.
    
- Authentication configuration and JWT validation.
    
- Configuring authorization policies.
    
- Resolving the authenticated user's application identity.
    
- Request validation integration.
    
- Exception handling middleware.
    
- Dependency Injection composition root.
    
- API-specific configuration.
    

Controllers must remain lightweight.

They should delegate application operations to the Application layer rather than implement business logic directly.

#### Apm.Application – Application Layer

Responsible for orchestrating application use cases.

Responsibilities:

- Implementing application use cases.
    
- Organizing application logic using a feature-based structure.
    
- Coordinating operations between repositories and domain objects.
    
- Defining repository interfaces and other abstractions required by application logic.
    
- Handling application-level validation.
    
- Enforcing application workflows and authorization rules requiring application or resource context.
    
- Defining DTOs and application-level data contracts.
    
- Coordinating transaction boundaries.
    
- Mapping Domain entities to DTOs and vice versa where appropriate.
    

The Application layer must not depend on Infrastructure or API.

#### Apm.Domain – Domain Layer

Contains the core business model and business rules.

Responsibilities:

- Domain entities.
    
- Value objects, where appropriate.
    
- Domain enums.
    
- Business invariants.
    
- Domain-level validation and rules.
    

The Domain layer must remain independent of infrastructure and presentation technologies.

#### Apm.Infrastructure – Infrastructure Layer

Responsible for implementing technical details and external integrations.

Responsibilities:

- Entity Framework Core configuration.
    
- Shared `AppDbContext`.
    
- Repository implementations.
    
- Database connectivity.
    
- Database migrations and database-specific objects.
    
- The user repository used by provisioning, and seeding infrastructure. The provisioning logic itself is an Application use case called by `UserProvisioningMiddleware` in Api (§6).
    
- External service integrations (the HTTP client for the Ansible tooling service; Infrastructure never runs Ansible processes itself).
    
- Infrastructure-specific configuration.
    

Infrastructure implements abstractions defined in the Application layer.

### 3.3 Dependency Direction

The dependency direction must remain consistent with the following structure:

```
Apm.Api
   |
   v
Apm.Application
   |
   v
Apm.Domain

Apm.Infrastructure
   |
   +------> Apm.Application
   |
   +------> Apm.Domain
   |
   +------> Apm.AnsibleTooling.Contracts <------ Apm.AnsibleTooling
```

`Apm.AnsibleTooling` references no other APM project except the contracts.

Additional composition-root dependency:

- API references Infrastructure to register infrastructure implementations in Dependency Injection.
    

Domain must not reference any other project.

Application must not reference Infrastructure or API.

Infrastructure implements interfaces defined by Application.

### 3.4 Architectural Principles

- Keep business logic independent of infrastructure.
    
- Avoid unnecessary abstractions and additional architectural complexity.
    
- Prefer explicit dependencies and clear responsibilities.
    
- Keep controllers thin.
    
- Do not introduce design patterns without a concrete justification.
    
- Maintain separation between business rules and technical implementation.
    

## 4. Application Organization

The Application layer uses a feature-based organizational structure.

Related application use cases are grouped according to their functional area.

Example:

```
Apm.Application/
├── Features/
│   ├── Users/
│   ├── Playbooks/
│   └── Reviews/
│
├── Interfaces/
├── Common/
└── DependencyInjection.cs
```

### 4.1 CQRS

Full CQRS is not required for the current project scope.

The implementation should use straightforward application services and use cases without introducing unnecessary command/query abstractions.

MediatR and similar mediator libraries are not required.

The architecture should remain simple and proportionate to the project's size.

## 5. Authentication

### 5.1 Authentication Provider

Keycloak is the central identity provider for APM.

Keycloak is responsible for authenticating users and issuing access tokens.

External identity providers (e.g. Microsoft Entra ID) are out of the current scope (`doc/DECISIONS.md` D-01). If added later, Keycloak acts as the identity broker and the API never authenticates users against them directly.

The API trusts exclusively tokens issued by the designated Keycloak instance.

### 5.2 JWT Validation

The API is responsible for independently validating incoming JWT access tokens.

Validation must include:

- Signature validation using Keycloak JWKS.
    
- Issuer (`iss`) validation.
    
- Audience (`aud`) validation.
    
- Expiration (`exp`) validation.
    
- Validation of required claims.
    

The API must reject invalid, expired, or improperly issued tokens.

JWKS keys must be obtained and managed through standard Keycloak mechanisms, including key rotation support.

Authentication configuration and the detailed Keycloak setup are defined in `authentication.md`.

### 5.3 User Identity Mapping

APM maintains its own internal user records.

External identities are associated with internal users using the combination of:

- `Issuer` – identity provider identifier.
    
- `Subject` – external subject identifier (`sub`).
    

The database represents this relationship through the `user_identities` table.

A local user may have multiple external identities associated with their account.

The combination of `(issuer, subject)` must uniquely identify an external identity.

The internal APM user ID is the primary identifier used throughout application logic.

Email addresses must not be used as primary user identifiers because they can change and are not guaranteed to be globally unique.

Matching email addresses must not automatically link separate external identities to an existing local account.

The identity mapping must remain independent of the identity provider implementation.

### 5.4 Current User Context

After successful token validation, the backend resolves the external identity to an internal APM user.

Application operations must use the internal APM user ID rather than relying directly on external identity claims.

The resolved user context should expose the information required by application logic, including:

- Internal user ID.
    
- Display name.
    
- Current application role snapshot.
    

The Application layer should not need to interpret raw JWT claims or depend on Keycloak-specific claim structures.

## 6. User Provisioning

The project uses Just-in-Time (JIT) provisioning for local APM user records.

When an authenticated user makes their first request to the API:

1. The API validates the Keycloak access token.
    
2. The backend extracts the external identity using `iss` and `sub`.
    
3. The backend searches for the corresponding record in `user_identities`.
    
4. If the identity is not yet registered, a local `users` record and its associated `user_identities` record are created.
    
5. The local user profile and role snapshot are made available to the application.
    

Layering: `UserProvisioningMiddleware` (Api) extracts the validated claims and calls a provisioning use case in Application, which uses a user repository whose implementation lives in Infrastructure.

The provisioning process must be idempotent and must not create duplicate users when multiple requests arrive concurrently: the new `users` and `user_identities` rows are inserted in one `SaveChangesAsync`; on SQLSTATE `23505` the change tracker is cleared and the identity is reloaded. Profile, roles and `last_seen_at` are written only when display name, email or roles differ from the token, or `last_seen_at` is older than 5 minutes.

The identity mapping must use `(issuer, subject)`, never email.

Keycloak is responsible for assigning identity-provider roles. Newly provisioned users receive the `Author` role through Keycloak's default realm roles.

The backend must not independently assign default roles during JIT provisioning.

The local `users.roles` field stores a snapshot of the roles supplied by Keycloak. This snapshot must remain consistent with the authenticated user's current token and is used by application authorization and database-level safeguards.

The provisioning mechanism must not store user passwords or Keycloak credentials.

An administrative interface for user management is outside the current MVP scope.

Detailed provisioning and synchronization behavior is defined in `authentication.md`.

## 7. Authorization

Authorization decisions are enforced by the APM backend.

Keycloak is responsible for authentication and role assignment. APM is responsible for enforcing application permissions and business authorization.

Keycloak is the source of truth for application role assignments. The local `users.roles` field is a snapshot used by the backend and database-level safeguards; it is not an independent role-management system.

Separate `roles` and `user_roles` tables are not required.

### 7.1 Authorization Mechanisms

The API uses ASP.NET Core:

- Policy-based authorization for general authorization requirements.
    
- Resource-based authorization for operations requiring checks against specific resources.
    

The API layer may enforce general role requirements through authorization policies.

The Application layer is responsible for authorization decisions that require access to application state or domain context.

Possessing a role does not automatically grant access to every resource.

Resource ownership, workflow state, and other business constraints must be verified independently.

Every authorization rule must be enforced by the backend. Hiding functionality in the client is not a security measure.

### 7.2 Application Roles

The initial application roles are:

- `Admin`
    
- `Author`
    
- `Reviewer`
    

Roles are independent. A user may hold any combination of them.

Possessing `Admin` does not automatically imply `Author` or `Reviewer`.

The detailed permission matrix is defined in `workflow.md` and must remain the single source of truth for role-specific workflow permissions.

The following principles apply:

- Author manages their own playbooks and drafts.
    
- Reviewer handles submitted versions according to the review workflow.
    
- A reviewer must not approve or reject a version they authored.
    
- Admin manages administrative resources and operations defined by the permission matrix.
    
- Admin does not bypass the review workflow, ownership restrictions, or validation requirements.
    
- Submitted, approved, and rejected versions are immutable.
    

The Application layer must enforce resource ownership and separation-of-duties rules, including the restriction that a version cannot be reviewed by its author.

Detailed role configuration, token claims, and authorization behavior are defined in `authentication.md`.

## 8. Data Access and Persistence

### 8.1 ORM

Entity Framework Core 10 is the standard ORM used throughout the backend.

PostgreSQL 18 is the application database, accessed through the Npgsql 10.x provider.

### 8.2 DbContext

The backend uses one shared `AppDbContext`.

Separate DbContext instances for individual application modules are not required at the current project scale.

### 8.3 Repository Pattern

The application uses specialized repositories rather than a generic repository abstraction.

Repository interfaces are defined in Application.

Their implementations reside in Infrastructure.

Repositories should expose operations relevant to their respective domain entities and application use cases.

### 8.4 Transactions

Application is responsible for coordinating transaction boundaries.

The shared `AppDbContext` provides a common unit of work for repository operations.

The following rules apply:

- Repository methods are responsible for retrieving and modifying tracked entities.
    
- Repositories should not independently commit changes after each operation.
    
- Application use cases coordinate persistence through a common Unit of Work abstraction.
    
- A single `SaveChangesAsync` operation should be preferred whenever possible.
    
- EF Core's default transaction behavior should be used for operations that can be completed within a single `SaveChangesAsync` call.
    
- Explicit database transactions should only be introduced when an operation requires multiple database commands or multiple `SaveChangesAsync` calls to be executed atomically.
    

The Unit of Work abstraction should remain lightweight and should not duplicate EF Core functionality unnecessarily.

Transaction implementation resides in Infrastructure.

Application must not depend directly on EF Core transaction APIs.

### 8.5 Database Schema

Database entities, relationships, constraints, indexes, triggers, and other persistence-specific details are defined in `database.md`.

The database specification is the source of truth for the target PostgreSQL schema.

EF Core mappings and migrations must remain consistent with that specification, including database-specific behavior that cannot be represented directly through EF Core conventions.

The backend architecture document defines architectural responsibilities rather than duplicating the database specification.

## 9. Data Mapping

DTOs and Domain entities must remain separate.

The backend uses explicit manual mapping implemented in C#.

AutoMapper, Mapster, and similar mapping libraries are not required.

Mapping should be organized within the relevant Application features, close to the code that uses it.

Example:

```
Features/
└── Playbooks/
    ├── CreatePlaybook/
    ├── UpdatePlaybook/
    ├── GetPlaybook/
    └── Mapping/
        └── PlaybookMappings.cs
```

Mapping should follow these principles:

- Explicitly define which properties are transferred.
    
- Do not automatically expose all Domain entity properties through DTOs.
    
- Avoid global mapping abstractions.
    
- Keep mapping simple and maintainable.
    
- Use ordinary C# methods for conversions.
    

Separate mapping classes are not mandatory for every feature. Simple mappings may be implemented as private methods within the relevant application service.

## 10. Validation

Validation is performed independently on both frontend and backend.

The backend must never trust data received from clients, regardless of whether the frontend has already validated it.

### 10.1 Request Validation

Request validation is hand-written (AD-13): model binding with `[ApiController]` rejects malformed bodies, and the Application layer validates content (level 1, [ansible-integration.md §4.3](ansible-integration.md#43-level-1-validation-backend-own-code--runs-on-save-preview-validate-and-submit)). Both produce ProblemDetails with `code = validation_failed` and error keys in the contract format (`tasks[2].params.state`) – see [api.md §6](api.md#6-errors).

Validation must cover:

- Required fields.
    
- Data types.
    
- String lengths.
    
- Formats.
    
- Numeric and other value ranges.
    
- Other applicable input constraints.
    

Application and Domain layers remain responsible for business rules and invariants.

Input validation must not be treated as a replacement for business authorization.

### 10.2 Ansible Validation

Playbook validation operates on the complete generated YAML representation rather than individual tasks in isolation.

The validation process includes:

1. Application-level validation of task configuration and module options.
    
2. Syntax and structural validation using actual Ansible tooling.
    
3. Static analysis using Ansible Lint.
    

Successful validation is required before a playbook version can be submitted for review.

External tooling results are recorded in `validation_runs` according to the database specification.

The validation process is static and does not guarantee that a playbook will execute successfully in a real environment.

Detailed validation behavior and workflow requirements are defined in the relevant application and integration documentation.

## 11. Error Handling

The API uses centralized exception handling.

A central exception-handling middleware is responsible for:

- Catching unhandled exceptions.
    
- Mapping known exceptions to appropriate HTTP status codes.
    
- Returning consistent error responses.
    
- Preventing internal implementation details from leaking to clients in production.
    

The API uses the standard ASP.NET Core `ProblemDetails` format for error responses.

Detailed HTTP error response conventions are defined in `api.md`.

Unexpected exceptions must be logged with sufficient context for debugging.

## 12. Logging

The built-in `Microsoft.Extensions.Logging` (`ILogger`) is used with the JSON console formatter (`AddJsonConsole`) (AD-13). No third-party logging library.

### 12.1 Logging Requirements

- Structured logging.
    
- Console logging as the initial output destination.
    
- Standard logging levels: Debug, Information, Warning, Error, Fatal.
    
- Internal APM UserId should be included in logs associated with authenticated user operations where applicable.
    

### 12.2 Sensitive Information

The backend must never log:

- Passwords.
    
- JWT access tokens.
    
- Authentication credentials.
    
- Client secrets.
    
- Other sensitive authentication material.
    

Production logs must not expose sensitive personal information unnecessarily.

### 12.3 External Monitoring

External monitoring and log aggregation systems are outside the current MVP scope.

The logging implementation should not prevent their future integration.

## 13. Communication and Integrations

### 13.1 Frontend to API

Communication uses:

- REST.
    
- HTTPS.
    
- JSON.
    

The API must remain independent of frontend-specific implementation details.

### 13.2 API to Keycloak

Authentication integration uses standard OpenID Connect mechanisms.

The API validates access tokens using Keycloak's public signing keys obtained through JWKS.

The API does not issue tokens or authenticate users directly against external identity providers.

### 13.3 API to Database

The API communicates with PostgreSQL using Entity Framework Core and Npgsql.

### 13.4 API to Ansible Tooling

The backend integrates with Ansible tooling to validate generated playbooks.

The integration is used for static validation only.

APM does not execute exported playbooks against target infrastructure.

### 13.5 Messaging and Internal Communication

No message broker or additional asynchronous messaging infrastructure is required for the initial MVP.

RabbitMQ and gRPC are not part of the current backend architecture.

## 14. Dependency Injection

The built-in ASP.NET Core Dependency Injection container is used.

Service registrations should be organized according to project responsibilities.

Infrastructure services, including repository implementations, are registered through Infrastructure registration extensions.

The API project acts as the composition root.

Application services and validators should be registered through their respective application registration mechanisms.

Services should normally use scoped lifetimes when they depend on `AppDbContext` or other scoped services.

Singleton services must not depend on scoped services.

## 15. API Conventions

The API uses URL-based versioning.

The initial API version is `v1`, using the following general structure:

```
/api/v1/...
```

New API versions should only be introduced when required by actual compatibility or product requirements.

Detailed endpoint definitions, request models, response models, and status codes are defined in `api.md`.

### 15.1 Pagination

Collection endpoints use page-based pagination.

Pagination requests use:

- `page` – requested page number, starting at 1.
    
- `pageSize` – requested number of records per page.
    

The default page size is 20 records.

The maximum page size is 100 records.

The backend must enforce the maximum allowed page size and must not allow clients to request arbitrarily large collections.

Detailed request parameters and response metadata are defined in `api.md`.

## 16. Asynchronous Programming

Asynchronous programming must be used for I/O-bound operations.

This includes:

- Database queries and persistence.
    
- External service communication.
    
- Other operations involving asynchronous I/O.
    

The following conventions apply:

- Use `async`/`await` for asynchronous operations.
    
- Use asynchronous EF Core methods such as `ToListAsync`, `FirstOrDefaultAsync` and `SaveChangesAsync`.
    
- Avoid blocking asynchronous operations through `.Result`, `.Wait()` or equivalent synchronous blocking.
    
- Do not introduce artificial asynchronous methods for purely synchronous operations.
    

### 16.1 CancellationToken

`CancellationToken` should be propagated through application layers for operations that support cancellation.

The token should be passed from the HTTP request context through:

- Controllers.
    
- Application services and use cases.
    
- Repository interfaces.
    
- Infrastructure implementations.
    
- EF Core asynchronous operations.
    

Long-running operations should respect cancellation whenever possible.

Cancellation caused by client disconnection or request abortion should not be treated as an unexpected application error.

## 17. Concurrency Control

The backend uses optimistic concurrency control where concurrent modifications could result in lost updates or inconsistent business state.

For `playbook_versions`, PostgreSQL's system column `xmin` is used as the concurrency token and is mapped through EF Core/Npgsql.

The client sends the token back as `rowVersion`. The handler compares it with the loaded row **before** level-1 validation (api.md §3: a stale save gets 409 before 400) and then sets it as the property's original value, so a save committed between the read and the write is still detected by EF Core at `SaveChangesAsync`.

The following principles apply:

- Updates must detect whether the underlying entity has changed since it was read.
    
- Concurrent modifications must not silently overwrite previously committed changes.
    
- Concurrency conflicts must be handled explicitly.
    
- Appropriate conflicts should be translated into an HTTP `409 Conflict` response.
    
- Clients should be informed that the operation could not be completed because the resource has changed.
    

Concurrency control must complement, not replace, business-level state validation.

Other entities should use concurrency control only where concurrent modification is relevant.

## 18. Security

### 18.1 CORS

Cross-Origin Resource Sharing must be explicitly configured.

The backend should only allow origins required by the deployed frontend applications.

The following principles apply:

- Allowed origins must be configurable per environment.
    
- Wildcard origins must not be used in production.
    
- Credentials must not be combined with unrestricted wildcard origins.
    
- Only required HTTP methods and headers should be allowed.
    

CORS is not an authentication or authorization mechanism.

### 18.2 Rate Limiting

The backend should use the built-in ASP.NET Core rate limiting middleware.

Rate limiting should be applied to protect the API from excessive requests and resource exhaustion.

Initial principles:

- Configure limits for unauthenticated and authenticated requests separately where appropriate.
    
- Use IP-based limiting for unauthenticated endpoints.
    
- Prefer authenticated user identity as the partition key for authenticated requests.
    
- Apply more restrictive limits to particularly sensitive or resource-intensive operations where justified.
    
- Return HTTP `429 Too Many Requests` when a configured limit is exceeded.
    

Exact thresholds should be configurable and adjusted based on application requirements and deployment conditions.

The concrete policies are defined in [api.md §9](api.md#9-limits) and are the only ones implemented: validation and preview, per user (partitioned by the token's `sub`), wired in B4. Their configuration keys (`RateLimiting:*`, defaults = the api.md §9 values, validated on start) are listed there too. The principles above (e.g. IP-based limits for unauthenticated endpoints) do not add further limiters to the MVP; where 429 ranks among the other errors is api.md §3 step 1c.

Rate limiting must not interfere with legitimate application workflows.

### 18.3 Dependency Vulnerabilities

NuGet Audit (`backend/Directory.Build.props`) checks every restore – direct and transitive packages (`NuGetAuditMode=all`):

- An advisory of severity **moderate or higher** (NU1902–NU1904) is an error through `TreatWarningsAsErrors`, so `dotnet restore` / `dotnet build` fail – locally and in the CI `backend` job. Fix it by updating the package (a Dependabot PR usually exists), not by suppressing the warning.
- If the advisory is in a package that is only a **transitive** dependency, pin the fixed version with a `PackageVersion` in `backend/Directory.Packages.props` (`CentralPackageTransitivePinningEnabled` is on, so the pin applies where the package is not referenced directly) and add a comment saying when to remove the pin – once the package that pulls it in depends on the fixed version itself. Example: `Microsoft.Bcl.Cryptography` 10.0.16 (CVE-2026-128145, via JwtBearer → `Microsoft.IdentityModel.*`).
- **Low** advisories are not reported by the build (`NuGetAuditLevel=moderate`); Dependabot (`.github/dependabot.yml`) proposes those updates.
- **NU1900** (the vulnerability data could not be downloaded) stays a warning (`WarningsNotAsErrors`), so an unreachable feed never blocks a build.
- The Dockerfiles publish with `-p:NuGetAudit=false`: CI has already audited the same code, and a newly published advisory must not stop `docker compose up` (docker.md §6).

The web app uses the same rule for its runtime dependencies: the CI `web` job runs `npm audit --omit=dev --audit-level=high`.

## 19. Configuration and Secrets

Configuration must support separate environments, including development and production.

Environment-specific configuration must not require source code modifications.

### 19.1 Configuration Sources

The application should use the standard ASP.NET Core configuration system.

Configuration sources may include:

- `appsettings.json` for non-sensitive defaults.
    
- Environment-specific configuration files.
    
- Environment variables.
    
- Development User Secrets.
    
- A dedicated secret management solution in production.
    

### 19.2 Secret Management

Sensitive values must never be committed to source control.

This includes:

- Database credentials.
    
- Keycloak client secrets, where applicable.
    
- External service credentials.
    
- Encryption keys.
    
- Other authentication secrets.
    

Development secrets should be managed through .NET User Secrets or another suitable local mechanism.

Production secrets should be supplied through the deployment environment's secret management mechanism.

The application must not require hardcoded credentials or secrets.

Container-specific secret delivery is defined in `docker.md`.

## 20. Testing

The project uses xUnit as the primary testing framework.

Tests should be separated into dedicated projects according to their purpose.

### 20.1 Unit Tests

Unit tests should cover:

- Domain business rules and invariants.
    
- Application use cases.
    
- Application-level validation.
    
- Authorization-related business rules where applicable.
    

Unit tests should remain independent of external infrastructure.

Dependencies should be substituted with appropriate test doubles when necessary.

### 20.2 Integration Tests

Integration tests should verify the interaction between application components and infrastructure.

They should cover:

- Repository implementations.
    
- EF Core persistence.
    
- Database relationships and constraints.
    
- Transaction behavior.
    
- Optimistic concurrency handling.
    

Integration tests should use a real PostgreSQL instance rather than relying exclusively on an in-memory database provider.

A disposable PostgreSQL test instance, for example through Testcontainers, is preferred.

### 20.3 API Integration Tests

API integration tests should verify:

- HTTP endpoint behavior.
    
- Request validation.
    
- Error handling.
    
- Authentication and authorization.
    
- JIT user provisioning and identity mapping.
    
- Application and infrastructure integration.
    
- HTTP status codes and response formats.
    

ASP.NET Core `WebApplicationFactory` should be used where appropriate.

Authentication can be substituted with a dedicated test authentication handler for most API integration tests.

JWT validation should also receive dedicated tests of the real `JwtBearer` configuration: sign tokens with a locally generated RSA key exposed through test metadata, and assert that a wrong issuer, wrong audience, expired token or bad signature is rejected. Keycloak itself is covered by the scripted smoke test against the Compose environment (authentication.md §8).

### 20.4 Testing Principles

- Tests must be repeatable and independent.
    
- Tests must not depend on production data or services.
    
- External dependencies should be isolated where appropriate.
    
- Critical business rules must be covered by automated tests.
    
- Integration tests must verify actual database behavior.
    
- Negative tests assert the **exact** expected failure, never a broad class: in database tests the SQLSTATE (`23514` CHECK/trigger, `23505` unique, `23503` FK) and the constraint name or trigger message of the rule under test; in API tests the status, the `code` and the specific `errors` key. Test data is complete, so only the targeted rule can fail – a NOT NULL error (`23502`) or any other error must not let a test meant for a trigger or CHECK pass. A test that needs a real host says so (e.g. the 413 test runs on real Kestrel, api.md §6.1).
    

The testing infrastructure should remain proportionate to the project size.

## 21. Database Migrations

Entity Framework Core migrations are used to manage database schema changes.

The following principles apply:

- Migrations must be generated and committed to source control.
    
- Each migration must be reviewed before being applied.
    
- Migrations should represent intentional database schema changes.
    
- The migration history must remain consistent with the application model.
    
- Database-specific objects such as triggers, functions, and constraints must be included in the migration process where required by the database specification.
    
- The resulting schema must remain equivalent to the reference schema defined in `reference/schema.sql`.
    
- Database migration execution must be separated from normal API request handling.
    

### 21.1 Development Environment

During development, migrations may be applied using the EF Core CLI.

For example:

```
dotnet ef database update
```

In Docker Compose the API applies pending migrations on startup because `ASPNETCORE_ENVIRONMENT=Development` **and** `Database__ApplyMigrationsOnStartup=true` (AD-12). The flag is ignored outside Development.

### 21.2 Production Environment

Production database migrations must be executed as a deliberate deployment or initialization step.

The API must not automatically apply pending migrations on every application startup in production.

Migration execution must be controlled and must use the appropriate database credentials.

The exact migration execution workflow is defined in `docker.md` and deployment documentation.

## 22. Health Checks and Operational Readiness

The backend should expose health-check endpoints using ASP.NET Core Health Checks.

Health checks should distinguish between application liveness and readiness.

### 22.1 Liveness

Liveness checks determine whether the API process is running and able to continue operating.

A liveness endpoint should not depend on external services.

### 22.2 Readiness

Readiness checks determine whether the application is ready to accept requests.

The initial readiness checks should include:

- API initialization status.
    
- Database connectivity.
    

The Ansible tooling service is **not** part of readiness (AD-15): the API stays ready while validation is unavailable, and tooling-dependent operations return 503.

Health-check responses must not expose sensitive infrastructure details or credentials.

The endpoints should be suitable for use by Docker health checks and future orchestration systems.

## 23. Implementation Notes

The following details may be refined during implementation without changing the overall architecture:

- Exact rate-limiting thresholds.
    
- Environment-specific secret delivery.
    
- Detailed health-check configuration.
    
- Test fixture organization and Testcontainers configuration.
    

These are implementation-level refinements rather than blockers for the overall architecture.

## 24. Architectural Constraints

The following constraints must be preserved during implementation:

1. The backend is independent of frontend implementation.
    
2. Authentication is delegated to Keycloak.
    
3. External identity providers are out of the current scope; if added later, only through Keycloak.
    
4. The API accepts and validates only tokens issued by the designated Keycloak instance.
    
5. External identities are mapped using `(issuer, subject)`, never email.
    
6. APM maintains internal user profiles and uses an internal user ID throughout application logic.
    
7. Keycloak is the source of truth for application role assignments; `users.roles` is a local snapshot.
    
8. Application authorization must enforce both role requirements and resource-specific business rules.
    
9. Roles are independent; Admin does not automatically imply Author or Reviewer.
    
10. The Domain layer must remain independent of infrastructure.
    
11. Application must not depend on API or Infrastructure.
    
12. Infrastructure implements abstractions defined by Application.
    
13. Backend validation is mandatory regardless of frontend validation.
    
14. Business rules must not be implemented in controllers.
    
15. Application organization must remain feature-based without requiring full CQRS.
    
16. DTO mapping must remain explicit and manual.
    
17. Database access must use specialized repositories rather than a generic repository abstraction.
    
18. Transaction boundaries must be coordinated at the Application layer.
    
19. Database operations must use asynchronous APIs where available.
    
20. `CancellationToken` should be propagated through asynchronous application operations.
    
21. Concurrent modifications must not silently overwrite one another where concurrency control is required.
    
22. Secrets must never be committed to source control.
    
23. Production migrations must not be automatically executed on every API startup.
    
24. Avoid unnecessary architectural complexity and abstractions.
    
25. Do not introduce additional technologies without a concrete architectural justification.