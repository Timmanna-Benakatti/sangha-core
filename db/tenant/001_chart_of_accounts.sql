-- =====================================================================
-- Chart of accounts seed: Pattina Sahakari Sangha (Karnataka) template
-- Target: PostgreSQL 14+ | One database per sangha, so no tenant_id
-- Idempotent: safe to run more than once (ON CONFLICT DO NOTHING)
-- Kannada names should be reviewed by the sangha's accountant/auditor
-- =====================================================================

BEGIN;

-- ---------------------------------------------------------------------
-- Report lines: where each ledger appears in the balance sheet / P&L.
-- A change in the Registrar's format = remap ledgers, no code change.
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS report_line (
    code        varchar(40)  PRIMARY KEY,
    statement   char(2)      NOT NULL CHECK (statement IN ('BS', 'PL')),
    side        varchar(10)  NOT NULL CHECK (side IN ('CAPITAL', 'LIABILITY', 'ASSET', 'INCOME', 'EXPENSE')),
    sort_order  int          NOT NULL,
    name_en     varchar(120) NOT NULL,
    name_kn     varchar(200) NOT NULL
);

CREATE TABLE IF NOT EXISTS gl_account (
    id                  bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    code                varchar(10)  NOT NULL UNIQUE,
    parent_code         varchar(10)  REFERENCES gl_account (code),
    level               smallint     NOT NULL CHECK (level IN (1, 2, 3)),  -- 1 class, 2 group, 3 ledger
    account_type        varchar(10)  NOT NULL CHECK (account_type IN ('CAPITAL', 'LIABILITY', 'ASSET', 'INCOME', 'EXPENSE')),
    normal_balance      char(1)      NOT NULL CHECK (normal_balance IN ('D', 'C')),
    is_control          boolean      NOT NULL DEFAULT false,  -- fed only by member/teller/agent sub-ledgers
    allow_manual        boolean      NOT NULL DEFAULT true,   -- manual journal vouchers allowed
    is_system           boolean      NOT NULL DEFAULT true,   -- shipped by template; cannot be deleted
    is_active           boolean      NOT NULL DEFAULT true,
    report_line_code    varchar(40)  REFERENCES report_line (code),
    name_en             varchar(120) NOT NULL,
    name_kn             varchar(200) NOT NULL,
    is_postable         boolean      GENERATED ALWAYS AS (level = 3) STORED,
    CONSTRAINT chk_root_has_no_parent  CHECK ((level = 1) = (parent_code IS NULL)),
    CONSTRAINT chk_control_not_manual  CHECK (NOT (is_control AND allow_manual)),
    CONSTRAINT chk_ledger_has_report   CHECK (level < 3 OR report_line_code IS NOT NULL)
);

CREATE INDEX IF NOT EXISTS ix_gl_account_parent ON gl_account (parent_code);

-- ---------------------------------------------------------------------
-- Report lines
-- ---------------------------------------------------------------------
INSERT INTO report_line (code, statement, side, sort_order, name_en, name_kn) VALUES
('BS_CAP_SHARE',          'BS', 'CAPITAL',   10, 'Share capital',                     'ಷೇರು ಬಂಡವಾಳ'),
('BS_CAP_RESERVES',       'BS', 'CAPITAL',   20, 'Reserves and funds',                'ಮೀಸಲು ಮತ್ತು ನಿಧಿಗಳು'),
('BS_CAP_PL',             'BS', 'CAPITAL',   30, 'Profit and loss',                   'ಲಾಭ ಮತ್ತು ನಷ್ಟ'),
('BS_LIA_DEPOSITS',       'BS', 'LIABILITY', 40, 'Deposits',                          'ಠೇವಣಿಗಳು'),
('BS_LIA_BORROWINGS',     'BS', 'LIABILITY', 50, 'Borrowings',                        'ಪಡೆದ ಸಾಲಗಳು'),
('BS_LIA_INT_PAYABLE',    'BS', 'LIABILITY', 60, 'Interest payable and provisions',   'ಪಾವತಿಸಬೇಕಾದ ಬಡ್ಡಿ ಮತ್ತು ಏರ್ಪಾಡುಗಳು'),
('BS_LIA_OTHER',          'BS', 'LIABILITY', 70, 'Other liabilities',                 'ಇತರ ಹೊಣೆಗಾರಿಕೆಗಳು'),
('BS_AST_CASH_BANK',      'BS', 'ASSET',     80, 'Cash and bank balances',            'ನಗದು ಮತ್ತು ಬ್ಯಾಂಕ್ ಶಿಲ್ಕು'),
('BS_AST_INVESTMENTS',    'BS', 'ASSET',     90, 'Investments',                       'ಹೂಡಿಕೆಗಳು'),
('BS_AST_LOANS',          'BS', 'ASSET',    100, 'Loans and advances',                'ಸಾಲ ಮತ್ತು ಮುಂಗಡಗಳು'),
('BS_AST_INT_RECEIVABLE', 'BS', 'ASSET',    110, 'Interest receivable',               'ಬರಬೇಕಾದ ಬಡ್ಡಿ'),
('BS_AST_FIXED',          'BS', 'ASSET',    120, 'Fixed assets',                      'ಸ್ಥಿರ ಆಸ್ತಿಗಳು'),
('BS_AST_OTHER',          'BS', 'ASSET',    130, 'Other assets',                      'ಇತರ ಆಸ್ತಿಗಳು'),
('PL_INC_INTEREST',       'PL', 'INCOME',   200, 'Interest earned',                   'ಗಳಿಸಿದ ಬಡ್ಡಿ'),
('PL_INC_OTHER',          'PL', 'INCOME',   210, 'Fees and other income',             'ಶುಲ್ಕ ಮತ್ತು ಇತರ ಆದಾಯ'),
('PL_EXP_INTEREST',       'PL', 'EXPENSE',  300, 'Interest expended',                 'ಪಾವತಿಸಿದ ಬಡ್ಡಿ'),
('PL_EXP_STAFF',          'PL', 'EXPENSE',  310, 'Staff expenses',                    'ಸಿಬ್ಬಂದಿ ವೆಚ್ಚ'),
('PL_EXP_ADMIN',          'PL', 'EXPENSE',  320, 'Administrative expenses',           'ಆಡಳಿತ ವೆಚ್ಚ'),
('PL_EXP_GOVERNANCE',     'PL', 'EXPENSE',  330, 'Board, meeting and audit expenses', 'ಮಂಡಳಿ, ಸಭೆ ಮತ್ತು ಲೆಕ್ಕ ಪರಿಶೋಧನಾ ವೆಚ್ಚ'),
('PL_EXP_PROVISIONS',     'PL', 'EXPENSE',  340, 'Depreciation and provisions',       'ಸವಕಳಿ ಮತ್ತು ಏರ್ಪಾಡುಗಳು')
ON CONFLICT (code) DO NOTHING;

-- ---------------------------------------------------------------------
-- Accounts. Inserted in parent-before-child order.
-- Columns: code, parent, level, type, normal balance, control, manual, report line, English, Kannada
-- ---------------------------------------------------------------------
INSERT INTO gl_account (code, parent_code, level, account_type, normal_balance, is_control, allow_manual, report_line_code, name_en, name_kn) VALUES
-- 1 · Capital and funds
('1',    NULL,   1, 'CAPITAL',   'C', false, false, NULL,                    'Capital and funds',                     'ಬಂಡವಾಳ ಮತ್ತು ನಿಧಿಗಳು'),
('1100', '1',    2, 'CAPITAL',   'C', false, false, 'BS_CAP_SHARE',          'Share capital',                         'ಷೇರು ಬಂಡವಾಳ'),
('1101', '1100', 3, 'CAPITAL',   'C', true,  false, 'BS_CAP_SHARE',          'Share capital - regular members',       'ಷೇರು ಬಂಡವಾಳ - ಸಾಮಾನ್ಯ ಸದಸ್ಯರು'),
('1102', '1100', 3, 'CAPITAL',   'C', true,  false, 'BS_CAP_SHARE',          'Share capital - nominal members',       'ಷೇರು ಬಂಡವಾಳ - ನಾಮಮಾತ್ರ ಸದಸ್ಯರು'),
('1200', '1',    2, 'CAPITAL',   'C', false, false, 'BS_CAP_RESERVES',       'Reserves and funds',                    'ಮೀಸಲು ಮತ್ತು ನಿಧಿಗಳು'),
('1201', '1200', 3, 'CAPITAL',   'C', false, true,  'BS_CAP_RESERVES',       'Statutory reserve fund',                'ಶಾಸನಬದ್ಧ ಮೀಸಲು ನಿಧಿ'),
('1202', '1200', 3, 'CAPITAL',   'C', false, true,  'BS_CAP_RESERVES',       'Building fund',                         'ಕಟ್ಟಡ ನಿಧಿ'),
('1203', '1200', 3, 'CAPITAL',   'C', false, true,  'BS_CAP_RESERVES',       'Dividend equalisation fund',            'ಲಾಭಾಂಶ ಸಮೀಕರಣ ನಿಧಿ'),
('1204', '1200', 3, 'CAPITAL',   'C', false, true,  'BS_CAP_RESERVES',       'Bad and doubtful debts reserve',        'ಕೆಟ್ಟ ಮತ್ತು ಸಂಶಯಾಸ್ಪದ ಸಾಲಗಳ ಮೀಸಲು'),
('1205', '1200', 3, 'CAPITAL',   'C', false, true,  'BS_CAP_RESERVES',       'Investment fluctuation reserve',        'ಹೂಡಿಕೆ ಏರಿಳಿತ ಮೀಸಲು'),
('1206', '1200', 3, 'CAPITAL',   'C', false, true,  'BS_CAP_RESERVES',       'Common good fund',                      'ಸಾರ್ವಜನಿಕ ಹಿತ ನಿಧಿ'),
('1207', '1200', 3, 'CAPITAL',   'C', false, true,  'BS_CAP_RESERVES',       'Members welfare fund',                  'ಸದಸ್ಯರ ಕಲ್ಯಾಣ ನಿಧಿ'),
('1208', '1200', 3, 'CAPITAL',   'C', false, true,  'BS_CAP_RESERVES',       'Staff welfare fund',                    'ಸಿಬ್ಬಂದಿ ಕಲ್ಯಾಣ ನಿಧಿ'),
('1300', '1',    2, 'CAPITAL',   'C', false, false, 'BS_CAP_PL',             'Profit and loss',                       'ಲಾಭ ಮತ್ತು ನಷ್ಟ'),
('1301', '1300', 3, 'CAPITAL',   'C', false, false, 'BS_CAP_PL',             'Profit/loss - current year',            'ಪ್ರಸಕ್ತ ವರ್ಷದ ಲಾಭ/ನಷ್ಟ'),
('1302', '1300', 3, 'CAPITAL',   'C', false, true,  'BS_CAP_PL',             'Undistributed profit - previous years', 'ಹಿಂದಿನ ವರ್ಷಗಳ ಹಂಚಿಕೆಯಾಗದ ಲಾಭ'),

-- 2 · Deposits and liabilities
('2',    NULL,   1, 'LIABILITY', 'C', false, false, NULL,                    'Deposits and liabilities',              'ಠೇವಣಿ ಮತ್ತು ಹೊಣೆಗಾರಿಕೆಗಳು'),
('2100', '2',    2, 'LIABILITY', 'C', false, false, 'BS_LIA_DEPOSITS',       'Member deposits',                       'ಸದಸ್ಯರ ಠೇವಣಿಗಳು'),
('2101', '2100', 3, 'LIABILITY', 'C', true,  false, 'BS_LIA_DEPOSITS',       'Savings deposits',                      'ಉಳಿತಾಯ ಠೇವಣಿ'),
('2102', '2100', 3, 'LIABILITY', 'C', true,  false, 'BS_LIA_DEPOSITS',       'Fixed deposits',                        'ನಿರಖು ಠೇವಣಿ'),
('2103', '2100', 3, 'LIABILITY', 'C', true,  false, 'BS_LIA_DEPOSITS',       'Recurring deposits',                    'ಆವರ್ತ ಠೇವಣಿ'),
('2104', '2100', 3, 'LIABILITY', 'C', true,  false, 'BS_LIA_DEPOSITS',       'Pigmy deposits',                        'ಪಿಗ್ಮಿ ಠೇವಣಿ'),
('2105', '2100', 3, 'LIABILITY', 'C', true,  false, 'BS_LIA_DEPOSITS',       'Matured deposits - unclaimed',          'ಅವಧಿ ಮುಗಿದ ಕ್ಲೇಮ್ ಮಾಡದ ಠೇವಣಿ'),
('2200', '2',    2, 'LIABILITY', 'C', false, false, 'BS_LIA_BORROWINGS',     'Borrowings',                            'ಪಡೆದ ಸಾಲಗಳು'),
('2201', '2200', 3, 'LIABILITY', 'C', false, true,  'BS_LIA_BORROWINGS',     'DCC bank - cash credit',                'ಡಿಸಿಸಿ ಬ್ಯಾಂಕ್ - ನಗದು ಸಾಲ'),
('2202', '2200', 3, 'LIABILITY', 'C', false, true,  'BS_LIA_BORROWINGS',     'DCC bank - term loans',                 'ಡಿಸಿಸಿ ಬ್ಯಾಂಕ್ - ಅವಧಿ ಸಾಲ'),
('2300', '2',    2, 'LIABILITY', 'C', false, false, 'BS_LIA_INT_PAYABLE',    'Interest payable and provisions',       'ಪಾವತಿಸಬೇಕಾದ ಬಡ್ಡಿ ಮತ್ತು ಏರ್ಪಾಡುಗಳು'),
('2301', '2300', 3, 'LIABILITY', 'C', true,  false, 'BS_LIA_INT_PAYABLE',    'Interest payable on fixed deposits',    'ನಿರಖು ಠೇವಣಿ ಮೇಲಿನ ಪಾವತಿಸಬೇಕಾದ ಬಡ್ಡಿ'),
('2302', '2300', 3, 'LIABILITY', 'C', true,  false, 'BS_LIA_INT_PAYABLE',    'Interest payable on recurring deposits','ಆವರ್ತ ಠೇವಣಿ ಮೇಲಿನ ಪಾವತಿಸಬೇಕಾದ ಬಡ್ಡಿ'),
('2303', '2300', 3, 'LIABILITY', 'C', true,  false, 'BS_LIA_INT_PAYABLE',    'Interest payable on pigmy deposits',    'ಪಿಗ್ಮಿ ಠೇವಣಿ ಮೇಲಿನ ಪಾವತಿಸಬೇಕಾದ ಬಡ್ಡಿ'),
('2304', '2300', 3, 'LIABILITY', 'C', false, false, 'BS_LIA_INT_PAYABLE',    'Overdue interest reserve',              'ಸುಸ್ತಿ ಬಡ್ಡಿ ಮೀಸಲು'),
('2305', '2300', 3, 'LIABILITY', 'C', false, true,  'BS_LIA_INT_PAYABLE',    'Provision for expenses',                'ವೆಚ್ಚಗಳಿಗಾಗಿ ಏರ್ಪಾಡು'),
('2400', '2',    2, 'LIABILITY', 'C', false, false, 'BS_LIA_OTHER',          'Other liabilities',                     'ಇತರ ಹೊಣೆಗಾರಿಕೆಗಳು'),
('2401', '2400', 3, 'LIABILITY', 'C', false, false, 'BS_LIA_OTHER',          'TDS payable',                           'ಪಾವತಿಸಬೇಕಾದ ಟಿಡಿಎಸ್'),
('2402', '2400', 3, 'LIABILITY', 'C', false, false, 'BS_LIA_OTHER',          'Dividend payable',                      'ಪಾವತಿಸಬೇಕಾದ ಲಾಭಾಂಶ'),
('2403', '2400', 3, 'LIABILITY', 'C', false, false, 'BS_LIA_OTHER',          'Unclaimed dividend',                    'ಕ್ಲೇಮ್ ಮಾಡದ ಲಾಭಾಂಶ'),
('2404', '2400', 3, 'LIABILITY', 'C', false, true,  'BS_LIA_OTHER',          'Co-operative education fund payable',   'ಪಾವತಿಸಬೇಕಾದ ಸಹಕಾರ ಶಿಕ್ಷಣ ನಿಧಿ'),
('2405', '2400', 3, 'LIABILITY', 'C', true,  false, 'BS_LIA_OTHER',          'Pigmy agent security deposits',         'ಪಿಗ್ಮಿ ಏಜೆಂಟರ ಭದ್ರತಾ ಠೇವಣಿ'),
('2406', '2400', 3, 'LIABILITY', 'C', true,  false, 'BS_LIA_OTHER',          'Gold auction surplus due to borrowers', 'ಸಾಲಗಾರರಿಗೆ ಸಲ್ಲಬೇಕಾದ ಬಂಗಾರ ಹರಾಜು ಹೆಚ್ಚುವರಿ'),
('2407', '2400', 3, 'LIABILITY', 'C', false, true,  'BS_LIA_OTHER',          'Sundry creditors',                      'ವಿವಿಧ ಸಾಲದಾತರು'),
('2408', '2400', 3, 'LIABILITY', 'C', false, true,  'BS_LIA_OTHER',          'Suspense - credit',                     'ತಾತ್ಕಾಲಿಕ ಖಾತೆ - ಜಮಾ'),

-- 3 · Assets
('3',    NULL,   1, 'ASSET',     'D', false, false, NULL,                    'Assets',                                'ಆಸ್ತಿಗಳು'),
('3100', '3',    2, 'ASSET',     'D', false, false, 'BS_AST_CASH_BANK',      'Cash',                                  'ನಗದು'),
('3101', '3100', 3, 'ASSET',     'D', false, true,  'BS_AST_CASH_BANK',      'Cash in hand - main safe',              'ಕೈಯಲ್ಲಿರುವ ನಗದು - ಮುಖ್ಯ ತಿಜೋರಿ'),
('3102', '3100', 3, 'ASSET',     'D', true,  false, 'BS_AST_CASH_BANK',      'Cash with tellers',                     'ಕ್ಯಾಷಿಯರ್ ಬಳಿ ನಗದು'),
('3103', '3100', 3, 'ASSET',     'D', true,  false, 'BS_AST_CASH_BANK',      'Cash with pigmy agents - in transit',   'ಪಿಗ್ಮಿ ಏಜೆಂಟರ ಬಳಿ ನಗದು'),
('3200', '3',    2, 'ASSET',     'D', false, false, 'BS_AST_CASH_BANK',      'Bank balances',                         'ಬ್ಯಾಂಕ್ ಶಿಲ್ಕು'),
('3201', '3200', 3, 'ASSET',     'D', false, true,  'BS_AST_CASH_BANK',      'DCC bank - current account',            'ಡಿಸಿಸಿ ಬ್ಯಾಂಕ್ - ಚಾಲ್ತಿ ಖಾತೆ'),
('3202', '3200', 3, 'ASSET',     'D', false, true,  'BS_AST_CASH_BANK',      'Other banks',                           'ಇತರ ಬ್ಯಾಂಕುಗಳು'),
('3300', '3',    2, 'ASSET',     'D', false, false, 'BS_AST_INVESTMENTS',    'Investments',                           'ಹೂಡಿಕೆಗಳು'),
('3301', '3300', 3, 'ASSET',     'D', false, true,  'BS_AST_INVESTMENTS',    'DCC bank fixed deposits',               'ಡಿಸಿಸಿ ಬ್ಯಾಂಕ್ ನಿರಖು ಠೇವಣಿ'),
('3302', '3300', 3, 'ASSET',     'D', false, true,  'BS_AST_INVESTMENTS',    'Shares in DCC bank and federations',    'ಡಿಸಿಸಿ ಬ್ಯಾಂಕ್ ಮತ್ತು ಮಹಾಮಂಡಳಗಳಲ್ಲಿ ಷೇರು'),
('3303', '3300', 3, 'ASSET',     'D', false, true,  'BS_AST_INVESTMENTS',    'Other investments',                     'ಇತರ ಹೂಡಿಕೆಗಳು'),
('3400', '3',    2, 'ASSET',     'D', false, false, 'BS_AST_LOANS',          'Loans and advances',                    'ಸಾಲ ಮತ್ತು ಮುಂಗಡಗಳು'),
('3401', '3400', 3, 'ASSET',     'D', true,  false, 'BS_AST_LOANS',          'Gold loans',                            'ಬಂಗಾರ ಆಭರಣ ಸಾಲ'),
('3402', '3400', 3, 'ASSET',     'D', true,  false, 'BS_AST_LOANS',          'Surety loans',                          'ಜಾಮೀನು ಸಾಲ'),
('3403', '3400', 3, 'ASSET',     'D', true,  false, 'BS_AST_LOANS',          'Vehicle loans',                         'ವಾಹನ ಸಾಲ'),
('3404', '3400', 3, 'ASSET',     'D', true,  false, 'BS_AST_LOANS',          'Mortgage loans',                        'ಸ್ಥಿರಾಸ್ತಿ ಅಡಮಾನ ಸಾಲ'),
('3405', '3400', 3, 'ASSET',     'D', true,  false, 'BS_AST_LOANS',          'Loans against deposits',                'ಠೇವಣಿ ಆಧಾರಿತ ಸಾಲ'),
('3406', '3400', 3, 'ASSET',     'D', true,  false, 'BS_AST_LOANS',          'Staff loans',                           'ಸಿಬ್ಬಂದಿ ಸಾಲ'),
('3500', '3',    2, 'ASSET',     'D', false, false, 'BS_AST_INT_RECEIVABLE', 'Interest receivable',                   'ಬರಬೇಕಾದ ಬಡ್ಡಿ'),
('3501', '3500', 3, 'ASSET',     'D', true,  false, 'BS_AST_INT_RECEIVABLE', 'Interest receivable on loans',          'ಸಾಲಗಳ ಮೇಲೆ ಬರಬೇಕಾದ ಬಡ್ಡಿ'),
('3502', '3500', 3, 'ASSET',     'D', false, true,  'BS_AST_INT_RECEIVABLE', 'Interest accrued on investments',       'ಹೂಡಿಕೆಗಳ ಮೇಲೆ ಸಂಚಿತ ಬಡ್ಡಿ'),
('3600', '3',    2, 'ASSET',     'D', false, false, 'BS_AST_FIXED',          'Fixed assets',                          'ಸ್ಥಿರ ಆಸ್ತಿಗಳು'),
('3601', '3600', 3, 'ASSET',     'D', false, true,  'BS_AST_FIXED',          'Land and building',                     'ಭೂಮಿ ಮತ್ತು ಕಟ್ಟಡ'),
('3602', '3600', 3, 'ASSET',     'D', false, true,  'BS_AST_FIXED',          'Furniture and fixtures',                'ಪೀಠೋಪಕರಣ'),
('3603', '3600', 3, 'ASSET',     'D', false, true,  'BS_AST_FIXED',          'Safe and strong room',                  'ತಿಜೋರಿ ಮತ್ತು ಭದ್ರತಾ ಕೋಣೆ'),
('3604', '3600', 3, 'ASSET',     'D', false, true,  'BS_AST_FIXED',          'Computers and printers',                'ಕಂಪ್ಯೂಟರ್ ಮತ್ತು ಪ್ರಿಂಟರ್'),
('3605', '3600', 3, 'ASSET',     'D', false, true,  'BS_AST_FIXED',          'Gold testing equipment',                'ಬಂಗಾರ ಪರೀಕ್ಷಾ ಉಪಕರಣ'),
('3606', '3600', 3, 'ASSET',     'D', false, true,  'BS_AST_FIXED',          'Vehicles',                              'ವಾಹನಗಳು'),
('3607', '3600', 3, 'ASSET',     'C', false, true,  'BS_AST_FIXED',          'Accumulated depreciation (contra)',     'ಸಂಚಿತ ಸವಕಳಿ'),
('3700', '3',    2, 'ASSET',     'D', false, false, 'BS_AST_OTHER',          'Other assets',                          'ಇತರ ಆಸ್ತಿಗಳು'),
('3701', '3700', 3, 'ASSET',     'D', false, true,  'BS_AST_OTHER',          'Stationery and passbook stock',         'ಲೇಖನ ಸಾಮಗ್ರಿ ಮತ್ತು ಪಾಸ್‌ಬುಕ್ ದಾಸ್ತಾನು'),
('3702', '3700', 3, 'ASSET',     'D', false, true,  'BS_AST_OTHER',          'Rent and other deposits paid',          'ಬಾಡಿಗೆ ಮತ್ತು ಇತರ ಮುಂಗಡ ಠೇವಣಿ'),
('3703', '3700', 3, 'ASSET',     'D', false, true,  'BS_AST_OTHER',          'Advances and prepaid expenses',         'ಮುಂಗಡಗಳು ಮತ್ತು ಮುಂಗಡ ವೆಚ್ಚಗಳು'),
('3704', '3700', 3, 'ASSET',     'D', false, true,  'BS_AST_OTHER',          'TDS receivable',                        'ಬರಬೇಕಾದ ಟಿಡಿಎಸ್'),
('3705', '3700', 3, 'ASSET',     'D', false, true,  'BS_AST_OTHER',          'Suspense - debit',                      'ತಾತ್ಕಾಲಿಕ ಖಾತೆ - ಖರ್ಚು'),
('3706', '3700', 3, 'ASSET',     'D', false, true,  'BS_AST_OTHER',          'Preliminary (formation) expenses',      'ಪ್ರಾಥಮಿಕ (ಸ್ಥಾಪನಾ) ವೆಚ್ಚಗಳು'),

-- 4 · Income
('4',    NULL,   1, 'INCOME',    'C', false, false, NULL,                    'Income',                                'ಆದಾಯ'),
('4100', '4',    2, 'INCOME',    'C', false, false, 'PL_INC_INTEREST',       'Interest on loans',                     'ಸಾಲಗಳ ಮೇಲಿನ ಬಡ್ಡಿ'),
('4101', '4100', 3, 'INCOME',    'C', false, false, 'PL_INC_INTEREST',       'Interest on gold loans',                'ಬಂಗಾರ ಆಭರಣ ಸಾಲದ ಬಡ್ಡಿ'),
('4102', '4100', 3, 'INCOME',    'C', false, false, 'PL_INC_INTEREST',       'Interest on surety loans',              'ಜಾಮೀನು ಸಾಲದ ಬಡ್ಡಿ'),
('4103', '4100', 3, 'INCOME',    'C', false, false, 'PL_INC_INTEREST',       'Interest on vehicle loans',             'ವಾಹನ ಸಾಲದ ಬಡ್ಡಿ'),
('4104', '4100', 3, 'INCOME',    'C', false, false, 'PL_INC_INTEREST',       'Interest on mortgage loans',            'ಅಡಮಾನ ಸಾಲದ ಬಡ್ಡಿ'),
('4105', '4100', 3, 'INCOME',    'C', false, false, 'PL_INC_INTEREST',       'Interest on loans against deposits',    'ಠೇವಣಿ ಆಧಾರಿತ ಸಾಲದ ಬಡ್ಡಿ'),
('4106', '4100', 3, 'INCOME',    'C', false, false, 'PL_INC_INTEREST',       'Interest on staff loans',               'ಸಿಬ್ಬಂದಿ ಸಾಲದ ಬಡ್ಡಿ'),
('4200', '4',    2, 'INCOME',    'C', false, false, 'PL_INC_INTEREST',       'Penal interest',                        'ದಂಡ ಬಡ್ಡಿ'),
('4201', '4200', 3, 'INCOME',    'C', false, false, 'PL_INC_INTEREST',       'Penal interest on loans',               'ಸಾಲಗಳ ಮೇಲಿನ ದಂಡ ಬಡ್ಡಿ'),
('4300', '4',    2, 'INCOME',    'C', false, false, 'PL_INC_INTEREST',       'Interest on investments',               'ಹೂಡಿಕೆಗಳ ಮೇಲಿನ ಬಡ್ಡಿ'),
('4301', '4300', 3, 'INCOME',    'C', false, true,  'PL_INC_INTEREST',       'Interest on DCC bank fixed deposits',   'ಡಿಸಿಸಿ ಬ್ಯಾಂಕ್ ನಿರಖು ಠೇವಣಿ ಬಡ್ಡಿ'),
('4302', '4300', 3, 'INCOME',    'C', false, true,  'PL_INC_INTEREST',       'Interest on bank savings accounts',     'ಬ್ಯಾಂಕ್ ಉಳಿತಾಯ ಖಾತೆ ಬಡ್ಡಿ'),
('4400', '4',    2, 'INCOME',    'C', false, false, 'PL_INC_OTHER',          'Fees and charges',                      'ಶುಲ್ಕಗಳು'),
('4401', '4400', 3, 'INCOME',    'C', false, false, 'PL_INC_OTHER',          'Admission fee',                         'ಪ್ರವೇಶ ಶುಲ್ಕ'),
('4402', '4400', 3, 'INCOME',    'C', false, false, 'PL_INC_OTHER',          'Loan processing fee',                   'ಸಾಲ ಪ್ರಕ್ರಿಯಾ ಶುಲ್ಕ'),
('4403', '4400', 3, 'INCOME',    'C', false, false, 'PL_INC_OTHER',          'Gold appraisal charges',                'ಬಂಗಾರ ಮೌಲ್ಯಮಾಪನ ಶುಲ್ಕ'),
('4404', '4400', 3, 'INCOME',    'C', false, true,  'PL_INC_OTHER',          'Passbook and form charges',             'ಪಾಸ್‌ಬುಕ್ ಮತ್ತು ಅರ್ಜಿ ಶುಲ್ಕ'),
('4405', '4400', 3, 'INCOME',    'C', false, false, 'PL_INC_OTHER',          'Premature closure charges',             'ಅವಧಿಪೂರ್ವ ಮುಕ್ತಾಯ ಶುಲ್ಕ'),
('4406', '4400', 3, 'INCOME',    'C', false, false, 'PL_INC_OTHER',          'SMS charges',                           'ಎಸ್‌ಎಂಎಸ್ ಶುಲ್ಕ'),
('4500', '4',    2, 'INCOME',    'C', false, false, 'PL_INC_OTHER',          'Other income',                          'ಇತರ ಆದಾಯ'),
('4501', '4500', 3, 'INCOME',    'C', false, true,  'PL_INC_OTHER',          'Dividend on shares held',               'ಹೊಂದಿರುವ ಷೇರುಗಳ ಮೇಲಿನ ಲಾಭಾಂಶ'),
('4502', '4500', 3, 'INCOME',    'C', false, true,  'PL_INC_OTHER',          'Bad debts recovered',                   'ವಸೂಲಾದ ವಜಾ ಸಾಲಗಳು'),
('4503', '4500', 3, 'INCOME',    'C', false, true,  'PL_INC_OTHER',          'Miscellaneous income',                  'ಇತರೆ ಆದಾಯ'),

-- 5 · Expenses
('5',    NULL,   1, 'EXPENSE',   'D', false, false, NULL,                    'Expenses',                              'ವೆಚ್ಚಗಳು'),
('5100', '5',    2, 'EXPENSE',   'D', false, false, 'PL_EXP_INTEREST',       'Interest on deposits',                  'ಠೇವಣಿಗಳ ಮೇಲಿನ ಬಡ್ಡಿ'),
('5101', '5100', 3, 'EXPENSE',   'D', false, false, 'PL_EXP_INTEREST',       'Interest on savings deposits',          'ಉಳಿತಾಯ ಠೇವಣಿ ಬಡ್ಡಿ'),
('5102', '5100', 3, 'EXPENSE',   'D', false, false, 'PL_EXP_INTEREST',       'Interest on fixed deposits',            'ನಿರಖು ಠೇವಣಿ ಬಡ್ಡಿ'),
('5103', '5100', 3, 'EXPENSE',   'D', false, false, 'PL_EXP_INTEREST',       'Interest on recurring deposits',        'ಆವರ್ತ ಠೇವಣಿ ಬಡ್ಡಿ'),
('5104', '5100', 3, 'EXPENSE',   'D', false, false, 'PL_EXP_INTEREST',       'Interest on pigmy deposits',            'ಪಿಗ್ಮಿ ಠೇವಣಿ ಬಡ್ಡಿ'),
('5200', '5',    2, 'EXPENSE',   'D', false, false, 'PL_EXP_INTEREST',       'Interest on borrowings',                'ಪಡೆದ ಸಾಲಗಳ ಮೇಲಿನ ಬಡ್ಡಿ'),
('5201', '5200', 3, 'EXPENSE',   'D', false, true,  'PL_EXP_INTEREST',       'Interest on DCC bank borrowings',       'ಡಿಸಿಸಿ ಬ್ಯಾಂಕ್ ಸಾಲದ ಬಡ್ಡಿ'),
('5300', '5',    2, 'EXPENSE',   'D', false, false, 'PL_EXP_STAFF',          'Staff expenses',                        'ಸಿಬ್ಬಂದಿ ವೆಚ್ಚ'),
('5301', '5300', 3, 'EXPENSE',   'D', false, true,  'PL_EXP_STAFF',          'Salaries',                              'ವೇತನ'),
('5302', '5300', 3, 'EXPENSE',   'D', false, true,  'PL_EXP_STAFF',          'PF and ESI contribution',               'ಪಿಎಫ್ ಮತ್ತು ಇಎಸ್‌ಐ ವಂತಿಗೆ'),
('5303', '5300', 3, 'EXPENSE',   'D', false, false, 'PL_EXP_STAFF',          'Pigmy agent commission',                'ಪಿಗ್ಮಿ ಏಜೆಂಟ್ ಕಮಿಷನ್'),
('5304', '5300', 3, 'EXPENSE',   'D', false, true,  'PL_EXP_STAFF',          'Gold appraiser fees',                   'ಬಂಗಾರ ಮೌಲ್ಯಮಾಪಕರ ಶುಲ್ಕ'),
('5400', '5',    2, 'EXPENSE',   'D', false, false, 'PL_EXP_ADMIN',          'Administrative expenses',               'ಆಡಳಿತ ವೆಚ್ಚ'),
('5401', '5400', 3, 'EXPENSE',   'D', false, true,  'PL_EXP_ADMIN',          'Rent',                                  'ಬಾಡಿಗೆ'),
('5402', '5400', 3, 'EXPENSE',   'D', false, true,  'PL_EXP_ADMIN',          'Electricity',                           'ವಿದ್ಯುತ್'),
('5403', '5400', 3, 'EXPENSE',   'D', false, true,  'PL_EXP_ADMIN',          'Printing and stationery',               'ಮುದ್ರಣ ಮತ್ತು ಲೇಖನ ಸಾಮಗ್ರಿ'),
('5404', '5400', 3, 'EXPENSE',   'D', false, true,  'PL_EXP_ADMIN',          'Telephone and internet',                'ದೂರವಾಣಿ ಮತ್ತು ಇಂಟರ್ನೆಟ್'),
('5405', '5400', 3, 'EXPENSE',   'D', false, true,  'PL_EXP_ADMIN',          'Software and IT',                       'ಸಾಫ್ಟ್‌ವೇರ್ ಮತ್ತು ಐಟಿ'),
('5406', '5400', 3, 'EXPENSE',   'D', false, true,  'PL_EXP_ADMIN',          'Insurance - cash and gold',             'ವಿಮೆ - ನಗದು ಮತ್ತು ಬಂಗಾರ'),
('5407', '5400', 3, 'EXPENSE',   'D', false, true,  'PL_EXP_ADMIN',          'Travel',                                'ಪ್ರಯಾಣ ವೆಚ್ಚ'),
('5408', '5400', 3, 'EXPENSE',   'D', false, true,  'PL_EXP_ADMIN',          'Bank charges',                          'ಬ್ಯಾಂಕ್ ಶುಲ್ಕಗಳು'),
('5409', '5400', 3, 'EXPENSE',   'D', false, true,  'PL_EXP_ADMIN',          'Repairs and maintenance',               'ದುರಸ್ತಿ ಮತ್ತು ನಿರ್ವಹಣೆ'),
('5500', '5',    2, 'EXPENSE',   'D', false, false, 'PL_EXP_GOVERNANCE',     'Board, meeting and audit expenses',     'ಮಂಡಳಿ, ಸಭೆ ಮತ್ತು ಲೆಕ್ಕ ಪರಿಶೋಧನಾ ವೆಚ್ಚ'),
('5501', '5500', 3, 'EXPENSE',   'D', false, true,  'PL_EXP_GOVERNANCE',     'Board meeting expenses',                'ಆಡಳಿತ ಮಂಡಳಿ ಸಭೆ ವೆಚ್ಚ'),
('5502', '5500', 3, 'EXPENSE',   'D', false, true,  'PL_EXP_GOVERNANCE',     'General body meeting expenses',         'ಮಹಾಸಭೆ ವೆಚ್ಚ'),
('5503', '5500', 3, 'EXPENSE',   'D', false, true,  'PL_EXP_GOVERNANCE',     'Election expenses',                     'ಚುನಾವಣಾ ವೆಚ್ಚ'),
('5504', '5500', 3, 'EXPENSE',   'D', false, true,  'PL_EXP_GOVERNANCE',     'Audit fees',                            'ಲೆಕ್ಕ ಪರಿಶೋಧನಾ ಶುಲ್ಕ'),
('5505', '5500', 3, 'EXPENSE',   'D', false, true,  'PL_EXP_GOVERNANCE',     'Legal and recovery expenses',           'ಕಾನೂನು ಮತ್ತು ವಸೂಲಾತಿ ವೆಚ್ಚ'),
('5600', '5',    2, 'EXPENSE',   'D', false, false, 'PL_EXP_PROVISIONS',     'Depreciation, provisions and write-offs','ಸವಕಳಿ, ಏರ್ಪಾಡು ಮತ್ತು ವಜಾ'),
('5601', '5600', 3, 'EXPENSE',   'D', false, true,  'PL_EXP_PROVISIONS',     'Depreciation',                          'ಸವಕಳಿ'),
('5602', '5600', 3, 'EXPENSE',   'D', false, true,  'PL_EXP_PROVISIONS',     'Provision for bad and doubtful debts',  'ಸಂಶಯಾಸ್ಪದ ಸಾಲಗಳಿಗೆ ಏರ್ಪಾಡು'),
('5603', '5600', 3, 'EXPENSE',   'D', false, true,  'PL_EXP_PROVISIONS',     'Bad debts written off',                 'ವಜಾಗೊಳಿಸಿದ ಕೆಟ್ಟ ಸಾಲಗಳು'),
('5604', '5600', 3, 'EXPENSE',   'D', false, true,  'PL_EXP_PROVISIONS',     'Preliminary expenses written off',      'ಪ್ರಾಥಮಿಕ ವೆಚ್ಚಗಳ ವಜಾ')
ON CONFLICT (code) DO NOTHING;

-- ---------------------------------------------------------------------
-- Integrity checks: abort the whole seed if the tree is inconsistent
-- ---------------------------------------------------------------------
DO $$
DECLARE
    bad_count int;
BEGIN
    -- Child must share its parent's account type and sit one level below
    SELECT count(*) INTO bad_count
    FROM gl_account c
    JOIN gl_account p ON p.code = c.parent_code
    WHERE c.account_type <> p.account_type OR c.level <> p.level + 1;
    IF bad_count > 0 THEN
        RAISE EXCEPTION 'Seed error: % accounts with wrong type or level under parent', bad_count;
    END IF;

    -- Every group must have at least one postable ledger
    SELECT count(*) INTO bad_count
    FROM gl_account g
    WHERE g.level = 2
      AND NOT EXISTS (SELECT 1 FROM gl_account l WHERE l.parent_code = g.code);
    IF bad_count > 0 THEN
        RAISE EXCEPTION 'Seed error: % groups without ledgers', bad_count;
    END IF;

    -- Contra accounts must be explicitly known (normal balance against type)
    SELECT count(*) INTO bad_count
    FROM gl_account
    WHERE level = 3
      AND normal_balance <> CASE WHEN account_type IN ('ASSET', 'EXPENSE') THEN 'D' ELSE 'C' END
      AND code NOT IN ('3607');
    IF bad_count > 0 THEN
        RAISE EXCEPTION 'Seed error: % unexpected contra accounts', bad_count;
    END IF;
END $$;

COMMIT;
