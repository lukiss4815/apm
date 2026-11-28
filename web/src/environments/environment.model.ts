export interface Environment {
  /** API origin; contract paths already start with /api/v1. */
  apiBaseUrl: string;
  /** Keycloak OIDC settings; null in mock mode (no Keycloak, mock auth added in F1). */
  auth: { authority: string; clientId: string } | null;
}
