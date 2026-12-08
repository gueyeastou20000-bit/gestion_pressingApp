-- =====================================================================
-- Pressing Manager : rôles PostgreSQL utilisés par l'application.
-- Une seule fois par PC (les rôles sont communs à tout le serveur PostgreSQL).
-- Connecté en tant que postgres, dans n'importe quelle base.
-- Mots de passe de DÉVELOPPEMENT uniquement : sur le serveur réel, changez-les
-- (installer_sauvegarde.ps1 génère celui de pressing_sauvegarde).
--
--   pressing_app        : l'application WPF, soumise au cloisonnement des entreprises
--   pressing_service    : service d'arrière-plan (e-mails, rappels), toutes entreprises
--   pressing_sauvegarde : sauvegardes, lecture seule de toute la base
-- =====================================================================

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pressing_app') THEN
        CREATE ROLE pressing_app LOGIN PASSWORD 'pressing_app_dev';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pressing_service') THEN
        CREATE ROLE pressing_service LOGIN PASSWORD 'pressing_service_dev';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pressing_sauvegarde') THEN
        CREATE ROLE pressing_sauvegarde LOGIN PASSWORD 'pressing_sauvegarde_dev';
    END IF;
END $$;
