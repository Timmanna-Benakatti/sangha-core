-- =====================================================================
-- 021 · Member loans with sureties
-- Personal, agricultural and vehicle loans repaid in monthly instalments
-- (EMI on the reducing balance). Interest is charged on the actual amount
-- outstanding for the days it was out; instalments not paid by their due
-- date carry penal interest. One or more members stand surety. A clerk
-- enters the loan; the manager sanctions it in Approvals, which pays it out.
-- Postings: the scheme's loan ledger (3402 surety, 3403 vehicle), its
-- interest ledger (4102, 4103), 4201 penal interest, 4402 processing fee.
-- =====================================================================
BEGIN;

CREATE TABLE ln_scheme (
    code            varchar(10)   PRIMARY KEY CHECK (code ~ '^[A-Z0-9]{2,10}$'),
    name_en         varchar(120)  NOT NULL,
    name_kn         varchar(200)  NOT NULL,
    product_code    varchar(10)   NOT NULL REFERENCES product (code),
    interest_gl     varchar(10)   NOT NULL REFERENCES gl_account (code),
    rate            numeric(6,3)  NOT NULL CHECK (rate > 0 AND rate < 36),
    penal_rate      numeric(6,3)  NOT NULL DEFAULT 2 CHECK (penal_rate BETWEEN 0 AND 12),
    min_amount      numeric(18,2) NOT NULL DEFAULT 5000 CHECK (min_amount > 0),
    max_amount      numeric(18,2) NOT NULL CHECK (max_amount >= min_amount),
    max_months      int           NOT NULL CHECK (max_months BETWEEN 1 AND 240),
    min_sureties    int           NOT NULL DEFAULT 2 CHECK (min_sureties BETWEEN 0 AND 5),
    max_sureties    int           NOT NULL DEFAULT 3 CHECK (max_sureties >= min_sureties AND max_sureties <= 5),
    processing_pct  numeric(6,3)  NOT NULL DEFAULT 0.5 CHECK (processing_pct BETWEEN 0 AND 5),
    processing_min  numeric(18,2) NOT NULL DEFAULT 100 CHECK (processing_min >= 0),
    is_active       boolean       NOT NULL DEFAULT true,
    sort            smallint      NOT NULL DEFAULT 100
);

CREATE TABLE ln_loan (
    id                  bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    branch_id           smallint      NOT NULL REFERENCES branch (id),
    sub_account_id      bigint        UNIQUE REFERENCES sub_account (id),
    scheme_code         varchar(10)   NOT NULL REFERENCES ln_scheme (code),
    member_id           bigint        NOT NULL REFERENCES member (id),
    purpose             varchar(300)  NOT NULL,
    status              varchar(10)   NOT NULL DEFAULT 'PENDING' CHECK (status IN ('PENDING', 'ACTIVE', 'CLOSED', 'REJECTED')),
    applied_on          date          NOT NULL,
    amount              numeric(18,2) NOT NULL CHECK (amount > 0),
    months              int           NOT NULL CHECK (months > 0),
    rate                numeric(6,3)  NOT NULL,
    penal_rate          numeric(6,3)  NOT NULL,
    emi                 numeric(18,2) NOT NULL,
    processing_fee      numeric(18,2) NOT NULL DEFAULT 0,
    disburse_to         varchar(4)    NOT NULL CHECK (disburse_to IN ('CASH', 'SB')),
    sanctioned_on       date,
    first_due           date,
    last_due            date,
    outstanding         numeric(18,2) NOT NULL DEFAULT 0 CHECK (outstanding >= 0),
    principal_repaid    numeric(18,2) NOT NULL DEFAULT 0,
    accrued_till        date,
    interest_carry      numeric(18,2) NOT NULL DEFAULT 0,
    penal_carry         numeric(18,2) NOT NULL DEFAULT 0,
    interest_paid       numeric(18,2) NOT NULL DEFAULT 0,
    penal_paid          numeric(18,2) NOT NULL DEFAULT 0,
    remarks             varchar(300),
    request_id          bigint        REFERENCES txn_request (id),
    open_voucher_id     bigint        REFERENCES voucher (id),
    close_voucher_id    bigint        REFERENCES voucher (id),
    closed_on           date,
    created_by          bigint        NOT NULL REFERENCES app_user (id),
    sanctioned_by       bigint        REFERENCES app_user (id),
    CONSTRAINT chk_ln_active CHECK (status IN ('PENDING', 'REJECTED') OR (sub_account_id IS NOT NULL AND sanctioned_on IS NOT NULL)),
    CONSTRAINT chk_ln_closed CHECK (status <> 'CLOSED' OR (outstanding = 0 AND closed_on IS NOT NULL))
);
CREATE INDEX ix_ln_member ON ln_loan (member_id);
CREATE INDEX ix_ln_status ON ln_loan (branch_id, status);

CREATE TABLE ln_surety (
    loan_id    bigint   NOT NULL REFERENCES ln_loan (id),
    member_id  bigint   NOT NULL REFERENCES member (id),
    seq        smallint NOT NULL,
    PRIMARY KEY (loan_id, member_id)
);
CREATE INDEX ix_ln_surety_member ON ln_surety (member_id);

-- Products for the two loan ledgers (only where products are set up; the demo seed adds them otherwise)
INSERT INTO product (code, kind, name_en, name_kn, control_gl_code, account_prefix, rules)
SELECT x.code, 'LOAN', x.en, x.kn, x.gl, x.code, '{"max_sureties_per_member":2}'
  FROM (VALUES ('SL', 'Surety loan', 'ಜಾಮೀನು ಸಾಲ', '3402'), ('VL', 'Vehicle loan', 'ವಾಹನ ಸಾಲ', '3403')) AS x(code, en, kn, gl)
 WHERE EXISTS (SELECT 1 FROM product) AND NOT EXISTS (SELECT 1 FROM product p WHERE p.code = x.code);

INSERT INTO ln_scheme (code, name_en, name_kn, product_code, interest_gl, rate, min_amount, max_amount, max_months, min_sureties, max_sureties, sort)
SELECT * FROM (VALUES
  ('PL',   'Personal loan (surety)', 'ವೈಯಕ್ತಿಕ ಸಾಲ (ಜಾಮೀನು)', 'SL', '4102', 13.000, 5000, 100000, 36, 2, 3, 10),
  ('AGRI', 'Agricultural loan',      'ಕೃಷಿ ಸಾಲ',              'SL', '4102', 11.000, 5000, 200000, 24, 2, 3, 20),
  ('TW',   'Two-wheeler loan',       'ದ್ವಿಚಕ್ರ ವಾಹನ ಸಾಲ',      'VL', '4103', 12.500, 10000, 150000, 48, 1, 2, 30)
) AS x(code, name_en, name_kn, product_code, interest_gl, rate, min_amount, max_amount, max_months, min_sureties, max_sureties, sort)
 WHERE EXISTS (SELECT 1 FROM product WHERE code = x.product_code)
ON CONFLICT (code) DO NOTHING;
COMMIT;
