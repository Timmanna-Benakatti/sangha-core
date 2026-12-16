-- =====================================================================
-- 023 · Pigmy (daily deposit) collection
-- An agent visits members every day and collects small amounts. Each
-- collection is credited to the member at once; the cash sits with the
-- agent (3103, one sub-account per agent) until a cashier receives it.
-- Interest is on daily balances, paid at closure. Closing before the
-- minimum months earns nothing and pays a deduction. Agents earn a
-- commission on what they collect, worked out month by month.
-- Postings: 2104 Pigmy deposits (control), 3103 cash with agents (control),
-- 5104 interest, 5303 commission, 2409 commission payable, 4408 deductions.
-- =====================================================================
BEGIN;

INSERT INTO gl_account (code, parent_code, level, account_type, normal_balance, is_control, allow_manual, report_line_code, name_en, name_kn) VALUES
('2409', '2400', 3, 'LIABILITY', 'C', false, false, 'BS_LIA_OTHER', 'Pigmy agent commission payable', 'ಪಾವತಿಸಬೇಕಾದ ಪಿಗ್ಮಿ ಏಜೆಂಟ್ ಕಮಿಷನ್'),
('4408', '4400', 3, 'INCOME',    'C', false, false, 'PL_INC_OTHER', 'Pigmy early closure deductions', 'ಪಿಗ್ಮಿ ಅವಧಿಪೂರ್ವ ಮುಕ್ತಾಯ ಕಡಿತ')
ON CONFLICT (code) DO NOTHING;

-- Agents sign in to collect; they see only their own members
INSERT INTO app_role (code, name_en, name_kn, permissions) VALUES
('AGENT', 'Pigmy agent', 'ಪಿಗ್ಮಿ ಏಜೆಂಟ್', ARRAY['pigmy.collect'])
ON CONFLICT (code) DO NOTHING;
UPDATE app_role SET permissions = array_append(permissions, 'pigmy.manage')
 WHERE code = 'MANAGER' AND NOT 'pigmy.manage' = ANY (permissions);

CREATE TABLE pg_scheme (
    code                   varchar(10)   PRIMARY KEY CHECK (code ~ '^[A-Z0-9]{2,10}$'),
    name_en                varchar(120)  NOT NULL,
    name_kn                varchar(200)  NOT NULL,
    months                 int           NOT NULL CHECK (months BETWEEN 3 AND 120),
    rate                   numeric(6,3)  NOT NULL CHECK (rate >= 0 AND rate < 20),
    min_daily              numeric(18,2) NOT NULL DEFAULT 10 CHECK (min_daily > 0),
    -- Closing before this many months: no interest, and this share of the balance is kept
    premature_min_months   int           NOT NULL DEFAULT 6 CHECK (premature_min_months >= 0),
    premature_deduction    numeric(6,3)  NOT NULL DEFAULT 3 CHECK (premature_deduction BETWEEN 0 AND 10),
    -- Closing after that but before maturity: the rate less this
    premature_rate_cut     numeric(6,3)  NOT NULL DEFAULT 1 CHECK (premature_rate_cut BETWEEN 0 AND 10),
    is_active              boolean       NOT NULL DEFAULT true,
    sort                   smallint      NOT NULL DEFAULT 100
);

CREATE TABLE pg_agent (
    id               int           GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    user_id          bigint        NOT NULL REFERENCES app_user (id),
    branch_id        smallint      NOT NULL REFERENCES branch (id),
    sub_account_id   bigint        NOT NULL UNIQUE REFERENCES sub_account (id),    -- cash held by the agent (3103)
    member_id        bigint        REFERENCES member (id),                          -- commission can go to this member's savings
    commission_pct   numeric(6,3)  NOT NULL DEFAULT 3 CHECK (commission_pct BETWEEN 0 AND 10),
    security_deposit numeric(18,2) NOT NULL DEFAULT 0 CHECK (security_deposit >= 0),
    area             varchar(200),
    is_active        boolean       NOT NULL DEFAULT true,
    joined_on        date          NOT NULL,
    UNIQUE (user_id, branch_id)
);

CREATE TABLE pg_account (
    sub_account_id    bigint        PRIMARY KEY REFERENCES sub_account (id),
    scheme_code       varchar(10)   NOT NULL REFERENCES pg_scheme (code),
    member_id         bigint        NOT NULL REFERENCES member (id),
    agent_id          int           NOT NULL REFERENCES pg_agent (id),
    daily_amount      numeric(18,2) NOT NULL CHECK (daily_amount > 0),
    months            int           NOT NULL CHECK (months > 0),
    rate              numeric(6,3)  NOT NULL CHECK (rate >= 0),
    opened_on         date          NOT NULL,
    maturity_date     date          NOT NULL,
    status            varchar(10)   NOT NULL DEFAULT 'ACTIVE' CHECK (status IN ('ACTIVE', 'CLOSED')),
    closed_on         date,
    closure_type      varchar(10)   CHECK (closure_type IN ('MATURITY', 'PREMATURE')),
    interest_paid     numeric(18,2) NOT NULL DEFAULT 0,
    deduction         numeric(18,2) NOT NULL DEFAULT 0,
    close_voucher_id  bigint        REFERENCES voucher (id),
    opened_by         bigint        NOT NULL REFERENCES app_user (id),
    CONSTRAINT chk_pg_closed CHECK ((status = 'CLOSED') = (closed_on IS NOT NULL))
);
CREATE INDEX ix_pg_agent ON pg_account (agent_id) WHERE status = 'ACTIVE';
CREATE INDEX ix_pg_member ON pg_account (member_id);

-- One row per amount collected; the day it came in fixes the interest it earns
CREATE TABLE pg_collection (
    id              bigint        GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    sub_account_id  bigint        NOT NULL REFERENCES pg_account (sub_account_id),
    agent_id        int           NOT NULL REFERENCES pg_agent (id),
    collected_on    date          NOT NULL,
    amount          numeric(18,2) NOT NULL CHECK (amount > 0),
    mode            varchar(6)    NOT NULL CHECK (mode IN ('FIELD', 'SHEET')),
    voucher_id      bigint        NOT NULL REFERENCES voucher (id),
    entered_by      bigint        NOT NULL REFERENCES app_user (id),
    entered_at      timestamptz   NOT NULL DEFAULT now()
);
CREATE INDEX ix_pg_collection_acct ON pg_collection (sub_account_id, collected_on);
CREATE INDEX ix_pg_collection_agent ON pg_collection (agent_id, collected_on);

-- Cash an agent hands to a cashier
CREATE TABLE pg_handover (
    id           bigint        GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    agent_id     int           NOT NULL REFERENCES pg_agent (id),
    business_date date         NOT NULL,
    held         numeric(18,2) NOT NULL,
    counted      numeric(18,2) NOT NULL CHECK (counted >= 0),
    remarks      varchar(300),
    voucher_id   bigint        NOT NULL REFERENCES voucher (id),
    received_by  bigint        NOT NULL REFERENCES app_user (id),
    received_at  timestamptz   NOT NULL DEFAULT now()
);

-- Commission for one agent for one month
CREATE TABLE pg_commission (
    id               bigint        GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    agent_id         int           NOT NULL REFERENCES pg_agent (id),
    month            date          NOT NULL CHECK (extract(day FROM month) = 1),
    collected        numeric(18,2) NOT NULL,
    pct              numeric(6,3)  NOT NULL,
    amount           numeric(18,2) NOT NULL CHECK (amount >= 0),
    voucher_id       bigint        NOT NULL REFERENCES voucher (id),
    paid_voucher_id  bigint        REFERENCES voucher (id),
    paid_on          date,
    paid_via         varchar(4)    CHECK (paid_via IN ('CASH', 'SB')),
    UNIQUE (agent_id, month)
);

INSERT INTO product (code, kind, name_en, name_kn, control_gl_code, account_prefix, rules)
SELECT 'PG', 'PIGMY', 'Pigmy deposit', 'ಪಿಗ್ಮಿ ಠೇವಣಿ', '2104', 'PG', '{}'
 WHERE EXISTS (SELECT 1 FROM product) AND NOT EXISTS (SELECT 1 FROM product WHERE kind = 'PIGMY');

INSERT INTO pg_scheme (code, name_en, name_kn, months, rate, min_daily, premature_min_months, premature_deduction, premature_rate_cut, sort) VALUES
('PG12', 'Pigmy, 1 year',  'ಪಿಗ್ಮಿ, 1 ವರ್ಷ',  12, 4.000, 10, 6, 3, 1, 10),
('PG24', 'Pigmy, 2 years', 'ಪಿಗ್ಮಿ, 2 ವರ್ಷ',  24, 4.500, 10, 6, 3, 1, 20)
ON CONFLICT (code) DO NOTHING;
COMMIT;
