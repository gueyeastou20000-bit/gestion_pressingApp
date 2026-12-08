-- =====================================================================
-- Migration 003 : notifications internes (alertes dans l'application)
-- Auteur : Membre 2         Branche : feature/base-commune
-- Références CDC : EF-130 à EF-133, EF-142
--
-- Les notifications sont créées par la base elle-même (triggers et generer_notifications),
-- dans la même transaction que l'événement. L'application se contente de les lire :
-- notifications_lister(), notifications_non_lues(), notification_marquer_lue().
-- Sans serveur API (pas de SignalR), l'application interroge la base toutes les 30 secondes.
-- =====================================================================

-- ---------------------------------------------------------------------
-- 1. Destinataire : un utilisateur précis OU un rôle dans une agence (EF-132)
--    Ni l'un ni l'autre : tous les utilisateurs de l'agence (ou de l'entreprise si agence nulle).
-- ---------------------------------------------------------------------
ALTER TABLE notification ADD COLUMN role_id bigint REFERENCES role(id);
ALTER TABLE notification ADD COLUMN livraison_id bigint REFERENCES livraison(id);
ALTER TABLE notification ADD COLUMN cle varchar(120);
ALTER TABLE notification ADD CONSTRAINT ck_notification_destinataire
    CHECK (destinataire_id IS NULL OR role_id IS NULL);
-- Un même événement ne crée qu'une notification (clé d'idempotence)
CREATE UNIQUE INDEX ux_notification_cle ON notification (entreprise_id, cle) WHERE cle IS NOT NULL;
CREATE INDEX ix_notification_destinataire ON notification (destinataire_id, cree_le DESC) WHERE destinataire_id IS NOT NULL;

-- Événements du §4.13 (EF-131)
ALTER TABLE notification DROP CONSTRAINT notification_type_notification_check;
ALTER TABLE notification ADD CONSTRAINT notification_type_notification_check CHECK (type_notification IN (
    'COMMANDE_PRETE', 'COMMANDE_EN_RETARD', 'PAIEMENT_INCOMPLET',
    'LIVRAISON_AFFECTEE', 'LIVRAISON_EN_COURS', 'LIVRAISON_CONFIRMEE', 'LIVRAISON_ECHEC',
    'CAISSE_NON_FERMEE', 'EMAIL_ECHEC', 'LICENCE_EXPIRATION', 'SAUVEGARDE_ECHEC', 'SYSTEME'));

-- Identifiant d'un rôle système à partir de son code
CREATE FUNCTION public.role_systeme(p_code text) RETURNS bigint
    LANGUAGE sql STABLE
    AS $$ SELECT id FROM role WHERE code = p_code AND entreprise_id IS NULL AND est_systeme $$;

-- Création commune (ignore silencieusement un doublon de clé)
CREATE FUNCTION public.notifier(p_entreprise bigint, p_agence bigint, p_type text, p_niveau text, p_titre text,
        p_message text, p_destinataire bigint DEFAULT NULL, p_role text DEFAULT NULL,
        p_commande bigint DEFAULT NULL, p_livraison bigint DEFAULT NULL, p_cle text DEFAULT NULL)
    RETURNS bigint
    LANGUAGE plpgsql
    AS $$
DECLARE v_id bigint;
BEGIN
    INSERT INTO notification (entreprise_id, agence_id, type_notification, niveau, titre, message,
                              destinataire_id, role_id, commande_id, livraison_id, cle)
    VALUES (p_entreprise, p_agence, p_type, p_niveau, left(p_titre, 150), p_message, p_destinataire,
            CASE WHEN p_destinataire IS NULL AND p_role IS NOT NULL THEN role_systeme(p_role) END,
            p_commande, p_livraison, p_cle)
    ON CONFLICT DO NOTHING
    RETURNING id INTO v_id;
    RETURN v_id;
END $$;

-- ---------------------------------------------------------------------
-- 2. Livraisons : affectée, en cours, confirmée, échec
-- ---------------------------------------------------------------------
CREATE FUNCTION public.livraison_notifier() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
DECLARE v_num text; v_livreur livreur%ROWTYPE; v_suffixe text;
BEGIN
    SELECT numero INTO v_num FROM commande WHERE id = NEW.commande_id;
    v_suffixe := NEW.id || ':' || NEW.numero_tentative;

    IF NEW.statut = 'ASSIGNEE' AND NEW.livreur_id IS NOT NULL
       AND (OLD.statut IS DISTINCT FROM 'ASSIGNEE' OR OLD.livreur_id IS DISTINCT FROM NEW.livreur_id) THEN
        SELECT * INTO v_livreur FROM livreur WHERE id = NEW.livreur_id;
        IF v_livreur.utilisateur_id IS NOT NULL THEN
            PERFORM notifier(NEW.entreprise_id, NEW.agence_id, 'LIVRAISON_AFFECTEE', 'INFO',
                'Nouvelle livraison', 'La livraison de la commande ' || v_num || ' vous est affectée : ' || NEW.adresse || '.',
                v_livreur.utilisateur_id, NULL, NEW.commande_id, NEW.id,
                'LIV_AFF:' || v_suffixe || ':' || NEW.livreur_id);
        END IF;
    END IF;

    IF NEW.depart_le IS NOT NULL AND OLD.depart_le IS NULL THEN
        PERFORM notifier(NEW.entreprise_id, NEW.agence_id, 'LIVRAISON_EN_COURS', 'INFO',
            'Livraison en cours', 'Le livreur est parti livrer la commande ' || v_num || '.',
            NULL, 'GERANT', NEW.commande_id, NEW.id, 'LIV_DEP:' || v_suffixe);
    END IF;

    IF NEW.statut = 'LIVREE' AND OLD.statut IS DISTINCT FROM 'LIVREE' THEN
        PERFORM notifier(NEW.entreprise_id, NEW.agence_id, 'LIVRAISON_CONFIRMEE', 'INFO',
            'Livraison confirmée', 'La commande ' || v_num || ' a été remise à ' || COALESCE(NEW.nom_receptionnaire, '?') || '.',
            NULL, 'GERANT', NEW.commande_id, NEW.id, 'LIV_OK:' || v_suffixe);
    END IF;

    IF NEW.statut = 'NON_LIVREE' AND OLD.statut IS DISTINCT FROM 'NON_LIVREE' THEN
        PERFORM notifier(NEW.entreprise_id, NEW.agence_id, 'LIVRAISON_ECHEC', 'ATTENTION',
            'Échec de livraison', 'La livraison de la commande ' || v_num || ' a échoué : ' || COALESCE(NEW.motif_echec, '?') || '.',
            NULL, 'GERANT', NEW.commande_id, NEW.id, 'LIV_KO:' || v_suffixe);
    END IF;
    RETURN NULL;
END $$;

CREATE TRIGGER trg_livraison_notifier AFTER UPDATE ON livraison
    FOR EACH ROW EXECUTE FUNCTION livraison_notifier();

-- ---------------------------------------------------------------------
-- 3. Échec définitif d'un e-mail : alerte à l'administrateur d'entreprise (EF-142)
-- ---------------------------------------------------------------------
CREATE FUNCTION public.email_notifier_echec() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
BEGIN
    PERFORM notifier(NEW.entreprise_id, NULL, 'EMAIL_ECHEC', 'ATTENTION',
        'E-mail non envoyé', 'L''e-mail « ' || NEW.type_email || ' » pour ' || NEW.destinataire_email
            || ' n''a pas pu être envoyé après ' || NEW.tentatives || ' tentatives : ' || COALESCE(left(NEW.derniere_erreur, 300), '?'),
        NULL, 'PROPRIETAIRE', NEW.commande_id, NEW.livraison_id, 'EMAIL_KO:' || NEW.id || ':' || NEW.tentatives);
    RETURN NULL;
END $$;

CREATE TRIGGER trg_email_notifier_echec AFTER UPDATE OF statut ON email_sortant
    FOR EACH ROW WHEN (NEW.statut = 'ECHEC' AND OLD.statut IS DISTINCT FROM 'ECHEC')
    EXECUTE FUNCTION email_notifier_echec();

GRANT SELECT ON role TO pressing_service;

-- ---------------------------------------------------------------------
-- 4. Contrôles périodiques : retards, paiements incomplets, caisses non fermées, licence
--    L'application l'appelle toutes les 5 minutes ; aucun doublon n'est créé.
-- ---------------------------------------------------------------------
CREATE OR REPLACE FUNCTION public.generer_notifications(p_entreprise_id bigint DEFAULT NULL::bigint) RETURNS integer
    LANGUAGE plpgsql
    AS $$
DECLARE
    v_ent bigint := COALESCE(p_entreprise_id, app_entreprise());
    v_nb integer := 0; v_tmp integer; r record;
BEGIN
    INSERT INTO notification (entreprise_id, agence_id, type_notification, niveau, titre, message, commande_id)
    SELECT c.entreprise_id, c.agence_id, 'COMMANDE_EN_RETARD', 'ATTENTION', 'Commande en retard',
           'La commande ' || c.numero || ' devait être retirée le ' || to_char(c.date_retrait_prevue, 'DD/MM/YYYY') || '.', c.id
      FROM v_commande_en_retard c
     WHERE v_ent IS NULL OR c.entreprise_id = v_ent
    ON CONFLICT DO NOTHING;
    GET DIAGNOSTICS v_tmp = ROW_COUNT; v_nb := v_nb + v_tmp;

    INSERT INTO notification (entreprise_id, agence_id, type_notification, niveau, titre, message, commande_id)
    SELECT s.entreprise_id, s.agence_id, 'PAIEMENT_INCOMPLET', 'ATTENTION', 'Paiement incomplet',
           'La commande ' || s.numero || ' est prête mais il reste ' || s.solde_restant::text || ' ' || s.devise_code || ' à régler.',
           s.commande_id
      FROM v_commande_solde s
     WHERE s.statut_commande = 'TERMINEE' AND s.solde_restant > 0
       AND (v_ent IS NULL OR s.entreprise_id = v_ent)
    ON CONFLICT DO NOTHING;
    GET DIAGNOSTICS v_tmp = ROW_COUNT; v_nb := v_nb + v_tmp;

    -- Session de caisse restée ouverte d'un jour sur l'autre : le caissier et le gérant sont prévenus
    FOR r IN SELECT s.id, s.entreprise_id, s.agence_id, s.utilisateur_id, s.ouverte_le, a.code
               FROM session_caisse s JOIN agence a ON a.id = s.agence_id
              WHERE s.statut = 'OUVERTE' AND s.ouverte_le < date_trunc('day', now())
                AND (v_ent IS NULL OR s.entreprise_id = v_ent)
    LOOP
        IF notifier(r.entreprise_id, r.agence_id, 'CAISSE_NON_FERMEE', 'IMPORTANT', 'Caisse non fermée',
               'Votre session de caisse ouverte le ' || to_char(r.ouverte_le, 'DD/MM/YYYY à HH24:MI') || ' n''est pas clôturée.',
               r.utilisateur_id, NULL, NULL, NULL, 'CAISSE:' || r.id || ':' || current_date || ':U') IS NOT NULL THEN
            v_nb := v_nb + 1;
        END IF;
        IF notifier(r.entreprise_id, r.agence_id, 'CAISSE_NON_FERMEE', 'IMPORTANT', 'Caisse non fermée',
               'Une session de caisse de l''agence ' || r.code || ' ouverte le ' || to_char(r.ouverte_le, 'DD/MM/YYYY')
                   || ' n''est pas clôturée.',
               NULL, 'GERANT', NULL, NULL, 'CAISSE:' || r.id || ':' || current_date || ':G') IS NOT NULL THEN
            v_nb := v_nb + 1;
        END IF;
    END LOOP;

    -- Licence qui expire dans 15 jours ou moins
    FOR r IN SELECT l.entreprise_id, l.licence_id, l.date_fin
               FROM v_licence_entreprise l
              WHERE l.etat = 'VALIDE' AND l.date_fin IS NOT NULL AND l.date_fin <= current_date + 15
                AND (v_ent IS NULL OR l.entreprise_id = v_ent)
    LOOP
        IF notifier(r.entreprise_id, NULL, 'LICENCE_EXPIRATION', 'IMPORTANT', 'Licence bientôt expirée',
               'Votre licence expire le ' || to_char(r.date_fin, 'DD/MM/YYYY') || '. Contactez votre fournisseur pour la renouveler.',
               NULL, 'PROPRIETAIRE', NULL, NULL, 'LICENCE:' || r.licence_id || ':' || r.date_fin) IS NOT NULL THEN
            v_nb := v_nb + 1;
        END IF;
    END LOOP;

    RETURN v_nb;
END $$;

-- ---------------------------------------------------------------------
-- 5. Lecture par l'application (EF-130)
-- ---------------------------------------------------------------------
-- Notifications visibles par l'utilisateur connecté dans son agence de travail.
CREATE FUNCTION public.notifications_visibles(p_agence bigint) RETURNS SETOF notification
    LANGUAGE sql STABLE
    AS $$
    SELECT n.*
      FROM notification n
     WHERE app_utilisateur() IS NOT NULL
       -- Portée : l'agence de travail ; les notifications d'entreprise (agence nulle) ; tout pour le propriétaire.
       AND (n.agence_id IS NULL OR n.agence_id = p_agence OR auth_est_proprietaire(app_utilisateur()))
       AND (
            n.destinataire_id = app_utilisateur()
         OR (n.destinataire_id IS NULL AND n.role_id IS NULL)
         OR (n.destinataire_id IS NULL AND EXISTS (
                SELECT 1 FROM utilisateur_role ur
                 WHERE ur.utilisateur_id = app_utilisateur() AND ur.role_id = n.role_id
                   AND (ur.agence_id IS NULL OR ur.agence_id = n.agence_id OR n.agence_id IS NULL)))
       )
$$;

CREATE FUNCTION public.notifications_lister(p_agence bigint, p_non_lues_seulement boolean DEFAULT false,
        p_limite integer DEFAULT 50)
    RETURNS TABLE(notification_id bigint, type_notification varchar, niveau varchar, titre varchar, message text,
                  agence_id bigint, commande_id bigint, livraison_id bigint, cree_le timestamptz, lue boolean)
    LANGUAGE sql STABLE
    AS $$
    SELECT n.id, n.type_notification, n.niveau, n.titre, n.message, n.agence_id, n.commande_id, n.livraison_id, n.cree_le,
           EXISTS (SELECT 1 FROM notification_lecture l WHERE l.notification_id = n.id AND l.utilisateur_id = app_utilisateur())
      FROM notifications_visibles(p_agence) n
     WHERE NOT p_non_lues_seulement
        OR NOT EXISTS (SELECT 1 FROM notification_lecture l WHERE l.notification_id = n.id AND l.utilisateur_id = app_utilisateur())
     ORDER BY n.cree_le DESC
     LIMIT GREATEST(LEAST(COALESCE(p_limite, 50), 500), 1)
$$;

-- Compteur de l'icône (EF-130)
CREATE FUNCTION public.notifications_non_lues(p_agence bigint) RETURNS integer
    LANGUAGE sql STABLE
    AS $$
    SELECT count(*)::integer
      FROM notifications_visibles(p_agence) n
     WHERE NOT EXISTS (SELECT 1 FROM notification_lecture l WHERE l.notification_id = n.id AND l.utilisateur_id = app_utilisateur())
$$;

CREATE FUNCTION public.notification_marquer_lue(p_notification bigint, p_agence bigint) RETURNS void
    LANGUAGE sql
    AS $$
    INSERT INTO notification_lecture (notification_id, utilisateur_id)
    SELECT n.id, app_utilisateur() FROM notifications_visibles(p_agence) n WHERE n.id = p_notification
    ON CONFLICT DO NOTHING
$$;

CREATE FUNCTION public.notifications_tout_marquer_lues(p_agence bigint) RETURNS integer
    LANGUAGE plpgsql
    AS $$
DECLARE n integer;
BEGIN
    INSERT INTO notification_lecture (notification_id, utilisateur_id)
    SELECT v.id, app_utilisateur() FROM notifications_visibles(p_agence) v
    ON CONFLICT DO NOTHING;
    GET DIAGNOSTICS n = ROW_COUNT;
    RETURN n;
END $$;

INSERT INTO schema_version (version, nom) VALUES (3, 'Notifications internes');
