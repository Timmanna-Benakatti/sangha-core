-- =====================================================================
-- 002 Core: branches, users, roles, audit log
-- One tenant database per sangha. Every operational row carries branch_id
-- so a sangha can run any number of branches from day one.
-- =====================================================================

BEGIN;

-- Extra ledgers needed by later modules (payments, inter-branch)
INSERT INTO gl_account (code, parent_code, level, account_type, normal_balance, is_control, allow_manual, report_line_code, name_en, name_kn) VALUES
('2409', '2400', 3, 'LIABILITY', 'C', false, false, 'BS_LIA_OTHER', 'Outward payments in transit', 'ರವಾನೆಯಲ್ಲಿರುವ ಹೊರಹೋಗುವ ಪಾವತಿಗಳು'),
('3708', '3700', 3, 'ASSET',     'D', false, false, 'BS_AST_OTHER', 'Inter-branch account',        'ಶಾಖೆಗಳ ನಡುವಿನ ಖಾತೆ')
ON CONFLICT (code) DO NOTHING;

-- ---------------------------------------------------------------------
-- Sangha profile (one row) and branches
-- ---------------------------------------------------------------------
CREATE TABLE sangha_profile (
    id              smallint     PRIMARY KEY DEFAULT 1 CHECK (id = 1),
    code            varchar(20)  NOT NULL,
    name_en         varchar(200) NOT NULL,
    name_kn         varchar(300) NOT NULL,
    registered_act  varchar(20)  NOT NULL CHECK (registered_act IN ('KCS_1959', 'SOUHARDA_1997')),
    registration_no varchar(60),
    registered_on   date,
    address_en      text,
    address_kn      text,
    phone           varchar(20)
);

CREATE TABLE branch (
    id          smallint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    code        varchar(10)  NOT NULL UNIQUE CHECK (code ~ '^[A-Z0-9]{2,10}$'),
    name_en     varchar(120) NOT NULL,
    name_kn     varchar(200) NOT NULL,
    is_head_office boolean   NOT NULL DEFAULT false,
    status      varchar(10)  NOT NULL DEFAULT 'ACTIVE' CHECK (status IN ('ACTIVE', 'CLOSED')),
    opened_on   date         NOT NULL,
    address_en  text,
    address_kn  text
);
CREATE UNIQUE INDEX ux_branch_one_head_office ON branch ((true)) WHERE is_head_office;

-- ---------------------------------------------------------------------
-- Users and roles. Passwords are hashed by the API, never stored plain.
-- A user can hold a different role in each branch.
-- ---------------------------------------------------------------------
CREATE TABLE app_role (
    code        varchar(20)  PRIMARY KEY,
    name_en     varchar(60)  NOT NULL,
    name_kn     varchar(120) NOT NULL,
    permissions text[]       NOT NULL
);

INSERT INTO app_role (code, name_en, name_kn, permissions) VALUES
('ADMIN',   'Administrator',  'ನಿರ್ವಾಹಕ',      ARRAY['*']),
('MANAGER', 'Manager / CEO',  'ವ್ಯವಸ್ಥಾಪಕ',     ARRAY['day.open','day.close','member.*','account.*','txn.post','txn.approve','txn.reverse','report.*']),
('CLERK',   'Clerk',          'ಗುಮಾಸ್ತ',        ARRAY['member.view','member.create','member.edit','account.view','account.open','txn.post','report.view']),
('CASHIER', 'Cashier',        'ಕ್ಯಾಷಿಯರ್',      ARRAY['member.view','account.view','txn.post','cash.handle']),
('AUDITOR', 'Auditor',        'ಲೆಕ್ಕ ಪರಿಶೋಧಕ',  ARRAY['member.view','account.view','report.*','audit.view']);

CREATE TABLE app_user (
    id             bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    username       varchar(60)  NOT NULL UNIQUE CHECK (username ~ '^[a-z0-9._-]{3,60}$'),
    full_name      varchar(120) NOT NULL,
    phone          varchar(15),
    password_hash  text         NOT NULL,
    preferred_lang char(2)      NOT NULL DEFAULT 'kn' CHECK (preferred_lang IN ('kn', 'en')),
    status         varchar(10)  NOT NULL DEFAULT 'ACTIVE' CHECK (status IN ('ACTIVE', 'LOCKED', 'DISABLED')),
    failed_logins  smallint     NOT NULL DEFAULT 0,
    created_at     timestamptz  NOT NULL DEFAULT now()
);

CREATE TABLE user_branch_role (
    user_id    bigint      NOT NULL REFERENCES app_user (id),
    branch_id  smallint    NOT NULL REFERENCES branch (id),
    role_code  varchar(20) NOT NULL REFERENCES app_role (code),
    PRIMARY KEY (user_id, branch_id)
);

-- ---------------------------------------------------------------------
-- Audit log: append-only record of every action, for the auditor
-- ---------------------------------------------------------------------
CREATE TABLE audit_log (
    id          bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    at          timestamptz  NOT NULL DEFAULT now(),
    user_id     bigint       REFERENCES app_user (id),
    branch_id   smallint     REFERENCES branch (id),
    action      varchar(60)  NOT NULL,
    entity      varchar(40),
    entity_id   varchar(60),
    details     jsonb
);
CREATE INDEX ix_audit_log_entity ON audit_log (entity, entity_id);
CREATE INDEX ix_audit_log_at     ON audit_log (at);

CREATE FUNCTION trg_append_only() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    RAISE EXCEPTION '% rows cannot be changed or deleted; post a reversal instead', TG_TABLE_NAME;
END $$;

CREATE TRIGGER audit_log_append_only BEFORE UPDATE OR DELETE ON audit_log
    FOR EACH ROW EXECUTE FUNCTION trg_append_only();

COMMIT;
