-- Admission charges set by each sangha, and closing a membership.
BEGIN;

-- What a new member pays besides shares. None of it is ever refunded.
-- ADMISSION_FEE is always collected; the others are optional per sangha (and per member when not mandatory).
CREATE TABLE admission_charge (
    code        varchar(20)   PRIMARY KEY CHECK (code ~ '^[A-Z_]{3,20}$'),
    name_en     varchar(80)   NOT NULL,
    name_kn     varchar(120)  NOT NULL,
    gl_code     varchar(10)   NOT NULL REFERENCES gl_account (code),
    amount      numeric(12,2) NOT NULL DEFAULT 0 CHECK (amount >= 0),
    mandatory   boolean       NOT NULL DEFAULT false,
    default_on  boolean       NOT NULL DEFAULT false,
    is_active   boolean       NOT NULL DEFAULT false,
    sort        smallint      NOT NULL DEFAULT 0,
    updated_by  bigint        REFERENCES app_user (id),
    updated_at  timestamptz,
    CONSTRAINT chk_active_needs_amount CHECK (NOT is_active OR amount > 0),
    CONSTRAINT chk_fee_mandatory CHECK (code <> 'ADMISSION_FEE' OR mandatory)
);

-- Admission fee keeps the amount the share product already had (0 on a new database; the seed or settings set it)
INSERT INTO admission_charge (code, name_en, name_kn, gl_code, amount, mandatory, default_on, is_active, sort)
SELECT 'ADMISSION_FEE', 'Admission fee', 'ಪ್ರವೇಶ ಶುಲ್ಕ', '4401', fee, true, true, fee > 0, 1
  FROM (SELECT coalesce((SELECT (rules->>'admission_fee')::numeric FROM product WHERE kind = 'SHARE' ORDER BY id LIMIT 1), 0) AS fee) f;
INSERT INTO admission_charge (code, name_en, name_kn, gl_code, sort) VALUES
('KALYAN_FUND',   'Kalyan (member welfare) fund', 'ಕಲ್ಯಾಣ ನಿಧಿ',  '1207', 2),
('BUILDING_FUND', 'Building fund',                'ಕಟ್ಟಡ ನಿಧಿ',   '1202', 3),
('MISC',          'Miscellaneous charges',        'ಇತರೆ ಶುಲ್ಕ',   '4503', 4);

-- Closing a membership: when, why, and from which signed application
ALTER TABLE member
    ADD COLUMN closed_on                date,
    ADD COLUMN closure_reason           text,
    ADD COLUMN closure_application_on   date,
    ADD CONSTRAINT chk_closed_has_date CHECK (status <> 'CLOSED' OR closed_on IS NOT NULL);

-- Managers set the admission charges
UPDATE app_role SET permissions = array_append(permissions, 'settings.edit')
 WHERE code = 'MANAGER' AND NOT 'settings.edit' = ANY (permissions);

COMMIT;
