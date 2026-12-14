#!/usr/bin/env sh
# Builds throwaway test databases (sangha_dbtest*) from the scripts and runs the ledger rule tests.
# Uses the standard PG* environment variables (PGHOST, PGUSER, PGPASSWORD...).
set -eu
cd "$(dirname "$0")"
run() { psql -v ON_ERROR_STOP=1 -q -X "$@" >/dev/null; }

psql -X -q -d postgres -c "DROP DATABASE IF EXISTS sangha_dbtest_catalog" -c "DROP DATABASE IF EXISTS sangha_dbtest" \
     -c "CREATE DATABASE sangha_dbtest_catalog" -c "CREATE DATABASE sangha_dbtest"

for f in catalog/*.sql; do run -d sangha_dbtest_catalog -f "$f"; done
run -d sangha_dbtest_catalog -f seed/demo_catalog.sql

for f in tenant/*.sql; do run -d sangha_dbtest -f "$f"; done
run -d sangha_dbtest -f seed/demo_tenant.sql

psql -X -q -d sangha_dbtest -f tests/ledger_tests.sql
