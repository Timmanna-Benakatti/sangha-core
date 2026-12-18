-- Search-as-you-type for members: name fragments stay fast as membership grows, and the
-- last four digits of Aadhaar, the mobile number and the father's or spouse's name can be searched.
DO $$
BEGIN
    CREATE EXTENSION IF NOT EXISTS pg_trgm;
EXCEPTION WHEN insufficient_privilege OR undefined_file THEN
    RAISE NOTICE 'pg_trgm not available; member search falls back to plain scans';
END $$;

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_extension WHERE extname = 'pg_trgm') THEN
        CREATE INDEX IF NOT EXISTS ix_member_name_en_trgm ON member USING gin (name_en gin_trgm_ops);
        CREATE INDEX IF NOT EXISTS ix_member_name_kn_trgm ON member USING gin (name_kn gin_trgm_ops);
        CREATE INDEX IF NOT EXISTS ix_member_father_trgm  ON member USING gin (father_or_spouse gin_trgm_ops);
    END IF;
END $$;

CREATE INDEX IF NOT EXISTS ix_member_aadhaar_last4 ON member (aadhaar_last4) WHERE aadhaar_last4 IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_member_phone ON member (phone) WHERE phone IS NOT NULL;
