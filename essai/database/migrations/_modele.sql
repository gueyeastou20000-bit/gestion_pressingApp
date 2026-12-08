-- =====================================================================
-- Migration NNN : <ce que fait cette migration, en une phrase>
-- Auteur : <prénom>         Branche : feature/<nom>
-- Références CDC : <EF-xx, RG-xx>
--
-- Copier ce fichier en NNN_description.sql (NNN réservé dans le groupe).
-- Pas de BEGIN / COMMIT : le script d'installation exécute le fichier
-- dans une seule transaction.
-- =====================================================================

-- 1. Les changements
-- ALTER TABLE client ADD COLUMN telephone_secondaire varchar(30);

-- CREATE TABLE public.exemple (
--     id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
--     entreprise_id bigint NOT NULL REFERENCES entreprise(id),
--     cree_le timestamptz NOT NULL DEFAULT now()
-- );
-- GRANT SELECT, INSERT, UPDATE, DELETE ON public.exemple TO pressing_app;
-- GRANT SELECT, USAGE ON SEQUENCE public.exemple_id_seq TO pressing_app;

-- 2. L'enregistrement de la migration (obligatoire, même numéro que le fichier)
INSERT INTO schema_version (version, nom) VALUES (NNN, '<description courte>');
