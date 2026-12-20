-- =====================================================================
-- 028 · Bank payments through the sangha's current account at ICICI or Axis
-- One connection per sangha. Mode OFF, SIMULATE (everything works; the bank's replies
-- are made up here) or LIVE (needs the bank's specifications; refused until then).
--
-- Payments out: from a member's savings to their own verified bank account.
--   Prepared (no posting) -> approved by a second person -> sent: Dr savings, Cr bank
--   (the bank takes the money when it accepts the payment) -> PAID, or FAILED/RETURNED:
--   Dr bank, Cr savings (the money comes back).
-- Money in: each member has a virtual account number (VAN). The bank asks whether a
--   number is valid before crediting; a credit posts Dr bank, Cr member's savings.
--   Money for no known number goes to 2409 Unidentified bank receipts until placed.
-- Statement: lines from the bank are matched to payments, credits and cheques; what
--   is left (charges, interest) is posted from the matching screen.
-- =====================================================================
BEGIN;

INSERT INTO gl_account (code, parent_code, level, account_type, normal_balance, is_control, allow_manual, report_line_code, name_en, name_kn) VALUES
('3203', '3200', 3, 'ASSET',     'D', false, true,  'BS_AST_CASH_BANK', 'Payments bank - current account', 'ಪಾವತಿ ಬ್ಯಾಂಕ್ - ಚಾಲ್ತಿ ಖಾತೆ'),
('2409', '2400', 3, 'LIABILITY', 'C', false, false, 'BS_LIA_OTHER',     'Unidentified bank receipts',      'ಗುರುತಿಸದ ಬ್ಯಾಂಕ್ ಜಮೆಗಳು')
ON CONFLICT (code) DO NOTHING;

-- The vouchers the bank's replies post are made by 'system.bank', a user nobody can sign in as.
-- It is created the first time it is needed (not here), so it never takes the place of the first users.

CREATE TABLE bank_settings (
    id                 smallint      PRIMARY KEY DEFAULT 1 CHECK (id = 1),
    mode               varchar(10)   NOT NULL DEFAULT 'OFF' CHECK (mode IN ('OFF', 'SIMULATE', 'LIVE')),
    provider           varchar(10)   NOT NULL DEFAULT 'ICICI' CHECK (provider IN ('ICICI', 'AXIS')),
    bank_gl            varchar(10)   NOT NULL DEFAULT '3203' REFERENCES gl_account (code),
    account_no         varchar(20),                          -- the sangha's current account at the bank
    ifsc               varchar(11),
    van_prefix         varchar(8)    NOT NULL DEFAULT 'SDGS' CHECK (van_prefix ~ '^[A-Z0-9]{3,8}$'),
    per_payment_limit  numeric(18,2) NOT NULL DEFAULT 200000 CHECK (per_payment_limit > 0),
    daily_limit        numeric(18,2) NOT NULL DEFAULT 1000000 CHECK (daily_limit > 0),
    hook_secret        text          NOT NULL DEFAULT encode(sha256((random()::text || clock_timestamp()::text)::bytea), 'hex'),  -- the bank's calls to us carry it
    client_id          varchar(100),                         -- LIVE only: given by the bank after onboarding
    client_secret      text,                                 -- never sent to the browser
    api_base_url       text,
    statement_upto     bigint        NOT NULL DEFAULT 0,     -- last statement line id fetched (simulation)
    updated_at         timestamptz   NOT NULL DEFAULT now(),
    updated_by         bigint        REFERENCES app_user (id)
);
INSERT INTO bank_settings (id) VALUES (1);

-- Members' own accounts at other banks, where payments go
CREATE TABLE member_bank_account (
    id               bigint        GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    member_id        bigint        NOT NULL REFERENCES member (id),
    account_no       varchar(20)   NOT NULL CHECK (account_no ~ '^[0-9]{9,18}$'),
    ifsc             char(11)      NOT NULL CHECK (ifsc ~ '^[A-Z]{4}0[A-Z0-9]{6}$'),
    holder_name      varchar(120)  NOT NULL,                 -- as the member says
    bank_name        varchar(80),
    status           varchar(12)   NOT NULL DEFAULT 'UNVERIFIED' CHECK (status IN ('UNVERIFIED', 'VERIFIED', 'MISMATCH', 'INVALID', 'REMOVED')),
    name_at_bank     varchar(120),                           -- what the bank says (penny drop)
    verified_at      timestamptz,
    verify_ref       varchar(40),
    is_primary       boolean       NOT NULL DEFAULT false,
    added_by         bigint        NOT NULL REFERENCES app_user (id),
    added_at         timestamptz   NOT NULL DEFAULT now()
);
CREATE UNIQUE INDEX ux_member_bank_live ON member_bank_account (member_id, account_no, ifsc) WHERE status <> 'REMOVED';

CREATE TABLE bank_payment (
    id                bigint        GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    branch_id         smallint      NOT NULL REFERENCES branch (id),
    member_id         bigint        NOT NULL REFERENCES member (id),
    sb_sub_account_id bigint        NOT NULL REFERENCES sub_account (id),
    bank_account_id   bigint        NOT NULL REFERENCES member_bank_account (id),
    amount            numeric(18,2) NOT NULL CHECK (amount > 0),
    purpose           varchar(20)   NOT NULL CHECK (purpose IN ('LOAN_AMOUNT', 'FD_PAYOUT', 'SAVINGS', 'OTHER')),
    narration         varchar(140),
    mode              varchar(6)    CHECK (mode IN ('IMPS', 'NEFT', 'RTGS', 'UPI')),
    status            varchar(10)   NOT NULL DEFAULT 'PREPARED'
                      CHECK (status IN ('PREPARED', 'SENT', 'PAID', 'FAILED', 'RETURNED', 'REJECTED', 'CANCELLED')),
    prepared_by       bigint        NOT NULL REFERENCES app_user (id),
    prepared_at       timestamptz   NOT NULL DEFAULT now(),
    approved_by       bigint        REFERENCES app_user (id),
    sent_at           timestamptz,
    sent_on           date,                                  -- business day the money left savings
    bank_ref          varchar(40),                           -- the bank's id for the payment
    utr               varchar(30),
    finished_at       timestamptz,
    failure_reason    varchar(200),
    voucher_id        bigint        REFERENCES voucher (id), -- Dr savings, Cr bank
    reversal_voucher_id bigint      REFERENCES voucher (id), -- Dr bank, Cr savings
    reversal_pending  boolean       NOT NULL DEFAULT false,  -- failed while the day was closed
    rejected_reason   varchar(200),
    idempotency_key   varchar(64)   NOT NULL UNIQUE
);
CREATE INDEX ix_bank_payment_status ON bank_payment (status);

-- Money that came in through the bank
CREATE TABLE bank_inward (
    id              bigint        GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    utr             varchar(30)   NOT NULL UNIQUE,           -- the same credit told twice is one credit
    van             varchar(30)   NOT NULL,
    amount          numeric(18,2) NOT NULL CHECK (amount > 0),
    mode            varchar(6)    NOT NULL,
    payer_name      varchar(120),
    payer_account   varchar(30),
    payer_ifsc      varchar(11),
    received_at     timestamptz   NOT NULL DEFAULT now(),
    member_id       bigint        REFERENCES member (id),
    sb_sub_account_id bigint      REFERENCES sub_account (id),
    branch_id       smallint      REFERENCES branch (id),
    status          varchar(10)   NOT NULL CHECK (status IN ('PENDING', 'CREDITED', 'UNMATCHED', 'PLACED', 'RETURNED')),
    voucher_id      bigint        REFERENCES voucher (id),   -- Dr bank, Cr savings (or Cr 2409 when unmatched)
    placed_voucher_id bigint      REFERENCES voucher (id),   -- Dr 2409, Cr savings, or Dr 2409, Cr bank when returned
    placed_by       bigint        REFERENCES app_user (id),
    note            varchar(200)
);
CREATE INDEX ix_bank_inward_status ON bank_inward (status);

-- The bank's statement, line by line
CREATE TABLE bank_statement_line (
    id            bigint        GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    value_date    date          NOT NULL,
    narration     varchar(200)  NOT NULL,
    ref           varchar(40),                               -- UTR, payment reference or cheque number
    debit         numeric(18,2) NOT NULL DEFAULT 0,
    credit        numeric(18,2) NOT NULL DEFAULT 0,
    balance       numeric(18,2),
    bank_line_id  varchar(40)   NOT NULL UNIQUE,             -- the bank's own id: fetched twice, stored once
    matched_kind  varchar(10)   CHECK (matched_kind IN ('PAYMENT', 'INWARD', 'CHEQUE', 'POSTED', 'IGNORED')),
    matched_id    bigint,
    voucher_id    bigint        REFERENCES voucher (id),     -- for lines posted from here (charges, interest)
    matched_by    bigint        REFERENCES app_user (id),
    matched_at    timestamptz,
    fetched_at    timestamptz   NOT NULL DEFAULT now()
);
CREATE INDEX ix_statement_unmatched ON bank_statement_line (id) WHERE matched_kind IS NULL;

COMMIT;
