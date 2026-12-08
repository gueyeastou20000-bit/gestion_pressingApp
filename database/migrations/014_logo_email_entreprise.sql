-- Logo facultatif incorporé dans l'en-tête des e-mails (CID inline).
ALTER TABLE public.configuration_smtp
    ADD COLUMN logo_email_mime varchar(50),
    ADD COLUMN logo_email_contenu bytea,
    ADD CONSTRAINT configuration_smtp_logo_pair CHECK (
        (logo_email_mime IS NULL AND logo_email_contenu IS NULL)
        OR (logo_email_mime IN ('image/png', 'image/jpeg')
            AND logo_email_contenu IS NOT NULL
            AND octet_length(logo_email_contenu) BETWEEN 1 AND 512000)
    );

INSERT INTO public.schema_version (version, nom)
VALUES (14, 'logo inline des e-mails');
