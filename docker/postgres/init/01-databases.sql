-- Stage 32 Крок 3: dedicated databases for extracted services.
--
-- postgres:17 runs files in /docker-entrypoint-initdb.d ONLY when the data
-- directory is empty (first container start). For an existing dev volume
-- (pgdata already initialized) this script never runs — create the database
-- manually instead:
--
--   docker exec erp_postgres_db psql -U erp_admin -d postgres \
--     -c "CREATE DATABASE erp_inventory;"
--
-- The \gexec guard below keeps this file idempotent on fresh volumes: the
-- CREATE DATABASE statement is emitted only when the database is missing.
-- (CREATE DATABASE cannot run inside a transaction block or a DO block,
-- hence the psql meta-command instead of a PL/pgSQL IF.)
SELECT 'CREATE DATABASE erp_inventory'
WHERE NOT EXISTS (SELECT 1 FROM pg_database WHERE datname = 'erp_inventory')\gexec
