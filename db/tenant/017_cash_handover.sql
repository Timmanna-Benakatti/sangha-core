-- =====================================================================
-- 017 · Day-end cash handover
-- Each cashier counts the drawer note by note and hands it to the manager,
-- who puts it in the main safe. A shortage is held in Suspense - debit (3705)
-- until recovered; an excess in Suspense - credit (2408). The day cannot be
-- closed while a drawer still holds cash or a count is waiting.
-- In the morning the manager issues cash from the safe to each drawer.
-- =====================================================================
BEGIN;

CREATE TABLE cash_handover (
    id             bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    branch_id      smallint      NOT NULL REFERENCES branch (id),
    business_date  date          NOT NULL,
    drawer_id      bigint        NOT NULL REFERENCES sub_account (id),
    cashier_id     bigint        NOT NULL REFERENCES app_user (id),
    -- Notes and coins counted: {"500": 12, "200": 3, ...}; loose_amount holds odd coins and paise
    denominations  jsonb         NOT NULL,
    loose_amount   numeric(18,2) NOT NULL DEFAULT 0 CHECK (loose_amount >= 0),
    counted        numeric(18,2) NOT NULL CHECK (counted >= 0),
    book_balance   numeric(18,2) NOT NULL,
    difference     numeric(18,2) GENERATED ALWAYS AS (counted - book_balance) STORED,
    remarks        varchar(300),
    status         varchar(10)   NOT NULL DEFAULT 'SUBMITTED' CHECK (status IN ('SUBMITTED', 'ACCEPTED', 'RETURNED')),
    submitted_at   timestamptz   NOT NULL DEFAULT now(),
    decided_by     bigint        REFERENCES app_user (id),
    decided_at     timestamptz,
    decision_note  varchar(300),
    voucher_id     bigint        REFERENCES voucher (id),
    CONSTRAINT chk_handover_decided CHECK (status = 'SUBMITTED' OR (decided_by IS NOT NULL AND decided_at IS NOT NULL)),
    CONSTRAINT chk_handover_posted CHECK (status <> 'ACCEPTED' OR voucher_id IS NOT NULL)
);
CREATE INDEX ix_cash_handover_day ON cash_handover (branch_id, business_date);
-- One count at a time per drawer
CREATE UNIQUE INDEX ux_cash_handover_waiting ON cash_handover (drawer_id) WHERE status = 'SUBMITTED';

-- close_day gains the cash check. Opening balances close their go-live day without it,
-- since drawers may start with cash brought in from the old books.
DROP FUNCTION close_day(smallint, date, bigint);
CREATE FUNCTION close_day(p_branch_id smallint, p_date date, p_user_id bigint, p_check_cash boolean DEFAULT true) RETURNS void
LANGUAGE plpgsql AS $$
DECLARE
    bad int;
    pending int;
    holders text;
BEGIN
    SELECT count(*) INTO bad FROM v_control_reconciliation WHERE branch_id = p_branch_id AND difference <> 0;
    IF bad > 0 THEN
        RAISE EXCEPTION 'Cannot close %: % control account(s) do not match their sub-ledger', p_date, bad;
    END IF;
    SELECT count(*) INTO pending FROM txn_request WHERE branch_id = p_branch_id AND status IN ('PENDING', 'APPROVED');
    IF pending > 0 THEN
        RAISE EXCEPTION 'Cannot close %: % request(s) are waiting for approval or posting', p_date, pending;
    END IF;
    IF p_check_cash THEN
        SELECT string_agg(DISTINCT s.owner_name, ', ') INTO holders
          FROM sub_account s
          LEFT JOIN account_balance ab ON ab.sub_account_id = s.id
         WHERE s.owner_type = 'TELLER' AND s.branch_id = p_branch_id
           AND (coalesce(ab.balance, 0) <> 0
                OR EXISTS (SELECT 1 FROM cash_handover h WHERE h.drawer_id = s.id AND h.status = 'SUBMITTED'));
        IF holders IS NOT NULL THEN
            RAISE EXCEPTION 'Cannot close %: cash not handed over by %', p_date, holders;
        END IF;
    END IF;
    UPDATE business_day SET state = 'CLOSED', closed_at = now(), closed_by = p_user_id
     WHERE branch_id = p_branch_id AND business_date = p_date AND state = 'OPEN';
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Business day % is not open at this branch', p_date;
    END IF;
END $$;

COMMIT;
