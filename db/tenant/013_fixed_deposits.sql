-- =====================================================================
-- 013: Fixed deposits
-- Schemes are the sangha's rate card; each FD locks its rate, tenure and
-- payout mode when it is opened. Money moves only through vouchers.
-- =====================================================================
BEGIN;

CREATE TABLE fd_scheme (
    code               varchar(10)   PRIMARY KEY CHECK (code ~ '^[A-Z0-9]{2,10}$'),
    name_en            varchar(120)  NOT NULL,
    name_kn            varchar(200)  NOT NULL,
    min_days           int           NOT NULL CHECK (min_days >= 7),
    max_days           int           NOT NULL CHECK (max_days <= 3660),
    rate               numeric(6,3)  NOT NULL CHECK (rate > 0 AND rate < 30),
    senior_extra       numeric(6,3)  NOT NULL DEFAULT 0 CHECK (senior_extra >= 0 AND senior_extra <= 3),
    women_extra        numeric(6,3)  NOT NULL DEFAULT 0 CHECK (women_extra >= 0 AND women_extra <= 3),
    -- How interest reaches the member: added and paid at maturity, or paid out to savings every month/quarter
    interest_mode      varchar(12)   NOT NULL CHECK (interest_mode IN ('CUMULATIVE', 'MONTHLY', 'QUARTERLY')),
    min_amount         numeric(18,2) NOT NULL DEFAULT 1000 CHECK (min_amount > 0),
    max_amount         numeric(18,2) CHECK (max_amount IS NULL OR max_amount >= min_amount),
    premature_penalty  numeric(6,3)  NOT NULL DEFAULT 1 CHECK (premature_penalty >= 0 AND premature_penalty <= 5),
    premature_min_days int           NOT NULL DEFAULT 90 CHECK (premature_min_days >= 0),
    is_active          boolean       NOT NULL DEFAULT true,
    sort               smallint      NOT NULL DEFAULT 100,
    CONSTRAINT chk_fd_tenure CHECK (max_days >= min_days)
);

CREATE TABLE fd_account (
    sub_account_id   bigint        PRIMARY KEY REFERENCES sub_account (id),
    scheme_code      varchar(10)   NOT NULL REFERENCES fd_scheme (code),
    member_id        bigint        NOT NULL REFERENCES member (id),
    principal        numeric(18,2) NOT NULL CHECK (principal > 0),
    rate             numeric(6,3)  NOT NULL CHECK (rate > 0),
    -- Senior citizen or women's premium included in rate, kept apart for early closure
    premium          numeric(6,3)  NOT NULL DEFAULT 0 CHECK (premium >= 0),
    premium_kind     varchar(6)    CHECK (premium_kind IN ('SENIOR', 'WOMEN')),
    interest_mode    varchar(12)   NOT NULL CHECK (interest_mode IN ('CUMULATIVE', 'MONTHLY', 'QUARTERLY')),
    opened_on        date          NOT NULL,
    tenure_days      int           NOT NULL CHECK (tenure_days > 0),
    maturity_date    date          NOT NULL,
    maturity_amount  numeric(18,2) NOT NULL,
    payout_account_id bigint       REFERENCES sub_account (id),
    paid_till        date          NOT NULL,
    interest_paid    numeric(18,2) NOT NULL DEFAULT 0,
    status           varchar(10)   NOT NULL DEFAULT 'ACTIVE' CHECK (status IN ('ACTIVE', 'CLOSED')),
    closed_on        date,
    closure_type     varchar(10)   CHECK (closure_type IN ('MATURITY', 'PREMATURE')),
    renewed_from_id  bigint        REFERENCES sub_account (id),
    open_voucher_id  bigint        REFERENCES voucher (id),
    close_voucher_id bigint        REFERENCES voucher (id),
    CONSTRAINT chk_fd_payout CHECK (interest_mode = 'CUMULATIVE' OR payout_account_id IS NOT NULL),
    CONSTRAINT chk_fd_closed CHECK ((status = 'CLOSED') = (closed_on IS NOT NULL))
);
CREATE INDEX ix_fd_member ON fd_account (member_id);
CREATE INDEX ix_fd_maturity ON fd_account (maturity_date) WHERE status = 'ACTIVE';

-- FD product under the fixed deposits control ledger
-- (Only where products are already set up; a new sangha gets it with its other products, or on first use)
INSERT INTO product (code, kind, name_en, name_kn, control_gl_code, account_prefix, rules)
SELECT 'FD', 'FIXED', 'Fixed deposit', 'ನಿರಖು ಠೇವಣಿ', '2102', 'FD', '{}'
 WHERE EXISTS (SELECT 1 FROM product) AND NOT EXISTS (SELECT 1 FROM product WHERE kind = 'FIXED');

-- The curated starting rate card (December 2026); the board reviews it every quarter
INSERT INTO fd_scheme (code, name_en, name_kn, min_days, max_days, rate, senior_extra, women_extra, interest_mode, min_amount, max_amount, sort) VALUES
('ST180',  'Short term (91-180 days)',  'ಅಲ್ಪಾವಧಿ ಠೇವಣಿ (91-180 ದಿನ)',  91,  180, 6.750, 0.50, 0.25, 'CUMULATIVE', 1000,  NULL, 10),
('ST364',  'Short term (181-364 days)', 'ಅಲ್ಪಾವಧಿ ಠೇವಣಿ (181-364 ದಿನ)', 181, 364, 7.500, 0.50, 0.25, 'CUMULATIVE', 1000,  NULL, 20),
('REG',    'Regular (12-17 months)',    'ವಾರ್ಷಿಕ ಠೇವಣಿ (12-17 ತಿಂಗಳು)', 365, 539, 8.000, 0.50, 0.25, 'CUMULATIVE', 1000,  NULL, 30),
('SS555',  'Sadguru 555',               'ಸದ್ಗುರು 555',                    555, 555, 8.500, 0.50, 0.25, 'CUMULATIVE', 10000, 1000000, 5),
('LT',     'Long term (19 months-5 years)', 'ದೀರ್ಘಾವಧಿ ಠೇವಣಿ (19 ತಿಂಗಳು-5 ವರ್ಷ)', 570, 1826, 8.250, 0.50, 0.25, 'CUMULATIVE', 1000, NULL, 40),
('LTQ',    'Long term, quarterly interest', 'ದೀರ್ಘಾವಧಿ ಠೇವಣಿ, ತ್ರೈಮಾಸಿಕ ಬಡ್ಡಿ', 570, 1826, 8.250, 0.50, 0.25, 'QUARTERLY', 10000, NULL, 45),
('MIS',    'Monthly income (2-3 years)', 'ಮಾಸಿಕ ಆದಾಯ ಠೇವಣಿ (2-3 ವರ್ಷ)', 730, 1096, 7.750, 0.50, 0.25, 'MONTHLY', 25000, NULL, 50)
ON CONFLICT (code) DO NOTHING;

UPDATE app_role SET permissions = array_append(permissions, 'fd.close_early')
 WHERE code = 'MANAGER' AND NOT 'fd.close_early' = ANY (permissions);
COMMIT;
