-- Photos taken when the ornaments are handed back at closing, kept beside the pledge photos.
-- Together they show what was received and what was returned.
BEGIN;

ALTER TABLE gold_loan_photo
    ADD COLUMN stage varchar(8) NOT NULL DEFAULT 'PLEDGE' CHECK (stage IN ('PLEDGE', 'RELEASE'));
ALTER TABLE gold_loan_photo DROP CONSTRAINT gold_loan_photo_seq_check;
ALTER TABLE gold_loan_photo ADD CONSTRAINT gold_loan_photo_seq_check CHECK (seq BETWEEN 1 AND 16);

COMMIT;
