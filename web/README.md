# APM web

Angular client of APM. Conventions, environments and screens: [agent-docs/frontend.md](../agent-docs/frontend.md).

| Command | Purpose |
|---|---|
| `npm start` | Dev server against the local backend (`http://localhost:5080`) |
| `npm start -- -c mock` | Dev server against the Prism mock (`docker compose --profile mock up -d api-mock`) |
| `npm run api:generate` | Regenerate `src/app/api/generated/` from the contract and commit the result |
| `npm run lint` / `npm test` / `npm run build` | Lint, unit tests (single run), production build |

## Sign-in

- **Local:** `npm start` signs in through the compose Keycloak (`http://localhost:8080/realms/apm`, client `apm-web`) – test users `author`, `author2`, `reviewer`, `lead`, `admin`, password `KC_DEV_USERS_PASSWORD` from `.env`. Use port 4200 (the only redirect URI of `apm-web`). After login you return to the in-app URL you opened (saved in `sessionStorage` as `apm.returnUrl`; only a relative path such as `/admin/audit` is accepted – anything else, e.g. `//host` or `javascript:`, falls back to `/playbooks`, `src/app/core/auth/return-url.ts`).
- **Mock:** no Keycloak. The mock user is `author` by default; open `http://localhost:4200/?mockUser=admin` to switch to `admin` (kept for the browser tab; Logout resets it). Roles always come from `GET /api/v1/me` (Prism's named example), never from the mock.
- The mock auth (`src/app/core/auth/auth.providers.mock.ts`) is wired only through `fileReplacements` of the `mock` configuration and is not part of a production build.

## Tokens

- `angular-auth-oidc-client` keeps its whole state in **`sessionStorage`** (library default `DefaultSessionStorageService`) under one key, `0-apm-web` (`<config index>-<clientId>`), as JSON: the access token in `authzData`, the ID and refresh tokens in `authnResult` (`id_token`, `refresh_token`), plus flow data (`codeVerifier`, …). Nothing goes to `localStorage` or cookies; closing the tab ends the local session.
- The library attaches `Authorization: Bearer <authzData>` only when the request URL **starts with** a `secureRoutes` entry – here `http://localhost:5080/` (API base URL + `/`, `src/app/core/auth/oidc-config.ts`) – and only while an ID token is stored too. Without the trailing slash `http://localhost:50800/…` and `http://localhost:5080.evil.example/…` would match as well. Tested in `src/app/core/auth/auth.providers.spec.ts`.

## Manual check: forced 401 (local, logged in)

DevTools → _Network_ open, then in the console:

```js
// 1) Broken access token → one refresh, one retry, no login
const k = '0-apm-web',
  s = JSON.parse(sessionStorage[k]);
s.authzData = 'broken';
sessionStorage[k] = JSON.stringify(s);
```

Reload the page (in F1 `/me` is the only API call; it is sent once per page load). Expected, without a login: `GET /api/v1/me` **401** → `POST …/openid-connect/token` (`grant_type=refresh_token`) **200** → `GET /api/v1/me` **200**.

```js
// 2) Broken access token and refresh token → refresh fails → login
const k = '0-apm-web',
  s = JSON.parse(sessionStorage[k]);
s.authzData = 'broken';
s.authnResult.refresh_token = 'broken';
sessionStorage[k] = JSON.stringify(s);
```

Expected: `GET /api/v1/me` **401** → `POST …/token` **400** → redirect to the Keycloak login → after login `POST …/token` (`authorization_code`) **200** → `GET /api/v1/me` **200**.
