-- Demo catalog: one pilot sangha
INSERT INTO sangha (code, name_en, name_kn, registered_act, database_name, schema_version)
VALUES ('sadguru-sai', 'Shri Sadguru Sai Pattina Sahakari Sangha Niyamita, Kaladagi',
        'ಶ್ರೀ ಸದ್ಗುರು ಸಾಯಿ ಪತ್ತಿನ ಸಹಕಾರಿ ಸಂಘ ನಿಯಮಿತ, ಕಲಾದಗಿ', 'KCS_1959', 'sangha_sadguru_sai', 4)
ON CONFLICT (code) DO NOTHING;
