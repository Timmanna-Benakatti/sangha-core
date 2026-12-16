-- =====================================================================
-- 018 · Savings interest run
-- Interest on savings is worked out on the lowest balance between a set day
-- (the 10th by default) and the last day of each month, at the rate in force
-- at the month's end (plus the senior extra for members aged 60 or more), and
-- credited at the end of each period: monthly, quarterly, half-yearly or yearly.
-- A run covers the months since the last run, is checked in a preview, and is
-- posted as one voucher: Dr 5101 Interest on savings deposits, Cr each account.
-- =====================================================================
BEGIN;

CREATE TABLE sb_interest_run (
    id             bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    branch_id      smallint      NOT NULL REFERENCES branch (id),
    product_id     smallint      NOT NULL REFERENCES product (id),
    period_from    date          NOT NULL,
    period_to      date          NOT NULL CHECK (period_to >= period_from),
    frequency      varchar(12)   NOT NULL CHECK (frequency IN ('MONTHLY', 'QUARTERLY', 'HALF_YEARLY', 'YEARLY')),
    from_day       smallint      NOT NULL CHECK (from_day BETWEEN 1 AND 28),
    round_rupee    boolean       NOT NULL,
    accounts       int           NOT NULL CHECK (accounts >= 0),
    total          numeric(18,2) NOT NULL CHECK (total >= 0),
    status         varchar(10)   NOT NULL DEFAULT 'POSTED' CHECK (status IN ('POSTED', 'REVERSED')),
    voucher_id     bigint        REFERENCES voucher (id),
    run_by         bigint        NOT NULL REFERENCES app_user (id),
    run_at         timestamptz   NOT NULL DEFAULT now(),
    business_date  date          NOT NULL,
    reversed_by    bigint        REFERENCES app_user (id),
    reversed_at    timestamptz,
    reverse_reason varchar(300),
    reverse_voucher_id bigint    REFERENCES voucher (id),
    CONSTRAINT chk_sb_run_posted CHECK (status <> 'POSTED' OR total = 0 OR voucher_id IS NOT NULL)
);
-- A period is credited once; a reversed run frees it
CREATE UNIQUE INDEX ux_sb_interest_period ON sb_interest_run (branch_id, product_id, period_to) WHERE status = 'POSTED';

CREATE TABLE sb_interest_line (
    run_id          bigint        NOT NULL REFERENCES sb_interest_run (id),
    sub_account_id  bigint        NOT NULL REFERENCES sub_account (id),
    -- [{"month":"2026-10-01","minBalance":1234.00,"rate":4.0,"interest":4.11}, ...]
    months          jsonb         NOT NULL,
    interest        numeric(18,2) NOT NULL CHECK (interest > 0),
    PRIMARY KEY (run_id, sub_account_id)
);

-- Defaults for the savings product: half-yearly, lowest balance from the 10th, rounded to the rupee
UPDATE product SET rules = rules || '{"interest_frequency":"HALF_YEARLY","interest_from_day":10,"interest_round_rupee":true}'::jsonb
 WHERE kind = 'SAVINGS' AND NOT rules ? 'interest_frequency';

COMMIT;
