-- =====================================================================
-- Migration 002 : permissions, rôles système, agences et employés
-- Auteur : Membre 2         Branche : feature/base-commune
-- Références CDC : §4.2.1 à §4.2.4 (EF-10 à EF-13), RG-02 à RG-04, EF-01 à EF-06
--
-- Contenu :
--   1. le catalogue des permissions (§4.2.2) et les 7 rôles système (§4.2.3) ;
--   2. un rôle peut être attribué pour une agence précise (EF-10) ;
--   3. les fonctions de gestion, qui contrôlent elles-mêmes les droits de l'utilisateur
--      connecté : un écran ne peut donc pas les contourner (EF-11 notamment) ;
--   4. les fonctions de la plateforme (création d'entreprise, licences) : RG-02.
-- =====================================================================

-- ---------------------------------------------------------------------
-- 1. Catalogue des permissions (défini par l'éditeur, non modifiable par les entreprises)
-- ---------------------------------------------------------------------
INSERT INTO permission (code, module, libelle) VALUES
    ('PLATEFORME_ENTREPRISES_GERER',  'Plateforme', 'Créer, suspendre et réactiver les entreprises'),
    ('PLATEFORME_LICENCES_GERER',     'Plateforme', 'Gérer les licences'),
    ('PLATEFORME_SUPERVISER',         'Plateforme', 'Superviser les installations'),
    ('ENTREPRISE_PARAMETRER',         'Entreprise', 'Paramétrer l''entreprise'),
    ('AGENCE_GERER',                  'Entreprise', 'Créer, modifier et désactiver les agences'),
    ('UTILISATEUR_GERER',             'Entreprise', 'Gérer les utilisateurs'),
    ('ROLE_GERER',                    'Entreprise', 'Gérer les rôles de l''entreprise'),
    ('AUDIT_CONSULTER',               'Entreprise', 'Consulter le journal d''audit'),
    ('CLIENT_CONSULTER',              'Clients',    'Consulter les clients'),
    ('CLIENT_CREER',                  'Clients',    'Créer un client'),
    ('CLIENT_MODIFIER',               'Clients',    'Modifier un client'),
    ('CLIENT_FUSIONNER',              'Clients',    'Fusionner des fiches clients'),
    ('CATALOGUE_CONSULTER',           'Catalogue',  'Consulter le catalogue'),
    ('CATALOGUE_GERER',               'Catalogue',  'Gérer articles et prestations'),
    ('TARIF_GERER',                   'Catalogue',  'Gérer les tarifs'),
    ('COMMANDE_CONSULTER',            'Commandes',  'Consulter les commandes'),
    ('COMMANDE_CREER',                'Commandes',  'Créer une commande'),
    ('COMMANDE_MODIFIER',             'Commandes',  'Modifier une commande en attente'),
    ('COMMANDE_ANNULER',              'Commandes',  'Annuler une commande'),
    ('COMMANDE_ANNULER_EN_TRAITEMENT','Commandes',  'Annuler une commande en traitement'),
    ('COMMANDE_REMETTRE',             'Commandes',  'Remettre une commande au client'),
    ('COMMANDE_REMETTRE_AVEC_SOLDE',  'Commandes',  'Remettre une commande non soldée'),
    ('REMISE_EXCEPTIONNELLE',         'Commandes',  'Accorder une remise exceptionnelle'),
    ('PRODUCTION_CONSULTER',          'Production', 'Consulter le suivi de production'),
    ('PRODUCTION_METTRE_A_JOUR',      'Production', 'Enregistrer les étapes de production'),
    ('PAIEMENT_ENREGISTRER',          'Paiements',  'Enregistrer un paiement'),
    ('PAIEMENT_ANNULER',              'Paiements',  'Annuler un paiement'),
    ('REMBOURSEMENT_EFFECTUER',       'Paiements',  'Effectuer un remboursement'),
    ('REMBOURSEMENT_AUTORISER',       'Paiements',  'Autoriser un remboursement'),
    ('CAISSE_OUVRIR_FERMER',          'Caisse',     'Ouvrir et fermer la caisse'),
    ('CAISSE_MOUVEMENT',              'Caisse',     'Enregistrer un mouvement de caisse'),
    ('DEPENSE_ENREGISTRER',           'Caisse',     'Enregistrer une dépense'),
    ('CAISSE_RAPPORT',                'Caisse',     'Consulter le rapport de caisse'),
    ('LIVRAISON_DEMANDER',            'Livraisons', 'Demander une livraison'),
    ('LIVRAISON_AFFECTER',            'Livraisons', 'Affecter une livraison à un livreur'),
    ('LIVRAISON_EXECUTER',            'Livraisons', 'Effectuer et confirmer une livraison'),
    ('LIVRAISON_TARIF_EXCEPTIONNEL',  'Livraisons', 'Appliquer un tarif de livraison exceptionnel'),
    ('ZONE_LIVRAISON_GERER',          'Livraisons', 'Gérer les zones et tarifs de livraison'),
    ('FIDELITE_CONSULTER',            'Fidélité',   'Consulter la fidélité'),
    ('FIDELITE_PARAMETRER',           'Fidélité',   'Paramétrer le programme de fidélité'),
    ('FIDELITE_AJUSTER',              'Fidélité',   'Ajuster manuellement un compteur'),
    ('RECU_IMPRIMER',                 'Reçus',      'Imprimer un reçu'),
    ('RECU_REIMPRIMER',               'Reçus',      'Réimprimer un reçu (duplicata)'),
    ('RAPPORT_AGENCE',                'Rapports',   'Rapports de ses agences'),
    ('RAPPORT_CONSOLIDE',             'Rapports',   'Rapports consolidés de l''entreprise'),
    ('RAPPORT_EXPORTER',              'Rapports',   'Exporter les rapports (PDF, Excel)'),
    ('EMAIL_PARAMETRER',              'E-mails',    'Paramétrer le SMTP et les modèles'),
    ('EMAIL_JOURNAL_CONSULTER',       'E-mails',    'Consulter le journal des e-mails'),
    ('SAUVEGARDE_GERER',              'Sauvegardes','Lancer et consulter les sauvegardes')
ON CONFLICT (code) DO NOTHING;

-- ---------------------------------------------------------------------
-- 2. Rôles système (entreprise_id nul : communs à toutes les entreprises, non modifiables)
-- ---------------------------------------------------------------------
INSERT INTO role (entreprise_id, code, libelle, description, est_systeme) VALUES
    (NULL, 'ADMIN_PLATEFORME', 'Administrateur plateforme', 'Personnel de l''éditeur : entreprises et licences, sans accès aux données métier', true),
    (NULL, 'PROPRIETAIRE',     'Administrateur d''entreprise', 'Propriétaire : toutes les agences de son entreprise', true),
    (NULL, 'GERANT',           'Gérant d''agence',  'Supervise les opérations, la caisse et les livraisons de son agence', true),
    (NULL, 'RECEPTIONNISTE',   'Réceptionniste',    'Accueil des clients, création des commandes, reçus', true),
    (NULL, 'AGENT_PRODUCTION', 'Agent de production','Fait avancer les commandes dans les étapes', true),
    (NULL, 'CAISSIER',         'Caissier',          'Paiements, remboursements et caisse', true),
    (NULL, 'LIVREUR',          'Livreur',           'Effectue et confirme les livraisons', true)
ON CONFLICT DO NOTHING;

-- Matrice du §4.2.3
INSERT INTO role_permission (role_id, permission_id)
SELECT r.id, p.id
  FROM (VALUES
    ('ADMIN_PLATEFORME', ARRAY['PLATEFORME_ENTREPRISES_GERER','PLATEFORME_LICENCES_GERER','PLATEFORME_SUPERVISER']),
    ('GERANT', ARRAY['UTILISATEUR_GERER','CLIENT_CONSULTER','CLIENT_CREER','CLIENT_MODIFIER','CATALOGUE_CONSULTER',
        'COMMANDE_CONSULTER','COMMANDE_CREER','COMMANDE_MODIFIER','COMMANDE_ANNULER','COMMANDE_ANNULER_EN_TRAITEMENT',
        'COMMANDE_REMETTRE','COMMANDE_REMETTRE_AVEC_SOLDE','REMISE_EXCEPTIONNELLE','PRODUCTION_CONSULTER',
        'PRODUCTION_METTRE_A_JOUR','PAIEMENT_ENREGISTRER','PAIEMENT_ANNULER','REMBOURSEMENT_EFFECTUER',
        'REMBOURSEMENT_AUTORISER','CAISSE_OUVRIR_FERMER','CAISSE_MOUVEMENT','DEPENSE_ENREGISTRER','CAISSE_RAPPORT',
        'LIVRAISON_DEMANDER','LIVRAISON_AFFECTER','LIVRAISON_TARIF_EXCEPTIONNEL','FIDELITE_CONSULTER',
        'RECU_IMPRIMER','RECU_REIMPRIMER','RAPPORT_AGENCE','RAPPORT_EXPORTER','EMAIL_JOURNAL_CONSULTER']),
    ('RECEPTIONNISTE', ARRAY['CLIENT_CONSULTER','CLIENT_CREER','CLIENT_MODIFIER','CATALOGUE_CONSULTER',
        'COMMANDE_CONSULTER','COMMANDE_CREER','COMMANDE_MODIFIER','COMMANDE_REMETTRE','PRODUCTION_CONSULTER',
        'LIVRAISON_DEMANDER','FIDELITE_CONSULTER','RECU_IMPRIMER']),
    ('AGENT_PRODUCTION', ARRAY['CATALOGUE_CONSULTER','COMMANDE_CONSULTER','PRODUCTION_CONSULTER','PRODUCTION_METTRE_A_JOUR']),
    ('CAISSIER', ARRAY['CLIENT_CONSULTER','COMMANDE_CONSULTER','PAIEMENT_ENREGISTRER','REMBOURSEMENT_EFFECTUER',
        'CAISSE_OUVRIR_FERMER','CAISSE_MOUVEMENT','DEPENSE_ENREGISTRER','CAISSE_RAPPORT','FIDELITE_CONSULTER','RECU_IMPRIMER']),
    ('LIVREUR', ARRAY['CLIENT_CONSULTER','COMMANDE_CONSULTER','LIVRAISON_EXECUTER'])
  ) AS m(role_code, codes)
  JOIN role r ON r.code = m.role_code AND r.entreprise_id IS NULL AND r.est_systeme
  JOIN permission p ON p.code = ANY (m.codes)
ON CONFLICT DO NOTHING;

-- Le propriétaire a toutes les permissions sauf celles de la plateforme et l'exécution des livraisons.
INSERT INTO role_permission (role_id, permission_id)
SELECT r.id, p.id
  FROM role r CROSS JOIN permission p
 WHERE r.code = 'PROPRIETAIRE' AND r.entreprise_id IS NULL AND r.est_systeme
   AND p.module <> 'Plateforme' AND p.code <> 'LIVRAISON_EXECUTER'
ON CONFLICT DO NOTHING;

-- ---------------------------------------------------------------------
-- 3. Un rôle peut être attribué pour une agence précise (EF-10)
--    agence_id nul = rôle d'entreprise (propriétaire), valable partout.
-- ---------------------------------------------------------------------
ALTER TABLE utilisateur_role ADD COLUMN agence_id bigint REFERENCES agence(id);
ALTER TABLE utilisateur_role DROP CONSTRAINT utilisateur_role_pkey;
CREATE UNIQUE INDEX ux_utilisateur_role_agence
    ON utilisateur_role (utilisateur_id, role_id, COALESCE(agence_id, 0));
CREATE INDEX ix_utilisateur_role_agence ON utilisateur_role (agence_id);

CREATE OR REPLACE FUNCTION public.utilisateur_role_verifier() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
DECLARE
    v_ent_user bigint; v_plateforme boolean; v_ent_role bigint; v_code varchar; v_ent_agence bigint;
BEGIN
    SELECT entreprise_id, est_admin_plateforme INTO v_ent_user, v_plateforme FROM utilisateur WHERE id = NEW.utilisateur_id;
    SELECT entreprise_id, code INTO v_ent_role, v_code FROM role WHERE id = NEW.role_id;

    IF v_ent_role IS NOT NULL AND v_ent_role IS DISTINCT FROM v_ent_user THEN
        RAISE EXCEPTION 'Ce rôle appartient à une autre entreprise';
    END IF;
    IF upper(v_code) = 'ADMIN_PLATEFORME' AND NOT v_plateforme THEN
        RAISE EXCEPTION 'Le rôle ADMIN_PLATEFORME est réservé aux administrateurs de la plateforme';
    END IF;
    IF upper(v_code) = 'PROPRIETAIRE' AND NEW.agence_id IS NOT NULL THEN
        RAISE EXCEPTION 'Le rôle de propriétaire porte sur toute l''entreprise : il ne s''attribue pas à une agence';
    END IF;
    IF NEW.agence_id IS NOT NULL THEN
        SELECT entreprise_id INTO v_ent_agence FROM agence WHERE id = NEW.agence_id;
        IF v_ent_agence IS DISTINCT FROM v_ent_user THEN
            RAISE EXCEPTION 'Cette agence appartient à une autre entreprise';
        END IF;
    ELSIF upper(v_code) NOT IN ('PROPRIETAIRE', 'ADMIN_PLATEFORME') THEN
        RAISE EXCEPTION 'Un rôle d''agence doit préciser l''agence (EF-10)';
    END IF;
    RETURN NEW;
END $$;

-- Les droits dans une agence = union des rôles d'entreprise et des rôles de cette agence (§3.2)
CREATE OR REPLACE FUNCTION public.auth_permissions_agence(p_utilisateur bigint, p_agence bigint DEFAULT NULL::bigint)
    RETURNS TABLE(code character varying)
    LANGUAGE plpgsql STABLE SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
DECLARE u utilisateur%ROWTYPE;
BEGIN
    SELECT * INTO u FROM utilisateur WHERE id = p_utilisateur;
    IF NOT FOUND OR NOT u.actif THEN RAISE EXCEPTION 'Compte introuvable ou désactivé.'; END IF;
    IF NOT u.est_admin_plateforme THEN
        IF p_agence IS NULL THEN
            IF NOT auth_est_proprietaire(p_utilisateur) THEN
                RAISE EXCEPTION 'Choisissez une agence de travail.';
            END IF;
        ELSIF NOT EXISTS (SELECT 1 FROM auth_agences_utilisateur(p_utilisateur) g WHERE g.agence_id = p_agence) THEN
            RAISE EXCEPTION 'Vous n''avez pas accès à cette agence.';
        END IF;
    END IF;
    RETURN QUERY
        SELECT DISTINCT p.code::varchar
          FROM utilisateur_role ur
          JOIN role r ON r.id = ur.role_id AND (r.entreprise_id IS NULL OR r.entreprise_id = u.entreprise_id)
          JOIN role_permission rp ON rp.role_id = r.id
          JOIN permission p ON p.id = rp.permission_id
         WHERE ur.utilisateur_id = p_utilisateur
           AND (ur.agence_id IS NULL OR ur.agence_id = p_agence)
         ORDER BY 1;
END $$;

-- ---------------------------------------------------------------------
-- 4. Contrôle des droits de l'utilisateur connecté (app.utilisateur_id)
-- ---------------------------------------------------------------------
CREATE FUNCTION public.a_permission(p_code text, p_agence bigint DEFAULT NULL) RETURNS boolean
    LANGUAGE plpgsql STABLE
    AS $$
BEGIN
    IF app_utilisateur() IS NULL THEN RETURN false; END IF;
    RETURN EXISTS (SELECT 1 FROM auth_permissions_agence(app_utilisateur(), p_agence) x WHERE x.code = p_code);
EXCEPTION WHEN raise_exception THEN
    RETURN false;   -- pas d'accès à l'agence ou compte désactivé
END $$;

CREATE FUNCTION public.exiger_permission(p_code text, p_agence bigint DEFAULT NULL) RETURNS void
    LANGUAGE plpgsql STABLE
    AS $$
DECLARE v_libelle text;
BEGIN
    IF NOT a_permission(p_code, p_agence) THEN
        SELECT libelle INTO v_libelle FROM permission WHERE code = p_code;
        RAISE EXCEPTION 'Vous n''avez pas l''autorisation : %.', lower(COALESCE(v_libelle, p_code))
            USING ERRCODE = '42501';
    END IF;
END $$;

-- ---------------------------------------------------------------------
-- 5. Agences (EF-03, EF-04 ; la limite de licence est contrôlée par trg_agence_licence)
-- ---------------------------------------------------------------------
CREATE FUNCTION public.agence_enregistrer(p_id bigint, p_code text, p_nom text, p_adresse text DEFAULT NULL,
        p_telephone text DEFAULT NULL, p_email text DEFAULT NULL, p_devise text DEFAULT NULL)
    RETURNS bigint
    LANGUAGE plpgsql
    AS $$
DECLARE v_id bigint; v_code text := upper(btrim(COALESCE(p_code, '')));
BEGIN
    PERFORM exiger_permission('AGENCE_GERER');
    IF v_code !~ '^[A-Z0-9]{2,10}$' THEN
        RAISE EXCEPTION 'Le code d''agence doit contenir de 2 à 10 lettres ou chiffres (ex. AG01).';
    END IF;
    IF p_nom IS NULL OR btrim(p_nom) = '' THEN RAISE EXCEPTION 'Le nom de l''agence est obligatoire.'; END IF;

    IF p_id IS NULL THEN
        INSERT INTO agence (entreprise_id, code, nom, adresse, telephone, email, devise_code)
        VALUES (app_entreprise(), v_code, btrim(p_nom), NULLIF(btrim(p_adresse), ''), NULLIF(btrim(p_telephone), ''),
                NULLIF(btrim(p_email), ''), NULLIF(btrim(p_devise), ''))
        RETURNING id INTO v_id;
    ELSE
        -- Le code n'est pas modifiable : il figure dans les numéros de commande et de reçu déjà émis.
        UPDATE agence SET nom = btrim(p_nom), adresse = NULLIF(btrim(p_adresse), ''),
               telephone = NULLIF(btrim(p_telephone), ''), email = NULLIF(btrim(p_email), ''),
               devise_code = NULLIF(btrim(p_devise), '')
         WHERE id = p_id
         RETURNING id INTO v_id;
        IF v_id IS NULL THEN RAISE EXCEPTION 'Agence introuvable.'; END IF;
        IF EXISTS (SELECT 1 FROM agence WHERE id = p_id AND code <> v_code) THEN
            RAISE EXCEPTION 'Le code d''une agence ne peut pas être modifié.';
        END IF;
    END IF;
    RETURN v_id;
EXCEPTION WHEN unique_violation THEN
    RAISE EXCEPTION 'Le code d''agence % est déjà utilisé.', v_code;
END $$;

CREATE FUNCTION public.agence_activer(p_id bigint, p_actif boolean) RETURNS void
    LANGUAGE plpgsql
    AS $$
BEGIN
    PERFORM exiger_permission('AGENCE_GERER');
    IF NOT p_actif AND EXISTS (SELECT 1 FROM session_caisse WHERE agence_id = p_id AND statut = 'OUVERTE') THEN
        RAISE EXCEPTION 'Une session de caisse est encore ouverte dans cette agence.';
    END IF;
    UPDATE agence SET actif = p_actif WHERE id = p_id;
    IF NOT FOUND THEN RAISE EXCEPTION 'Agence introuvable.'; END IF;
END $$;

-- ---------------------------------------------------------------------
-- 6. Employés (EF-10 à EF-12)
-- ---------------------------------------------------------------------

-- Attribue un rôle dans une agence (ou d'entreprise si p_agence est nul).
-- EF-11 : on ne peut pas accorder une permission que l'on ne possède pas soi-même dans cette agence.
CREATE FUNCTION public.role_attribuer(p_utilisateur bigint, p_role bigint, p_agence bigint) RETURNS void
    LANGUAGE plpgsql
    AS $$
DECLARE v_code text; v_manquantes text;
BEGIN
    PERFORM exiger_permission('UTILISATEUR_GERER', p_agence);
    SELECT code INTO v_code FROM role WHERE id = p_role;
    IF NOT FOUND THEN RAISE EXCEPTION 'Rôle introuvable.'; END IF;
    IF NOT EXISTS (SELECT 1 FROM utilisateur WHERE id = p_utilisateur) THEN RAISE EXCEPTION 'Employé introuvable.'; END IF;
    IF p_utilisateur = app_utilisateur() THEN RAISE EXCEPTION 'Vous ne pouvez pas modifier vos propres rôles.'; END IF;
    IF (p_agence IS NULL OR v_code = 'PROPRIETAIRE') AND NOT auth_est_proprietaire(app_utilisateur()) THEN
        RAISE EXCEPTION 'Seul le propriétaire peut attribuer un rôle d''entreprise.';
    END IF;

    -- Le propriétaire attribue tous les rôles de son entreprise (y compris Livreur, dont il n'exécute pas
    -- les livraisons). Les autres (gérant) sont limités à leurs propres droits dans l'agence.
    IF NOT auth_est_proprietaire(app_utilisateur()) THEN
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
        VALUES (p_utilisateur, p_agence, app_entreprise())
        ON CONFLICT DO NOTHING;
    END IF;
    INSERT INTO utilisateur_role (utilisateur_id, role_id, agence_id)
    VALUES (p_utilisateur, p_role, p_agence)
    ON CONFLICT DO NOTHING;
END $$;

CREATE FUNCTION public.role_retirer(p_utilisateur bigint, p_role bigint, p_agence bigint) RETURNS void
    LANGUAGE plpgsql
    AS $$
BEGIN
    PERFORM exiger_permission('UTILISATEUR_GERER', p_agence);
    IF p_utilisateur = app_utilisateur() THEN RAISE EXCEPTION 'Vous ne pouvez pas modifier vos propres rôles.'; END IF;
    IF p_agence IS NULL AND NOT auth_est_proprietaire(app_utilisateur()) THEN
        RAISE EXCEPTION 'Seul le propriétaire peut retirer un rôle d''entreprise.';
    END IF;
    DELETE FROM utilisateur_role
     WHERE utilisateur_id = p_utilisateur AND role_id = p_role AND agence_id IS NOT DISTINCT FROM p_agence;
    -- Plus aucun rôle dans l'agence : l'employé n'y est plus affecté.
    IF p_agence IS NOT NULL AND NOT EXISTS (
        SELECT 1 FROM utilisateur_role WHERE utilisateur_id = p_utilisateur AND agence_id = p_agence) THEN
        DELETE FROM utilisateur_agence WHERE utilisateur_id = p_utilisateur AND agence_id = p_agence;
    END IF;
END $$;

-- Crée un employé avec son premier rôle. Le mot de passe arrive déjà haché par l'application (EF-21) ;
-- il est provisoire : l'employé devra le changer à sa première connexion.
CREATE FUNCTION public.employe_creer(p_login text, p_hash_provisoire text, p_nom text, p_prenom text,
        p_email text, p_telephone text, p_agence bigint, p_role bigint,
        p_matricule text DEFAULT NULL, p_poste text DEFAULT NULL, p_date_embauche date DEFAULT NULL)
    RETURNS bigint
    LANGUAGE plpgsql
    AS $$
DECLARE v_id bigint; v_login text := lower(btrim(COALESCE(p_login, '')));
BEGIN
    PERFORM exiger_permission('UTILISATEUR_GERER', p_agence);
    IF v_login !~ '^[a-z0-9._-]{3,60}$' THEN
        RAISE EXCEPTION 'L''identifiant doit contenir de 3 à 60 caractères : lettres, chiffres, point, tiret.';
    END IF;
    IF p_hash_provisoire IS NULL OR length(p_hash_provisoire) < 40 THEN
        RAISE EXCEPTION 'Empreinte de mot de passe invalide.';
    END IF;
    IF p_nom IS NULL OR btrim(p_nom) = '' THEN RAISE EXCEPTION 'Le nom est obligatoire.'; END IF;

    BEGIN
        INSERT INTO utilisateur (entreprise_id, nom_utilisateur, mot_de_passe_hash, nom, prenom, email, telephone,
                                 doit_changer_mot_de_passe)
        VALUES (app_entreprise(), v_login, p_hash_provisoire, btrim(p_nom), NULLIF(btrim(p_prenom), ''),
                NULLIF(btrim(p_email), ''), NULLIF(btrim(p_telephone), ''), true)
        RETURNING id INTO v_id;
    EXCEPTION WHEN unique_violation THEN
        RAISE EXCEPTION 'L''identifiant « % » est déjà utilisé.', v_login;
    END;

    INSERT INTO profil_employe (utilisateur_id, entreprise_id, matricule, poste, date_embauche)
    VALUES (v_id, app_entreprise(), NULLIF(btrim(p_matricule), ''), NULLIF(btrim(p_poste), ''), p_date_embauche);

    PERFORM role_attribuer(v_id, p_role, p_agence);
    RETURN v_id;
END $$;

CREATE FUNCTION public.employe_modifier(p_utilisateur bigint, p_nom text, p_prenom text, p_email text,
        p_telephone text, p_matricule text, p_poste text, p_date_embauche date, p_date_depart date)
    RETURNS void
    LANGUAGE plpgsql
    AS $$
BEGIN
    IF NOT a_permission('UTILISATEUR_GERER', NULL) AND NOT EXISTS (
        SELECT 1 FROM utilisateur_agence ua WHERE ua.utilisateur_id = p_utilisateur
           AND a_permission('UTILISATEUR_GERER', ua.agence_id)) THEN
        PERFORM exiger_permission('UTILISATEUR_GERER', -1);   -- message d'erreur standard
    END IF;
    IF p_nom IS NULL OR btrim(p_nom) = '' THEN RAISE EXCEPTION 'Le nom est obligatoire.'; END IF;
    UPDATE utilisateur SET nom = btrim(p_nom), prenom = NULLIF(btrim(p_prenom), ''),
           email = NULLIF(btrim(p_email), ''), telephone = NULLIF(btrim(p_telephone), '')
     WHERE id = p_utilisateur;
    IF NOT FOUND THEN RAISE EXCEPTION 'Employé introuvable.'; END IF;
    INSERT INTO profil_employe (utilisateur_id, entreprise_id, matricule, poste, date_embauche, date_depart)
    VALUES (p_utilisateur, app_entreprise(), NULLIF(btrim(p_matricule), ''), NULLIF(btrim(p_poste), ''), p_date_embauche, p_date_depart)
    ON CONFLICT (utilisateur_id) DO UPDATE SET matricule = EXCLUDED.matricule, poste = EXCLUDED.poste,
        date_embauche = EXCLUDED.date_embauche, date_depart = EXCLUDED.date_depart;
END $$;

-- EF-12 : désactivation, jamais de suppression.
CREATE FUNCTION public.employe_activer(p_utilisateur bigint, p_actif boolean) RETURNS void
    LANGUAGE plpgsql
    AS $$
BEGIN
    IF p_utilisateur = app_utilisateur() THEN RAISE EXCEPTION 'Vous ne pouvez pas désactiver votre propre compte.'; END IF;
    IF NOT a_permission('UTILISATEUR_GERER', NULL) AND NOT EXISTS (
        SELECT 1 FROM utilisateur_agence ua WHERE ua.utilisateur_id = p_utilisateur
           AND a_permission('UTILISATEUR_GERER', ua.agence_id)) THEN
        PERFORM exiger_permission('UTILISATEUR_GERER', -1);
    END IF;
    IF auth_est_proprietaire(p_utilisateur) AND NOT auth_est_proprietaire(app_utilisateur()) THEN
        RAISE EXCEPTION 'Seul le propriétaire peut désactiver un autre propriétaire.';
    END IF;
    IF NOT p_actif AND EXISTS (SELECT 1 FROM session_caisse WHERE utilisateur_id = p_utilisateur AND statut = 'OUVERTE') THEN
        RAISE EXCEPTION 'Cet employé a une session de caisse ouverte : clôturez-la d''abord.';
    END IF;
    UPDATE utilisateur SET actif = p_actif WHERE id = p_utilisateur;
    IF NOT FOUND THEN RAISE EXCEPTION 'Employé introuvable.'; END IF;
END $$;

-- Liste des employés visibles par l'utilisateur connecté (le gérant ne voit que ceux de ses agences).
CREATE FUNCTION public.employes_lister(p_agence bigint DEFAULT NULL) RETURNS TABLE(
        utilisateur_id bigint, nom_utilisateur varchar, nom varchar, prenom varchar, email varchar, telephone varchar,
        actif boolean, derniere_connexion timestamptz, matricule varchar, poste varchar, roles text)
    LANGUAGE plpgsql STABLE
    AS $$
BEGIN
    IF p_agence IS NULL THEN
        PERFORM exiger_permission('UTILISATEUR_GERER', NULL);
    ELSE
        PERFORM exiger_permission('UTILISATEUR_GERER', p_agence);
    END IF;
    RETURN QUERY
        SELECT u.id, u.nom_utilisateur, u.nom, u.prenom, u.email, u.telephone, u.actif, u.derniere_connexion,
               pe.matricule, pe.poste,
               (SELECT string_agg(r.libelle || COALESCE(' (' || a.code || ')', ''), ', ' ORDER BY r.libelle, a.code)
                  FROM utilisateur_role ur JOIN role r ON r.id = ur.role_id LEFT JOIN agence a ON a.id = ur.agence_id
                 WHERE ur.utilisateur_id = u.id)
          FROM utilisateur u
          LEFT JOIN profil_employe pe ON pe.utilisateur_id = u.id
         WHERE p_agence IS NULL
            OR EXISTS (SELECT 1 FROM utilisateur_agence ua WHERE ua.utilisateur_id = u.id AND ua.agence_id = p_agence)
         ORDER BY u.nom, u.prenom;
END $$;

-- Réinitialisation par un administrateur (EF-23) : contrôle des droits avant d'appeler la fonction d'authentification.
-- SECURITY DEFINER car auth_reinitialiser_mot_de_passe n'est plus accessible directement (voir section 8).
CREATE FUNCTION public.employe_reinitialiser_mot_de_passe(p_utilisateur bigint, p_hash_provisoire text) RETURNS void
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
BEGIN
    -- Contrôle explicite de l'entreprise : une fonction SECURITY DEFINER n'est pas soumise au cloisonnement.
    IF app_entreprise() IS NULL OR NOT EXISTS (
        SELECT 1 FROM utilisateur WHERE id = p_utilisateur AND entreprise_id = app_entreprise()) THEN
        RAISE EXCEPTION 'Employé introuvable.';
    END IF;
    IF NOT a_permission('UTILISATEUR_GERER', NULL) AND NOT EXISTS (
        SELECT 1 FROM utilisateur_agence ua WHERE ua.utilisateur_id = p_utilisateur
           AND a_permission('UTILISATEUR_GERER', ua.agence_id)) THEN
        PERFORM exiger_permission('UTILISATEUR_GERER', -1);
    END IF;
    IF p_utilisateur = app_utilisateur() THEN
        RAISE EXCEPTION 'Pour votre propre compte, utilisez « Changer mon mot de passe ».';
    END IF;
    PERFORM auth_reinitialiser_mot_de_passe(p_utilisateur, p_hash_provisoire);
END $$;

-- ---------------------------------------------------------------------
-- 6 bis. Durcissement des fonctions d'authentification existantes
--    Avant cette migration, n'importe quel poste pouvait changer ou réinitialiser
--    le mot de passe de n'importe quel compte.
-- ---------------------------------------------------------------------
-- Changer son propre mot de passe uniquement (après connexion, app.utilisateur_id renseigné).
CREATE OR REPLACE FUNCTION public.auth_changer_mot_de_passe(p_utilisateur_id bigint, p_nouveau_hash text) RETURNS void
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $_$
BEGIN
    IF app_utilisateur() IS DISTINCT FROM p_utilisateur_id THEN
        RAISE EXCEPTION 'Vous ne pouvez changer que votre propre mot de passe.' USING ERRCODE = '42501';
    END IF;
    IF p_nouveau_hash IS NULL OR length(p_nouveau_hash) < 40 THEN
        RAISE EXCEPTION 'Empreinte de mot de passe invalide.';
    END IF;
    UPDATE utilisateur SET mot_de_passe_hash = p_nouveau_hash, doit_changer_mot_de_passe = false, modifie_le = now()
     WHERE id = p_utilisateur_id;
    IF NOT FOUND THEN RAISE EXCEPTION 'Utilisateur introuvable.'; END IF;
END $_$;

-- La réinitialisation passe désormais par employe_reinitialiser_mot_de_passe (contrôle des droits).
REVOKE EXECUTE ON FUNCTION public.auth_reinitialiser_mot_de_passe(bigint, text) FROM pressing_app;

-- ---------------------------------------------------------------------
-- 7. Plateforme (RG-02) : l'éditeur crée les entreprises et gère les licences,
--    sans jamais voir leurs données métier.
-- ---------------------------------------------------------------------
CREATE FUNCTION public.plateforme_verifier() RETURNS void
    LANGUAGE plpgsql STABLE SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM utilisateur WHERE id = app_utilisateur() AND est_admin_plateforme AND actif) THEN
        RAISE EXCEPTION 'Opération réservée à l''administrateur de la plateforme.' USING ERRCODE = '42501';
    END IF;
END $$;

-- Crée l'entreprise et son compte propriétaire (mot de passe provisoire déjà haché).
CREATE FUNCTION public.plateforme_creer_entreprise(p_nom text, p_devise text, p_telephone text, p_email text,
        p_login_proprietaire text, p_hash_provisoire text, p_nom_proprietaire text, p_prenom_proprietaire text DEFAULT NULL)
    RETURNS bigint
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
DECLARE v_ent bigint; v_user bigint; v_login text := lower(btrim(COALESCE(p_login_proprietaire, '')));
BEGIN
    PERFORM plateforme_verifier();
    IF p_nom IS NULL OR btrim(p_nom) = '' THEN RAISE EXCEPTION 'Le nom de l''entreprise est obligatoire.'; END IF;
    IF v_login !~ '^[a-z0-9._-]{3,60}$' THEN RAISE EXCEPTION 'Identifiant du propriétaire invalide.'; END IF;
    IF p_hash_provisoire IS NULL OR length(p_hash_provisoire) < 40 THEN RAISE EXCEPTION 'Empreinte de mot de passe invalide.'; END IF;

    INSERT INTO entreprise (nom, devise_code, telephone, email)
    VALUES (btrim(p_nom), COALESCE(NULLIF(btrim(p_devise), ''), 'XAF'), NULLIF(btrim(p_telephone), ''), NULLIF(btrim(p_email), ''))
    RETURNING id INTO v_ent;

    INSERT INTO utilisateur (entreprise_id, nom_utilisateur, mot_de_passe_hash, nom, prenom, email, doit_changer_mot_de_passe)
    VALUES (v_ent, v_login, p_hash_provisoire, btrim(p_nom_proprietaire), NULLIF(btrim(p_prenom_proprietaire), ''),
            NULLIF(btrim(p_email), ''), true)
    RETURNING id INTO v_user;

    INSERT INTO utilisateur_role (utilisateur_id, role_id, agence_id)
    SELECT v_user, id, NULL FROM role WHERE code = 'PROPRIETAIRE' AND entreprise_id IS NULL AND est_systeme;
    INSERT INTO profil_employe (utilisateur_id, entreprise_id, poste) VALUES (v_user, v_ent, 'Propriétaire');
    RETURN v_ent;
EXCEPTION WHEN unique_violation THEN
    RAISE EXCEPTION 'Une entreprise de ce nom ou cet identifiant existe déjà.';
END $$;

CREATE FUNCTION public.plateforme_lister_entreprises() RETURNS TABLE(
        entreprise_id bigint, nom varchar, actif boolean, type_licence varchar, etat_licence varchar,
        date_fin date, nb_agences bigint, nb_utilisateurs bigint)
    LANGUAGE plpgsql STABLE SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
BEGIN
    PERFORM plateforme_verifier();
    -- Uniquement des informations d'organisation et de licence : aucune donnée métier (RG-02).
    RETURN QUERY
        SELECT e.id, e.nom, e.actif, l.type_licence, l.etat, l.date_fin,
               (SELECT count(*) FROM agence a WHERE a.entreprise_id = e.id AND a.actif),
               (SELECT count(*) FROM utilisateur u WHERE u.entreprise_id = e.id AND u.actif)
          FROM entreprise e
          LEFT JOIN v_licence_entreprise l ON l.entreprise_id = e.id
         ORDER BY e.nom;
END $$;

CREATE FUNCTION public.plateforme_activer_entreprise(p_entreprise bigint, p_actif boolean) RETURNS void
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
BEGIN
    PERFORM plateforme_verifier();
    UPDATE entreprise SET actif = p_actif WHERE id = p_entreprise;
    IF NOT FOUND THEN RAISE EXCEPTION 'Entreprise introuvable.'; END IF;
END $$;

-- Nouvelle licence : la précédente (encore active) est clôturée la veille du début de la nouvelle.
CREATE FUNCTION public.plateforme_definir_licence(p_entreprise bigint, p_type text, p_date_debut date, p_date_fin date,
        p_nb_agences integer, p_nb_utilisateurs integer) RETURNS bigint
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
DECLARE v_id bigint;
BEGIN
    PERFORM plateforme_verifier();
    UPDATE licence SET date_fin = p_date_debut
     WHERE entreprise_id = p_entreprise AND statut <> 'REVOQUEE'
       AND (date_fin IS NULL OR date_fin > p_date_debut) AND date_debut < p_date_debut;
    INSERT INTO licence (entreprise_id, cle_licence, type_licence, date_debut, date_fin, nb_agences_max,
                         nb_utilisateurs_max, cree_par_id)
    VALUES (p_entreprise, upper(p_type) || '-' || upper(left(replace(gen_random_uuid()::text, '-', ''), 12)),
            upper(p_type), p_date_debut, p_date_fin, p_nb_agences, p_nb_utilisateurs, app_utilisateur())
    RETURNING id INTO v_id;
    RETURN v_id;
END $$;

REVOKE ALL ON FUNCTION public.plateforme_verifier(), public.plateforme_creer_entreprise(text, text, text, text, text, text, text, text),
    public.plateforme_lister_entreprises(), public.plateforme_activer_entreprise(bigint, boolean),
    public.plateforme_definir_licence(bigint, text, date, date, integer, integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.plateforme_creer_entreprise(text, text, text, text, text, text, text, text),
    public.plateforme_lister_entreprises(), public.plateforme_activer_entreprise(bigint, boolean),
    public.plateforme_definir_licence(bigint, text, date, date, integer, integer) TO pressing_app;

INSERT INTO schema_version (version, nom) VALUES (2, 'Permissions, rôles système, agences et employés');
