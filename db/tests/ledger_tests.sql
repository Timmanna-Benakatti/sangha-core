-- =====================================================================
-- Ledger rule tests against the demo tenant. Everything runs in one
-- transaction that is rolled back, so the tests never change data.
-- Prints PASS or FAIL per test; the run fails if any test fails.
-- =====================================================================
\set QUIET on
\set ON_ERROR_STOP on
\o /dev/null
BEGIN;
SET client_min_messages = notice;

CREATE TEMP TABLE test_result (name text, ok boolean, detail text);

-- p_expect: a fragment the error must contain, so a test can't pass for the wrong reason
CREATE FUNCTION pg_temp.expect_error(p_name text, p_expect text, p_sql text) RETURNS void LANGUAGE plpgsql AS $$
BEGIN
    BEGIN
        EXECUTE p_sql;
        SET CONSTRAINTS ALL IMMEDIATE;
        RAISE EXCEPTION 'TEST_DID_NOT_FAIL';
    EXCEPTION WHEN others THEN
        IF SQLERRM = 'TEST_DID_NOT_FAIL' THEN
            INSERT INTO test_result VALUES (p_name, false, 'statement was accepted');
        ELSIF position(lower(p_expect) IN lower(SQLERRM)) = 0 THEN
            INSERT INTO test_result VALUES (p_name, false, 'wrong error: ' || SQLERRM);
        ELSE
            INSERT INTO test_result VALUES (p_name, true, SQLERRM);
        END IF;
    END;
END $$;

CREATE FUNCTION pg_temp.check(p_name text, p_ok boolean) RETURNS void LANGUAGE sql AS $$
    INSERT INTO test_result VALUES (p_name, coalesce(p_ok, false), NULL)
$$;

-- Balancing and structure
SELECT pg_temp.expect_error('T01 unbalanced voucher rejected', 'does not balance',
 $q$SELECT post_voucher(1::smallint,'2026-10-30','RECEIPT','TEST','t','t01',4,
   '[{"gl":"3102","account_no":"TL-KLD-000001","debit":100},{"gl":"2101","account_no":"SB-KLD-000001","credit":90}]')$q$);

SELECT pg_temp.expect_error('T02 one-line voucher rejected at commit', 'at least 2',
 $q$WITH v AS (INSERT INTO voucher (voucher_no, branch_id, business_date, voucher_type, event_code, idempotency_key, maker_id)
              VALUES ('TEST/1',1,'2026-10-30','RECEIPT','TEST','t02',4) RETURNING id)
    INSERT INTO voucher_line (voucher_id, line_no, gl_code, debit) SELECT id, 1, '3101', 50 FROM v$q$);

SELECT pg_temp.expect_error('T03 control ledger needs a sub-account', 'must name a sub-account',
 $q$SELECT post_voucher(1::smallint,'2026-10-30','RECEIPT','TEST','t','t03',4,
   '[{"gl":"3101","debit":500},{"gl":"2101","credit":500}]')$q$);

SELECT pg_temp.expect_error('T04 sub-account must match its control ledger', 'belongs to gl',
 $q$SELECT post_voucher(1::smallint,'2026-10-30','RECEIPT','TEST','t','t04',4,
   '[{"gl":"3102","account_no":"TL-KLD-000001","debit":500},{"gl":"2102","account_no":"SB-KLD-000001","credit":500}]')$q$);

SELECT pg_temp.expect_error('T05 groups cannot take postings', 'cannot take postings',
 $q$SELECT post_voucher(1::smallint,'2026-10-30','RECEIPT','TEST','t','t05',4,
   '[{"gl":"3101","debit":500},{"gl":"4400","credit":500}]')$q$);

SELECT pg_temp.expect_error('T06 savings account cannot go negative', 'would go negative',
 $q$SELECT post_voucher(1::smallint,'2026-10-30','PAYMENT','TEST','t','t06',4,
   '[{"gl":"2101","account_no":"SB-KLD-000003","debit":999999},{"gl":"3101","credit":999999}]')$q$);

SELECT pg_temp.expect_error('T07 cashier drawer cannot go negative', 'would go negative',
 $q$SELECT post_voucher(1::smallint,'2026-10-30','PAYMENT','TEST','t','t07',4,
   '[{"gl":"3101","debit":999999},{"gl":"3102","account_no":"TL-KLD-000001","credit":999999}]')$q$);

-- Immutability
SELECT pg_temp.expect_error('T08 voucher lines cannot be updated', 'cannot be changed',
 $q$UPDATE voucher_line SET debit = debit + 1 WHERE id = (SELECT min(id) FROM voucher_line)$q$);
SELECT pg_temp.expect_error('T09 vouchers cannot be deleted', 'cannot be changed',
 $q$DELETE FROM voucher WHERE id = (SELECT max(id) FROM voucher)$q$);
SELECT pg_temp.expect_error('T10 audit log cannot be edited', 'cannot be changed',
 $q$INSERT INTO audit_log (action) VALUES ('test'); DELETE FROM audit_log WHERE action = 'test'$q$);

-- Business days and branches
SELECT pg_temp.expect_error('T11 posting on a day that is not open', 'is not open',
 $q$SELECT post_voucher(1::smallint,'2026-10-29','RECEIPT','TEST','t','t11',4,
   '[{"gl":"3101","debit":10},{"gl":"4503","credit":10}]')$q$);

SELECT pg_temp.expect_error('T12 one open day per branch', 'still open',
 $q$SELECT open_day(1::smallint,'2026-10-31',2)$q$);

SELECT pg_temp.expect_error('T13 other branch account rejected', 'another branch',
 $q$SELECT open_day(2::smallint,'2026-10-30',1);
    SELECT post_voucher(2::smallint,'2026-10-30','RECEIPT','TEST','t','t13',1,
   '[{"gl":"3101","debit":100},{"gl":"2101","account_no":"SB-KLD-000001","credit":100}]')$q$);

SELECT pg_temp.expect_error('T14 checker cannot be the maker', 'chk_checker_not_maker',
 $q$SELECT post_voucher(1::smallint,'2026-10-30','RECEIPT','TEST','t','t14',3,
   '[{"gl":"3101","debit":10},{"gl":"4503","credit":10}]', NULL, 3)$q$);

SELECT pg_temp.expect_error('T15 day cannot close with a pending request', 'waiting for approval',
 $q$INSERT INTO txn_request (branch_id, kind, payload, amount, maker_id) VALUES (1,'SB_WITHDRAWAL','{}',60000,3);
    SELECT close_day(1::smallint,'2026-10-30',2)$q$);

-- Behaviour
DO $$
DECLARE a bigint; b bigint; n int;
BEGIN
    a := post_voucher(1::smallint,'2026-10-30','RECEIPT','SB_DEPOSIT_CASH','t16','t16-key',4,
         '[{"gl":"3102","account_no":"TL-KLD-000001","debit":200},{"gl":"2101","account_no":"SB-KLD-000003","credit":200}]');
    b := post_voucher(1::smallint,'2026-10-30','RECEIPT','SB_DEPOSIT_CASH','t16','t16-key',4,
         '[{"gl":"3102","account_no":"TL-KLD-000001","debit":200},{"gl":"2101","account_no":"SB-KLD-000003","credit":200}]');
    SELECT count(*) INTO n FROM voucher WHERE idempotency_key = 't16-key';
    PERFORM pg_temp.check('T16 idempotent retry posts once', a = b AND n = 1);
END $$;

DO $$
DECLARE before_bal numeric; after_bal numeric; v bigint; r bigint;
BEGIN
    SELECT balance INTO before_bal FROM account_balance ab JOIN sub_account s ON s.id = ab.sub_account_id
     WHERE s.account_no = 'SB-KLD-000002';
    v := post_voucher(1::smallint,'2026-10-30','RECEIPT','SB_DEPOSIT_CASH','t17','t17-key',4,
         '[{"gl":"3102","account_no":"TL-KLD-000001","debit":750},{"gl":"2101","account_no":"SB-KLD-000002","credit":750}]');
    r := reverse_voucher(v, '2026-10-30', 2, 'entered in wrong account');
    SELECT balance INTO after_bal FROM account_balance ab JOIN sub_account s ON s.id = ab.sub_account_id
     WHERE s.account_no = 'SB-KLD-000002';
    PERFORM pg_temp.check('T17 reversal restores balance and links original',
        before_bal = after_bal AND (SELECT reverses_voucher_id FROM voucher WHERE id = r) = v);
END $$;

SELECT pg_temp.check('T18 voucher numbers carry branch and year',
    (SELECT bool_and(voucher_no ~ '^KLD/2026-27/[0-9]{6}$') FROM voucher WHERE branch_id = 1));

SELECT pg_temp.check('T19 voucher numbers are gapless per branch',
    (SELECT count(*) = max(split_part(voucher_no, '/', 3)::int) FROM voucher WHERE branch_id = 1));

SELECT pg_temp.check('T20 control ledgers match sub-ledgers',
    NOT EXISTS (SELECT 1 FROM v_control_reconciliation WHERE difference <> 0));

SELECT pg_temp.check('T21 trial balance agrees per branch',
    NOT EXISTS (SELECT 1 FROM v_trial_balance GROUP BY branch_id HAVING sum(debit_balance) <> sum(credit_balance)));

SELECT pg_temp.check('T22 seed balances: Ravi SB is 5000',
    (SELECT balance = 5000 FROM account_balance ab JOIN sub_account s ON s.id = ab.sub_account_id
      WHERE s.account_no = 'SB-KLD-000001' AND s.owner_name = 'Ravi'));

-- Manual vouchers (expense, income, transfer, journal)
SELECT pg_temp.expect_error('T23 a journal cannot move cash', 'cannot move cash',
 $q$SELECT post_voucher(1::smallint,'2026-10-30','TRANSFER','JV_JOURNAL','t','t23',2,
   '[{"gl":"5601","debit":10},{"gl":"3101","credit":10}]')$q$);

SELECT pg_temp.expect_error('T24 manual vouchers cannot touch member accounts', 'cannot take manual entries',
 $q$SELECT post_voucher(1::smallint,'2026-10-30','PAYMENT','JV_PAYMENT','t','t24',2,
   '[{"gl":"2101","account_no":"SB-KLD-000001","debit":10},{"gl":"3101","credit":10}]')$q$);

SELECT pg_temp.expect_error('T25 manual vouchers cannot use heads fed by the modules', 'does not take manual entries',
 $q$SELECT post_voucher(1::smallint,'2026-10-30','RECEIPT','JV_RECEIPT','t','t25',2,
   '[{"gl":"3101","debit":10},{"gl":"4401","credit":10}]')$q$);

SELECT pg_temp.check('T26 an expense can be paid from a cash drawer',
    (SELECT post_voucher(1::smallint,'2026-10-30','PAYMENT','JV_PAYMENT','Stationery','t26',4,
       '[{"gl":"5403","debit":10},{"gl":"3102","account_no":"TL-KLD-000001","credit":10}]') IS NOT NULL));

SELECT pg_temp.check('T27 new heads take the next free code in their group', next_ledger_code('3200') = '3204');

\o
SELECT CASE WHEN ok THEN 'PASS' ELSE 'FAIL' END AS result, name, coalesce(detail, '') AS detail
  FROM test_result ORDER BY name;

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM test_result WHERE NOT ok) THEN
        RAISE EXCEPTION '% test(s) failed', (SELECT count(*) FROM test_result WHERE NOT ok);
    END IF;
END $$;
ROLLBACK;
