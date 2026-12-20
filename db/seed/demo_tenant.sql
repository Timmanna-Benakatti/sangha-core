-- =====================================================================
-- Demo tenant data: two branches, four staff, share and savings products,
-- an opening day with a few transactions. For local testing only.
-- Passwords are set by the API on first start (see api/README.md).
-- =====================================================================

BEGIN;

-- Registration as on the certificate issued by the Deputy Registrar of Co-operative Societies, Bagalkot
INSERT INTO sangha_profile (code, name_en, name_kn, registered_act, registration_no, registered_on, address_en, address_kn)
VALUES ('sadguru-sai', 'Shri Sadguru Sai Pattina Sahakara Sangha Niyamita',
        'ಶ್ರೀ ಸದ್ಗುರು ಸಾಯಿ ಪತ್ತಿನ ಸಹಕಾರ ಸಂಘ ನಿಯಮಿತ', 'KCS_1959', 'DRBGK/RSR/RGN/58099/2026-27', '2026-09-23',
        'Kaladagi, Tq & Dist: Bagalkot', 'ಕಲಾದಗಿ, ತಾ: ಜಿ: ಬಾಗಲಕೋಟೆ');

INSERT INTO branch (code, name_en, name_kn, is_head_office, opened_on) VALUES
('KLD',   'Kaladagi (Head office)', 'ಕಲಾದಗಿ (ಪ್ರಧಾನ ಕಚೇರಿ)', true,  '2026-10-30'),
('DEMO2', 'Demo branch 2',          'ಡೆಮೊ ಶಾಖೆ 2',           false, '2026-10-30');

INSERT INTO app_user (username, full_name, password_hash, preferred_lang) VALUES
('admin',    'Administrator', '!unset', 'en'),
('manager1', 'Manager',       '!unset', 'kn'),
('clerk1',   'Clerk',         '!unset', 'kn'),
('cashier1', 'Cashier',       '!unset', 'kn'),
('agent1',   'Ramesh (pigmy agent)', '!unset', 'kn');

-- By username, not by id: a user made earlier (by a migration or by hand) must not shift everyone's role
INSERT INTO user_branch_role (user_id, branch_id, role_code)
SELECT u.id, v.branch_id, v.role_code
  FROM (VALUES ('admin', 1, 'ADMIN'), ('admin', 2, 'ADMIN'), ('manager1', 1, 'MANAGER'), ('clerk1', 1, 'CLERK'),
               ('cashier1', 1, 'CASHIER'), ('agent1', 1, 'AGENT')) AS v (username, branch_id, role_code)
  JOIN app_user u ON u.username = v.username;

INSERT INTO product (code, kind, name_en, name_kn, control_gl_code, account_prefix, rules) VALUES
('SH', 'SHARE',   'Share capital',   'ಷೇರು ಬಂಡವಾಳ', '1101', 'SH',
    '{"face_value":100,"min_shares":10,"max_shares":1000,"admission_fee":100,"admission_fee_gl":"4401"}'),
('SB', 'SAVINGS', 'Savings deposit', 'ಉಳಿತಾಯ ಠೇವಣಿ', '2101', 'SB',
    '{"min_balance":500,"min_opening":500,"approval_above":50000,"interest_frequency":"HALF_YEARLY","interest_from_day":10,"interest_round_rupee":true}'),
('FD', 'FIXED',   'Fixed deposit',   'ನಿರಖು ಠೇವಣಿ',  '2102', 'FD', '{}'),
('DL', 'LOAN', 'Loan against deposit', 'ಠೇವಣಿ ಆಧಾರಿತ ಸಾಲ', '3405', 'DL', '{"ltv":90,"margin":2,"penal":2,"min_amount":1000}'),
('SL', 'LOAN', 'Surety loan', 'ಜಾಮೀನು ಸಾಲ', '3402', 'SL', '{"max_sureties_per_member":2}'),
('VL', 'LOAN', 'Vehicle loan', 'ವಾಹನ ಸಾಲ', '3403', 'VL', '{"max_sureties_per_member":2}'),
('RD', 'RECURRING', 'Recurring deposit', 'ಆವರ್ತ ಠೇವಣಿ', '2103', 'RD', '{}'),
('GL', 'LOAN',    'Gold loan',       'ಬಂಗಾರ ಆಭರಣ ಸಾಲ', '3401', 'GL', '{}'),
('PG', 'PIGMY',   'Pigmy deposit',   'ಪಿಗ್ಮಿ ಠೇವಣಿ',  '2104', 'PG', '{}');

INSERT INTO product_rate (product_id, effective_from, rate, senior_extra, approved_by) VALUES
(2, '2026-10-30', 4.000, 0.500, 2);

-- Cash drawers at the head office: cashier first, then the clerk (who also admits members)
INSERT INTO sub_account (account_no, branch_id, owner_type, user_id, owner_name, control_gl_code, opened_on)
VALUES (next_account_no('TL', 1::smallint), 1, 'TELLER', 4, 'Cashier', '3102', '2026-10-30');
INSERT INTO sub_account (account_no, branch_id, owner_type, user_id, owner_name, control_gl_code, opened_on)
VALUES (next_account_no('TL', 1::smallint), 1, 'TELLER', 3, 'Clerk', '3102', '2026-10-30');

SELECT open_day(1::smallint, '2026-10-30', 2);

-- The day's gold rate (₹ per gram of 22 carat), set by the manager
INSERT INTO gold_rate (effective_on, rate_22k, note, set_by) VALUES ('2026-10-30', 14200.00, 'Opening rate', (SELECT id FROM app_user WHERE username = 'manager1'));

INSERT INTO member (member_no, home_branch_id, name_en, name_kn, gender, phone, joined_on, created_by) VALUES
(next_member_no(1::smallint), 1, 'Ravi',      'ರವಿ',      'M', '9000000001', '2026-10-30', 3),
(next_member_no(1::smallint), 1, 'Lakshmi',   'ಲಕ್ಷ್ಮಿ',   'F', '9000000002', '2026-10-30', 3),
(next_member_no(1::smallint), 1, 'Basavaraj', 'ಬಸವರಾಜ',  'M', '9000000003', '2026-10-30', 3);

INSERT INTO sub_account (account_no, branch_id, owner_type, member_id, product_id, owner_name, control_gl_code, opened_on)
SELECT next_account_no(p.account_prefix, 1::smallint), 1, 'MEMBER', m.id, p.id, m.name_en, p.control_gl_code, '2026-10-30'
  FROM member m CROSS JOIN product p
 WHERE p.kind IN ('SHARE', 'SAVINGS')
 ORDER BY p.id, m.id;

-- Shares (10 x ₹100) and admission fee (₹100) in cash
SELECT post_voucher(1::smallint, '2026-10-30', 'RECEIPT', 'SHARE_PURCHASE', 'Shares and admission: ' || owner_name,
                    'seed-share-' || account_no, 4,
                    jsonb_build_array(
                        jsonb_build_object('gl','3102','account_no','TL-KLD-000001','debit',1100),
                        jsonb_build_object('gl','1101','account_no',account_no,'credit',1000),
                        jsonb_build_object('gl','4401','credit',100)))
  FROM sub_account WHERE account_no LIKE 'SH-%' ORDER BY id;

-- Savings deposits in cash
SELECT post_voucher(1::smallint, '2026-10-30', 'RECEIPT', 'SB_DEPOSIT_CASH', 'Savings deposit', 'seed-sb-' || x.acct, 4,
                    jsonb_build_array(
                        jsonb_build_object('gl','3102','account_no','TL-KLD-000001','debit',x.amt),
                        jsonb_build_object('gl','2101','account_no',x.acct,'credit',x.amt)))
  FROM (VALUES ('SB-KLD-000001', 5000), ('SB-KLD-000002', 12000), ('SB-KLD-000003', 3000)) AS x(acct, amt);

-- Admission charges for the demo (each sangha sets its own in Settings)
-- A pigmy agent at the head office, with the cash he holds kept under 3103
INSERT INTO sub_account (account_no, branch_id, owner_type, user_id, owner_name, control_gl_code, opened_on)
VALUES (next_account_no('AG', 1::smallint), 1, 'AGENT', (SELECT id FROM app_user WHERE username = 'agent1'), 'Ramesh (pigmy agent)', '3103', '2026-10-30');
INSERT INTO pg_agent (user_id, branch_id, sub_account_id, commission_pct, area, joined_on)
SELECT user_id, 1, id, 3, 'Kaladagi market and bus stand', '2026-10-30' FROM sub_account WHERE owner_type = 'AGENT' AND user_id = (SELECT id FROM app_user WHERE username = 'agent1');
UPDATE admission_charge SET amount = 100, is_active = true WHERE code = 'ADMISSION_FEE';
UPDATE admission_charge SET amount = 50,  is_active = true, default_on = false WHERE code = 'KALYAN_FUND';
UPDATE admission_charge SET amount = 100, is_active = true, default_on = false WHERE code = 'BUILDING_FUND';

-- Member loan schemes (the migration adds them only where products already existed)
INSERT INTO ln_scheme (code, name_en, name_kn, product_code, interest_gl, rate, min_amount, max_amount, max_months, min_sureties, max_sureties, sort) VALUES
  ('PL',   'Personal loan (surety)', 'ವೈಯಕ್ತಿಕ ಸಾಲ (ಜಾಮೀನು)', 'SL', '4102', 13.000, 5000, 100000, 36, 2, 3, 10),
  ('AGRI', 'Agricultural loan',      'ಕೃಷಿ ಸಾಲ',              'SL', '4102', 11.000, 5000, 200000, 24, 2, 3, 20),
  ('TW',   'Two-wheeler loan',       'ದ್ವಿಚಕ್ರ ವಾಹನ ಸಾಲ',      'VL', '4103', 12.500, 10000, 150000, 48, 1, 2, 30)
ON CONFLICT (code) DO NOTHING;

COMMIT;
