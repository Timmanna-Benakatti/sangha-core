-- =====================================================================
-- Catalog database: one per installation. Lists the sanghas it serves.
-- Each sangha's data lives in its own tenant database (db/tenant/*).
-- An on-prem install is the same thing with one row here.
-- =====================================================================

BEGIN;

CREATE TABLE sangha (
    id              int GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    code            varchar(20)  NOT NULL UNIQUE CHECK (code ~ '^[a-z0-9-]{3,20}$'),  -- used in URLs: <code>.app-domain
    name_en         varchar(200) NOT NULL,
    name_kn         varchar(300) NOT NULL,
    registered_act  varchar(20)  NOT NULL CHECK (registered_act IN ('KCS_1959', 'SOUHARDA_1997')),
    database_name   varchar(63)  NOT NULL UNIQUE CHECK (database_name ~ '^[a-z0-9_]{3,63}$'),
    schema_version  int          NOT NULL DEFAULT 0,
    status          varchar(12)  NOT NULL DEFAULT 'ACTIVE' CHECK (status IN ('ONBOARDING', 'ACTIVE', 'SUSPENDED')),
    created_at      timestamptz  NOT NULL DEFAULT now()
);

-- Platform operators (you), separate from each sangha's own staff
CREATE TABLE platform_admin (
    id             int GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    username       varchar(60) NOT NULL UNIQUE,
    password_hash  text        NOT NULL,
    created_at     timestamptz NOT NULL DEFAULT now()
);

COMMIT;
