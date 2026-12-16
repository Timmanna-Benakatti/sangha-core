-- =====================================================================
-- 024 · Pigmy, completed
-- · Loans against a pigmy balance (deposit loans now accept pigmy accounts)
-- · Commission recovered from the agent when an account closes early
-- =====================================================================
BEGIN;

-- Deposit loans may be secured by a pigmy account
ALTER TABLE dl_loan DROP CONSTRAINT IF EXISTS dl_loan_deposit_kind_check;
ALTER TABLE dl_loan ADD CONSTRAINT dl_loan_deposit_kind_check CHECK (deposit_kind IN ('FIXED', 'RECURRING', 'PIGMY'));
-- A smaller share of a pigmy balance is lent: it is built up a little at a time
UPDATE product SET rules = rules || '{"pigmy_ltv":75}'::jsonb WHERE code = 'DL' AND NOT rules ? 'pigmy_ltv';

-- Closed before this many months: the commission paid on the account comes back from the agent
ALTER TABLE pg_scheme ADD COLUMN commission_recovery_months int NOT NULL DEFAULT 6 CHECK (commission_recovery_months BETWEEN 0 AND 60);

-- What each agent owes back, taken from their next commission
CREATE TABLE pg_commission_recovery (
    id              bigint        GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    agent_id        int           NOT NULL REFERENCES pg_agent (id),
    sub_account_id  bigint        REFERENCES pg_account (sub_account_id),     -- NULL for an amount carried forward
    collected       numeric(18,2) NOT NULL,
    pct             numeric(6,3)  NOT NULL,
    amount          numeric(18,2) NOT NULL CHECK (amount > 0),
    created_on      date          NOT NULL,
    commission_id   bigint        REFERENCES pg_commission (id),               -- the commission it was taken from
    note            varchar(200)
);
CREATE INDEX ix_pg_recovery_open ON pg_commission_recovery (agent_id) WHERE commission_id IS NULL;

-- A month's commission may be wiped out by recoveries: then nothing is posted
ALTER TABLE pg_commission ALTER COLUMN voucher_id DROP NOT NULL;
ALTER TABLE pg_commission ADD COLUMN gross numeric(18,2);
ALTER TABLE pg_commission ADD COLUMN recovered numeric(18,2) NOT NULL DEFAULT 0;
UPDATE pg_commission SET gross = amount WHERE gross IS NULL;
ALTER TABLE pg_commission ALTER COLUMN gross SET NOT NULL;

-- Collections taken on the agent's phone without a signal are sent later: keep when they were actually taken
ALTER TABLE pg_collection ADD COLUMN taken_at timestamptz;

COMMIT;
