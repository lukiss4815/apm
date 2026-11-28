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
|Client `apm-web`|public; standard flow only; PKCE S256 (`pkce.code.challenge.method=S256`); redirect URIs `http://localhost:4200/*`; post-logout redirect URIs `+`; web origins `http://localhost:4200`|
|Client `apm-mobile`|public; standard flow only; PKCE S256; redirect URI `apm://auth/callback` (+ the Expo development redirect if used, see [mobile.md](mobile.md))|
|Client `apm-dev-cli`|**development realm only.** Public, direct access grants enabled, used by scripts/tests to obtain tokens with `curl`. Never present in a non-development realm.|
|Client scope `apm-api`|Audience mapper (`oidc-audience-mapper`, included custom audience `apm-api`, add to access token). Assigned as a **default** client scope to all three clients.|
|Roles in token|default `roles` scope → `realm_access.roles` in the access token|
|Token lifetimes|Keycloak defaults: access token 5 min, SSO session idle 30 min, SSO session max 10 h|
|Test users (dev only)|`author` (Author), `author2` (Author), `reviewer` (Reviewer), `lead` (Author + Reviewer), `admin` (Admin + Author + Reviewer). Password from `${KC_DEV_USERS_PASSWORD}`; emails `<user>@apm.local`, verified.|

The test users cover separation of duties: `lead` can review `author`'s version but not their own; `admin` shows that Admin cannot review their own version either.

**Role assignment of test users (important):** `default-roles-apm` is a composite role that contains `Author`, so any user who holds it gets `Author` in `realm_access.roles`. The realm import therefore lists each test user's `realmRoles` explicitly: `author`/`author2` → `default-roles-apm`; `lead` → `default-roles-apm`, `Reviewer`; `admin` → `default-roles-apm`, `Reviewer`, `Admin`; `reviewer` → **only** `Reviewer` (no `default-roles-apm`), because database and workflow tests need a Reviewer-only user. Users created later (e.g. in the Keycloak admin console) still receive `default-roles-apm` → `Author`. Stage B0 verifies this by decoding a `reviewer` token: `realm_access.roles` must not contain `Author`.

### Realm file structure (`realm-apm.json`)

- **Client scopes:** Keycloak creates its built-in client scopes only when the import has no `clientScopes` array. Because the file must define `apm-api`, it lists **all built-in client scopes exported from Keycloak 26.8.2**, with ids removed, plus `apm-api`. The 16 built-in scopes are `acr`, `basic`, `email`, `profile`, `roles`, `web-origins`, `address`, `phone`, `offline_access`, `microprofile-jwt`, `organization`, `service_account`, `kc-admin-api`, `role_list`, `saml_organization` and `AuthnContextClassRef`.
  - Without them, tokens lose claims. In particular, `sub` comes from the `basic` scope and `realm_access.roles` from `roles`.
- **Keycloak upgrades:** when the Keycloak image version changes, re-export the built-in scopes and update the file in the same PR.
  1. Start the new image with `start-dev`.
  2. Create an empty realm: `kcadm.sh create realms -s realm=probe -s enabled=true`.
  3. Export its scopes: `kcadm.sh get client-scopes -r probe`.
  4. Replace the built-in scopes in the file, keeping `apm-api`.
  5. Compare the default and optional scope lists: `kcadm.sh get default-default-client-scopes -r probe` and `kcadm.sh get default-optional-client-scopes -r probe`.
  6. Reset the volume and re-run the B0 token checks.
- **Default scopes:** `defaultDefaultClientScopes` and each client's `defaultClientScopes` are `web-origins`, `acr`, `profile`, `roles`, `basic`, `email` and `apm-api`. The SAML-only built-in scopes (`role_list`, `saml_organization`, `AuthnContextClassRef`) exist in the realm but are intentionally not default scopes, because APM has no SAML clients.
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
  "RequireHttpsMetadata": false
}
```

- The **issuer** is the public URL that browsers and phones use (`http://localhost:8080/...`). Inside Docker the API reaches Keycloak as `http://keycloak:8080`. Keycloak is started with `KC_HOSTNAME=http://localhost:8080` and `KC_HOSTNAME_BACKCHANNEL_DYNAMIC=true`, so the metadata fetched via `keycloak:8080` still reports the public issuer while the JWKS URL points to the backchannel host. The API therefore sets `MetadataAddress` to the internal URL and `ValidIssuer` to the public one.
    
- `AddAuthentication().AddJwtBearer(...)` with: `MetadataAddress`, `RequireHttpsMetadata` (false only in Development), `MapInboundClaims = false` (keep `iss`, `sub`, `preferred_username`), `TokenValidationParameters { ValidIssuer, ValidAudience = "apm-api", NameClaimType = "preferred_username", ClockSkew = 30 s }`.
    
- `KeycloakRolesClaimsTransformation : IClaimsTransformation` reads the `realm_access` JSON claim and adds one `role` claim per entry that is one of `Author`, `Reviewer`, `Admin` (others ignored). The transformation must operate on the already validated principal.
    
- Every API controller requires an authenticated user by default. Anonymous access is explicitly limited to health endpoints and `/openapi` (Development only).
    
- Policies: `RequireAuthor`, `RequireReviewer`, `RequireAdmin` (role checks). Resource rules (ownership, version author, self-review) are checked in the Application layer, not with attributes.
    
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

`UserProvisioningMiddleware` runs after authentication on authenticated API requests, before controller execution and application authorization that depends on the local user context.

1. Read the validated `iss` and `sub` claims, profile claims (`email`, `name`, with `preferred_username` as a display-name fallback) and mapped application roles.
    
2. Look up `user_identities` using `(issuer, subject)`.
    
3. If the identity does not exist, create a local `users` record and the corresponding `user_identities` record.
    
4. If the identity exists, load its associated local user.
    
5. Synchronize the local profile fields and `users.roles` snapshot when they differ.
    
6. Update `last_seen_at` according to the database/application update policy.
    
7. Expose the resolved local user through `ICurrentUser { Id, DisplayName, Roles }` to the Application layer.
    

Provisioning must be idempotent and safe under concurrent first requests. The unique constraint on `(issuer, subject)` is the final protection against duplicate identity mappings; the implementation must handle a concurrent insert conflict by loading the identity that was created by the competing request.

The backend must not create or assign Keycloak roles. Newly created Keycloak users receive the `Author` role through Keycloak's default realm roles.

### 4.2 Role snapshot synchronization

`users.roles` is a local snapshot of the application roles contained in the validated Keycloak access token.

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
|Storage|In memory / `sessionStorage` (library default); never `localStorage` for refresh tokens|Platform secure storage (Keychain / Keystore)|
|Attaching tokens|Library interceptor, only for the API base URL (`secureRoutes`)|Single fetch wrapper that adds the header|
|Renewal|Refresh token grant before expiry (`useRefreshToken: true`, silent renew)|Refresh token grant on 401 / before expiry|
|401 from API|Try one refresh; if it fails, start login again|Same|
|403 from API|Show "not allowed" – never retry with another token|Same|
|Logout|RP-initiated logout (`end_session_endpoint` with `id_token_hint`)|Same + delete stored tokens|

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

- Most integration tests do **not** call Keycloak. `Apm.Api.IntegrationTests` replaces the JWT scheme with a `TestAuthHandler` (in the test project only) that builds a principal from a header, e.g. `X-Test-User: author` → predefined issuer, subject, name and roles. The rest of the pipeline (claims transformation, provisioning middleware, policies) runs unchanged.
    
- Provisioning tests must cover both first-time creation and subsequent requests for an existing `(issuer, subject)` identity.
    
- Identity mapping tests must verify that two different `(issuer, subject)` pairs can belong to one local user, while one pair cannot belong to two local users.
    
- Tests must verify that matching email addresses do not cause automatic account linking.
    
- Role synchronization tests must verify that `users.roles` reflects the validated token roles before application logic and database triggers execute.
    
- There is **no** development login endpoint or authentication bypass in production code.
    
- A manual/scripted smoke test obtains a real token with `apm-dev-cli` and calls `/api/v1/me`.