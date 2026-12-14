-- =====================================================================
-- 004 Ledger: business days, vouchers, posting rules, reversals
-- The database enforces the ledger rules as a safety net under the API:
-- nothing (a bug, a manual SQL session) can leave the books unbalanced.
-- =====================================================================

BEGIN;

-- ---------------------------------------------------------------------
-- Business days: each branch opens and closes its own day
-- ---------------------------------------------------------------------
CREATE TABLE business_day (
    branch_id      smallint    NOT NULL REFERENCES branch (id),
    business_date  date        NOT NULL,
    state          varchar(6)  NOT NULL CHECK (state IN ('OPEN', 'CLOSED')),
    opened_by      bigint      REFERENCES app_user (id),
    opened_at      timestamptz NOT NULL DEFAULT now(),
    closed_by      bigint      REFERENCES app_user (id),
    closed_at      timestamptz,
    PRIMARY KEY (branch_id, business_date)
);
-- At most one open day per branch
CREATE UNIQUE INDEX ux_business_day_one_open ON business_day (branch_id) WHERE state = 'OPEN';

-- Gapless voucher numbers per branch per financial year
CREATE TABLE voucher_sequence (
    branch_id       smallint   NOT NULL REFERENCES branch (id),
    financial_year  varchar(7) NOT NULL,
    last_no         bigint     NOT NULL DEFAULT 0,
    PRIMARY KEY (branch_id, financial_year)
);

CREATE TABLE voucher (
    id                   bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    voucher_no           varchar(40)  NOT NULL UNIQUE,
    branch_id            smallint     NOT NULL,
    business_date        date         NOT NULL,
    voucher_type         varchar(10)  NOT NULL CHECK (voucher_type IN ('RECEIPT', 'PAYMENT', 'TRANSFER', 'CONTRA')),
    event_code           varchar(40)  NOT NULL,
    narration            text,
    idempotency_key      varchar(80)  NOT NULL UNIQUE,
    maker_id             bigint       NOT NULL REFERENCES app_user (id),
    checker_id           bigint       REFERENCES app_user (id),
    reverses_voucher_id  bigint       UNIQUE REFERENCES voucher (id),
    posted_at            timestamptz  NOT NULL DEFAULT now(),
    FOREIGN KEY (branch_id, business_date) REFERENCES business_day (branch_id, business_date),
    CONSTRAINT chk_checker_not_maker CHECK (checker_id IS NULL OR checker_id <> maker_id)
);
CREATE INDEX ix_voucher_branch_date ON voucher (branch_id, business_date);

CREATE TABLE voucher_line (
    id              bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    voucher_id      bigint        NOT NULL REFERENCES voucher (id),
    line_no         smallint      NOT NULL,
    gl_code         varchar(10)   NOT NULL REFERENCES gl_account (code),
    sub_account_id  bigint        REFERENCES sub_account (id),
    debit           numeric(18,2) NOT NULL DEFAULT 0 CHECK (debit >= 0),
    credit          numeric(18,2) NOT NULL DEFAULT 0 CHECK (credit >= 0),
    CONSTRAINT chk_one_side  CHECK ((debit > 0) <> (credit > 0)),
    CONSTRAINT ux_line_no    UNIQUE (voucher_id, line_no)
);
CREATE INDEX ix_voucher_line_voucher ON voucher_line (voucher_id);
CREATE INDEX ix_voucher_line_gl      ON voucher_line (gl_code);
CREATE INDEX ix_voucher_line_sub     ON voucher_line (sub_account_id);

-- Requests that need a checker before they post (maker-checker)
CREATE TABLE txn_request (
    id            bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    branch_id     smallint     NOT NULL REFERENCES branch (id),
    kind          varchar(40)  NOT NULL,
    payload       jsonb        NOT NULL,
    amount        numeric(18,2) NOT NULL CHECK (amount > 0),
    reason        text,
    status        varchar(10)  NOT NULL DEFAULT 'PENDING' CHECK (status IN ('PENDING', 'APPROVED', 'REJECTED', 'POSTED')),
    maker_id      bigint       NOT NULL REFERENCES app_user (id),
    checker_id    bigint       REFERENCES app_user (id),
    voucher_id    bigint       REFERENCES voucher (id),
    created_at    timestamptz  NOT NULL DEFAULT now(),
    decided_at    timestamptz,
    CONSTRAINT chk_request_checker CHECK (checker_id IS NULL OR checker_id <> maker_id)
);
CREATE INDEX ix_txn_request_pending ON txn_request (branch_id) WHERE status = 'PENDING';

-- ---------------------------------------------------------------------
-- Helpers
-- ---------------------------------------------------------------------
CREATE FUNCTION financial_year(d date) RETURNS varchar
LANGUAGE sql IMMUTABLE AS $$
    WITH y AS (SELECT CASE WHEN extract(month FROM d) >= 4
                           THEN extract(year FROM d)::int
                           ELSE extract(year FROM d)::int - 1 END AS start_year)
    SELECT start_year::text || '-' || lpad(((start_year + 1) % 100)::text, 2, '0') FROM y
$$;

-- ---------------------------------------------------------------------
-- Rule: postings only on the branch's open business day
-- ---------------------------------------------------------------------
CREATE FUNCTION trg_voucher_day_open() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM business_day
                    WHERE branch_id = NEW.branch_id AND business_date = NEW.business_date AND state = 'OPEN') THEN
        RAISE EXCEPTION 'Business day % is not open at this branch', NEW.business_date;
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER voucher_day_open BEFORE INSERT ON voucher
    FOR EACH ROW EXECUTE FUNCTION trg_voucher_day_open();

-- ---------------------------------------------------------------------
-- Rule: lines post to ledgers; control ledgers need a matching, active
-- sub-account of the same branch
-- ---------------------------------------------------------------------
CREATE FUNCTION trg_voucher_line_check() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE
    g  gl_account%ROWTYPE;
    s  sub_account%ROWTYPE;
    v_branch smallint;
BEGIN
    SELECT * INTO g FROM gl_account WHERE code = NEW.gl_code;
    IF NOT g.is_postable OR NOT g.is_active THEN
        RAISE EXCEPTION 'GL % (%) cannot take postings; post to a ledger under it', g.code, g.name_en;
    END IF;

    IF g.is_control THEN
        IF NEW.sub_account_id IS NULL THEN
            RAISE EXCEPTION 'GL % (%) is a control account; the line must name a sub-account', g.code, g.name_en;
        END IF;
        SELECT * INTO s FROM sub_account WHERE id = NEW.sub_account_id;
        IF s.control_gl_code <> NEW.gl_code THEN
            RAISE EXCEPTION 'Account % belongs to GL %, not GL %', s.account_no, s.control_gl_code, NEW.gl_code;
        END IF;
        IF s.status <> 'ACTIVE' THEN
            RAISE EXCEPTION 'Account % is %', s.account_no, s.status;
        END IF;
        SELECT branch_id INTO v_branch FROM voucher WHERE id = NEW.voucher_id;
        IF s.branch_id <> v_branch THEN
            RAISE EXCEPTION 'Account % belongs to another branch; inter-branch postings are not enabled yet', s.account_no;
        END IF;
    ELSIF NEW.sub_account_id IS NOT NULL THEN
        RAISE EXCEPTION 'GL % is not a control account; the line must not name a sub-account', g.code;
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER voucher_line_check BEFORE INSERT ON voucher_line
    FOR EACH ROW EXECUTE FUNCTION trg_voucher_line_check();

-- ---------------------------------------------------------------------
-- Rule: keep balances in step; no sub-account may go negative
-- ---------------------------------------------------------------------
CREATE FUNCTION trg_voucher_line_balance() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE
    nb     char(1);
    delta  numeric(18,2);
    newbal numeric(18,2);
BEGIN
    IF NEW.sub_account_id IS NULL THEN
        RETURN NULL;
    END IF;
    SELECT normal_balance INTO nb FROM gl_account WHERE code = NEW.gl_code;
    delta := CASE WHEN nb = 'D' THEN NEW.debit - NEW.credit ELSE NEW.credit - NEW.debit END;

    UPDATE account_balance
       SET balance = balance + delta, row_version = row_version + 1, updated_at = now()
     WHERE sub_account_id = NEW.sub_account_id
    RETURNING balance INTO newbal;

    IF newbal < 0 THEN
        RAISE EXCEPTION 'Account % would go negative (%)',
            (SELECT account_no FROM sub_account WHERE id = NEW.sub_account_id), newbal;
    END IF;
    RETURN NULL;
END $$;
CREATE TRIGGER voucher_line_balance AFTER INSERT ON voucher_line
    FOR EACH ROW EXECUTE FUNCTION trg_voucher_line_balance();

-- ---------------------------------------------------------------------
-- Rule: every voucher balances and has at least two lines (at commit)
-- ---------------------------------------------------------------------
CREATE FUNCTION trg_voucher_balanced() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE
    vid    bigint;
    dr     numeric(18,2);
    cr     numeric(18,2);
    lines  int;
BEGIN
    IF TG_TABLE_NAME = 'voucher' THEN
        vid := NEW.id;
    ELSE
        vid := NEW.voucher_id;
    END IF;
    SELECT coalesce(sum(debit), 0), coalesce(sum(credit), 0), count(*)
      INTO dr, cr, lines
      FROM voucher_line WHERE voucher_id = vid;
    IF lines < 2 THEN
        RAISE EXCEPTION 'Voucher % has % line(s); at least 2 are required', vid, lines;
    END IF;
    IF dr <> cr THEN
        RAISE EXCEPTION 'Voucher % does not balance: debits % vs credits %', vid, dr, cr;
    END IF;
    RETURN NULL;
END $$;
CREATE CONSTRAINT TRIGGER voucher_balanced_on_voucher AFTER INSERT ON voucher
    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION trg_voucher_balanced();
CREATE CONSTRAINT TRIGGER voucher_balanced_on_line AFTER INSERT ON voucher_line
    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION trg_voucher_balanced();

-- ---------------------------------------------------------------------
-- Rule: posted entries are immutable; corrections are reversal vouchers
-- ---------------------------------------------------------------------
CREATE TRIGGER voucher_immutable BEFORE UPDATE OR DELETE ON voucher
    FOR EACH ROW EXECUTE FUNCTION trg_append_only();
CREATE TRIGGER voucher_line_immutable BEFORE UPDATE OR DELETE ON voucher_line
    FOR EACH ROW EXECUTE FUNCTION trg_append_only();
CREATE TRIGGER voucher_no_truncate BEFORE TRUNCATE ON voucher
    FOR EACH STATEMENT EXECUTE FUNCTION trg_append_only();
CREATE TRIGGER voucher_line_no_truncate BEFORE TRUNCATE ON voucher_line
    FOR EACH STATEMENT EXECUTE FUNCTION trg_append_only();

-- ---------------------------------------------------------------------
-- post_voucher: the single entry point for money movement
-- p_lines: [{"gl":"3102","account_no":"TL-KLD-000001","debit":1000},
--           {"gl":"2101","account_no":"SB-KLD-000001","credit":1000}]
-- The same idempotency key returns the first voucher instead of posting again.
-- ---------------------------------------------------------------------
CREATE FUNCTION post_voucher(
    p_branch_id        smallint,
    p_business_date    date,
    p_voucher_type     varchar,
    p_event_code       varchar,
    p_narration        text,
    p_idempotency_key  varchar,
    p_maker_id         bigint,
    p_lines            jsonb,
    p_reverses_id      bigint DEFAULT NULL,
    p_checker_id       bigint DEFAULT NULL
) RETURNS bigint LANGUAGE plpgsql AS $$
DECLARE
    v_id    bigint;
    v_fy    varchar := financial_year(p_business_date);
    v_no    bigint;
    v_code  varchar;
    v_dr    numeric(18,2);
    v_cr    numeric(18,2);
BEGIN
    SELECT id INTO v_id FROM voucher WHERE idempotency_key = p_idempotency_key;
    IF FOUND THEN
        RETURN v_id;
    END IF;

    SELECT coalesce(sum((l->>'debit')::numeric), 0), coalesce(sum((l->>'credit')::numeric), 0)
      INTO v_dr, v_cr
      FROM jsonb_array_elements(p_lines) l;
    IF jsonb_array_length(p_lines) < 2 OR v_dr <> v_cr THEN
        RAISE EXCEPTION 'Voucher does not balance: debits % vs credits % over % line(s)',
            v_dr, v_cr, jsonb_array_length(p_lines);
    END IF;

    IF EXISTS (SELECT 1 FROM jsonb_array_elements(p_lines) l
                WHERE l ? 'account_no'
                  AND NOT EXISTS (SELECT 1 FROM sub_account s WHERE s.account_no = l->>'account_no')) THEN
        RAISE EXCEPTION 'Unknown account number in voucher lines';
    END IF;

    -- Lock affected balances in id order to avoid deadlocks
    PERFORM 1 FROM account_balance
     WHERE sub_account_id IN (SELECT s.id FROM sub_account s
                               JOIN jsonb_array_elements(p_lines) l ON s.account_no = l->>'account_no')
     ORDER BY sub_account_id FOR UPDATE;

    INSERT INTO voucher_sequence (branch_id, financial_year, last_no) VALUES (p_branch_id, v_fy, 1)
    ON CONFLICT (branch_id, financial_year) DO UPDATE SET last_no = voucher_sequence.last_no + 1
    RETURNING last_no INTO v_no;
    SELECT code INTO v_code FROM branch WHERE id = p_branch_id;

    INSERT INTO voucher (voucher_no, branch_id, business_date, voucher_type, event_code, narration,
                         idempotency_key, maker_id, checker_id, reverses_voucher_id)
    VALUES (v_code || '/' || v_fy || '/' || lpad(v_no::text, 6, '0'), p_branch_id, p_business_date,
            p_voucher_type, p_event_code, p_narration, p_idempotency_key, p_maker_id, p_checker_id, p_reverses_id)
    RETURNING id INTO v_id;

    INSERT INTO voucher_line (voucher_id, line_no, gl_code, sub_account_id, debit, credit)
    SELECT v_id, l.ord, l.val->>'gl',
           (SELECT s.id FROM sub_account s WHERE s.account_no = l.val->>'account_no'),
           coalesce((l.val->>'debit')::numeric, 0), coalesce((l.val->>'credit')::numeric, 0)
      FROM jsonb_array_elements(p_lines) WITH ORDINALITY AS l(val, ord);

    RETURN v_id;
END $$;

-- Reversal: the original's lines with sides swapped, posted on today's open day
CREATE FUNCTION reverse_voucher(p_voucher_id bigint, p_business_date date, p_maker_id bigint, p_reason text)
RETURNS bigint LANGUAGE plpgsql AS $$
DECLARE
    v       voucher%ROWTYPE;
    v_lines jsonb;
BEGIN
    SELECT * INTO v FROM voucher WHERE id = p_voucher_id;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Voucher % not found', p_voucher_id;
    END IF;
    IF v.reverses_voucher_id IS NOT NULL THEN
        RAISE EXCEPTION 'Voucher % is itself a reversal', v.voucher_no;
    END IF;

    SELECT jsonb_agg(jsonb_strip_nulls(jsonb_build_object(
               'gl', vl.gl_code,
               'account_no', s.account_no,
               'debit', nullif(vl.credit, 0),
               'credit', nullif(vl.debit, 0))) ORDER BY vl.line_no)
      INTO v_lines
      FROM voucher_line vl LEFT JOIN sub_account s ON s.id = vl.sub_account_id
     WHERE vl.voucher_id = p_voucher_id;

    RETURN post_voucher(v.branch_id, p_business_date, v.voucher_type, 'REVERSAL',
                        'Reversal of ' || v.voucher_no || ': ' || p_reason,
                        'REV-' || v.id, p_maker_id, v_lines, v.id);
END $$;

-- ---------------------------------------------------------------------
-- Reporting views (every view carries branch_id; omit the filter for consolidated)
-- ---------------------------------------------------------------------
CREATE VIEW v_gl_branch_balance AS
SELECT v.branch_id, g.code, g.name_en, g.name_kn, g.account_type, g.normal_balance, g.is_control,
       sum(vl.debit)  AS total_debit,
       sum(vl.credit) AS total_credit,
       CASE WHEN g.normal_balance = 'D' THEN sum(vl.debit) - sum(vl.credit)
            ELSE sum(vl.credit) - sum(vl.debit) END AS balance
  FROM voucher_line vl
  JOIN voucher v    ON v.id = vl.voucher_id
  JOIN gl_account g ON g.code = vl.gl_code
 GROUP BY v.branch_id, g.id;

CREATE VIEW v_trial_balance AS
SELECT branch_id, code, name_en, name_kn,
       greatest(total_debit - total_credit, 0) AS debit_balance,
       greatest(total_credit - total_debit, 0) AS credit_balance
  FROM v_gl_branch_balance
 WHERE total_debit <> 0 OR total_credit <> 0;

-- Control ledger = sum of its sub-ledger, per branch (the day-end check)
CREATE VIEW v_control_reconciliation AS
WITH ctl AS (
    SELECT branch_id, code, balance FROM v_gl_branch_balance WHERE is_control
), sub AS (
    SELECT s.branch_id, s.control_gl_code AS code, sum(ab.balance) AS balance
      FROM sub_account s JOIN account_balance ab ON ab.sub_account_id = s.id
     GROUP BY s.branch_id, s.control_gl_code
)
SELECT coalesce(ctl.branch_id, sub.branch_id) AS branch_id,
       coalesce(ctl.code, sub.code)           AS code,
       coalesce(ctl.balance, 0)               AS control_balance,
       coalesce(sub.balance, 0)               AS sub_ledger_total,
       coalesce(ctl.balance, 0) - coalesce(sub.balance, 0) AS difference
  FROM ctl FULL JOIN sub ON ctl.branch_id = sub.branch_id AND ctl.code = sub.code;

CREATE VIEW v_account_statement AS
SELECT s.id AS sub_account_id, s.account_no, s.owner_name, v.branch_id, v.business_date,
       v.voucher_no, v.event_code, v.narration, vl.debit, vl.credit,
       sum(CASE WHEN g.normal_balance = 'D' THEN vl.debit - vl.credit ELSE vl.credit - vl.debit END)
           OVER (PARTITION BY s.id ORDER BY v.id, vl.line_no) AS running_balance,
       v.id AS voucher_id, vl.line_no
  FROM voucher_line vl
  JOIN voucher v      ON v.id = vl.voucher_id
  JOIN sub_account s  ON s.id = vl.sub_account_id
  JOIN gl_account g   ON g.code = vl.gl_code;

-- ---------------------------------------------------------------------
-- Day-begin and day-end, per branch
-- ---------------------------------------------------------------------
CREATE FUNCTION open_day(p_branch_id smallint, p_date date, p_user_id bigint) RETURNS void
LANGUAGE plpgsql AS $$
BEGIN
    IF EXISTS (SELECT 1 FROM business_day WHERE branch_id = p_branch_id AND state = 'OPEN') THEN
        RAISE EXCEPTION 'Another business day is still open at this branch; close it first';
    END IF;
    IF EXISTS (SELECT 1 FROM business_day WHERE branch_id = p_branch_id AND business_date >= p_date) THEN
        RAISE EXCEPTION 'Business day % is not after the last day at this branch', p_date;
    END IF;
    INSERT INTO business_day (branch_id, business_date, state, opened_by) VALUES (p_branch_id, p_date, 'OPEN', p_user_id);
END $$;

CREATE FUNCTION close_day(p_branch_id smallint, p_date date, p_user_id bigint) RETURNS void
LANGUAGE plpgsql AS $$
DECLARE
    bad int;
    pending int;
BEGIN
    SELECT count(*) INTO bad FROM v_control_reconciliation WHERE branch_id = p_branch_id AND difference <> 0;
    IF bad > 0 THEN
        RAISE EXCEPTION 'Cannot close %: % control account(s) do not match their sub-ledger', p_date, bad;
    END IF;
    SELECT count(*) INTO pending FROM txn_request WHERE branch_id = p_branch_id AND status IN ('PENDING', 'APPROVED');
    IF pending > 0 THEN
        RAISE EXCEPTION 'Cannot close %: % request(s) are waiting for approval or posting', p_date, pending;
    END IF;
    UPDATE business_day SET state = 'CLOSED', closed_at = now(), closed_by = p_user_id
     WHERE branch_id = p_branch_id AND business_date = p_date AND state = 'OPEN';
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Business day % is not open at this branch', p_date;
    END IF;
END $$;

COMMIT;
