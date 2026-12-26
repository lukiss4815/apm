# Authentication and Authorization

> **Read this when:** you touch login, tokens, Keycloak configuration, roles, user identity mapping, local user provisioning, or authorization checks.
> 
> **Related:** [backend-architecture.md](backend-architecture.md) · [database.md](database.md) · [api.md](api.md) · [workflow.md §4](workflow.md#4-permissions) (the single permission matrix) · [docker.md](docker.md)

## 1. Roles of the components

```mermaid
sequenceDiagram
    autonumber
    participant U as User (browser / phone)
    participant C as Client (apm-web / apm-mobile)
    participant K as Keycloak (realm apm)
    participant A as APM API
    participant DB as PostgreSQL

    C->>K: Authorization Code + PKCE
    K-->>U: Login page (local Keycloak account)
    K-->>C: Authorization code
    C->>K: Exchange code + code_verifier
    K-->>C: Access token, refresh token, ID token
    C->>A: API request with Bearer access token
    A->>A: Validate signature, issuer, audience and lifetime
    A->>A: Extract issuer, subject and realm roles
    A->>DB: Find user_identity by (issuer, subject)
    alt First authenticated request
        A->>DB: Create users and user_identities records
    else Existing identity
        A->>DB: Update local profile and role snapshot
    end
    A->>A: Build current user context
    A-->>C: API response
```

- **Keycloak** is the only identity provider trusted by the API. It authenticates users (local Keycloak accounts), manages realm roles and issues tokens.
    
- **The API is a resource server.** It validates access tokens and never issues tokens, stores passwords or authenticates users itself.
    
- **Clients** are public OIDC clients using Authorization Code + PKCE (S256). No client secrets in the web or mobile app. No implicit flow or password grant.
    
- **PostgreSQL** stores APM's local user profiles, external identity mappings and a snapshot of application roles. It does not replace Keycloak as the source of truth for role assignments.
    

## 2. Keycloak realm `apm` (required configuration)

Realm import file: `docker/keycloak/realm-apm.json`, imported with `start-dev --import-realm` (an existing realm is not overwritten – reset the volume to re-import). Secrets inside it use environment placeholders (`${ENV_NAME}`), never literal values.

|Item|Value|
|---|---|
|Realm|`apm`|
|Realm roles|`Author`, `Reviewer`, `Admin` (exact case)|
|Default roles|`default-roles-apm` includes `Author` → every new Keycloak user receives `Author`|
|Client `apm-web`|public; standard flow only; PKCE S256 (`pkce.code.challenge.method=S256`); redirect URIs `http://localhost:4200/*`; post-logout redirect URIs `+`; web origins `http://localhost:4200`; **no `offline_access`** among its client scopes (D-13): Keycloak **rejects** an authorization request that asks for it (`error=invalid_scope`, no login), so the client must request exactly `openid profile email` (§5); checked by the CI `config` job|
|Client `apm-mobile`|public; standard flow only; PKCE S256; redirect URI `apm://auth/callback` (+ the Expo development redirect if used, see [mobile.md](mobile.md))|
|Client `apm-dev-cli`|**development realm only.** Public, direct access grants enabled, used by scripts/tests to obtain tokens with `curl`. Never present in a non-development realm.|
|Client scope `apm-api`|Audience mapper (`oidc-audience-mapper`, included custom audience `apm-api`, add to access token). Assigned as a **default** client scope to all three clients.|
|Roles in token|default `roles` scope → `realm_access.roles` in the access token|
|Token lifetimes|Keycloak defaults: access token 5 min, SSO session idle 30 min, SSO session max 10 h|
|Test users (dev only)|`author` (Author), `author2` (Author), `reviewer` (Reviewer), `lead` (Author + Reviewer), `admin` (Admin + Author + Reviewer). Password from `${KC_DEV_USERS_PASSWORD}`; emails `<user>@apm.local`, verified.|

The test users cover separation of duties: `lead` can review `author`'s version but not their own; `admin` shows that Admin cannot review their own version either.

**Role assignment of test users (important):** `default-roles-apm` is a composite role that contains `Author`, so any user who holds it gets `Author` in `realm_access.roles`. The realm import therefore lists each test user's `realmRoles` explicitly: `author`/`author2` → `default-roles-apm`; `lead` → `default-roles-apm`, `Reviewer`; `admin` → `default-roles-apm`, `Reviewer`, `Admin`; `reviewer` → **only** `Reviewer` (no `default-roles-apm`), because database and workflow tests need a Reviewer-only user. Users created later (e.g. in the Keycloak admin console) still receive `default-roles-apm` → `Author`. Stage B0 verifies this by decoding a `reviewer` token: `realm_access.roles` must not contain `Author`.

### Realm file structure (`realm-apm.json`)

- **Client scopes:** Keycloak creates its built-in client scopes only when the import has no `clientScopes` array. Because the file must define `apm-api`, it lists **all built-in client scopes exported from Keycloak 26.8.4**, with ids removed, plus `apm-api`. The 16 built-in scopes are `acr`, `basic`, `email`, `profile`, `roles`, `web-origins`, `address`, `phone`, `offline_access`, `microprofile-jwt`, `organization`, `service_account`, `kc-admin-api`, `role_list`, `saml_organization` and `AuthnContextClassRef`.
  - Without them, tokens lose claims. In particular, `sub` comes from the `basic` scope and `realm_access.roles` from `roles`.
- **Keycloak upgrades:** when the Keycloak image version changes, re-export the built-in scopes and update the file in the same PR.
  1. Start the new image with `start-dev`.
  2. Create an empty realm: `kcadm.sh create realms -s realm=probe -s enabled=true`.
  3. Export its scopes: `kcadm.sh get client-scopes -r probe`.
  4. Replace the built-in scopes in the file, keeping `apm-api`.
  5. Compare the default and optional scope lists (keep `offline_access` out of the optional lists, see below): `kcadm.sh get default-default-client-scopes -r probe` and `kcadm.sh get default-optional-client-scopes -r probe`.
  6. Reset the volume and re-run the B0 token checks.
- **Default scopes:** `defaultDefaultClientScopes` and each client's `defaultClientScopes` are `web-origins`, `acr`, `profile`, `roles`, `basic`, `email` and `apm-api`. The SAML-only built-in scopes (`role_list`, `saml_organization`, `AuthnContextClassRef`) exist in the realm but are intentionally not default scopes, because APM has no SAML clients.
- **Optional scopes:** `defaultOptionalClientScopes` and the optional scopes of `apm-web` and `apm-dev-cli` are `address`, `phone`, `microprofile-jwt` and `organization` – **without `offline_access`** (D-13), deliberately different from the Keycloak export, so no client gets offline tokens (a request for it fails with `error=invalid_scope`). Only `apm-mobile` still has `offline_access` as an optional scope until M1 decides (`doc/PROGRESS.md` #22). The CI `config` job enforces this (`.github/scripts/check-realm.mjs`).
- **Test users need `firstName` and `lastName`** (plus a verified `email`). Keycloak's default declarative user profile requires them. Without them the password grant fails with "Account is not fully set up".

### Getting a token in development

```
curl -s http://localhost:8080/realms/apm/protocol/openid-connect/token \
  -d client_id=apm-dev-cli -d grant_type=password \
  -d username=author -d password="$KC_DEV_USERS_PASSWORD" -d scope=openid \
  | jq -r .access_token
```

Decode it (jwt.io or `jq -R 'split(".")[1] | @base64d | fromjson'`) and check: `iss = http://localhost:8080/realms/apm`, `aud` contains `apm-api`, `realm_access.roles` contains `Author`.

## 3. Token validation in the API

Configuration (`appsettings.json` → env overrides):

```
"Auth": {
  "Issuer": "http://localhost:8080/realms/apm",
  "MetadataAddress": "http://keycloak:8080/realms/apm/.well-known/openid-configuration",
  "Audience": "apm-api",
  "RequireHttpsMetadata": true
}
```

The base `appsettings.json` keeps `RequireHttpsMetadata = true`; `appsettings.Development.json` sets it to `false` (no secrets in that file), and the development compose file also sets `Auth__RequireHttpsMetadata=false` (docker.md §3). The `Auth` section is validated at startup, before migrations: `Issuer`, `Audience` and `MetadataAddress` are required; `RequireHttpsMetadata=true` with an `http://` `MetadataAddress` is rejected in every environment, and `RequireHttpsMetadata=false` outside Development. A failed validation logs a Critical entry and exits with code 1. A token without `iss` or `sub` is rejected (401); role claims come only from `realm_access.roles` – any other `role` claim in the token is removed.

- The **issuer** is the public URL that browsers and phones use (`http://localhost:8080/...`). Inside Docker the API reaches Keycloak as `http://keycloak:8080`. Keycloak is started with `KC_HOSTNAME=http://localhost:8080` and `KC_HOSTNAME_BACKCHANNEL_DYNAMIC=true`, so the metadata fetched via `keycloak:8080` still reports the public issuer while the JWKS URL points to the backchannel host. The API therefore sets `MetadataAddress` to the internal URL and `ValidIssuer` to the public one.
    
- `AddAuthentication().AddJwtBearer(...)` with: `MetadataAddress`, `RequireHttpsMetadata` (false only in Development), `MapInboundClaims = false` (keep `iss`, `sub`, `preferred_username`), `TokenValidationParameters { ValidIssuer = Auth:Issuer, ValidAudience = Auth:Audience, NameClaimType = "preferred_username", RoleClaimType = "role", ClockSkew = 30 s }`. `RoleClaimType = "role"` is required: with `MapInboundClaims = false` the default role claim type is the long `…/claims/role` URI, and the `role` claims added below would never satisfy `RequireRole` / `IsInRole`.
    
- `KeycloakRolesClaimsTransformation : IClaimsTransformation` reads the `realm_access` JSON claim and adds one `role` claim per entry that is one of `Author`, `Reviewer`, `Admin` (others ignored) to the authenticated identity. The transformation must operate on the already validated principal and must be **idempotent**: ASP.NET Core may run it more than once per request, so it never adds a role claim that is already present.
    
- Every API controller requires an authenticated user by default. Anonymous access is explicitly limited to health endpoints and, from stage B6, `/openapi/v1.json` (Development only; it does not exist before B6, api.md §10).
    
- Policies: `RequireAuthor`, `RequireReviewer`, `RequireAdmin` (role checks). Resource rules (ownership, version author, self-review) are checked in the Application layer, not with attributes.
    
- Error bodies: one custom `IAuthorizationMiddlewareResultHandler` writes the ProblemDetails for both 401 (`unauthorized`, after `ChallengeAsync()` so `WWW-Authenticate` is kept) and 403 (`forbidden`). `JwtBearerEvents.OnChallenge` does not write a body. Details: [api.md §6.1](api.md#61-producing-the-error-shape-implementation).
    
- CORS: allow origin `http://localhost:4200` (configurable list), methods/headers needed by the API, no credentials (tokens go in headers, not cookies). **Expose** the response headers the web app reads – `Content-Disposition`, `X-Content-Sha256`, `Location`, `Retry-After` (`WithExposedHeaders`); browsers hide them from JavaScript otherwise. (The mobile app is not subject to CORS.)
    

## 4. Local user profile and external identity mapping

APM maintains local user profiles independently of Keycloak accounts.

The database uses two related tables:

- `users` – internal APM user profile, including the local role snapshot.
    
- `user_identities` – external identity mappings.
    

An external identity is identified by the combination of:

- `issuer` – the token's validated `iss` claim.
    
- `subject` – the token's `sub` claim.
    

The pair `(issuer, subject)` is unique in `user_identities`.

A local APM user may have multiple external identities associated with it. This allows the application to support multiple identity providers without changing its internal user references.

Email must never be used as the identity mapping key. Matching email addresses must not automatically link external identities to an existing APM account.

### 4.1 Just-in-Time provisioning

Layering:

- **Api:** `UserProvisioningMiddleware` runs after authentication on authenticated API requests, before controller execution and application authorization that depends on the local user context. It only extracts the claims below and calls the provisioning use case; it contains no persistence logic.
    
- **Application:** a provisioning use case (e.g. `ProvisionCurrentUserHandler`) implements steps 2–7 and uses the user repository port (e.g. `IUserRepository`) and `IUnitOfWork`.
    
- **Infrastructure:** the repository implementation (EF Core) and the unit of work.
    

Steps:

1. Read the validated `iss` and `sub` claims, profile claims (`email`, `name`, with `preferred_username` as a display-name fallback) and mapped application roles.
    
2. Look up `user_identities` using `(issuer, subject)`.
    
3. If the identity does not exist, create a local `users` record and the corresponding `user_identities` record in **one** `SaveChangesAsync` (one transaction).
    
4. If the identity exists, load its associated local user.
    
5. Write `display_name`, `email`, `roles` and `last_seen_at = now` only when the display name, email or roles differ from the token, or when `last_seen_at` is older than 5 minutes. Otherwise write nothing.
    
6. Roles are compared as a set (order does not matter).
    
7. Expose the resolved local user through `ICurrentUser { Id, DisplayName, Roles }` to the Application layer.
    

Provisioning must be idempotent and safe under concurrent first requests. The unique index `user_identities_issuer_subject_uq` on `(issuer, subject)` is the final protection against duplicate identity mappings. When the insert in step 3 fails with SQLSTATE `23505`, the transaction has rolled back both rows (no orphan `users` row); the use case clears the change tracker (through the unit of work) and reloads the identity created by the competing request.

The backend must not create or assign Keycloak roles. Newly created Keycloak users receive the `Author` role through Keycloak's default realm roles.

### 4.2 Role snapshot synchronization

`users.roles` is a local snapshot of the application roles contained in the validated Keycloak access token. It is rewritten under the write rule of §4.1 step 5; a token with different roles always triggers the write.

The snapshot is synchronized before the request reaches application logic so that both application authorization and database triggers operate on the same role state.

- Keycloak remains the source of truth for role assignments.
    
- The API does not maintain independent role assignments.
    
- Role changes become effective for API requests when the client obtains a token containing the updated roles.
    
- The API must not infer roles from email, profile attributes or unvalidated client input.
    

The snapshot is not a separate role-management system. No `roles` or `user_roles` tables are required.

The local identity mapping and profile model are defined in `database.md`.

## 5. Token handling in clients

|Concern|Web (Angular)|Mobile (React Native)|
|---|---|---|
|Library|`angular-auth-oidc-client` (code flow + PKCE)|`react-native-app-auth` or `expo-auth-session` – see [mobile.md](mobile.md)|
|Scope|`openid profile email` – **never `offline_access`** (library samples add it). `apm-web` does not have that scope, so Keycloak answers such a request with `error=invalid_scope` and the login fails (verified with Keycloak 26.8.2). The `apm-api` audience comes from a default client scope and is not requested.|Same (the mobile client's scopes are decided in M1)|
|Storage|In memory / `sessionStorage` (library default); never `localStorage` for refresh tokens|Platform secure storage (Keychain / Keystore)|
|Attaching tokens|Library interceptor, only for the API base URL: `secureRoutes: ['<apiBaseUrl>/']` **with a trailing slash** (the library matches by prefix, so `http://localhost:5080` would also match `http://localhost:50800`)|Single fetch wrapper that adds the header|
|Renewal|Refresh token grant before expiry (`useRefreshToken: true`, silent renew)|Refresh token grant on 401 / before expiry|
|401 from API|The library does **not** retry on 401 – the app does. The error interceptor, once per request and only for API URLs (never Keycloak URLs), calls `forceRefreshSession()` and retries the request once with the new token; if the refresh or the retried request fails with 401 → `authorize()` (login). Only one login redirect at a time: further calls are ignored for 5 s; if the page is still open then (the user cancelled the redirect in the editor's unsaved-changes prompt, [frontend.md §6](frontend.md#6-draft-editor)), a later 401 starts the login again.|Refresh once and retry once; then login|
|403 from API|Show "not allowed" – never retry with another token|Same|
|Logout|RP-initiated logout (`end_session_endpoint` with `id_token_hint`). The library clears the local tokens as soon as it starts the redirect, so the shell leaves the current page first and calls `logoff()` only if the editor's unsaved-changes guard did not refuse ([frontend.md §6](frontend.md#6-draft-editor))|RP-initiated logout + delete stored tokens|

Clients read roles only from `GET /api/v1/me` (for navigation, e.g. showing the Admin menu). What a user may do with a specific object always comes from `allowedActions` in API responses.

## 6. Authorization rules

The permission matrix is in [workflow.md §4](workflow.md#4-permissions) – it is the single source; do not copy it elsewhere. Principles:

- Roles are independent. A user may hold any combination. `Admin` does **not** imply `Author` or `Reviewer`.
    
- **Admin is not a super-user for the workflow.** Admin manages host groups, the module catalog, sees the full audit log and may archive playbooks / discard drafts, but cannot edit another user's draft, cannot review a version they authored and cannot bypass validation.
    
- Separation of duties: the reviewer of a version must be a different user than its author (`playbook_versions.created_by`). This applies to everybody, including Admin.
    
- Every rule is enforced in the backend. Hidden buttons in a client are not a security measure.
    

## 7. External identity providers (deferred)

External identity providers – Microsoft Entra ID, AD/LDAP or any other OIDC/SAML provider – are **out of the current scope** (`doc/DECISIONS.md` D-01). Do not add identity-provider configuration, scripts or environment variables.

If they are added later, they are configured **in Keycloak only** (identity brokering or user federation). The API, the web app and the mobile app must not change: they keep trusting Keycloak tokens, and identities stay keyed by the Keycloak `(issuer, subject)` pair. Nothing in the code may depend on which provider authenticated a user.

## 8. Tests

- Most integration tests do **not** call Keycloak. `Apm.Api.IntegrationTests` replaces the JWT scheme with a `TestAuthHandler` (in the test project only) that builds a principal from a header, e.g. `X-Test-User: author` → predefined issuer, subject, name and a `realm_access` claim with the roles. The rest of the pipeline (claims transformation, provisioning middleware, policies, the 401/403 result handler) runs unchanged. `TestAuthHandler` writes no body in its challenge or forbid; without the header it returns no result, so the request gets the regular 401 ProblemDetails.
    
- Role policies need a **positive** test as well as a negative one: Admin → 200 and Author → 403 on an Admin-policy endpoint. A test-only controller registered in the integration test host is allowed for this (B1 has no other endpoints).
    
- The real `JwtBearer` configuration is tested with tokens signed by a locally generated RSA key exposed through test metadata: a valid token → 200; wrong issuer, wrong audience, expired token and bad signature → 401 (backend-architecture.md §20.3).
    
- Provisioning tests must cover both first-time creation and subsequent requests for an existing `(issuer, subject)` identity.
    
- Identity mapping tests must verify that two different `(issuer, subject)` pairs can belong to one local user, while one pair cannot belong to two local users.
    
- Tests must verify that matching email addresses do not cause automatic account linking.
    
- Role synchronization tests must verify that `users.roles` reflects the validated token roles before application logic and database triggers execute.
    
- There is **no** development login endpoint or authentication bypass in production code.
    
- A manual/scripted smoke test obtains a real token with `apm-dev-cli` and calls `/api/v1/me`.