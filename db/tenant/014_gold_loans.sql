-- =====================================================================
-- 014 · Gold loans
-- Schemes, the day's gold rate, loans with the pledged ornaments, and the
-- dues carried between payments. Postings go through post_voucher like
-- everything else: 3401 Gold loans (control), 4101 interest, 4201 penal
-- interest, 4402 processing fee, 4403 appraisal charges.
-- =====================================================================

-- The rate the sangha values pledged gold at, per gram of 22 carat. The latest
-- rate on or before a day applies to that day.
CREATE TABLE gold_rate (
    id            bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    effective_on  date          NOT NULL UNIQUE,
    rate_22k      numeric(10,2) NOT NULL CHECK (rate_22k > 0),
    note          text,
    set_by        bigint        NOT NULL REFERENCES app_user (id),
    set_at        timestamptz   NOT NULL DEFAULT now()
);

CREATE TABLE gold_loan_scheme (
    code              varchar(10)   PRIMARY KEY CHECK (code ~ '^[A-Z0-9]{2,10}$'),
    name_en           varchar(120)  NOT NULL,
    name_kn           varchar(200)  NOT NULL,
    rate              numeric(5,2)  NOT NULL CHECK (rate > 0 AND rate < 36),        -- % a year, simple, on the outstanding
    penal_rate        numeric(5,2)  NOT NULL DEFAULT 2 CHECK (penal_rate >= 0 AND penal_rate < 12), -- extra % a year once overdue
    max_months        smallint      NOT NULL CHECK (max_months BETWEEN 1 AND 36),
    max_ltv           numeric(5,2)  NOT NULL CHECK (max_ltv > 0 AND max_ltv <= 90),  -- % of the gold's value
    per_gram_cap      numeric(10,2) CHECK (per_gram_cap > 0),                        -- at most this much per gram of 22 carat
    min_amount        numeric(12,2) NOT NULL DEFAULT 1000 CHECK (min_amount > 0),
    max_amount        numeric(14,2) CHECK (max_amount IS NULL OR max_amount > 0),
    processing_pct    numeric(5,2)  NOT NULL DEFAULT 0 CHECK (processing_pct >= 0 AND processing_pct <= 5),
    processing_min    numeric(10,2) NOT NULL DEFAULT 0 CHECK (processing_min >= 0),
    appraisal_fee     numeric(10,2) NOT NULL DEFAULT 0 CHECK (appraisal_fee >= 0),
    min_interest_days smallint      NOT NULL DEFAULT 15 CHECK (min_interest_days BETWEEN 0 AND 90),
    is_active         boolean       NOT NULL DEFAULT true,
    sort              smallint      NOT NULL DEFAULT 0
);

INSERT INTO gold_loan_scheme (code, name_en, name_kn, rate, penal_rate, max_months, max_ltv, per_gram_cap, min_amount, max_amount,
                              processing_pct, processing_min, appraisal_fee, min_interest_days, sort) VALUES
('GL12', 'Gold loan (12 months)',            'ಬಂಗಾರ ಆಭರಣ ಸಾಲ (12 ತಿಂಗಳು)',      11.50, 2.00, 12, 75, 10000, 1000, 500000, 0.25, 50, 50, 15, 1),
('GLS6', 'Short gold loan (6 months)',       'ಅಲ್ಪಾವಧಿ ಬಂಗಾರ ಸಾಲ (6 ತಿಂಗಳು)',     11.00, 2.00,  6, 75, 10000, 1000, 250000, 0.25, 50, 50, 15, 2),
('GLAG', 'Agricultural gold loan (12 months)','ಕೃಷಿ ಬಂಗಾರ ಸಾಲ (12 ತಿಂಗಳು)',       10.50, 2.00, 12, 75, 10000, 1000, 300000, 0.00,  0, 50, 15, 3)
ON CONFLICT (code) DO NOTHING;

CREATE TABLE gold_loan (
    id                 bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    branch_id          smallint      NOT NULL REFERENCES branch (id),
    sub_account_id     bigint        UNIQUE REFERENCES sub_account (id),   -- given when the loan is sanctioned
    scheme_code        varchar(10)   NOT NULL REFERENCES gold_loan_scheme (code),
    member_id          bigint        NOT NULL REFERENCES member (id),
    status             varchar(10)   NOT NULL DEFAULT 'PENDING' CHECK (status IN ('PENDING', 'ACTIVE', 'CLOSED', 'REJECTED')),
    applied_on         date          NOT NULL,
    sanctioned_on      date,
    due_date           date,
    months             smallint      NOT NULL CHECK (months BETWEEN 1 AND 36),
    principal          numeric(14,2) NOT NULL CHECK (principal > 0),       -- amount sanctioned
    outstanding        numeric(14,2) NOT NULL DEFAULT 0 CHECK (outstanding >= 0),
    rate               numeric(5,2)  NOT NULL,
    penal_rate         numeric(5,2)  NOT NULL,
    min_interest_days  smallint      NOT NULL,
    gold_rate          numeric(10,2) NOT NULL,                             -- ₹ per gram of 22 carat used for the valuation
    gross_weight       numeric(10,3) NOT NULL CHECK (gross_weight > 0),
    net_weight         numeric(10,3) NOT NULL CHECK (net_weight > 0),
    fine_weight        numeric(10,3) NOT NULL CHECK (fine_weight > 0),     -- net weight in 22 carat terms
    gold_value         numeric(14,2) NOT NULL,
    eligible           numeric(14,2) NOT NULL,
    processing_fee     numeric(10,2) NOT NULL DEFAULT 0,
    appraisal_fee      numeric(10,2) NOT NULL DEFAULT 0,
    disburse_to        varchar(4)    NOT NULL CHECK (disburse_to IN ('CASH', 'SB')),
    disburse_account_id bigint       REFERENCES sub_account (id),
    packet_no          varchar(30),
    appraiser          varchar(120),
    remarks            text,
    -- dues: interest is worked out up to accrued_till; whatever was not paid then is carried
    accrued_till       date,
    interest_carry     numeric(12,2) NOT NULL DEFAULT 0 CHECK (interest_carry >= 0),
    penal_carry        numeric(12,2) NOT NULL DEFAULT 0 CHECK (penal_carry >= 0),
    interest_paid      numeric(12,2) NOT NULL DEFAULT 0,
    penal_paid         numeric(12,2) NOT NULL DEFAULT 0,
    closed_on          date,
    released_to        varchar(120),
    released_at        timestamptz,
    request_id         bigint        REFERENCES txn_request (id),
    open_voucher_id    bigint        REFERENCES voucher (id),
    close_voucher_id   bigint        REFERENCES voucher (id),
    created_by         bigint        NOT NULL REFERENCES app_user (id),
    sanctioned_by      bigint        REFERENCES app_user (id),
    created_at         timestamptz   NOT NULL DEFAULT now(),
    CONSTRAINT chk_gold_active_has_account CHECK (status IN ('PENDING', 'REJECTED') OR (sub_account_id IS NOT NULL AND sanctioned_on IS NOT NULL)),
    CONSTRAINT chk_gold_closed CHECK (status <> 'CLOSED' OR (outstanding = 0 AND closed_on IS NOT NULL))
);
CREATE INDEX ix_gold_loan_member ON gold_loan (member_id);
CREATE INDEX ix_gold_loan_branch_status ON gold_loan (branch_id, status);
-- A packet (cover) number is used once among loans still holding gold
CREATE UNIQUE INDEX ux_gold_loan_packet ON gold_loan (branch_id, packet_no) WHERE status IN ('PENDING', 'ACTIVE') AND packet_no IS NOT NULL;

CREATE TABLE gold_loan_item (
    loan_id        bigint        NOT NULL REFERENCES gold_loan (id),
    seq            smallint      NOT NULL,
    kind           varchar(30)   NOT NULL,                       -- CHAIN, NECKLACE, BANGLE, RING, EARRING, ...
    description    varchar(200),
    pieces         smallint      NOT NULL DEFAULT 1 CHECK (pieces > 0),
    gross_weight   numeric(10,3) NOT NULL CHECK (gross_weight > 0),
    deduction      numeric(10,3) NOT NULL DEFAULT 0 CHECK (deduction >= 0),   -- stones, wax, thread
    net_weight     numeric(10,3) NOT NULL CHECK (net_weight > 0),
    carat          numeric(4,1)  NOT NULL CHECK (carat BETWEEN 14 AND 24),
    fine_weight    numeric(10,3) NOT NULL,
    PRIMARY KEY (loan_id, seq),
    CONSTRAINT chk_item_net CHECK (net_weight = gross_weight - deduction)
);

-- The manager sanctions gold loans
UPDATE app_role SET permissions = array_append(permissions, 'loan.sanction')
 WHERE code = 'MANAGER' AND NOT 'loan.sanction' = ANY (permissions);

-- The gold loan product, for sanghas that already have products (new ones get it from their setup)
INSERT INTO product (code, kind, name_en, name_kn, control_gl_code, account_prefix, rules)
SELECT 'GL', 'LOAN', 'Gold loan', 'ಬಂಗಾರ ಆಭರಣ ಸಾಲ', '3401', 'GL', '{}'
 WHERE EXISTS (SELECT 1 FROM product) AND NOT EXISTS (SELECT 1 FROM product WHERE code = 'GL')
ON CONFLICT (code) DO NOTHING;
