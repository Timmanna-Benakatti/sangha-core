-- =====================================================================
-- 026 · Cheques received from members (inward cheque register)
-- The usual co-operative practice: a cheque is acknowledged, not receipted; it is
-- sent to the sangha's bank; only when the bank has credited it is the member's
-- savings account credited (Dr bank, Cr savings). From there it pays a loan,
-- an FD or anything else as usual. A bounced cheque posts nothing to the member;
-- a return charge may be recovered.
-- =====================================================================
BEGIN;

INSERT INTO gl_account (code, parent_code, level, account_type, normal_balance, is_control, allow_manual, report_line_code, name_en, name_kn) VALUES
('4409', '4400', 3, 'INCOME', 'C', false, false, 'PL_INC_OTHER', 'Cheque return charges', 'ಚೆಕ್ ಹಿಂತಿರುಗಿದ ಶುಲ್ಕ')
ON CONFLICT (code) DO NOTHING;

CREATE TABLE cheque_inward (
    id                bigint        GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    branch_id         smallint      NOT NULL REFERENCES branch (id),
    member_id         bigint        NOT NULL REFERENCES member (id),
    sb_sub_account_id bigint        NOT NULL REFERENCES sub_account (id),   -- credited when the cheque clears
    purpose           varchar(20)   NOT NULL CHECK (purpose IN ('LOAN_CLOSE', 'LOAN_PAYMENT', 'SAVINGS', 'FD', 'RD', 'OTHER')),
    for_account_no    varchar(30),                                         -- the loan or deposit it is meant for
    cheque_no         char(6)       NOT NULL CHECK (cheque_no ~ '^[0-9]{6}$'),
    cheque_date       date          NOT NULL,
    drawee_bank       varchar(80)   NOT NULL,                              -- the bank the cheque is drawn on
    drawer_name       varchar(120),                                        -- the name on the cheque account, if not the member
    amount            numeric(18,2) NOT NULL CHECK (amount > 0),
    status            varchar(10)   NOT NULL DEFAULT 'RECEIVED' CHECK (status IN ('RECEIVED', 'DEPOSITED', 'CLEARED', 'BOUNCED', 'RETURNED')),
    received_on       date          NOT NULL,
    received_by       bigint        NOT NULL REFERENCES app_user (id),
    deposited_on      date,
    deposited_gl      varchar(10)   REFERENCES gl_account (code),          -- the sangha's bank account it was paid into
    deposited_by      bigint        REFERENCES app_user (id),
    cleared_on        date,
    cleared_by        bigint        REFERENCES app_user (id),
    voucher_id        bigint        REFERENCES voucher (id),               -- Dr bank, Cr member's savings
    bounced_on        date,
    bounce_reason     varchar(200),
    bounce_charge     numeric(18,2) NOT NULL DEFAULT 0,
    bounce_voucher_id bigint        REFERENCES voucher (id),
    closed_by         bigint        REFERENCES app_user (id),              -- who cleared, bounced or handed it back
    notes             varchar(300),
    created_at        timestamptz   NOT NULL DEFAULT now(),
    idempotency_key   varchar(80)   NOT NULL UNIQUE
);
CREATE INDEX ix_cheque_open ON cheque_inward (branch_id, status) WHERE status IN ('RECEIVED', 'DEPOSITED');
CREATE INDEX ix_cheque_member ON cheque_inward (member_id, received_on DESC);
-- The same cheque cannot be entered twice while it is being processed
CREATE UNIQUE INDEX ux_cheque_live ON cheque_inward (lower(drawee_bank), cheque_no, amount) WHERE status IN ('RECEIVED', 'DEPOSITED', 'CLEARED');

COMMIT;
