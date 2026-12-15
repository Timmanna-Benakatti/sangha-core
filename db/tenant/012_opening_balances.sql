-- =====================================================================
-- 012: Opening balances when a branch starts using the software.
-- Drafted freely, posted once as a single OPENING voucher on the
-- "as on" date, before the branch's first business day.
-- =====================================================================
BEGIN;

CREATE TABLE opening_batch (
    branch_id   smallint     PRIMARY KEY REFERENCES branch (id),
    as_of       date         NOT NULL,
    status      varchar(8)   NOT NULL DEFAULT 'DRAFT' CHECK (status IN ('DRAFT', 'POSTED')),
    voucher_id  bigint       REFERENCES voucher (id),
    updated_by  bigint       REFERENCES app_user (id),
    updated_at  timestamptz  NOT NULL DEFAULT now(),
    posted_by   bigint       REFERENCES app_user (id),
    posted_at   timestamptz,
    CONSTRAINT chk_posted_voucher CHECK ((status = 'POSTED') = (voucher_id IS NOT NULL))
);

-- Sangha-level heads, as they stand in the old trial balance
CREATE TABLE opening_head_line (
    branch_id  smallint      NOT NULL REFERENCES opening_batch (branch_id),
    gl_code    varchar(10)   NOT NULL REFERENCES gl_account (code),
    debit      numeric(18,2) NOT NULL DEFAULT 0 CHECK (debit >= 0),
    credit     numeric(18,2) NOT NULL DEFAULT 0 CHECK (credit >= 0),
    note       varchar(200),
    PRIMARY KEY (branch_id, gl_code),
    CONSTRAINT chk_opening_one_side CHECK ((debit > 0) <> (credit > 0))
);

-- Each member account's balance (shares, savings), in the account's normal direction
CREATE TABLE opening_account_line (
    sub_account_id  bigint        PRIMARY KEY REFERENCES sub_account (id),
    branch_id       smallint      NOT NULL REFERENCES opening_batch (branch_id),
    amount          numeric(18,2) NOT NULL CHECK (amount > 0)
);
CREATE INDEX ix_opening_account_branch ON opening_account_line (branch_id);

-- Once posted, the draft is history: no more changes
CREATE FUNCTION trg_opening_locked() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE
    v_branch smallint := coalesce(NEW.branch_id, OLD.branch_id);
BEGIN
    IF EXISTS (SELECT 1 FROM opening_batch WHERE branch_id = v_branch AND status = 'POSTED') THEN
        RAISE EXCEPTION 'Opening balances of this branch are already posted; they cannot be changed';
    END IF;
    RETURN coalesce(NEW, OLD);
END $$;
CREATE TRIGGER opening_head_locked BEFORE INSERT OR UPDATE OR DELETE ON opening_head_line
    FOR EACH ROW EXECUTE FUNCTION trg_opening_locked();
CREATE TRIGGER opening_account_locked BEFORE INSERT OR UPDATE OR DELETE ON opening_account_line
    FOR EACH ROW EXECUTE FUNCTION trg_opening_locked();

-- Old member numbers are how members and staff know each other; make them searchable per branch
CREATE UNIQUE INDEX ux_member_old_no_branch ON member (home_branch_id, old_account_no) WHERE old_account_no IS NOT NULL;
COMMIT;
