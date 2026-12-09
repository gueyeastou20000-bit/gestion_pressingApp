-- Mise à jour non destructive du schéma de démonstration jusqu'à la version 025.
-- Ne supprime aucune table ni donnée et n'insère aucune clé de licence.
-- À exécuter avec psql depuis la racine du dépôt, sur la base cible :
--   psql -h localhost -p 5432 -U postgres -d pressing -W -v ON_ERROR_STOP=1 -f database/demo/mettre_a_jour_schema_demo.sql
-- Les commandes \ir / \if sont des méta-commandes psql : ce fichier ne s'exécute pas dans pgAdmin.
-- Prérequis : schéma initial et migrations jusqu'à la version 020.

\set ON_ERROR_STOP on

SELECT to_regclass('public.schema_version') IS NOT NULL AS schema_version_existe \gset
\if :schema_version_existe
\else
  \echo 'Base non initialisée : exécutez d’abord database/installer_base.ps1 (base neuve) ou restaurez le schéma initial.'
  \quit 3
\endif

SELECT COALESCE(MAX(version), 0) >= 20 AS base_compatible FROM public.schema_version \gset
\if :base_compatible
\else
  \echo 'Base antérieure à la version 020 : mettez-la d’abord à niveau avec database/installer_base.ps1 -MigrationsSeulement.'
  \quit 3
\endif

BEGIN;

SELECT NOT EXISTS (SELECT 1 FROM public.schema_version WHERE version = 21) AS appliquer_021 \gset
\if :appliquer_021
  \echo 'Application de la migration 021...'
  \ir ../migrations/021_ia_rag_et_licences.sql
\endif

SELECT NOT EXISTS (SELECT 1 FROM public.schema_version WHERE version = 22) AS appliquer_022 \gset
\if :appliquer_022
  \echo 'Application de la migration 022...'
  \ir ../migrations/022_fix_ia_consommer_message.sql
\endif

SELECT NOT EXISTS (SELECT 1 FROM public.schema_version WHERE version = 23) AS appliquer_023 \gset
\if :appliquer_023
  \echo 'Application de la migration 023...'
  \ir ../migrations/023_fix_ia_consommer_message_definitif.sql
\endif

SELECT NOT EXISTS (SELECT 1 FROM public.schema_version WHERE version = 24) AS appliquer_024 \gset
\if :appliquer_024
  \echo 'Application de la migration 024...'
  \ir ../migrations/024_activation_cles_abonnement.sql
\endif

SELECT NOT EXISTS (SELECT 1 FROM public.schema_version WHERE version = 25) AS appliquer_025 \gset
\if :appliquer_025
  \echo 'Application de la migration 025...'
  \ir ../migrations/025_sessions_connectees.sql
\endif

DO $$
BEGIN
    IF COALESCE((SELECT MAX(version) FROM public.schema_version), 0) < 25 THEN
        RAISE EXCEPTION 'La mise à jour du schéma n''a pas atteint la version 025.';
    END IF;
END $$;

COMMIT;
\echo 'Mise à jour terminée. Schéma au minimum en version 025; aucune donnée métier ni clé de licence n’a été exportée ou insérée.'
