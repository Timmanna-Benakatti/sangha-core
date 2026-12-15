-- =====================================================================
-- 010: Manual vouchers (expense, income, transfer, journal) and the
-- sangha's own account heads
-- =====================================================================
BEGIN;

-- Who was paid or who paid, the bill, and how: kept beside the voucher, never changed
CREATE TABLE voucher_detail (
    voucher_id      bigint       PRIMARY KEY REFERENCES voucher (id),
    kind            varchar(10)  NOT NULL CHECK (kind IN ('PAYMENT', 'RECEIPT', 'TRANSFER', 'JOURNAL')),
    party           varchar(160),
    reference_no    varchar(60),
    payment_mode    varchar(10)  CHECK (payment_mode IN ('CASH', 'CHEQUE', 'NEFT', 'UPI', 'OTHER')),
    instrument_no   varchar(40),
    line_notes      jsonb,
    request_id      bigint       REFERENCES txn_request (id)
);
CREATE TRIGGER voucher_detail_immutable BEFORE UPDATE OR DELETE ON voucher_detail
    FOR EACH ROW EXECUTE FUNCTION trg_append_only();

-- ---------------------------------------------------------------------
-- Rule: manual vouchers (event JV_*) touch only heads open to manual
-- entries; the only control ledger they may use is a cash drawer, and a
-- journal never moves cash.
-- ---------------------------------------------------------------------
CREATE FUNCTION trg_manual_voucher_line() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE
    v_event varchar;
    g       gl_account%ROWTYPE;
BEGIN
    SELECT event_code INTO v_event FROM voucher WHERE id = NEW.voucher_id;
    IF v_event NOT LIKE 'JV\_%' THEN
        RETURN NEW;
    END IF;
    SELECT * INTO g FROM gl_account WHERE code = NEW.gl_code;
    IF g.is_control AND g.code <> '3102' THEN
        RAISE EXCEPTION 'GL % (%) is kept by the member and loan modules; it cannot take manual entries', g.code, g.name_en;
    END IF;
    IF NOT g.is_control AND NOT g.allow_manual THEN
        RAISE EXCEPTION 'GL % (%) does not take manual entries', g.code, g.name_en;
    END IF;
    IF v_event = 'JV_JOURNAL' AND g.parent_code = '3100' THEN
        RAISE EXCEPTION 'A journal voucher cannot move cash; use an expense, income or transfer voucher';
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER voucher_line_manual BEFORE INSERT ON voucher_line
    FOR EACH ROW EXECUTE FUNCTION trg_manual_voucher_line();

-- ---------------------------------------------------------------------
-- Account heads the sangha adds itself (a second bank account, a local
-- expense head): always a plain ledger under an existing group
-- ---------------------------------------------------------------------
CREATE FUNCTION next_ledger_code(p_parent varchar) RETURNS varchar
LANGUAGE plpgsql AS $$
DECLARE
    v_next int;
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('gl_account_code'));
    SELECT coalesce(max(code::int), p_parent::int) + 1 INTO v_next
      FROM gl_account WHERE parent_code = p_parent AND code ~ '^[0-9]+$';
    IF v_next >= p_parent::int + 100 THEN
        RAISE EXCEPTION 'Group % has no free ledger codes left', p_parent;
    END IF;
    RETURN v_next::text;
END $$;

COMMIT;
