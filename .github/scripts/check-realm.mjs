// Static checks of the Keycloak realm import (authentication.md §2). Run by the CI `config` job:
//   node .github/scripts/check-realm.mjs [docker/keycloak/realm-apm.json]
// Exits with 1 and lists every violated rule; prints "realm check: OK" otherwise.
import { readFileSync } from 'node:fs';

const path = process.argv[2] ?? 'docker/keycloak/realm-apm.json';
const realm = JSON.parse(readFileSync(path, 'utf8'));
const failures = [];
const fail = (message) => failures.push(message);

const client = (id) => realm.clients?.find((c) => c.clientId === id);
const user = (name) => realm.users?.find((u) => u.username === name);

// 1. reviewer has exactly Reviewer – no default-roles-apm (it is a composite that contains Author).
const reviewer = user('reviewer');
if (!reviewer) {
  fail('user reviewer is missing');
} else if (JSON.stringify(reviewer.realmRoles ?? []) !== JSON.stringify(['Reviewer'])) {
  fail(`user reviewer must have realmRoles ["Reviewer"] only, has ${JSON.stringify(reviewer.realmRoles)}`);
}

// 2. apm-api is a default client scope of every client, and it is an audience mapper for apm-api.
for (const id of ['apm-web', 'apm-mobile', 'apm-dev-cli']) {
  const c = client(id);
  if (!c) {
    fail(`client ${id} is missing`);
  } else if (!(c.defaultClientScopes ?? []).includes('apm-api')) {
    fail(`client ${id}: apm-api must be a default client scope`);
  }
}
const apmApi = realm.clientScopes?.find((s) => s.name === 'apm-api');
const audience = apmApi?.protocolMappers?.find((m) => m.protocolMapper === 'oidc-audience-mapper');
if (!audience) {
  fail('client scope apm-api with an oidc-audience-mapper is missing');
} else {
  if (audience.config?.['included.custom.audience'] !== 'apm-api') fail('apm-api audience mapper must include the custom audience apm-api');
  if (audience.config?.['access.token.claim'] !== 'true') fail('apm-api audience mapper must add the audience to the access token');
}

// 3. apm-web and apm-mobile: public, standard flow only, PKCE S256.
for (const id of ['apm-web', 'apm-mobile']) {
  const c = client(id);
  if (!c) continue;
  if (c.publicClient !== true) fail(`client ${id} must be public`);
  if (c.standardFlowEnabled !== true) fail(`client ${id} must use the standard (authorization code) flow`);
  if (c.implicitFlowEnabled !== false) fail(`client ${id}: implicitFlowEnabled must be explicitly false`);
  if (c.directAccessGrantsEnabled !== false) fail(`client ${id}: directAccessGrantsEnabled (password grant) must be explicitly false`);
  if (c.serviceAccountsEnabled === true) fail(`client ${id} must not have a service account`);
  if (c.attributes?.['pkce.code.challenge.method'] !== 'S256') fail(`client ${id} must require PKCE S256`);
  if ('secret' in c) fail(`client ${id} is public and must not have a secret`);
}

// 4. No literal secrets: every credential is the ${KC_DEV_USERS_PASSWORD} placeholder, and no other
//    password/secret value in the file is a literal.
for (const u of realm.users ?? []) {
  for (const cred of u.credentials ?? []) {
    if (cred.value !== '${KC_DEV_USERS_PASSWORD}') fail(`user ${u.username}: credential must be the \${KC_DEV_USERS_PASSWORD} placeholder`);
    if ('hashedSaltedValue' in cred || 'secretData' in cred) fail(`user ${u.username}: no hashed credentials in the import`);
  }
}
const placeholder = /^\$\{[A-Z0-9_]+\}$/;
(function walk(node, at) {
  if (Array.isArray(node)) return node.forEach((v, i) => walk(v, `${at}[${i}]`));
  if (node === null || typeof node !== 'object') return;
  for (const [key, value] of Object.entries(node)) {
    if (/password|secret/i.test(key) && typeof value === 'string' && value !== '' && !placeholder.test(value)) {
      fail(`literal secret at ${at}.${key}`);
    }
    walk(value, `${at}.${key}`);
  }
})(realm, '$');

// 5. No offline tokens (D-13): offline_access is neither a default nor an optional scope of apm-web and apm-dev-cli,
//    and not a realm-wide default scope, so clients created later do not get it either. Keycloak then rejects a request
//    for it with error=invalid_scope. apm-mobile is deliberately not checked: offline tokens on mobile are decided in M1
//    (doc/PROGRESS.md #3, #22).
for (const id of ['apm-web', 'apm-dev-cli']) {
  const c = client(id);
  if (!c) continue;
  for (const list of ['defaultClientScopes', 'optionalClientScopes']) {
    if ((c[list] ?? []).includes('offline_access')) fail(`client ${id}: offline_access must not be in ${list}`);
  }
}
for (const list of ['defaultDefaultClientScopes', 'defaultOptionalClientScopes']) {
  if ((realm[list] ?? []).includes('offline_access')) fail(`realm: offline_access must not be in ${list}`);
}

if (failures.length > 0) {
  console.error(`realm check: ${failures.length} problem(s) in ${path}`);
  for (const f of failures) console.error(`::error file=${path}::${f}`);
  process.exit(1);
}
console.log(`realm check: OK (${path})`);
