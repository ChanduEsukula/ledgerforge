-- LedgerForge — Neon PostgreSQL Least-Privilege Role Bootstrap
-- Run ONCE against your Neon DIRECT (unpooled) endpoint as the database owner (e.g., neondb_owner)
-- AFTER creating your Neon project and BEFORE deploying runtime containers.
--
-- IMPORTANT:
--   1. Replace <STRONG_RUNTIME_PASSWORD> with a randomly generated 32+ char password.
--   2. NEVER commit real passwords or connection strings to git.
--   3. Use the owner/migration role ONLY in POSTGRES_MIGRATION_CONNECTION (direct endpoint, no -pooler).
--   4. Use ledgerforge_runtime ONLY in POSTGRES_RUNTIME_CONNECTION (pooled -pooler endpoint).

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'ledgerforge_runtime') THEN
        CREATE ROLE ledgerforge_runtime LOGIN PASSWORD '<STRONG_RUNTIME_PASSWORD>' NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT;
    END IF;
END
$$;

-- Allow connecting to the database and reading/writing schema objects without DDL rights.
GRANT CONNECT ON DATABASE neondb TO ledgerforge_runtime;
GRANT USAGE ON SCHEMA public TO ledgerforge_runtime;
REVOKE CREATE ON SCHEMA public FROM ledgerforge_runtime;

-- Grant DML on existing tables/sequences (if migrations have already been applied).
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO ledgerforge_runtime;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO ledgerforge_runtime;

-- Ensure future tables/sequences created by neondb_owner during EF Core migrations
-- automatically grant DML rights to ledgerforge_runtime.
ALTER DEFAULT PRIVILEGES FOR ROLE neondb_owner IN SCHEMA public
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO ledgerforge_runtime;

ALTER DEFAULT PRIVILEGES FOR ROLE neondb_owner IN SCHEMA public
    GRANT USAGE, SELECT ON SEQUENCES TO ledgerforge_runtime;
