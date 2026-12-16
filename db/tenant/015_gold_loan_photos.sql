-- Photos of the pledged ornaments, taken when the gold is received (and more can be added
-- while the gold is held). They settle "this is not my chain" disputes at return.
-- Kept in the database like member documents: small JPEGs shrunk in the browser.
BEGIN;

CREATE TABLE gold_loan_photo (
    loan_id       bigint       NOT NULL REFERENCES gold_loan (id),
    seq           smallint     NOT NULL CHECK (seq BETWEEN 1 AND 8),
    caption       varchar(80),
    content_type  varchar(20)  NOT NULL CHECK (content_type IN ('image/jpeg', 'image/png', 'image/webp')),
    content       bytea        NOT NULL CHECK (octet_length(content) <= 1048576),
    taken_by      bigint       NOT NULL REFERENCES app_user (id),
    taken_at      timestamptz  NOT NULL DEFAULT now(),
    PRIMARY KEY (loan_id, seq)
);

-- Every loan now has a packet number; give older entries one from their loan id.
UPDATE gold_loan SET packet_no = 'P-' || lpad(id::text, 4, '0') WHERE packet_no IS NULL;
ALTER TABLE gold_loan ALTER COLUMN packet_no SET NOT NULL;

COMMIT;
