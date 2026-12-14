-- =====================================================================
-- 003 Members, products and accounts (the sub-ledger)
-- Products are configuration: a new deposit or loan scheme is a row,
-- not new code. Rates are effective-dated so changes never touch history.
-- =====================================================================

BEGIN;

CREATE TABLE member (
    id                bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    member_no         varchar(20)  NOT NULL UNIQUE,
    home_branch_id    smallint     NOT NULL REFERENCES branch (id),
    member_class      varchar(10)  NOT NULL DEFAULT 'REGULAR' CHECK (member_class IN ('REGULAR', 'NOMINAL')),
    name_en           varchar(120) NOT NULL,
    name_kn           varchar(200),
    father_or_spouse  varchar(120),
    gender            char(1)      CHECK (gender IN ('M', 'F', 'O')),
    date_of_birth     date,
    phone             varchar(15),
    address_en        text,
    address_kn        text,
    -- KYC: only the last 4 digits of Aadhaar are stored; documents live in file storage
    aadhaar_last4     char(4)      CHECK (aadhaar_last4 ~ '^[0-9]{4}$'),
    pan               char(10)     CHECK (pan ~ '^[A-Z]{5}[0-9]{4}[A-Z]$'),
    photo_ref         text,
    status            varchar(10)  NOT NULL DEFAULT 'ACTIVE' CHECK (status IN ('ACTIVE', 'CLOSED', 'DECEASED')),
    joined_on         date         NOT NULL,
    created_by        bigint       REFERENCES app_user (id),
    created_at        timestamptz  NOT NULL DEFAULT now()
);
CREATE INDEX ix_member_name  ON member (lower(name_en));
CREATE INDEX ix_member_phone ON member (phone);

CREATE TABLE member_nominee (
    member_id     bigint        NOT NULL REFERENCES member (id),
    seq           smallint      NOT NULL DEFAULT 1,
    name          varchar(120)  NOT NULL,
    relationship  varchar(40)   NOT NULL,
    share_percent numeric(5,2)  NOT NULL DEFAULT 100 CHECK (share_percent > 0 AND share_percent <= 100),
    PRIMARY KEY (member_id, seq)
);

-- ---------------------------------------------------------------------
-- Products
-- rules (JSON) per kind, read by the API:
--   SHARE:   {"face_value":100, "min_shares":10, "max_shares":1000, "admission_fee":100}
--   SAVINGS: {"min_balance":500, "min_opening":500, "approval_above":50000}
-- ---------------------------------------------------------------------
CREATE TABLE product (
    id               smallint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    code             varchar(10)  NOT NULL UNIQUE CHECK (code ~ '^[A-Z0-9]{2,10}$'),
    kind             varchar(10)  NOT NULL CHECK (kind IN ('SHARE', 'SAVINGS', 'FIXED', 'RECURRING', 'PIGMY', 'LOAN')),
    name_en          varchar(120) NOT NULL,
    name_kn          varchar(200) NOT NULL,
    control_gl_code  varchar(10)  NOT NULL REFERENCES gl_account (code),
    account_prefix   varchar(6)   NOT NULL CHECK (account_prefix ~ '^[A-Z]{2,6}$'),
    rules            jsonb        NOT NULL DEFAULT '{}',
    is_active        boolean      NOT NULL DEFAULT true
);

CREATE TABLE product_rate (
    product_id      smallint      NOT NULL REFERENCES product (id),
    effective_from  date          NOT NULL,
    rate            numeric(6,3)  NOT NULL CHECK (rate >= 0 AND rate < 50),
    senior_extra    numeric(6,3)  NOT NULL DEFAULT 0 CHECK (senior_extra >= 0),
    approved_by     bigint        REFERENCES app_user (id),
    PRIMARY KEY (product_id, effective_from)
);

-- ---------------------------------------------------------------------
-- Sub-accounts: one row per member account, cashier drawer or agent.
-- Each sits under a control ledger and belongs to one branch.
-- ---------------------------------------------------------------------
CREATE TABLE sub_account (
    id               bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    account_no       varchar(30)  NOT NULL UNIQUE,
    branch_id        smallint     NOT NULL REFERENCES branch (id),
    owner_type       varchar(10)  NOT NULL CHECK (owner_type IN ('MEMBER', 'TELLER', 'AGENT')),
    member_id        bigint       REFERENCES member (id),
    user_id          bigint       REFERENCES app_user (id),
    product_id       smallint     REFERENCES product (id),
    owner_name       varchar(120) NOT NULL,
    control_gl_code  varchar(10)  NOT NULL REFERENCES gl_account (code),
    status           varchar(10)  NOT NULL DEFAULT 'ACTIVE' CHECK (status IN ('ACTIVE', 'FROZEN', 'CLOSED')),
    opened_on        date         NOT NULL,
    closed_on        date,
    CONSTRAINT chk_member_owner  CHECK ((owner_type = 'MEMBER') = (member_id IS NOT NULL)),
    CONSTRAINT chk_member_product CHECK (owner_type <> 'MEMBER' OR product_id IS NOT NULL),
    CONSTRAINT chk_teller_user   CHECK (owner_type <> 'TELLER' OR user_id IS NOT NULL)
);
CREATE INDEX ix_sub_account_member ON sub_account (member_id);
-- One cash drawer per cashier per branch
CREATE UNIQUE INDEX ux_teller_drawer ON sub_account (user_id, branch_id) WHERE owner_type = 'TELLER';

-- Cached balance in the control ledger's normal direction; rebuildable from voucher lines
CREATE TABLE account_balance (
    sub_account_id  bigint        PRIMARY KEY REFERENCES sub_account (id),
    balance         numeric(18,2) NOT NULL DEFAULT 0,
    row_version     bigint        NOT NULL DEFAULT 0,
    updated_at      timestamptz   NOT NULL DEFAULT now()
);

-- Account numbers: <prefix>-<branch>-<6-digit sequence>, e.g. SB-KLD-000001
CREATE TABLE account_sequence (
    prefix     varchar(6)  NOT NULL,
    branch_id  smallint    NOT NULL REFERENCES branch (id),
    last_no    bigint      NOT NULL DEFAULT 0,
    PRIMARY KEY (prefix, branch_id)
);

CREATE FUNCTION next_account_no(p_prefix varchar, p_branch_id smallint) RETURNS varchar
LANGUAGE plpgsql AS $$
DECLARE
    v_no bigint;
    v_code varchar;
BEGIN
    INSERT INTO account_sequence (prefix, branch_id, last_no) VALUES (p_prefix, p_branch_id, 1)
    ON CONFLICT (prefix, branch_id) DO UPDATE SET last_no = account_sequence.last_no + 1
    RETURNING last_no INTO v_no;
    SELECT code INTO v_code FROM branch WHERE id = p_branch_id;
    RETURN p_prefix || '-' || v_code || '-' || lpad(v_no::text, 6, '0');
END $$;

-- Member numbers: M-<branch>-<6-digit sequence>
CREATE FUNCTION next_member_no(p_branch_id smallint) RETURNS varchar
LANGUAGE sql AS $$ SELECT next_account_no('M', p_branch_id) $$;

-- Rule: a sub-account sits under a control ledger; its product must match that ledger
CREATE FUNCTION trg_sub_account_check() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM gl_account WHERE code = NEW.control_gl_code AND is_control AND level = 3) THEN
        RAISE EXCEPTION 'Account % must belong to a control ledger; % is not one', NEW.account_no, NEW.control_gl_code;
    END IF;
    IF NEW.product_id IS NOT NULL AND NOT EXISTS (
        SELECT 1 FROM product WHERE id = NEW.product_id AND control_gl_code = NEW.control_gl_code) THEN
        RAISE EXCEPTION 'Account % ledger % does not match its product', NEW.account_no, NEW.control_gl_code;
    END IF;
    INSERT INTO account_balance (sub_account_id) VALUES (NEW.id) ON CONFLICT DO NOTHING;
    RETURN NEW;
END $$;
CREATE TRIGGER sub_account_check AFTER INSERT ON sub_account
    FOR EACH ROW EXECUTE FUNCTION trg_sub_account_check();

COMMIT;
