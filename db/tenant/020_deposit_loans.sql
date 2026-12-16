-- =====================================================================
-- 020 · Loans against deposits
-- A member borrows against their own FD or RD: up to a share of its balance,
-- at the deposit's rate plus a margin, due when the deposit matures. The
-- deposit is held (lien) while the loan runs; when the deposit is closed,
-- the loan is settled from it first. Postings: 3405 Loans against deposits
-- (control), 4105 interest, 4201 penal interest.
-- =====================================================================
BEGIN;

CREATE TABLE dl_loan (
    id                  bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    branch_id           smallint      NOT NULL REFERENCES branch (id),
    sub_account_id      bigint        NOT NULL UNIQUE REFERENCES sub_account (id),
    member_id           bigint        NOT NULL REFERENCES member (id),
    deposit_account_id  bigint        NOT NULL REFERENCES sub_account (id),
    deposit_kind        varchar(10)   NOT NULL CHECK (deposit_kind IN ('FIXED', 'RECURRING')),
    deposit_balance     numeric(18,2) NOT NULL,
    deposit_rate        numeric(6,3)  NOT NULL,
    ltv                 numeric(5,2)  NOT NULL,
    status              varchar(10)   NOT NULL DEFAULT 'ACTIVE' CHECK (status IN ('ACTIVE', 'CLOSED')),
    sanctioned_on       date          NOT NULL,
    due_date            date          NOT NULL,
    principal           numeric(18,2) NOT NULL CHECK (principal > 0),
    outstanding         numeric(18,2) NOT NULL CHECK (outstanding >= 0),
    rate                numeric(6,3)  NOT NULL CHECK (rate > 0),
    penal_rate          numeric(6,3)  NOT NULL DEFAULT 0,
    accrued_till        date          NOT NULL,
    interest_carry      numeric(18,2) NOT NULL DEFAULT 0,
    penal_carry         numeric(18,2) NOT NULL DEFAULT 0,
    interest_paid       numeric(18,2) NOT NULL DEFAULT 0,
    penal_paid          numeric(18,2) NOT NULL DEFAULT 0,
    disburse_to         varchar(4)    NOT NULL CHECK (disburse_to IN ('CASH', 'SB')),
    closed_on           date,
    -- How it ended: paid by the member, or taken from the deposit when it was closed
    closed_by           varchar(10)   CHECK (closed_by IN ('REPAID', 'DEPOSIT')),
    open_voucher_id     bigint        REFERENCES voucher (id),
    close_voucher_id    bigint        REFERENCES voucher (id),
    created_by          bigint        NOT NULL REFERENCES app_user (id),
    CONSTRAINT chk_dl_closed CHECK ((status = 'CLOSED') = (closed_on IS NOT NULL))
);
CREATE INDEX ix_dl_member ON dl_loan (member_id);
-- One running loan per deposit: the lien
CREATE UNIQUE INDEX ux_dl_lien ON dl_loan (deposit_account_id) WHERE status = 'ACTIVE';

INSERT INTO product (code, kind, name_en, name_kn, control_gl_code, account_prefix, rules)
SELECT 'DL', 'LOAN', 'Loan against deposit', 'ಠೇವಣಿ ಆಧಾರಿತ ಸಾಲ', '3405', 'DL', '{"ltv":90,"margin":2,"penal":2,"min_amount":1000}'
 WHERE EXISTS (SELECT 1 FROM product) AND NOT EXISTS (SELECT 1 FROM product WHERE code = 'DL');
COMMIT;
