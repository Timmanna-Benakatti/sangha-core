-- Audit log hardening: where each action came from, and a hash chain that makes any
-- change or removal of an entry detectable (the table is already append-only).
BEGIN;

-- The API sets app.client_ip / app.user_agent on its connection for each request
ALTER TABLE audit_log
    ADD COLUMN client_ip  text DEFAULT nullif(current_setting('app.client_ip', true), ''),
    ADD COLUMN user_agent text DEFAULT left(nullif(current_setting('app.user_agent', true), ''), 200),
    ADD COLUMN prev_hash  bytea,
    ADD COLUMN row_hash   bytea;

-- What goes into an entry's fingerprint: its content plus the previous entry's fingerprint
CREATE FUNCTION audit_row_hash(p_prev bytea, a audit_log) RETURNS bytea
LANGUAGE sql IMMUTABLE AS $$
    SELECT sha256(coalesce(p_prev, '\x'::bytea) || convert_to(concat_ws('|',
        a.id, to_char(a.at AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.US'), a.user_id, a.branch_id, a.action,
        a.entity, a.entity_id, a.details::text, a.client_ip), 'UTF8'))
$$;

CREATE FUNCTION trg_audit_chain() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    -- One writer at a time extends the chain, so two entries never claim the same predecessor
    PERFORM pg_advisory_xact_lock(hashtext('audit_log_chain'));
    SELECT row_hash INTO NEW.prev_hash FROM audit_log ORDER BY id DESC LIMIT 1;
    NEW.row_hash := audit_row_hash(NEW.prev_hash, NEW);
    RETURN NEW;
END $$;

-- Chain the entries written before this migration, in order
ALTER TABLE audit_log DISABLE TRIGGER audit_log_append_only;
DO $$
DECLARE r audit_log; prev bytea := NULL;
BEGIN
    FOR r IN SELECT * FROM audit_log ORDER BY id LOOP
        UPDATE audit_log SET prev_hash = prev, row_hash = audit_row_hash(prev, r) WHERE id = r.id;
        prev := audit_row_hash(prev, r);
    END LOOP;
END $$;
ALTER TABLE audit_log ENABLE TRIGGER audit_log_append_only;

CREATE TRIGGER audit_log_chain BEFORE INSERT ON audit_log FOR EACH ROW EXECUTE FUNCTION trg_audit_chain();

-- Walks the chain; returns the first entry that does not match (none = intact)
CREATE FUNCTION verify_audit_chain(OUT checked bigint, OUT first_broken_id bigint) LANGUAGE plpgsql STABLE AS $$
DECLARE r audit_log; prev bytea := NULL;
BEGIN
    checked := 0;
    FOR r IN SELECT * FROM audit_log ORDER BY id LOOP
        checked := checked + 1;
        IF r.prev_hash IS DISTINCT FROM prev OR r.row_hash IS DISTINCT FROM audit_row_hash(prev, r) THEN
            first_broken_id := r.id;
            RETURN;
        END IF;
        prev := r.row_hash;
    END LOOP;
END $$;

CREATE INDEX ix_audit_log_user ON audit_log (user_id, at);

-- Managers review staff activity
UPDATE app_role SET permissions = array_append(permissions, 'audit.view')
 WHERE code = 'MANAGER' AND NOT 'audit.view' = ANY (permissions);

COMMIT;
