-- =====================================================================
-- Pressing Manager : données de référence communes à toutes les branches.
-- À exécuter après 01_schema.sql, connecté en tant que postgres.
--
-- Le catalogue des permissions et les 7 rôles système sont créés par la
-- migration 002 (d'après le CDC §4.2.2 et §4.2.3), pas ici.
-- Reste à ajouter quand la base d'origine sera disponible : les variables des
-- modèles d'e-mails (modele_email_variable), voir database/LISEZ_MOI.md.
-- Ce fichier ne doit contenir AUCUNE donnée personnelle ni aucun secret.
-- =====================================================================

BEGIN;

INSERT INTO devise (code, nom, symbole, decimales) VALUES
    ('XAF', 'Franc CFA (CEMAC)', 'FCFA', 0),
    ('XOF', 'Franc CFA (UEMOA)', 'FCFA', 0),
    ('EUR', 'Euro',              '€',    2),
    ('USD', 'Dollar américain',  '$',    2)
ON CONFLICT (code) DO NOTHING;

COMMIT;
