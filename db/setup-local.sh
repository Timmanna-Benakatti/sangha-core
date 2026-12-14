#!/usr/bin/env sh
# Creates the catalog and demo tenant databases from scratch and runs the tests.
# Uses the standard PG* environment variables (PGHOST, PGUSER, PGPASSWORD...).
set -eu
cd "$(dirname "$0")"
run() { psql -v ON_ERROR_STOP=1 -q -X "$@" >/dev/null; }

psql -X -q -d postgres -c "DROP DATABASE IF EXISTS sangha_catalog" -c "DROP DATABASE IF EXISTS sangha_sadguru_sai" \
     -c "CREATE DATABASE sangha_catalog" -c "CREATE DATABASE sangha_sadguru_sai"

for f in catalog/*.sql; do run -d sangha_catalog -f "$f"; done
run -d sangha_catalog -f seed/demo_catalog.sql

for f in tenant/*.sql; do run -d sangha_sadguru_sai -f "$f"; done
run -d sangha_sadguru_sai -f seed/demo_tenant.sql

psql -X -q -d sangha_sadguru_sai -f tests/ledger_tests.sql
