-- =====================================================================
-- 025 · Text messages (SMS) to members
-- Messages are made from posted vouchers and from daily reminders, kept in an
-- outbox, and sent through the sangha's SMS company once DLT registration is done.
-- Until then the outbox can run in RECORD mode: written, not sent.
-- =====================================================================
BEGIN;

CREATE TABLE sms_settings (
    id                  smallint     PRIMARY KEY DEFAULT 1 CHECK (id = 1),
    mode                varchar(10)  NOT NULL DEFAULT 'OFF' CHECK (mode IN ('OFF', 'RECORD', 'SEND')),
    active_since        timestamptz,                       -- when messages were last switched on: nothing older is messaged
    entity_id           varchar(30),                       -- DLT principal entity ID
    header              varchar(6),                        -- sender name, e.g. SDGSAI
    office_phone        varchar(15),                       -- printed in messages; whitelisted on DLT
    short_name_en       varchar(60),                       -- the sangha's name at the end of each message
    short_name_kn       varchar(60),
    gateway_url         text,                              -- the SMS company's send address with {placeholders}
    gateway_key         text,                              -- never sent to the browser
    reminder_time       time         NOT NULL DEFAULT '09:30',
    loan_due_days       int          NOT NULL DEFAULT 3  CHECK (loan_due_days BETWEEN 1 AND 15),
    rd_due_days         int          NOT NULL DEFAULT 3  CHECK (rd_due_days BETWEEN 1 AND 15),
    fd_days             int          NOT NULL DEFAULT 7  CHECK (fd_days BETWEEN 1 AND 30),
    overdue_after_days  int          NOT NULL DEFAULT 7  CHECK (overdue_after_days BETWEEN 1 AND 60),
    overdue_every_days  int          NOT NULL DEFAULT 30 CHECK (overdue_every_days BETWEEN 7 AND 90),
    composed_upto       bigint       NOT NULL DEFAULT 0,   -- last voucher already turned into messages
    reminders_on        date,                              -- last day reminders were made
    updated_at          timestamptz  NOT NULL DEFAULT now(),
    updated_by          bigint       REFERENCES app_user (id)
);
INSERT INTO sms_settings (id) VALUES (1);

-- The wording registered on DLT, one row per message and language.
-- {#numeric#} / {#alphanumeric#} are filled in order from var_names; {office} and {sangha}
-- are fixed text taken from the settings (the same on every message, so registered as plain text).
CREATE TABLE sms_template (
    code             varchar(20)  NOT NULL,
    lang             char(2)      NOT NULL CHECK (lang IN ('en', 'kn')),
    body             text         NOT NULL,
    var_names        text[]       NOT NULL,
    dlt_template_id  varchar(30),
    is_active        boolean      NOT NULL DEFAULT true,
    member_can_stop  boolean      NOT NULL,
    sort             smallint     NOT NULL,
    PRIMARY KEY (code, lang)
);

INSERT INTO sms_template (code, lang, sort, member_can_stop, var_names, body) VALUES
('SAVINGS_CREDIT', 'en', 1, true,  '{amount,account,balance}', 'Rs {#numeric#} credited to your savings a/c XX{#numeric#}. Balance Rs {#numeric#}. -{sangha}'),
('SAVINGS_CREDIT', 'kn', 1, true,  '{account,amount,balance}', 'ನಿಮ್ಮ ಉಳಿತಾಯ ಖಾತೆ XX{#numeric#} ಗೆ ರೂ.{#numeric#} ಜಮೆಯಾಗಿದೆ. ಶಿಲ್ಕು ರೂ.{#numeric#}. -{sangha}'),
('SAVINGS_DEBIT',  'en', 2, false, '{amount,account,balance}', 'Rs {#numeric#} withdrawn from your savings a/c XX{#numeric#}. Balance Rs {#numeric#}. Not you? Call {office}. -{sangha}'),
('SAVINGS_DEBIT',  'kn', 2, false, '{account,amount,balance}', 'ಉಳಿತಾಯ ಖಾತೆ XX{#numeric#} ರಿಂದ ರೂ.{#numeric#} ತೆಗೆಯಲಾಗಿದೆ. ಶಿಲ್ಕು ರೂ.{#numeric#}. ನೀವಲ್ಲದಿದ್ದರೆ ಕರೆ ಮಾಡಿ {office}. -{sangha}'),
('PIGMY_COLLECT',  'en', 3, false, '{account,amount,balance}', 'Pigmy a/c XX{#numeric#}: Rs {#numeric#} collected by our agent. Balance Rs {#numeric#}. Wrong amount? Call {office}. -{sangha}'),
('PIGMY_COLLECT',  'kn', 3, false, '{account,amount,balance}', 'ಪಿಗ್ಮಿ ಖಾತೆ XX{#numeric#}: ಏಜೆಂಟರು ರೂ.{#numeric#} ಪಡೆದಿದ್ದಾರೆ. ಶಿಲ್ಕು ರೂ.{#numeric#}. ತಪ್ಪಿದ್ದರೆ ಕರೆ ಮಾಡಿ {office}. -{sangha}'),
('LOAN_PAYMENT',   'en', 4, true,  '{amount,account,balance}', 'Rs {#numeric#} received towards loan a/c XX{#numeric#}. Loan outstanding Rs {#numeric#}. -{sangha}'),
('LOAN_PAYMENT',   'kn', 4, true,  '{account,amount,balance}', 'ಸಾಲ ಖಾತೆ XX{#numeric#} ಗೆ ರೂ.{#numeric#} ಪಾವತಿ ಸ್ವೀಕರಿಸಲಾಗಿದೆ. ಬಾಕಿ ಸಾಲ ರೂ.{#numeric#}. -{sangha}'),
('LOAN_DUE',       'en', 5, true,  '{account,amount,date}',    'Loan a/c XX{#numeric#}: Rs {#numeric#} is due on {#alphanumeric#}. Please pay at the office. -{sangha}'),
('LOAN_DUE',       'kn', 5, true,  '{account,amount,date}',    'ಸಾಲ ಖಾತೆ XX{#numeric#}: ರೂ.{#numeric#} ಕಂತು {#alphanumeric#} ರಂದು ಪಾವತಿಸಬೇಕಿದೆ. ದಯವಿಟ್ಟು ಕಚೇರಿಯಲ್ಲಿ ಪಾವತಿಸಿ. -{sangha}'),
('LOAN_OVERDUE',   'en', 6, true,  '{account,amount}',         'Loan a/c XX{#numeric#}: Rs {#numeric#} is overdue and penal interest applies. Please pay soon or call {office}. -{sangha}'),
('LOAN_OVERDUE',   'kn', 6, true,  '{account,amount}',         'ಸಾಲ ಖಾತೆ XX{#numeric#}: ರೂ.{#numeric#} ಅವಧಿ ಮೀರಿ ಬಾಕಿ ಇದೆ, ದಂಡ ಬಡ್ಡಿ ಬೀಳುತ್ತದೆ. ಬೇಗ ಪಾವತಿಸಿ ಅಥವಾ ಕರೆ ಮಾಡಿ {office}. -{sangha}'),
('LOAN_PAID_OUT',  'en', 7, true,  '{account,amount,date}',    'Loan a/c XX{#numeric#} of Rs {#numeric#} is sanctioned and paid. First instalment due on {#alphanumeric#}. -{sangha}'),
('LOAN_PAID_OUT',  'kn', 7, true,  '{account,amount,date}',    'ಸಾಲ ಖಾತೆ XX{#numeric#}: ರೂ.{#numeric#} ಸಾಲ ಮಂಜೂರಾಗಿ ಪಾವತಿಸಲಾಗಿದೆ. ಮೊದಲ ಕಂತು {#alphanumeric#} ರಂದು. -{sangha}'),
('RD_DUE',         'en', 8, true,  '{account,amount,date}',    'RD a/c XX{#numeric#}: instalment of Rs {#numeric#} is due on {#alphanumeric#}. -{sangha}'),
('RD_DUE',         'kn', 8, true,  '{account,amount,date}',    'ಆವರ್ತ ಠೇವಣಿ ಖಾತೆ XX{#numeric#}: ರೂ.{#numeric#} ಕಂತು {#alphanumeric#} ರಂದು ಪಾವತಿಸಬೇಕಿದೆ. -{sangha}'),
('FD_MATURITY',    'en', 9, true,  '{account,date,amount}',    'FD a/c XX{#numeric#} matures on {#alphanumeric#} for Rs {#numeric#}. Visit the office to renew or collect. -{sangha}'),
('FD_MATURITY',    'kn', 9, true,  '{account,date,amount}',    'ನಿರಖು ಠೇವಣಿ XX{#numeric#} ರ ಅವಧಿ {#alphanumeric#} ರಂದು ಮುಗಿಯುತ್ತದೆ, ಮೊತ್ತ ರೂ.{#numeric#}. ನವೀಕರಿಸಲು ಅಥವಾ ಪಡೆಯಲು ಕಚೇರಿಗೆ ಬನ್ನಿ. -{sangha}'),
('GOLD_RETURNED',  'en', 10, false, '{account}',               'Gold loan a/c XX{#numeric#} is closed and your gold packet is returned. Not received? Call {office}. -{sangha}'),
('GOLD_RETURNED',  'kn', 10, false, '{account}',               'ಚಿನ್ನದ ಸಾಲ ಖಾತೆ XX{#numeric#} ಮುಕ್ತಾಯವಾಗಿದೆ, ನಿಮ್ಮ ಚಿನ್ನದ ಪೊಟ್ಟಣ ಹಿಂದಿರುಗಿಸಲಾಗಿದೆ. ಸಿಗದಿದ್ದರೆ ಕರೆ ಮಾಡಿ {office}. -{sangha}');

-- What each member gets: language, and the messages they asked to stop
ALTER TABLE member ADD COLUMN sms_lang char(2) NOT NULL DEFAULT 'kn' CHECK (sms_lang IN ('kn', 'en'));
ALTER TABLE member ADD COLUMN sms_stopped text[] NOT NULL DEFAULT '{}';

-- The outbox. ref_key makes each message once: a voucher line or a reminder for a day.
CREATE TABLE sms_message (
    id               bigint       GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    branch_id        smallint     REFERENCES branch (id),
    member_id        bigint       REFERENCES member (id),
    mobile           varchar(15),
    code             varchar(20)  NOT NULL,
    lang             char(2)      NOT NULL,
    vars             jsonb        NOT NULL,
    text             text         NOT NULL,
    dlt_template_id  varchar(30),
    status           varchar(10)  NOT NULL CHECK (status IN ('RECORDED', 'QUEUED', 'SENT', 'FAILED', 'SKIPPED')),
    reason           varchar(300),
    voucher_id       bigint       REFERENCES voucher (id),
    ref_key          varchar(120) NOT NULL UNIQUE,
    send_after       timestamptz  NOT NULL DEFAULT now(),
    attempts         int          NOT NULL DEFAULT 0,
    gateway_reply    varchar(300),
    created_at       timestamptz  NOT NULL DEFAULT now(),
    sent_at          timestamptz,
    is_test          boolean      NOT NULL DEFAULT false
);
CREATE INDEX ix_sms_queue  ON sms_message (send_after) WHERE status = 'QUEUED';
CREATE INDEX ix_sms_member ON sms_message (member_id, created_at DESC);
CREATE INDEX ix_sms_created ON sms_message (created_at DESC);

COMMIT;
