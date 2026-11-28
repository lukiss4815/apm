# Mobile App (React Native)

> **Read this when:** you work in `./mobile`.
> **Related:** [authentication.md §5](authentication.md#5-token-handling-in-clients) · [api.md](api.md) · [workflow.md](workflow.md) · [implementation-stages.md §5](implementation-stages.md#5-mobile-stages-react-native-mobile)

## 1. Scope
The mobile app supports reviewers on the go. MVP features only:
1. Log in (Keycloak, Authorization Code + PKCE).
2. Pending reviews list (`GET /reviews/pending`).
3. Version details: playbook name, version, author, target groups, task list summary (name + module), YAML (read-only, monospace, scrollable), validation summary.
4. Approve, or reject with a required comment (`POST /versions/{id}/reviews`).

Not in the MVP: authoring/editing, admin functions, push notifications, offline mode.

The platform choice follows the declared project stack: **React Native**. Turning the web app into a PWA ([frontend.md](frontend.md), stage F7) is an optional extra and does not replace this app unless the course supervisor agrees.

## 2. Stack
| Concern | Choice |
|---|---|
| Framework | React Native with Expo (TypeScript) |
| Auth | `expo-auth-session` (PKCE built in) – or `react-native-app-auth` if the team uses a bare React Native project |
| Token storage | `expo-secure-store` (Keychain / Keystore); never AsyncStorage |
| API types | Generated from `agent-docs/reference/openapi.yaml` (e.g. `openapi-typescript`); one small fetch wrapper adds the bearer token and parses ProblemDetails |
| Navigation | React Navigation (stack: Login → Pending → Version → Decision) |

Do not add global state libraries; React Query is acceptable for fetching/caching if the team wants it.

## 3. Rules
- Show Approve/Reject only when `Review` ∈ `allowedActions` of the version. The backend rejects self-review anyway; the app must not try to hide it by its own logic.
- Rejection requires a non-blank comment (client check + server 400).
- After a decision, reload the pending list (the version disappears).
- 401 → refresh once, then log in again. 409 `version_not_in_review` → "Someone else already reviewed this version", reload.

## 4. Local development
- Android emulator: the app uses `http://localhost:8080` (Keycloak) and `http://localhost:5080` (API). Run `adb reverse tcp:8080 tcp:8080` and `adb reverse tcp:5080 tcp:5080` so `localhost` inside the emulator reaches the host. This keeps the token issuer identical to the web app (`http://localhost:8080/realms/apm`).
- iOS simulator: `localhost` reaches the host directly.
- Physical phones would need a LAN address and a different `KC_HOSTNAME` – out of scope for the MVP.
- Keycloak client `apm-mobile`: redirect URI `apm://auth/callback` (development build with scheme `apm`). When testing in Expo Go, also register the URI printed by `AuthSession.makeRedirectUri()` in the **development** realm only.
