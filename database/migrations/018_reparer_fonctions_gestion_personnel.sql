-- Répare les deux fonctions utilisées par l'écran Personnel lorsque la 017
-- a été enregistrée sans que leurs définitions soient présentes dans public.
CREATE OR REPLACE FUNCTION public.roles_attribuables(p_agence bigint)
RETURNS TABLE(role_id bigint, code varchar, libelle varchar)
LANGUAGE plpgsql STABLE AS $$
DECLARE v_est_proprietaire boolean := auth_est_proprietaire(app_utilisateur());
BEGIN
    PERFORM exiger_permission('UTILISATEUR_GERER', p_agence);
    IF p_agence IS NULL AND NOT v_est_proprietaire THEN
        RAISE EXCEPTION 'Choisissez une agence pour gérer le personnel.';
    END IF;
    RETURN QUERY
    SELECT r.id, r.code, r.libelle FROM role r
     WHERE r.code <> 'ADMIN_PLATEFORME'
       AND (r.entreprise_id IS NULL OR r.entreprise_id = app_entreprise())
       AND (v_est_proprietaire OR (r.code NOT IN ('PROPRIETAIRE', 'GERANT') AND NOT EXISTS (
            SELECT 1 FROM role_permission rp JOIN permission p ON p.id = rp.permission_id
             WHERE rp.role_id = r.id
               AND p.code NOT IN (SELECT x.code FROM auth_permissions_agence(app_utilisateur(), p_agence) x))))
     ORDER BY r.libelle;
END $$;

CREATE OR REPLACE FUNCTION public.employe_roles_lister(p_utilisateur bigint, p_agence bigint)
RETURNS TABLE(role_id bigint, code varchar, libelle varchar, agence_id bigint, agence_code varchar)
LANGUAGE plpgsql STABLE AS $$
BEGIN
    PERFORM exiger_permission('UTILISATEUR_GERER', p_agence);
    IF NOT EXISTS (SELECT 1 FROM utilisateur WHERE id = p_utilisateur AND entreprise_id = app_entreprise()) THEN
        RAISE EXCEPTION 'Employé introuvable.';
    END IF;
    IF p_agence IS NOT NULL AND NOT EXISTS (
        SELECT 1 FROM utilisateur_agence ua WHERE ua.utilisateur_id = p_utilisateur AND ua.agence_id = p_agence) THEN
        RAISE EXCEPTION 'Cet employé n''est pas affecté à cette agence.';
    END IF;
    RETURN QUERY
    SELECT r.id, r.code, r.libelle, ur.agence_id, a.code
      FROM utilisateur_role ur JOIN role r ON r.id = ur.role_id LEFT JOIN agence a ON a.id = ur.agence_id
     WHERE ur.utilisateur_id = p_utilisateur
       AND (p_agence IS NULL OR ur.agence_id = p_agence OR ur.agence_id IS NULL)
     ORDER BY r.libelle;
END $$;

GRANT EXECUTE ON FUNCTION public.roles_attribuables(bigint),
    public.employe_roles_lister(bigint, bigint) TO pressing_app;

DO $$
BEGIN
    IF to_regprocedure('public.roles_attribuables(bigint)') IS NULL
       OR to_regprocedure('public.employe_roles_lister(bigint,bigint)') IS NULL THEN
        RAISE EXCEPTION 'Les fonctions de gestion du personnel ne sont pas installées correctement.';
    END IF;
END $$;

INSERT INTO public.schema_version(version, nom)
VALUES (18, 'Réparation des fonctions de gestion du personnel');
