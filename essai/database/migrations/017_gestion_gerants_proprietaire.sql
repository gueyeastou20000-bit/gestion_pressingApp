-- La gestion courante du personnel reste au gérant ; un gérant et le propriétaire
-- ne peuvent être administrés que par un propriétaire.

-- Empêche aussi les écritures directes sur utilisateur_role de contourner les
-- fonctions de gestion. Les scripts d'installation sans contexte utilisateur
-- conservent leur fonctionnement.
CREATE OR REPLACE FUNCTION public.utilisateur_role_verifier() RETURNS trigger
LANGUAGE plpgsql AS $$
DECLARE
    v_utilisateur bigint;
    v_role bigint;
    v_agence bigint;
    v_code varchar;
    v_ent_user bigint;
    v_ent_role bigint;
    v_ent_agence bigint;
    v_est_proprietaire boolean;
    v_creation_proprietaire_plateforme boolean := false;
    v_manquantes text;
BEGIN
    IF TG_OP = 'DELETE' THEN
        v_utilisateur := OLD.utilisateur_id;
        v_role := OLD.role_id;
        v_agence := OLD.agence_id;
    ELSE
        v_utilisateur := NEW.utilisateur_id;
        v_role := NEW.role_id;
        v_agence := NEW.agence_id;
    END IF;

    SELECT entreprise_id INTO v_ent_user FROM utilisateur WHERE id = v_utilisateur;
    SELECT entreprise_id, code INTO v_ent_role, v_code FROM role WHERE id = v_role;
    IF v_ent_role IS NOT NULL AND v_ent_role IS DISTINCT FROM v_ent_user THEN
        RAISE EXCEPTION 'Ce rôle appartient à une autre entreprise';
    END IF;
    IF v_code = 'ADMIN_PLATEFORME' THEN
        RAISE EXCEPTION 'Le rôle ADMIN_PLATEFORME ne peut pas être géré depuis une entreprise';
    END IF;
    IF v_code = 'PROPRIETAIRE' AND v_agence IS NOT NULL THEN
        RAISE EXCEPTION 'Le rôle de propriétaire porte sur toute l''entreprise : il ne s''attribue pas à une agence';
    END IF;
    IF v_agence IS NOT NULL THEN
        SELECT entreprise_id INTO v_ent_agence FROM agence WHERE id = v_agence;
        IF v_ent_agence IS DISTINCT FROM v_ent_user THEN
            RAISE EXCEPTION 'Cette agence appartient à une autre entreprise';
        END IF;
    ELSIF v_code NOT IN ('PROPRIETAIRE') THEN
        RAISE EXCEPTION 'Un rôle d''agence doit préciser l''agence (EF-10)';
    END IF;

    IF app_utilisateur() IS NOT NULL THEN
        v_est_proprietaire := auth_est_proprietaire(app_utilisateur());
        v_creation_proprietaire_plateforme := TG_OP = 'INSERT' AND v_code = 'PROPRIETAIRE' AND EXISTS (
            SELECT 1 FROM utilisateur WHERE id = app_utilisateur() AND est_admin_plateforme AND actif);
        IF v_utilisateur = app_utilisateur() THEN
            RAISE EXCEPTION 'Vous ne pouvez pas modifier vos propres rôles.';
        END IF;
        IF NOT v_creation_proprietaire_plateforme THEN
            PERFORM exiger_permission('UTILISATEUR_GERER', v_agence);
        END IF;
        IF NOT v_est_proprietaire AND NOT v_creation_proprietaire_plateforme AND (v_code IN ('PROPRIETAIRE', 'GERANT') OR EXISTS (
            SELECT 1 FROM utilisateur_role ur JOIN role r ON r.id = ur.role_id
             WHERE ur.utilisateur_id = v_utilisateur AND r.code IN ('PROPRIETAIRE', 'GERANT'))) THEN
            RAISE EXCEPTION 'Seul le propriétaire peut gérer le compte d''un gérant ou d''un propriétaire.';
        END IF;
        IF TG_OP <> 'DELETE' AND NOT v_est_proprietaire AND NOT v_creation_proprietaire_plateforme THEN
            SELECT string_agg(p.libelle, ', ' ORDER BY p.libelle) INTO v_manquantes
              FROM role_permission rp JOIN permission p ON p.id = rp.permission_id
             WHERE rp.role_id = v_role
               AND p.code NOT IN (SELECT x.code FROM auth_permissions_agence(app_utilisateur(), v_agence) x);
            IF v_manquantes IS NOT NULL THEN
                RAISE EXCEPTION 'Vous ne pouvez pas accorder des droits que vous n''avez pas vous-même (%).', v_manquantes;
            END IF;
        END IF;
    END IF;
    IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
    RETURN NEW;
END $$;

DROP TRIGGER IF EXISTS trg_utilisateur_role_verifier_delete ON public.utilisateur_role;
CREATE TRIGGER trg_utilisateur_role_verifier_delete
BEFORE DELETE ON public.utilisateur_role
FOR EACH ROW EXECUTE FUNCTION public.utilisateur_role_verifier();

CREATE OR REPLACE FUNCTION public.role_attribuer(p_utilisateur bigint, p_role bigint, p_agence bigint) RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE v_code text; v_manquantes text; v_est_proprietaire boolean := auth_est_proprietaire(app_utilisateur());
BEGIN
    PERFORM exiger_permission('UTILISATEUR_GERER', p_agence);
    SELECT code INTO v_code FROM role WHERE id = p_role AND (entreprise_id IS NULL OR entreprise_id = app_entreprise());
    IF NOT FOUND THEN RAISE EXCEPTION 'Rôle introuvable.'; END IF;
    IF NOT EXISTS (SELECT 1 FROM utilisateur WHERE id = p_utilisateur AND entreprise_id = app_entreprise()) THEN
        RAISE EXCEPTION 'Employé introuvable.';
    END IF;
    IF p_utilisateur = app_utilisateur() THEN RAISE EXCEPTION 'Vous ne pouvez pas modifier vos propres rôles.'; END IF;
    IF (p_agence IS NULL OR v_code IN ('PROPRIETAIRE', 'GERANT')) AND NOT v_est_proprietaire THEN
        RAISE EXCEPTION 'Seul le propriétaire peut gérer les rôles de propriétaire ou de gérant.';
    END IF;
    IF NOT v_est_proprietaire AND EXISTS (
        SELECT 1 FROM utilisateur_role ur JOIN role r ON r.id = ur.role_id
         WHERE ur.utilisateur_id = p_utilisateur AND r.code IN ('PROPRIETAIRE', 'GERANT')) THEN
        RAISE EXCEPTION 'Seul le propriétaire peut gérer le compte d''un gérant ou d''un propriétaire.';
    END IF;

    IF NOT v_est_proprietaire THEN
        SELECT string_agg(p.libelle, ', ' ORDER BY p.libelle) INTO v_manquantes
          FROM role_permission rp JOIN permission p ON p.id = rp.permission_id
         WHERE rp.role_id = p_role
           AND p.code NOT IN (SELECT x.code FROM auth_permissions_agence(app_utilisateur(), p_agence) x);
        IF v_manquantes IS NOT NULL THEN
            RAISE EXCEPTION 'Vous ne pouvez pas accorder des droits que vous n''avez pas vous-même (%).', v_manquantes;
        END IF;
    END IF;

    IF p_agence IS NOT NULL THEN
        INSERT INTO utilisateur_agence (utilisateur_id, agence_id, entreprise_id)
        VALUES (p_utilisateur, p_agence, app_entreprise()) ON CONFLICT DO NOTHING;
    END IF;
    INSERT INTO utilisateur_role (utilisateur_id, role_id, agence_id)
    VALUES (p_utilisateur, p_role, p_agence) ON CONFLICT DO NOTHING;
END $$;

CREATE OR REPLACE FUNCTION public.role_retirer(p_utilisateur bigint, p_role bigint, p_agence bigint) RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE v_code text; v_est_proprietaire boolean := auth_est_proprietaire(app_utilisateur());
BEGIN
    PERFORM exiger_permission('UTILISATEUR_GERER', p_agence);
    IF p_utilisateur = app_utilisateur() THEN RAISE EXCEPTION 'Vous ne pouvez pas modifier vos propres rôles.'; END IF;
    SELECT code INTO v_code FROM role WHERE id = p_role;
    IF NOT FOUND THEN RAISE EXCEPTION 'Rôle introuvable.'; END IF;
    IF NOT v_est_proprietaire AND (v_code IN ('PROPRIETAIRE', 'GERANT') OR EXISTS (
        SELECT 1 FROM utilisateur_role ur JOIN role r ON r.id = ur.role_id
         WHERE ur.utilisateur_id = p_utilisateur AND r.code IN ('PROPRIETAIRE', 'GERANT'))) THEN
        RAISE EXCEPTION 'Seul le propriétaire peut gérer le compte d''un gérant ou d''un propriétaire.';
    END IF;
    IF p_agence IS NULL AND NOT v_est_proprietaire THEN
        RAISE EXCEPTION 'Seul le propriétaire peut retirer un rôle d''entreprise.';
    END IF;
    DELETE FROM utilisateur_role
     WHERE utilisateur_id = p_utilisateur AND role_id = p_role AND agence_id IS NOT DISTINCT FROM p_agence;
    IF p_agence IS NOT NULL AND NOT EXISTS (
        SELECT 1 FROM utilisateur_role WHERE utilisateur_id = p_utilisateur AND agence_id = p_agence) THEN
        DELETE FROM utilisateur_agence WHERE utilisateur_id = p_utilisateur AND agence_id = p_agence;
    END IF;
END $$;

CREATE OR REPLACE FUNCTION public.employe_modifier(p_utilisateur bigint, p_nom text, p_prenom text, p_email text,
        p_telephone text, p_matricule text, p_poste text, p_date_embauche date, p_date_depart date)
RETURNS void LANGUAGE plpgsql AS $$
BEGIN
    IF NOT a_permission('UTILISATEUR_GERER', NULL) AND NOT EXISTS (
        SELECT 1 FROM utilisateur_agence ua WHERE ua.utilisateur_id = p_utilisateur
          AND a_permission('UTILISATEUR_GERER', ua.agence_id)) THEN
        PERFORM exiger_permission('UTILISATEUR_GERER', -1);
    END IF;
    IF NOT auth_est_proprietaire(app_utilisateur()) AND EXISTS (
        SELECT 1 FROM utilisateur_role ur JOIN role r ON r.id = ur.role_id
         WHERE ur.utilisateur_id = p_utilisateur AND r.code IN ('PROPRIETAIRE', 'GERANT')) THEN
        RAISE EXCEPTION 'Seul le propriétaire peut modifier le compte d''un gérant ou d''un propriétaire.';
    END IF;
    IF p_nom IS NULL OR btrim(p_nom) = '' THEN RAISE EXCEPTION 'Le nom est obligatoire.'; END IF;
    UPDATE utilisateur SET nom = btrim(p_nom), prenom = NULLIF(btrim(p_prenom), ''),
           email = NULLIF(btrim(p_email), ''), telephone = NULLIF(btrim(p_telephone), '')
     WHERE id = p_utilisateur AND entreprise_id = app_entreprise();
    IF NOT FOUND THEN RAISE EXCEPTION 'Employé introuvable.'; END IF;
    INSERT INTO profil_employe (utilisateur_id, entreprise_id, matricule, poste, date_embauche, date_depart)
    VALUES (p_utilisateur, app_entreprise(), NULLIF(btrim(p_matricule), ''), NULLIF(btrim(p_poste), ''), p_date_embauche, p_date_depart)
    ON CONFLICT (utilisateur_id) DO UPDATE SET matricule = EXCLUDED.matricule, poste = EXCLUDED.poste,
        date_embauche = EXCLUDED.date_embauche, date_depart = EXCLUDED.date_depart;
END $$;

CREATE OR REPLACE FUNCTION public.employe_activer(p_utilisateur bigint, p_actif boolean) RETURNS void
LANGUAGE plpgsql AS $$
BEGIN
    IF p_utilisateur = app_utilisateur() THEN RAISE EXCEPTION 'Vous ne pouvez pas désactiver votre propre compte.'; END IF;
    IF NOT a_permission('UTILISATEUR_GERER', NULL) AND NOT EXISTS (
        SELECT 1 FROM utilisateur_agence ua WHERE ua.utilisateur_id = p_utilisateur
          AND a_permission('UTILISATEUR_GERER', ua.agence_id)) THEN
        PERFORM exiger_permission('UTILISATEUR_GERER', -1);
    END IF;
    IF NOT auth_est_proprietaire(app_utilisateur()) AND EXISTS (
        SELECT 1 FROM utilisateur_role ur JOIN role r ON r.id = ur.role_id
         WHERE ur.utilisateur_id = p_utilisateur AND r.code IN ('PROPRIETAIRE', 'GERANT')) THEN
        RAISE EXCEPTION 'Seul le propriétaire peut désactiver ou réactiver un gérant ou un propriétaire.';
    END IF;
    IF NOT p_actif AND EXISTS (SELECT 1 FROM session_caisse WHERE utilisateur_id = p_utilisateur AND statut = 'OUVERTE') THEN
        RAISE EXCEPTION 'Cet employé a une session de caisse ouverte : clôturez-la d''abord.';
    END IF;
    UPDATE utilisateur SET actif = p_actif WHERE id = p_utilisateur AND entreprise_id = app_entreprise();
    IF NOT FOUND THEN RAISE EXCEPTION 'Employé introuvable.'; END IF;
END $$;

CREATE OR REPLACE FUNCTION public.employe_reinitialiser_mot_de_passe(p_utilisateur bigint, p_hash_provisoire text) RETURNS void
LANGUAGE plpgsql SECURITY DEFINER SET search_path TO 'public', 'pg_temp' AS $$
BEGIN
    IF app_entreprise() IS NULL OR NOT EXISTS (
        SELECT 1 FROM utilisateur WHERE id = p_utilisateur AND entreprise_id = app_entreprise()) THEN
        RAISE EXCEPTION 'Employé introuvable.';
    END IF;
    IF NOT a_permission('UTILISATEUR_GERER', NULL) AND NOT EXISTS (
        SELECT 1 FROM utilisateur_agence ua WHERE ua.utilisateur_id = p_utilisateur
          AND a_permission('UTILISATEUR_GERER', ua.agence_id)) THEN
        PERFORM exiger_permission('UTILISATEUR_GERER', -1);
    END IF;
    IF p_utilisateur = app_utilisateur() THEN RAISE EXCEPTION 'Pour votre propre compte, utilisez « Changer mon mot de passe ». '; END IF;
    IF NOT auth_est_proprietaire(app_utilisateur()) AND EXISTS (
        SELECT 1 FROM utilisateur_role ur JOIN role r ON r.id = ur.role_id
         WHERE ur.utilisateur_id = p_utilisateur AND r.code IN ('PROPRIETAIRE', 'GERANT')) THEN
        RAISE EXCEPTION 'Seul le propriétaire peut réinitialiser le mot de passe d''un gérant ou d''un propriétaire.';
    END IF;
    PERFORM auth_reinitialiser_mot_de_passe(p_utilisateur, p_hash_provisoire);
END $$;

CREATE FUNCTION public.roles_attribuables(p_agence bigint)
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

CREATE FUNCTION public.employe_roles_lister(p_utilisateur bigint, p_agence bigint)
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

GRANT EXECUTE ON FUNCTION public.roles_attribuables(bigint), public.employe_roles_lister(bigint, bigint) TO pressing_app;

INSERT INTO public.schema_version(version, nom) VALUES (17, 'Gestion des gérants réservée au propriétaire');
