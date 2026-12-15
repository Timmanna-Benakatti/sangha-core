-- =====================================================================
-- 011: Sangha profile details for letterheads, and branch contacts
-- =====================================================================
BEGIN;
ALTER TABLE sangha_profile
    ADD COLUMN pin_code   varchar(6)   CHECK (pin_code ~ '^[1-9][0-9]{5}$'),
    ADD COLUMN email      varchar(120),
    ADD COLUMN pan        varchar(10)  CHECK (pan ~ '^[A-Z]{5}[0-9]{4}[A-Z]$'),
    ADD COLUMN tan        varchar(10)  CHECK (tan ~ '^[A-Z]{4}[0-9]{5}[A-Z]$'),
    ADD COLUMN logo       bytea,
    ADD COLUMN logo_mime  varchar(20)  CHECK (logo_mime IN ('image/png', 'image/jpeg', 'image/webp')),
    ADD COLUMN updated_at timestamptz  NOT NULL DEFAULT now(),
    ADD CONSTRAINT chk_logo_pair CHECK ((logo IS NULL) = (logo_mime IS NULL));

ALTER TABLE branch
    ADD COLUMN phone    varchar(20),
    ADD COLUMN pin_code varchar(6) CHECK (pin_code ~ '^[1-9][0-9]{5}$');
COMMIT;
