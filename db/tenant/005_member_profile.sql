-- =====================================================================
-- 005 Full member profile for the admission wizard:
-- personal details, addresses, family and nominees, references,
-- bank details for future transfers, and documents.
-- Aadhaar: only the last 4 digits are ever stored, and the stored card
-- image must have the first 8 digits covered (Aadhaar regulations).
-- =====================================================================

BEGIN;

ALTER TABLE member
    ADD COLUMN mother_name      varchar(120),
    ADD COLUMN marital_status   varchar(10)  CHECK (marital_status IN ('SINGLE', 'MARRIED', 'WIDOWED', 'SEPARATED')),
    ADD COLUMN occupation       varchar(40),
    ADD COLUMN monthly_income   numeric(12,2) CHECK (monthly_income >= 0),
    ADD COLUMN whatsapp         varchar(15),
    ADD COLUMN email            varchar(120),
    ADD COLUMN voter_id         varchar(20),
    ADD COLUMN old_account_no   varchar(40),
    ADD COLUMN referrer_member_id bigint REFERENCES member (id);

CREATE INDEX ix_member_dob_last4 ON member (date_of_birth, aadhaar_last4);
CREATE INDEX ix_member_old_account ON member (old_account_no);

-- Current and permanent address; permanent may simply point back to current
CREATE TABLE member_address (
    member_id       bigint       NOT NULL REFERENCES member (id),
    kind            varchar(10)  NOT NULL CHECK (kind IN ('CURRENT', 'PERMANENT')),
    same_as_current boolean      NOT NULL DEFAULT false,
    line            text,
    village_city    varchar(80),
    taluk           varchar(60),
    district        varchar(60),
    state           varchar(40)  DEFAULT 'Karnataka',
    pin             char(6)      CHECK (pin ~ '^[1-9][0-9]{5}$'),
    landmark        varchar(120),
    residence_type  varchar(10)  CHECK (residence_type IN ('OWN', 'RENTED', 'FAMILY', 'OTHER')),
    PRIMARY KEY (member_id, kind),
    CONSTRAINT chk_same_only_permanent CHECK (NOT same_as_current OR kind = 'PERMANENT')
);

-- Family and nominees in one table: a nominee is a family row marked as such
CREATE TABLE member_family (
    member_id        bigint        NOT NULL REFERENCES member (id),
    seq              smallint      NOT NULL,
    name             varchar(120)  NOT NULL,
    relationship     varchar(40)   NOT NULL,
    age              smallint      CHECK (age BETWEEN 0 AND 120),
    phone            varchar(15),
    is_dependent     boolean       NOT NULL DEFAULT false,
    is_nominee       boolean       NOT NULL DEFAULT false,
    nominee_percent  numeric(5,2)  CHECK (nominee_percent > 0 AND nominee_percent <= 100),
    linked_member_id bigint        REFERENCES member (id),
    PRIMARY KEY (member_id, seq),
    CONSTRAINT chk_nominee_percent CHECK (is_nominee = (nominee_percent IS NOT NULL))
);

-- Carry over nominees recorded before this migration, then retire the old table
INSERT INTO member_family (member_id, seq, name, relationship, is_nominee, nominee_percent)
SELECT member_id, seq, name, relationship, true, share_percent FROM member_nominee;
DROP TABLE member_nominee;

-- People who know the member (useful later for surety loans and recovery)
CREATE TABLE member_reference (
    member_id        bigint       NOT NULL REFERENCES member (id),
    seq              smallint     NOT NULL,
    name             varchar(120) NOT NULL,
    phone            varchar(15),
    relationship     varchar(40),
    linked_member_id bigint       REFERENCES member (id),
    PRIMARY KEY (member_id, seq)
);

-- The member's own bank account, for future transfers to them
CREATE TABLE member_bank (
    member_id     bigint       PRIMARY KEY REFERENCES member (id),
    bank_name     varchar(120) NOT NULL,
    holder_name   varchar(120) NOT NULL,
    account_no    varchar(20)  NOT NULL CHECK (account_no ~ '^[0-9]{6,20}$'),
    ifsc          char(11)     NOT NULL CHECK (ifsc ~ '^[A-Z]{4}0[A-Z0-9]{6}$')
);

-- Photo, signature and ID images. Kept in the database for now (small,
-- compressed by the browser); can move to object storage behind the same API.
CREATE TABLE member_document (
    member_id     bigint       NOT NULL REFERENCES member (id),
    kind          varchar(10)  NOT NULL CHECK (kind IN ('PHOTO', 'SIGNATURE', 'AADHAAR', 'PAN', 'VOTER', 'DL')),
    content_type  varchar(20)  NOT NULL CHECK (content_type IN ('image/jpeg', 'image/png', 'image/webp')),
    content       bytea        NOT NULL CHECK (octet_length(content) <= 1048576),
    uploaded_by   bigint       REFERENCES app_user (id),
    uploaded_at   timestamptz  NOT NULL DEFAULT now(),
    PRIMARY KEY (member_id, kind)
);

COMMIT;
