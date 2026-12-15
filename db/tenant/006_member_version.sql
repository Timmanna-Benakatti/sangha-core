-- Editing a member after admission.
-- version: every edit must send the version it read; a stale edit is refused instead of overwriting someone else's change.
BEGIN;

ALTER TABLE member
    ADD COLUMN version     integer      NOT NULL DEFAULT 1 CHECK (version >= 1),
    ADD COLUMN updated_at  timestamptz,
    ADD COLUMN updated_by  bigint       REFERENCES app_user (id);

COMMIT;
