-- =====================================================================
-- 019 · Recurring deposits
-- A member pays a fixed amount every month for 12 to 60 months; each
-- instalment earns interest compounded quarterly until maturity. A late
-- instalment pays a fine per ₹100 for each month (or part) it is late; after
-- a number of missed instalments the RD stops taking payments until the
-- manager allows it. Early closure pays the savings rate less a penalty.
-- Postings: 2103 Recurring deposits (control), 5103 interest, 4407 fines.
-- =====================================================================
BEGIN;

INSERT INTO gl_account (code, parent_code, level, account_type, normal_balance, is_control, allow_manual, report_line_code, name_en, name_kn)
VALUES ('4407', '4400', 3, 'INCOME', 'C', false, false, 'PL_INC_OTHER', 'Late instalment fines', 'ತಡ ಕಂತು ದಂಡ')
ON CONFLICT (code) DO NOTHING;

CREATE TABLE rd_scheme (
    code                  varchar(10)   PRIMARY KEY CHECK (code ~ '^[A-Z0-9]{2,10}$'),
    name_en               varchar(120)  NOT NULL,
    name_kn               varchar(200)  NOT NULL,
    months                int           NOT NULL CHECK (months BETWEEN 6 AND 120),
    rate                  numeric(6,3)  NOT NULL CHECK (rate > 0 AND rate < 30),
    senior_extra          numeric(6,3)  NOT NULL DEFAULT 0 CHECK (senior_extra BETWEEN 0 AND 3),
    women_extra           numeric(6,3)  NOT NULL DEFAULT 0 CHECK (women_extra BETWEEN 0 AND 3),
    min_instalment        numeric(18,2) NOT NULL DEFAULT 100 CHECK (min_instalment > 0),
    max_instalment        numeric(18,2) CHECK (max_instalment IS NULL OR max_instalment >= min_instalment),
    -- Fine per ₹100 of instalment for each month (or part) late
    late_fee_per_100      numeric(6,2)  NOT NULL DEFAULT 1.50 CHECK (late_fee_per_100 BETWEEN 0 AND 10),
    -- Missed instalments after which the RD takes no payment until the manager allows it
    max_missed            int           NOT NULL DEFAULT 3 CHECK (max_missed BETWEEN 1 AND 12),
    -- Early closure: savings rate less this, after at least this many months
    premature_penalty     numeric(6,3)  NOT NULL DEFAULT 1 CHECK (premature_penalty BETWEEN 0 AND 5),
    premature_min_months  int           NOT NULL DEFAULT 3 CHECK (premature_min_months >= 0),
    is_active             boolean       NOT NULL DEFAULT true,
    sort                  smallint      NOT NULL DEFAULT 100
);

CREATE TABLE rd_account (
    sub_account_id    bigint        PRIMARY KEY REFERENCES sub_account (id),
    scheme_code       varchar(10)   NOT NULL REFERENCES rd_scheme (code),
    member_id         bigint        NOT NULL REFERENCES member (id),
    instalment        numeric(18,2) NOT NULL CHECK (instalment > 0),
    months            int           NOT NULL CHECK (months > 0),
    rate              numeric(6,3)  NOT NULL CHECK (rate > 0),
    premium           numeric(6,3)  NOT NULL DEFAULT 0 CHECK (premium >= 0),
    premium_kind      varchar(6)    CHECK (premium_kind IN ('SENIOR', 'WOMEN')),
    late_fee_per_100  numeric(6,2)  NOT NULL,
    max_missed        int           NOT NULL,
    opened_on         date          NOT NULL,
    maturity_date     date          NOT NULL,
    maturity_amount   numeric(18,2) NOT NULL,
    instalments_paid  int           NOT NULL DEFAULT 0 CHECK (instalments_paid >= 0),
    fines_paid        numeric(18,2) NOT NULL DEFAULT 0,
    fines_waived      numeric(18,2) NOT NULL DEFAULT 0,
    allowed_by        bigint        REFERENCES app_user (id),
    allowed_at        timestamptz,
    status            varchar(10)   NOT NULL DEFAULT 'ACTIVE' CHECK (status IN ('ACTIVE', 'CLOSED')),
    closed_on         date,
    closure_type      varchar(10)   CHECK (closure_type IN ('MATURITY', 'PREMATURE')),
    interest_paid     numeric(18,2) NOT NULL DEFAULT 0,
    open_voucher_id   bigint        REFERENCES voucher (id),
    close_voucher_id  bigint        REFERENCES voucher (id),
    CONSTRAINT chk_rd_paid CHECK (instalments_paid <= months),
    CONSTRAINT chk_rd_closed CHECK ((status = 'CLOSED') = (closed_on IS NOT NULL))
);
CREATE INDEX ix_rd_member ON rd_account (member_id);
CREATE INDEX ix_rd_maturity ON rd_account (maturity_date) WHERE status = 'ACTIVE';

-- One row per instalment paid; its due date fixes the fine and the interest it earns
CREATE TABLE rd_instalment (
    sub_account_id  bigint        NOT NULL REFERENCES rd_account (sub_account_id),
    seq             int           NOT NULL CHECK (seq >= 1),
    due_on          date          NOT NULL,
    paid_on         date          NOT NULL,
    amount          numeric(18,2) NOT NULL CHECK (amount > 0),
    fine            numeric(18,2) NOT NULL DEFAULT 0 CHECK (fine >= 0),
    fine_waived     numeric(18,2) NOT NULL DEFAULT 0 CHECK (fine_waived >= 0),
    voucher_id      bigint        NOT NULL REFERENCES voucher (id),
    PRIMARY KEY (sub_account_id, seq)
);

INSERT INTO product (code, kind, name_en, name_kn, control_gl_code, account_prefix, rules)
SELECT 'RD', 'RECURRING', 'Recurring deposit', 'ಆವರ್ತ ಠೇವಣಿ', '2103', 'RD', '{}'
 WHERE EXISTS (SELECT 1 FROM product) AND NOT EXISTS (SELECT 1 FROM product WHERE kind = 'RECURRING');

-- Starting rate card, a little under the FD card for the same tenure; the board reviews it with the FD rates
INSERT INTO rd_scheme (code, name_en, name_kn, months, rate, senior_extra, women_extra, min_instalment, sort) VALUES
('RD12', 'Recurring deposit, 1 year',  'ಆವರ್ತ ಠೇವಣಿ, 1 ವರ್ಷ',  12, 7.500, 0.50, 0.25, 100, 10),
('RD24', 'Recurring deposit, 2 years', 'ಆವರ್ತ ಠೇವಣಿ, 2 ವರ್ಷ',  24, 7.750, 0.50, 0.25, 100, 20),
('RD36', 'Recurring deposit, 3 years', 'ಆವರ್ತ ಠೇವಣಿ, 3 ವರ್ಷ',  36, 8.000, 0.50, 0.25, 100, 30),
('RD60', 'Recurring deposit, 5 years', 'ಆವರ್ತ ಠೇವಣಿ, 5 ವರ್ಷ',  60, 8.250, 0.50, 0.25, 100, 40)
ON CONFLICT (code) DO NOTHING;

UPDATE app_role SET permissions = array_append(permissions, 'rd.close_early')
 WHERE code = 'MANAGER' AND NOT 'rd.close_early' = ANY (permissions);
COMMIT;
