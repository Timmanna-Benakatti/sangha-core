-- Managing staff from the screen: first-login password change, last sign-in, disabling with a reason.
BEGIN;

ALTER TABLE app_user
    ADD COLUMN must_change_password boolean     NOT NULL DEFAULT false,
    ADD COLUMN last_login_at        timestamptz,
    ADD COLUMN password_changed_at  timestamptz,
    ADD COLUMN status_reason        text,
    ADD COLUMN updated_at           timestamptz;

-- Managers add and look after the staff of their branch (admins can do this everywhere through '*')
UPDATE app_role SET permissions = array_append(permissions, 'user.manage')
 WHERE code = 'MANAGER' AND NOT 'user.manage' = ANY (permissions);

COMMIT;
