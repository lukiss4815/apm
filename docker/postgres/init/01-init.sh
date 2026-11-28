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
