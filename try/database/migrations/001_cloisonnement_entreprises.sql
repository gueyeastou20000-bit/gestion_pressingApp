-- =====================================================================
-- Migration 001 : cloisonnement strict des entreprises (sécurité au niveau des lignes)
-- Auteur : Membre 2         Branche : feature/base-commune
-- Références CDC : RG-01, RG-02, ENF-10, CV-12, §5.2.1, §7.8 (barrière n° 3), §9.2
--
-- Principe : l'application se connecte avec le compte pressing_app et renseigne,
-- au début de chaque connexion, la variable app.entreprise_id (classe
-- BaseDeDonnees côté C#). Chaque table métier n'affiche et n'accepte alors QUE
-- les lignes de cette entreprise. Sans variable, aucune ligne n'est visible.
-- Le compte postgres (propriétaire des tables) n'est pas concerné : il sert
-- uniquement aux migrations et à l'administration.
-- =====================================================================

-- ---------------------------------------------------------------------
-- 1. Lecture du contexte de la session
-- ---------------------------------------------------------------------
CREATE FUNCTION public.app_entreprise() RETURNS bigint
    LANGUAGE sql STABLE
    AS $$ SELECT NULLIF(current_setting('app.entreprise_id', true), '')::bigint $$;

CREATE FUNCTION public.app_utilisateur() RETURNS bigint
    LANGUAGE sql STABLE
    AS $$ SELECT NULLIF(current_setting('app.utilisateur_id', true), '')::bigint $$;

CREATE FUNCTION public.app_agence() RETURNS bigint
    LANGUAGE sql STABLE
    AS $$ SELECT NULLIF(current_setting('app.agence_id', true), '')::bigint $$;

COMMENT ON FUNCTION public.app_entreprise() IS 'Entreprise de la session (variable app.entreprise_id), utilisée par toutes les politiques de cloisonnement.';

-- ---------------------------------------------------------------------
-- 2. Tables portant directement entreprise_id (non nul)
-- ---------------------------------------------------------------------
DO $$
DECLARE t text;
BEGIN
    FOREACH t IN ARRAY ARRAY[
        'agence','article','client','commande','configuration_smtp','creneau_livraison','depense',
        'email_sortant','etape_production','impression_document','licence','ligne_commande','livraison',
        'livraison_historique','livreur','modele_email','modele_impression','mouvement_caisse',
        'mouvement_fidelite','moyen_paiement','notification','paiement','parametre','prestation',
        'profil_employe','recompense_client','regle_fidelite','session_caisse','suivi_production',
        'tarif','tarif_livraison','utilisateur','utilisateur_agence','zone_livraison']
    LOOP
        EXECUTE format('ALTER TABLE public.%I ENABLE ROW LEVEL SECURITY', t);
        EXECUTE format('CREATE POLICY cloisonnement ON public.%I USING (entreprise_id = public.app_entreprise()) '
                       'WITH CHECK (entreprise_id = public.app_entreprise())', t);
    END LOOP;
END $$;

-- L'entreprise elle-même : on ne voit que la sienne. La création passe par la plateforme (migration 002).
ALTER TABLE public.entreprise ENABLE ROW LEVEL SECURITY;
CREATE POLICY cloisonnement ON public.entreprise
    USING (id = public.app_entreprise()) WITH CHECK (id = public.app_entreprise());

-- Rôles : les rôles système (entreprise_id nul) sont visibles par tous, mais non modifiables.
ALTER TABLE public.role ENABLE ROW LEVEL SECURITY;
CREATE POLICY role_lecture ON public.role FOR SELECT
    USING (entreprise_id IS NULL OR entreprise_id = public.app_entreprise());
CREATE POLICY role_creation ON public.role FOR INSERT
    WITH CHECK (entreprise_id = public.app_entreprise());
CREATE POLICY role_modification ON public.role FOR UPDATE
    USING (entreprise_id = public.app_entreprise()) WITH CHECK (entreprise_id = public.app_entreprise());
CREATE POLICY role_suppression ON public.role FOR DELETE
    USING (entreprise_id = public.app_entreprise());

-- Journal d'audit : écrit par les triggers (certaines lignes n'ont pas d'entreprise), lu par entreprise.
ALTER TABLE public.journal_audit ENABLE ROW LEVEL SECURITY;
CREATE POLICY audit_lecture ON public.journal_audit FOR SELECT
    USING (entreprise_id = public.app_entreprise());
CREATE POLICY audit_ecriture ON public.journal_audit FOR INSERT
    WITH CHECK (entreprise_id IS NULL OR entreprise_id = public.app_entreprise());

-- Journal des connexions : écrit par les fonctions auth_* (SECURITY DEFINER), lu par entreprise.
ALTER TABLE public.journal_connexion ENABLE ROW LEVEL SECURITY;
CREATE POLICY connexion_lecture ON public.journal_connexion FOR SELECT
    USING (entreprise_id = public.app_entreprise());

-- ---------------------------------------------------------------------
-- 3. Tables sans entreprise_id : cloisonnées par leur table parente
--    (la politique du parent s'applique dans la sous-requête)
-- ---------------------------------------------------------------------
ALTER TABLE public.compteur_commande ENABLE ROW LEVEL SECURITY;
CREATE POLICY cloisonnement ON public.compteur_commande
    USING (EXISTS (SELECT 1 FROM public.agence a WHERE a.id = agence_id))
    WITH CHECK (EXISTS (SELECT 1 FROM public.agence a WHERE a.id = agence_id));

ALTER TABLE public.compteur_recu ENABLE ROW LEVEL SECURITY;
CREATE POLICY cloisonnement ON public.compteur_recu
    USING (EXISTS (SELECT 1 FROM public.agence a WHERE a.id = agence_id))
    WITH CHECK (EXISTS (SELECT 1 FROM public.agence a WHERE a.id = agence_id));

ALTER TABLE public.historique_statut_commande ENABLE ROW LEVEL SECURITY;
CREATE POLICY cloisonnement ON public.historique_statut_commande
    USING (EXISTS (SELECT 1 FROM public.commande c WHERE c.id = commande_id))
    WITH CHECK (EXISTS (SELECT 1 FROM public.commande c WHERE c.id = commande_id));

ALTER TABLE public.livreur_agence ENABLE ROW LEVEL SECURITY;
CREATE POLICY cloisonnement ON public.livreur_agence
    USING (EXISTS (SELECT 1 FROM public.livreur l WHERE l.id = livreur_id))
    WITH CHECK (EXISTS (SELECT 1 FROM public.livreur l WHERE l.id = livreur_id));

ALTER TABLE public.notification_lecture ENABLE ROW LEVEL SECURITY;
CREATE POLICY cloisonnement ON public.notification_lecture
    USING (EXISTS (SELECT 1 FROM public.notification n WHERE n.id = notification_id))
    WITH CHECK (EXISTS (SELECT 1 FROM public.notification n WHERE n.id = notification_id));

ALTER TABLE public.utilisateur_role ENABLE ROW LEVEL SECURITY;
CREATE POLICY cloisonnement ON public.utilisateur_role
    USING (EXISTS (SELECT 1 FROM public.utilisateur u WHERE u.id = utilisateur_id))
    WITH CHECK (EXISTS (SELECT 1 FROM public.utilisateur u WHERE u.id = utilisateur_id));

ALTER TABLE public.role_permission ENABLE ROW LEVEL SECURITY;
CREATE POLICY rp_lecture ON public.role_permission FOR SELECT
    USING (EXISTS (SELECT 1 FROM public.role r WHERE r.id = role_id));
CREATE POLICY rp_creation ON public.role_permission FOR INSERT
    WITH CHECK (EXISTS (SELECT 1 FROM public.role r WHERE r.id = role_id AND r.entreprise_id = public.app_entreprise()));
CREATE POLICY rp_suppression ON public.role_permission FOR DELETE
    USING (EXISTS (SELECT 1 FROM public.role r WHERE r.id = role_id AND r.entreprise_id = public.app_entreprise()));

-- Restent globales, sans cloisonnement : devise, permission, modele_email_variable, schema_version.

-- ---------------------------------------------------------------------
-- 4. Les vues appliquent les droits de l'utilisateur qui les lit
--    (sinon elles s'exécutent avec les droits de postgres et ignoreraient le cloisonnement)
-- ---------------------------------------------------------------------
ALTER VIEW public.v_commande_en_retard    SET (security_invoker = true);
ALTER VIEW public.v_commande_solde        SET (security_invoker = true);
ALTER VIEW public.v_email_journal         SET (security_invoker = true);
ALTER VIEW public.v_licence_entreprise    SET (security_invoker = true);
ALTER VIEW public.v_livraison_etat        SET (security_invoker = true);
ALTER VIEW public.v_session_caisse_resume SET (security_invoker = true);

-- Les vues sont en lecture seule pour l'application.
REVOKE INSERT, UPDATE, DELETE ON public.v_commande_en_retard, public.v_commande_solde, public.v_email_journal,
    public.v_licence_entreprise, public.v_livraison_etat, public.v_session_caisse_resume FROM pressing_app;

-- ---------------------------------------------------------------------
-- 5. Droits de l'application resserrés (§5.2.1 : pas de suppression sur les tables
--    financières et d'audit ; EF-12 : un utilisateur n'est jamais supprimé)
-- ---------------------------------------------------------------------
REVOKE DELETE ON public.paiement, public.depense, public.session_caisse, public.mouvement_caisse,
    public.impression_document, public.commande, public.utilisateur, public.entreprise FROM pressing_app;
-- La licence est gérée par la plateforme uniquement (RG-02) : l'entreprise la lit, ne la modifie pas.
REVOKE INSERT, UPDATE, DELETE ON public.licence FROM pressing_app;

-- La création d'une entreprise remplit ses tables (moyens de paiement, étapes, catalogue, licence d'essai)
-- avant que l'entreprise existe dans le contexte : cette initialisation s'exécute avec les droits du propriétaire.
ALTER FUNCTION public.initialiser_entreprise(bigint) SECURITY DEFINER SET search_path = public, pg_temp;
REVOKE ALL ON FUNCTION public.initialiser_entreprise(bigint) FROM PUBLIC;

-- ---------------------------------------------------------------------
-- 6. Comptes techniques
-- ---------------------------------------------------------------------
DO $$
BEGIN
    -- Compte de sauvegarde en lecture seule (§5.2.1). Il doit lire toutes les entreprises.
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pressing_sauvegarde') THEN
        CREATE ROLE pressing_sauvegarde LOGIN;
    END IF;
END $$;
ALTER ROLE pressing_sauvegarde BYPASSRLS;
GRANT pg_read_all_data TO pressing_sauvegarde;
GRANT CONNECT ON DATABASE pressing TO pressing_sauvegarde;

-- Compte du service d'arrière-plan (e-mails, expirations, rappels) : il travaille pour toutes les entreprises,
-- mais uniquement sur les tables dont il a besoin.
ALTER ROLE pressing_service BYPASSRLS;
GRANT SELECT, UPDATE ON public.email_sortant TO pressing_service;
GRANT INSERT ON public.email_sortant TO pressing_service;
GRANT SELECT, USAGE ON SEQUENCE public.email_sortant_id_seq TO pressing_service;
GRANT SELECT ON public.configuration_smtp, public.modele_email, public.modele_email_variable, public.entreprise,
    public.agence, public.client, public.commande, public.paiement, public.parametre, public.licence,
    public.session_caisse, public.moyen_paiement, public.mouvement_caisse, public.depense, public.v_commande_solde,
    public.v_commande_en_retard, public.v_licence_entreprise, public.livreur, public.regle_fidelite TO pressing_service;
GRANT SELECT, UPDATE ON public.livraison, public.recompense_client TO pressing_service;
GRANT SELECT, INSERT ON public.notification, public.livraison_historique, public.journal_audit TO pressing_service;
GRANT SELECT, USAGE ON SEQUENCE public.notification_id_seq, public.livraison_historique_id_seq,
    public.journal_audit_id_seq TO pressing_service;

-- ---------------------------------------------------------------------
-- 7. Enregistrement
-- ---------------------------------------------------------------------
INSERT INTO schema_version (version, nom) VALUES (1, 'Cloisonnement des entreprises (RLS)');
