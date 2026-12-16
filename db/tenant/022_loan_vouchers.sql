-- =====================================================================
-- 022: every voucher of a member loan, linked to the loan.
-- A payment that only covers interest has no line on the loan account,
-- so the loan's history and the demand/collection register read this
-- link instead of looking for loan-account lines.
-- =====================================================================
BEGIN;

CREATE TABLE ln_voucher (
    loan_id     bigint NOT NULL REFERENCES ln_loan (id),
    voucher_id  bigint NOT NULL REFERENCES voucher (id),
    PRIMARY KEY (loan_id, voucher_id)
);
CREATE INDEX ix_ln_voucher_voucher ON ln_voucher (voucher_id);

-- Vouchers already posted that have a line on the loan account
INSERT INTO ln_voucher (loan_id, voucher_id)
SELECT DISTINCT l.id, vl.voucher_id
  FROM ln_loan l JOIN voucher_line vl ON vl.sub_account_id = l.sub_account_id
ON CONFLICT DO NOTHING;

-- A reversal belongs to the loan of the voucher it reverses
CREATE FUNCTION trg_ln_voucher_reversal() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF NEW.reverses_voucher_id IS NOT NULL THEN
        INSERT INTO ln_voucher (loan_id, voucher_id)
        SELECT loan_id, NEW.id FROM ln_voucher WHERE voucher_id = NEW.reverses_voucher_id
        ON CONFLICT DO NOTHING;
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER ln_voucher_reversal AFTER INSERT ON voucher FOR EACH ROW EXECUTE FUNCTION trg_ln_voucher_reversal();

COMMIT;
