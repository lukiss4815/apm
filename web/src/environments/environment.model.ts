export interface Environment {
  /** API origin; contract paths already start with /api/v1. */
  apiBaseUrl: string;
  /** Keycloak OIDC settings; null in mock mode (no Keycloak, auth.providers.mock.ts). */
  auth: { authority: string; clientId: string } | null;
}
