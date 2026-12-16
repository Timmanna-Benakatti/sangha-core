-- =====================================================================
-- 002: backup log. One row per database copied, nightly or on request.
-- =====================================================================
BEGIN;

CREATE TABLE backup_run (
    id             bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    database_name  varchar(63)  NOT NULL,
    sangha_code    varchar(20),                          -- NULL for the catalog
    kind           varchar(10)  NOT NULL CHECK (kind IN ('NIGHTLY', 'MANUAL', 'CATCH_UP')),
    status         varchar(10)  NOT NULL DEFAULT 'RUNNING' CHECK (status IN ('RUNNING', 'OK', 'FAILED')),
    started_at     timestamptz  NOT NULL DEFAULT now(),
    finished_at    timestamptz,
    file_name      text,                                 -- relative to the backup folder
    size_bytes     bigint,
    sha256         char(64),
    encrypted      boolean      NOT NULL DEFAULT false,
    requested_by   varchar(120),
    error          text,
    pruned_at      timestamptz                           -- file deleted by the keep rules
);
CREATE INDEX ix_backup_run_db ON backup_run (database_name, started_at DESC);

COMMIT;
