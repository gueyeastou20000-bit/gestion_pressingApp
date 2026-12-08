-- =====================================================================
-- Pressing Manager : schéma complet de la base PostgreSQL « pressing »
-- Source unique de vérité pour toutes les branches.
-- Reconstitué le 29/11/2026 à partir de la sauvegarde partagée par l'équipe
-- (PostgreSQL 17.12) : 48 tables, 6 vues, 67 fonctions, 57 triggers.
-- À exécuter dans une base « pressing » VIDE, connecté en tant que postgres,
-- APRÈS 00_roles.sql. Ne modifiez pas ce fichier : ajoutez une migration.
-- =====================================================================

SET client_encoding = 'UTF8';
SET standard_conforming_strings = on;
SET check_function_bodies = false;
SET client_min_messages = warning;
SET search_path = public, pg_catalog;

BEGIN;

CREATE EXTENSION IF NOT EXISTS btree_gist WITH SCHEMA public;

COMMENT ON EXTENSION btree_gist IS 'support for indexing common datatypes in GiST';

CREATE EXTENSION IF NOT EXISTS pg_trgm WITH SCHEMA public;

COMMENT ON EXTENSION pg_trgm IS 'text similarity measurement and index searching based on trigrams';

CREATE EXTENSION IF NOT EXISTS pgcrypto WITH SCHEMA public;

COMMENT ON EXTENSION pgcrypto IS 'cryptographic functions';

CREATE FUNCTION public.ajuster_fidelite(p_client bigint, p_points integer, p_motif text) RETURNS void
    LANGUAGE plpgsql
    AS $$
DECLARE cl client%ROWTYPE; v_net integer;
BEGIN
    SELECT * INTO cl FROM client WHERE id = p_client FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Client introuvable.'; END IF;
    IF p_points IS NULL OR p_points = 0 THEN RAISE EXCEPTION 'L''ajustement doit être différent de zéro.'; END IF;
    IF p_motif IS NULL OR btrim(p_motif) = '' THEN RAISE EXCEPTION 'Le motif de l''ajustement est obligatoire.'; END IF;
    SELECT COALESCE(sum(points), 0) INTO v_net FROM mouvement_fidelite WHERE client_id = p_client;
    IF v_net + p_points < 0 THEN RAISE EXCEPTION 'Le compteur ne peut pas devenir négatif.'; END IF;
    INSERT INTO mouvement_fidelite (entreprise_id, client_id, agence_id, type_mouvement, points, motif, cree_par_id)
    VALUES (cl.entreprise_id, p_client, cl.agence_creation_id, 'AJUSTEMENT', p_points, btrim(p_motif),
            NULLIF(current_setting('app.utilisateur_id', true), '')::bigint);
    PERFORM attribuer_recompenses_client(p_client, NULL);
END $$;

CREATE FUNCTION public.annuler_livraison(p_livraison bigint, p_motif text) RETURNS void
    LANGUAGE plpgsql
    AS $$
DECLARE l livraison%ROWTYPE;
BEGIN
    SELECT * INTO l FROM livraison WHERE id = p_livraison FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Livraison introuvable.'; END IF;
    IF l.statut = 'ANNULEE' THEN RAISE EXCEPTION 'Cette livraison est déjà annulée.'; END IF;
    IF l.statut = 'LIVREE' THEN RAISE EXCEPTION 'Une livraison effectuée ne peut pas être annulée.'; END IF;
    IF p_motif IS NULL OR btrim(p_motif) = '' THEN RAISE EXCEPTION 'Le motif d''annulation est obligatoire.'; END IF;

    UPDATE livraison
       SET statut = 'ANNULEE', code_hash = NULL, tentatives = 0, motif_annulation = btrim(p_motif),
           annulee_le = now(), modifie_le = now()
     WHERE id = l.id;

    UPDATE email_sortant
       SET statut = 'ANNULE', derniere_erreur = 'Livraison annulée', donnees = donnees - 'code' - 'qr'
     WHERE livraison_id = l.id AND statut = 'EN_ATTENTE';
END $$;

CREATE FUNCTION public.assigner_livreur(p_livraison bigint, p_livreur bigint) RETURNS text
    LANGUAGE plpgsql
    AS $$
DECLARE l livraison%ROWTYPE; lv livreur%ROWTYPE; c commande%ROWTYPE; cl client%ROWTYPE;
        v_code text; v_mail bigint;
BEGIN
    SELECT * INTO l FROM livraison WHERE id = p_livraison FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Livraison introuvable.'; END IF;
    IF l.statut NOT IN ('DEMANDEE','ASSIGNEE') THEN
        RAISE EXCEPTION 'Cette livraison est déjà %.', lower(l.statut);
    END IF;
    SELECT * INTO lv FROM livreur WHERE id = p_livreur AND actif AND entreprise_id = l.entreprise_id;
    IF NOT FOUND THEN RAISE EXCEPTION 'Livreur introuvable ou inactif.'; END IF;
    IF NOT EXISTS (SELECT 1 FROM livreur_agence WHERE livreur_id = p_livreur AND agence_id = l.agence_id) THEN
        RAISE EXCEPTION 'Ce livreur n''est pas affecté à l''agence de cette livraison.';
    END IF;
    SELECT * INTO c  FROM commande WHERE id = l.commande_id;
    SELECT * INTO cl FROM client   WHERE id = c.client_id;

    -- Une réaffectation invalide l'ancien code : ses e-mails encore en attente ne doivent pas partir.
    UPDATE email_sortant
       SET statut = 'ANNULE', derniere_erreur = 'Remplacé par une nouvelle affectation', donnees = donnees - 'code' - 'qr'
     WHERE livraison_id = l.id AND statut = 'EN_ATTENTE' AND type_email IN ('LIVRAISON_QR_CLIENT', 'LIVRAISON_AFFECTATION_LIVREUR');

    v_code := lpad((('x' || encode(gen_random_bytes(4), 'hex'))::bit(32)::bigint % 1000000)::text, 6, '0');

    UPDATE livraison
       SET livreur_id = p_livreur, statut = 'ASSIGNEE', code_hash = crypt(v_code, gen_salt('bf', 8)),
           tentatives = 0, assignee_le = now(), modifie_le = now()
     WHERE id = p_livraison;

    v_mail := email_mettre_en_file(l.entreprise_id, l.agence_id, 'LIVRAISON_QR_CLIENT', cl.email,
        trim(concat_ws(' ', cl.prenom, cl.nom)), c.id, cl.id, l.id,
        jsonb_build_object('code', v_code,
                           'qr', 'PMLIV|' || l.id || '|' || v_code,
                           'numero', c.numero, 'livreur', lv.nom, 'adresse', l.adresse));

    PERFORM email_mettre_en_file(l.entreprise_id, l.agence_id, 'LIVRAISON_AFFECTATION_LIVREUR', lv.email, lv.nom,
        c.id, NULL, l.id,
        jsonb_build_object('numero', c.numero, 'adresse', l.adresse,
                           'client', trim(concat_ws(' ', cl.prenom, cl.nom))));

    RETURN CASE WHEN v_mail IS NULL THEN v_code ELSE NULL END;
END $$;

CREATE FUNCTION public.attribuer_recompenses_client(p_client bigint, p_commande bigint DEFAULT NULL::bigint) RETURNS integer
    LANGUAGE plpgsql
    AS $$
DECLARE cl client%ROWTYPE; r regle_fidelite%ROWTYPE;
        v_net integer; v_dues integer; v_deja integer; v_rang integer; v_cree integer := 0;
        v_id bigint; v_expire timestamptz; v_agence bigint;
BEGIN
    SELECT * INTO cl FROM client WHERE id = p_client FOR UPDATE;
    IF NOT FOUND THEN RETURN 0; END IF;
    SELECT * INTO r FROM regle_fidelite WHERE entreprise_id = cl.entreprise_id AND actif;
    IF NOT FOUND THEN RETURN 0; END IF;

    SELECT COALESCE(sum(points), 0) INTO v_net FROM mouvement_fidelite WHERE client_id = p_client;
    v_dues := GREATEST(v_net, 0) / r.seuil_commandes;
    SELECT count(*) INTO v_deja FROM recompense_client WHERE client_id = p_client AND statut <> 'ANNULEE';
    SELECT COALESCE(max(rang), 0) INTO v_rang FROM recompense_client WHERE client_id = p_client;
    SELECT agence_id INTO v_agence FROM commande WHERE id = p_commande;
    v_agence := COALESCE(v_agence, cl.agence_creation_id);
    v_expire := now() + make_interval(days => r.validite_jours);

    WHILE v_deja < v_dues LOOP
        v_rang := v_rang + 1;
        INSERT INTO recompense_client (entreprise_id, client_id, regle_id, rang, type_recompense, valeur, devise_code,
                                       expire_le, commande_declencheur_id, agence_obtention_id)
        VALUES (cl.entreprise_id, p_client, r.id, v_rang, r.type_recompense, r.valeur, r.devise_code,
                v_expire, p_commande, v_agence)
        RETURNING id INTO v_id;
        v_deja := v_deja + 1;
        v_cree := v_cree + 1;
        PERFORM email_mettre_en_file(cl.entreprise_id, v_agence, 'RECOMPENSE_FIDELITE', cl.email,
            trim(concat_ws(' ', cl.prenom, cl.nom)), NULL, cl.id, NULL,
            jsonb_build_object('type', r.type_recompense, 'valeur', r.valeur, 'devise', r.devise_code,
                               'seuil', r.seuil_commandes, 'expire', v_expire));
    END LOOP;
    RETURN v_cree;
END $$;

CREATE FUNCTION public.audit_trace() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
DECLARE
    v_old  jsonb;
    v_new  jsonb;
    v_base jsonb;
BEGIN
    IF TG_OP IN ('UPDATE','DELETE') THEN v_old := to_jsonb(OLD); END IF;
    IF TG_OP IN ('INSERT','UPDATE') THEN v_new := to_jsonb(NEW); END IF;

    IF TG_OP = 'UPDATE' AND v_old = v_new THEN
        RETURN NULL;
    END IF;

    -- Changement de mot de passe : on le signale sans jamais stocker le hash
    IF TG_TABLE_NAME = 'utilisateur' AND TG_OP = 'UPDATE'
       AND v_old->>'mot_de_passe_hash' IS DISTINCT FROM v_new->>'mot_de_passe_hash' THEN
        v_new := v_new || '{"mot_de_passe_modifie": true}'::jsonb;
    END IF;

    -- Jamais de secret ni de binaire volumineux dans le journal
    v_old := v_old - ARRAY['mot_de_passe_hash','logo'];
    v_new := v_new - ARRAY['mot_de_passe_hash','logo'];

    v_base := COALESCE(v_new, v_old);

    INSERT INTO journal_audit (entreprise_id, agence_id, utilisateur_id, action, table_nom,
                               enregistrement_id, anciennes_valeurs, nouvelles_valeurs, nom_poste)
    VALUES (
        CASE WHEN TG_TABLE_NAME = 'entreprise' THEN (v_base->>'id')::bigint
             ELSE (v_base->>'entreprise_id')::bigint END,
        CASE WHEN TG_TABLE_NAME = 'agence' THEN (v_base->>'id')::bigint
             ELSE (v_base->>'agence_id')::bigint END,
        NULLIF(current_setting('app.utilisateur_id', true), '')::bigint,
        TG_OP,
        TG_TABLE_NAME,
        v_base->>'id',
        v_old,
        v_new,
        NULLIF(current_setting('app.nom_poste', true), '')
    );
    RETURN NULL;
END;
$$;

CREATE FUNCTION public.auth_agences_utilisateur(p_utilisateur bigint) RETURNS TABLE(agence_id bigint, code character varying, nom character varying)
    LANGUAGE plpgsql STABLE SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
DECLARE u utilisateur%ROWTYPE;
BEGIN
    SELECT * INTO u FROM utilisateur WHERE id = p_utilisateur AND actif;
    IF NOT FOUND OR u.est_admin_plateforme THEN RETURN; END IF;
    IF auth_est_proprietaire(p_utilisateur) THEN
        RETURN QUERY SELECT a.id, a.code::varchar, a.nom::varchar FROM agence a WHERE a.entreprise_id = u.entreprise_id AND a.actif ORDER BY a.nom;
    ELSE
        RETURN QUERY SELECT a.id, a.code::varchar, a.nom::varchar FROM utilisateur_agence ua JOIN agence a ON a.id = ua.agence_id
                      WHERE ua.utilisateur_id = p_utilisateur AND a.actif AND a.entreprise_id = u.entreprise_id ORDER BY a.nom;
    END IF;
END $$;

REVOKE ALL ON FUNCTION public.auth_agences_utilisateur(p_utilisateur bigint) FROM PUBLIC;

GRANT ALL ON FUNCTION public.auth_agences_utilisateur(p_utilisateur bigint) TO pressing_app;

CREATE FUNCTION public.auth_changer_mot_de_passe(p_utilisateur_id bigint, p_nouveau_hash text) RETURNS void
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $_$
BEGIN
    IF p_nouveau_hash IS NULL OR length(p_nouveau_hash) < 40 THEN
        RAISE EXCEPTION 'Empreinte de mot de passe invalide.';
    END IF;
    UPDATE utilisateur SET mot_de_passe_hash = p_nouveau_hash, doit_changer_mot_de_passe = false WHERE id = p_utilisateur_id;
    IF NOT FOUND THEN RAISE EXCEPTION 'Utilisateur introuvable.'; END IF;
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema='public' AND table_name='utilisateur' AND column_name='modifie_le') THEN
        EXECUTE 'UPDATE utilisateur SET modifie_le = now() WHERE id = $1' USING p_utilisateur_id;
    END IF;
END $_$;

REVOKE ALL ON FUNCTION public.auth_changer_mot_de_passe(p_utilisateur_id bigint, p_nouveau_hash text) FROM PUBLIC;

GRANT ALL ON FUNCTION public.auth_changer_mot_de_passe(p_utilisateur_id bigint, p_nouveau_hash text) TO pressing_app;

CREATE FUNCTION public.auth_enregistrer_echec(p_utilisateur_id bigint, p_login text, p_poste text, p_ip text) RETURNS TABLE(tentatives_restantes integer, verrouille_jusqua timestamp with time zone)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
DECLARE u utilisateur%ROWTYPE; v_max integer; v_min integer; v_n integer; v_lock timestamptz;
BEGIN
    SELECT * INTO u FROM utilisateur x WHERE x.id = p_utilisateur_id FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Utilisateur introuvable.'; END IF;
    v_max := parametre_entier(u.entreprise_id, NULL, 'auth_max_echecs', 5);
    v_min := parametre_entier(u.entreprise_id, NULL, 'auth_verrouillage_minutes', 15);
    v_n := COALESCE(u.nb_echecs_connexion, 0) + 1;
    v_lock := NULL;
    IF v_n >= v_max THEN v_lock := now() + make_interval(mins => v_min); END IF;
    UPDATE utilisateur x SET nb_echecs_connexion = v_n, verrouille_jusqua = COALESCE(v_lock, x.verrouille_jusqua) WHERE x.id = u.id;
    INSERT INTO journal_connexion (utilisateur_id, entreprise_id, nom_utilisateur_saisi, succes, motif_echec, nom_poste, adresse_ip, date_heure)
    VALUES (u.id, u.entreprise_id, left(btrim(COALESCE(p_login, '')), 60), false,
            CASE WHEN v_lock IS NOT NULL THEN 'MOT_DE_PASSE_INCORRECT_VERROUILLAGE' ELSE 'MOT_DE_PASSE_INCORRECT' END,
            left(p_poste, 100), left(p_ip, 45), now());
    RETURN QUERY SELECT GREATEST(v_max - v_n, 0), v_lock;
END $$;

REVOKE ALL ON FUNCTION public.auth_enregistrer_echec(p_utilisateur_id bigint, p_login text, p_poste text, p_ip text) FROM PUBLIC;

GRANT ALL ON FUNCTION public.auth_enregistrer_echec(p_utilisateur_id bigint, p_login text, p_poste text, p_ip text) TO pressing_app;

CREATE FUNCTION public.auth_enregistrer_succes(p_utilisateur_id bigint, p_login text, p_poste text, p_ip text) RETURNS void
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
DECLARE v_ent bigint;
BEGIN
    UPDATE utilisateur SET nb_echecs_connexion = 0, verrouille_jusqua = NULL, derniere_connexion = now()
     WHERE id = p_utilisateur_id RETURNING entreprise_id INTO v_ent;
    IF NOT FOUND THEN RAISE EXCEPTION 'Utilisateur introuvable.'; END IF;
    INSERT INTO journal_connexion (utilisateur_id, entreprise_id, nom_utilisateur_saisi, succes, motif_echec, nom_poste, adresse_ip, date_heure)
    VALUES (p_utilisateur_id, v_ent, left(btrim(COALESCE(p_login, '')), 60), true, NULL, left(p_poste, 100), left(p_ip, 45), now());
END $$;

REVOKE ALL ON FUNCTION public.auth_enregistrer_succes(p_utilisateur_id bigint, p_login text, p_poste text, p_ip text) FROM PUBLIC;

GRANT ALL ON FUNCTION public.auth_enregistrer_succes(p_utilisateur_id bigint, p_login text, p_poste text, p_ip text) TO pressing_app;

CREATE FUNCTION public.auth_est_proprietaire(p_utilisateur bigint) RETURNS boolean
    LANGUAGE sql STABLE SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
    SELECT EXISTS (SELECT 1 FROM utilisateur_role ur JOIN role r ON r.id = ur.role_id
                    WHERE ur.utilisateur_id = p_utilisateur AND r.code = 'PROPRIETAIRE' AND r.est_systeme)
$$;

REVOKE ALL ON FUNCTION public.auth_est_proprietaire(p_utilisateur bigint) FROM PUBLIC;

GRANT ALL ON FUNCTION public.auth_est_proprietaire(p_utilisateur bigint) TO pressing_app;

CREATE FUNCTION public.auth_livreur_utilisateur(p_utilisateur bigint) RETURNS bigint
    LANGUAGE sql STABLE SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
    SELECT id FROM livreur WHERE utilisateur_id = p_utilisateur AND actif
$$;

REVOKE ALL ON FUNCTION public.auth_livreur_utilisateur(p_utilisateur bigint) FROM PUBLIC;

GRANT ALL ON FUNCTION public.auth_livreur_utilisateur(p_utilisateur bigint) TO pressing_app;

CREATE FUNCTION public.auth_permissions_agence(p_utilisateur bigint, p_agence bigint DEFAULT NULL::bigint) RETURNS TABLE(code character varying)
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
         ORDER BY 1;
END $$;

REVOKE ALL ON FUNCTION public.auth_permissions_agence(p_utilisateur bigint, p_agence bigint) FROM PUBLIC;

GRANT ALL ON FUNCTION public.auth_permissions_agence(p_utilisateur bigint, p_agence bigint) TO pressing_app;

CREATE FUNCTION public.auth_reinitialiser_mot_de_passe(p_utilisateur_id bigint, p_hash_provisoire text) RETURNS void
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $_$
BEGIN
    IF p_hash_provisoire IS NULL OR length(p_hash_provisoire) < 40 THEN
        RAISE EXCEPTION 'Empreinte de mot de passe invalide.';
    END IF;
    UPDATE utilisateur SET mot_de_passe_hash = p_hash_provisoire, doit_changer_mot_de_passe = true,
           nb_echecs_connexion = 0, verrouille_jusqua = NULL
     WHERE id = p_utilisateur_id;
    IF NOT FOUND THEN RAISE EXCEPTION 'Utilisateur introuvable.'; END IF;
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema='public' AND table_name='utilisateur' AND column_name='modifie_le') THEN
        EXECUTE 'UPDATE utilisateur SET modifie_le = now() WHERE id = $1' USING p_utilisateur_id;
    END IF;
END $_$;

REVOKE ALL ON FUNCTION public.auth_reinitialiser_mot_de_passe(p_utilisateur_id bigint, p_hash_provisoire text) FROM PUBLIC;

GRANT ALL ON FUNCTION public.auth_reinitialiser_mot_de_passe(p_utilisateur_id bigint, p_hash_provisoire text) TO pressing_app;

CREATE FUNCTION public.auth_tenter_connexion(p_login text, p_poste text, p_ip text) RETURNS TABLE(utilisateur_id bigint, nom_utilisateur character varying, nom_complet text, mot_de_passe_hash text, entreprise_id bigint, est_admin_plateforme boolean, doit_changer_mot_de_passe boolean, actif boolean, est_verrouille boolean, verrouille_jusqua timestamp with time zone, tentatives_restantes integer)
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
DECLARE u utilisateur%ROWTYPE; v_max integer; v_login text;
BEGIN
    v_login := btrim(COALESCE(p_login, ''));
    SELECT * INTO u FROM utilisateur x WHERE lower(x.nom_utilisateur) = lower(v_login) FOR UPDATE;

    IF NOT FOUND THEN
        INSERT INTO journal_connexion (utilisateur_id, entreprise_id, nom_utilisateur_saisi, succes, motif_echec, nom_poste, adresse_ip, date_heure)
        VALUES (NULL, NULL, left(v_login, 60), false, 'IDENTIFIANT_INCONNU', left(p_poste, 100), left(p_ip, 45), now());
        RETURN;   -- aucune ligne : le C# affiche le même message qu'un mauvais mot de passe
    END IF;

    v_max := parametre_entier(u.entreprise_id, NULL, 'auth_max_echecs', 5);

    -- Un verrouillage échu remet le compteur à zéro.
    IF u.verrouille_jusqua IS NOT NULL AND u.verrouille_jusqua <= now() THEN
        UPDATE utilisateur x SET nb_echecs_connexion = 0, verrouille_jusqua = NULL WHERE x.id = u.id;
        u.nb_echecs_connexion := 0; u.verrouille_jusqua := NULL;
    END IF;

    IF NOT u.actif THEN
        INSERT INTO journal_connexion (utilisateur_id, entreprise_id, nom_utilisateur_saisi, succes, motif_echec, nom_poste, adresse_ip, date_heure)
        VALUES (u.id, u.entreprise_id, left(v_login, 60), false, 'COMPTE_DESACTIVE', left(p_poste, 100), left(p_ip, 45), now());
        RETURN QUERY SELECT u.id, u.nom_utilisateur, trim(concat_ws(' ', u.prenom, u.nom)), NULL::text, u.entreprise_id,
                            u.est_admin_plateforme, u.doit_changer_mot_de_passe, false, false, NULL::timestamptz, 0;
        RETURN;
    END IF;

    IF u.verrouille_jusqua IS NOT NULL AND u.verrouille_jusqua > now() THEN
        INSERT INTO journal_connexion (utilisateur_id, entreprise_id, nom_utilisateur_saisi, succes, motif_echec, nom_poste, adresse_ip, date_heure)
        VALUES (u.id, u.entreprise_id, left(v_login, 60), false, 'COMPTE_VERROUILLE', left(p_poste, 100), left(p_ip, 45), now());
        RETURN QUERY SELECT u.id, u.nom_utilisateur, trim(concat_ws(' ', u.prenom, u.nom)), NULL::text, u.entreprise_id,
                            u.est_admin_plateforme, u.doit_changer_mot_de_passe, true, true, u.verrouille_jusqua, 0;
        RETURN;
    END IF;

    RETURN QUERY SELECT u.id, u.nom_utilisateur, trim(concat_ws(' ', u.prenom, u.nom)), u.mot_de_passe_hash, u.entreprise_id,
                        u.est_admin_plateforme, u.doit_changer_mot_de_passe, true, false, NULL::timestamptz,
                        GREATEST(v_max - u.nb_echecs_connexion, 0);
END $$;

REVOKE ALL ON FUNCTION public.auth_tenter_connexion(p_login text, p_poste text, p_ip text) FROM PUBLIC;

GRANT ALL ON FUNCTION public.auth_tenter_connexion(p_login text, p_poste text, p_ip text) TO pressing_app;

CREATE FUNCTION public.caisse_verifier_session() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
DECLARE
    v_sess session_caisse%ROWTYPE;
BEGIN
    IF NEW.session_caisse_id IS NOT NULL THEN
        SELECT * INTO v_sess FROM session_caisse WHERE id = NEW.session_caisse_id FOR SHARE;
        IF NOT FOUND OR v_sess.statut <> 'OUVERTE' THEN
            RAISE EXCEPTION 'La session de caisse % n''est pas ouverte', NEW.session_caisse_id;
        END IF;
        IF v_sess.agence_id <> NEW.agence_id THEN
            RAISE EXCEPTION 'La session de caisse appartient à une autre agence';
        END IF;
    END IF;
    RETURN NEW;
END;
$$;

CREATE FUNCTION public.calculer_solde_theorique(p_session_id bigint) RETURNS numeric
    LANGUAGE sql STABLE
    AS $$
    SELECT s.fond_initial
         + COALESCE((SELECT SUM(CASE WHEN p.type_operation = 'PAIEMENT' THEN p.montant ELSE -p.montant END)
                       FROM paiement p
                       JOIN moyen_paiement m ON m.id = p.moyen_paiement_id
                      WHERE p.session_caisse_id = s.id AND m.est_especes), 0)
         + COALESCE((SELECT SUM(CASE WHEN mc.type_mouvement = 'ENTREE' THEN mc.montant ELSE -mc.montant END)
                       FROM mouvement_caisse mc
                      WHERE mc.session_caisse_id = s.id), 0)
         - COALESCE((SELECT SUM(d.montant)
                       FROM depense d
                      WHERE d.session_caisse_id = s.id AND NOT d.annulee), 0)
      FROM session_caisse s
     WHERE s.id = p_session_id;
$$;

CREATE FUNCTION public.cloturer_session_caisse(p_session_id bigint, p_montant_compte numeric, p_utilisateur_id bigint, p_observations text DEFAULT NULL::text) RETURNS numeric
    LANGUAGE plpgsql
    AS $$
DECLARE
    v_theorique numeric;
BEGIN
    PERFORM 1 FROM session_caisse WHERE id = p_session_id AND statut = 'OUVERTE' FOR UPDATE;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Session % introuvable ou déjà clôturée', p_session_id;
    END IF;

    v_theorique := calculer_solde_theorique(p_session_id);

    UPDATE session_caisse
       SET statut = 'CLOTUREE',
           cloturee_le = now(),
           cloture_par_id = p_utilisateur_id,
           solde_theorique = v_theorique,
           montant_compte = p_montant_compte,
           observations_cloture = p_observations
     WHERE id = p_session_id;

    RETURN p_montant_compte - v_theorique;
END;
$$;

CREATE FUNCTION public.commande_calculer_total() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
BEGIN
    NEW.montant_total := NEW.sous_total - NEW.montant_remise + NEW.montant_taxe;
    RETURN NEW;
END;
$$;

CREATE FUNCTION public.commande_fidelite() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
BEGIN
    PERFORM fidelite_evaluer_commande(NEW.id);
    RETURN NULL;
END $$;

CREATE FUNCTION public.commande_interdire_suppression() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
BEGIN
    RAISE EXCEPTION 'Suppression interdite : annulez la commande % au lieu de la supprimer', OLD.numero;
END;
$$;

CREATE FUNCTION public.commande_mail_prete() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
DECLARE cl client%ROWTYPE; a agence%ROWTYPE;
BEGIN
    SELECT * INTO cl FROM client WHERE id = NEW.client_id;
    SELECT * INTO a FROM agence WHERE id = NEW.agence_id;
    PERFORM email_mettre_en_file(NEW.entreprise_id, NEW.agence_id, 'COMMANDE_PRETE', cl.email,
        trim(concat_ws(' ', cl.prenom, cl.nom)), NEW.id, cl.id, NULL,
        jsonb_build_object('numero', NEW.numero, 'agence', a.nom, 'agence_telephone', a.telephone,
                           'whatsapp', regexp_replace(COALESCE(a.telephone, ''), '[^0-9]', '', 'g'),
                           'total', NEW.montant_total, 'devise', NEW.devise_code));
    RETURN NULL;
END $$;

CREATE FUNCTION public.commande_verifier_paiements() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
DECLARE
    v_net numeric;
BEGIN
    IF NEW.montant_total < OLD.montant_total
       OR (NEW.statut = 'ANNULEE' AND OLD.statut <> 'ANNULEE') THEN

        SELECT COALESCE(SUM(CASE WHEN type_operation = 'PAIEMENT' THEN montant ELSE -montant END), 0)
          INTO v_net FROM paiement WHERE commande_id = NEW.id;

        IF NEW.statut = 'ANNULEE' AND OLD.statut <> 'ANNULEE' AND v_net > 0 THEN
            RAISE EXCEPTION 'Annulation impossible : la commande % a % encaissé. Effectuez d''abord le remboursement.',
                NEW.numero, v_net;
        END IF;
        IF NEW.montant_total < v_net THEN
            RAISE EXCEPTION 'Le nouveau total (%) est inférieur au montant déjà encaissé (%) sur la commande %',
                NEW.montant_total, v_net, NEW.numero;
        END IF;
    END IF;
    RETURN NEW;
END;
$$;

CREATE FUNCTION public.confirmer_livraison(p_livraison bigint, p_code text, p_receptionnaire text, p_signature bytea DEFAULT NULL::bytea, p_autoriser_solde boolean DEFAULT false, p_motif text DEFAULT NULL::text) RETURNS text
    LANGUAGE plpgsql
    AS $$
DECLARE l livraison%ROWTYPE; c commande%ROWTYPE; v_max integer; v_reste numeric; v_mode text;
BEGIN
    SELECT * INTO l FROM livraison WHERE id = p_livraison FOR UPDATE;
    IF NOT FOUND THEN RETURN 'INTROUVABLE'; END IF;
    IF l.statut = 'LIVREE' THEN RETURN 'DEJA_LIVREE'; END IF;
    IF l.statut <> 'ASSIGNEE' THEN RETURN 'NON_CONFIRMABLE'; END IF;
    IF l.assignee_le + make_interval(hours => parametre_entier(l.entreprise_id, l.agence_id, 'livraison_delai_heures', 24)) <= now() THEN
        RETURN 'EXPIREE';
    END IF;
    IF p_receptionnaire IS NULL OR btrim(p_receptionnaire) = '' THEN RETURN 'RECEPTIONNAIRE_REQUIS'; END IF;

    -- Preuve : le code (6 chiffres) OU une signature.
    IF p_code IS NOT NULL AND btrim(p_code) <> '' THEN
        v_max := parametre_entier(l.entreprise_id, l.agence_id, 'livraison_max_tentatives', 5);
        IF l.tentatives >= v_max THEN RETURN 'BLOQUEE'; END IF;
        IF l.code_hash IS NULL OR l.code_hash <> crypt(btrim(p_code), l.code_hash) THEN
            UPDATE livraison SET tentatives = tentatives + 1, modifie_le = now() WHERE id = l.id;
            RETURN CASE WHEN l.tentatives + 1 >= v_max THEN 'BLOQUEE' ELSE 'CODE_INCORRECT' END;
        END IF;
        v_mode := 'CODE';
    ELSIF p_signature IS NOT NULL AND length(p_signature) > 0 THEN
        v_mode := 'SIGNATURE';
    ELSE
        RETURN 'PREUVE_REQUISE';
    END IF;

    -- La commande doit être prête (« TERMINEE » dans cette base) : RG-54, RG-26.
    SELECT * INTO c FROM commande WHERE id = l.commande_id FOR UPDATE;
    IF c.statut <> 'TERMINEE' THEN RETURN 'COMMANDE_NON_PRETE'; END IF;

    -- Solde nul, sauf autorisation avec motif : RG-27, EF-106.
    SELECT solde_restant INTO v_reste FROM v_commande_solde WHERE numero = c.numero;
    IF COALESCE(v_reste, 0) > 0 THEN
        IF NOT p_autoriser_solde OR p_motif IS NULL OR btrim(p_motif) = '' THEN
            RETURN 'SOLDE_NON_REGLE';
        END IF;
    END IF;

    UPDATE livraison
       SET statut = 'LIVREE', livree_le = now(), modifie_le = now(),
           nom_receptionnaire = btrim(p_receptionnaire), mode_confirmation = v_mode,
           signature = CASE WHEN v_mode = 'SIGNATURE' THEN p_signature END,
           motif_remise_solde = CASE WHEN COALESCE(v_reste, 0) > 0 THEN btrim(p_motif) END
     WHERE id = l.id;
    UPDATE commande SET statut = 'LIVREE', date_livraison = now() WHERE id = c.id;
    RETURN 'OK';
END $$;

CREATE FUNCTION public.demander_livraison(p_commande bigint, p_zone bigint, p_adresse text, p_quartier text DEFAULT NULL::text, p_point_repere text DEFAULT NULL::text, p_telephone text DEFAULT NULL::text, p_indications text DEFAULT NULL::text, p_date_souhaitee date DEFAULT NULL::date, p_creneau bigint DEFAULT NULL::bigint, p_prix_exceptionnel numeric DEFAULT NULL::numeric, p_motif_tarif text DEFAULT NULL::text) RETURNS bigint
    LANGUAGE plpgsql
    AS $$
DECLARE c commande%ROWTYPE; z zone_livraison%ROWTYPE; t record; cr creneau_livraison%ROWTYPE;
        v_prix numeric; v_devise varchar; v_type text := 'NORMAL'; v_motif text; v_id bigint;
BEGIN
    SELECT * INTO c FROM commande WHERE id = p_commande;
    IF NOT FOUND THEN RAISE EXCEPTION 'Commande introuvable.'; END IF;
    SELECT * INTO z FROM zone_livraison WHERE id = p_zone AND actif;
    IF NOT FOUND OR z.entreprise_id <> c.entreprise_id THEN
        RAISE EXCEPTION 'Zone de livraison invalide pour cette commande.';
    END IF;
    IF z.agence_id IS NOT NULL AND z.agence_id <> c.agence_id THEN
        RAISE EXCEPTION 'Cette zone de livraison n''est pas disponible dans l''agence de la commande.';
    END IF;
    IF c.statut IN ('ANNULEE','LIVREE') THEN
        RAISE EXCEPTION 'Une commande % ne peut pas être livrée à domicile.', lower(c.statut);
    END IF;
    IF EXISTS (SELECT 1 FROM livraison x WHERE x.commande_id = c.id AND x.statut IN ('DEMANDEE','ASSIGNEE','LIVREE')) THEN
        RAISE EXCEPTION 'Cette commande a déjà une livraison active (EF-90).';
    END IF;
    IF p_adresse IS NULL OR btrim(p_adresse) = '' THEN
        RAISE EXCEPTION 'L''adresse de livraison est obligatoire.';
    END IF;
    IF p_date_souhaitee IS NOT NULL AND p_date_souhaitee < current_date THEN
        RAISE EXCEPTION 'La date de livraison souhaitée ne peut pas être dans le passé.';
    END IF;
    IF p_creneau IS NOT NULL THEN
        SELECT * INTO cr FROM creneau_livraison WHERE id = p_creneau AND actif AND entreprise_id = c.entreprise_id;
        IF NOT FOUND THEN RAISE EXCEPTION 'Créneau de livraison invalide.'; END IF;
    END IF;

    SELECT * INTO t FROM tarif_livraison_courant(p_zone);
    IF t.prix IS NULL THEN
        RAISE EXCEPTION 'Aucun tarif de livraison en vigueur pour la zone « % ».', z.nom;
    END IF;
    IF t.devise_code <> c.devise_code THEN
        RAISE EXCEPTION 'La devise du tarif de livraison (%) diffère de celle de la commande (%).', t.devise_code, c.devise_code;
    END IF;
    v_prix := t.prix; v_devise := t.devise_code;

    IF p_prix_exceptionnel IS NOT NULL THEN
        IF p_prix_exceptionnel < 0 THEN RAISE EXCEPTION 'Le tarif exceptionnel ne peut pas être négatif.'; END IF;
        IF p_motif_tarif IS NULL OR btrim(p_motif_tarif) = '' THEN RAISE EXCEPTION 'Le motif du tarif exceptionnel est obligatoire.'; END IF;
        v_prix := p_prix_exceptionnel; v_type := 'EXCEPTIONNEL'; v_motif := btrim(p_motif_tarif);
    ELSIF t.seuil_gratuite IS NOT NULL AND COALESCE(c.sous_total, 0) >= t.seuil_gratuite THEN
        v_prix := 0; v_type := 'GRATUIT_SEUIL'; v_motif := 'Prestations >= ' || t.seuil_gratuite;
    END IF;

    INSERT INTO livraison (entreprise_id, agence_id, commande_id, zone_id, adresse, prix, devise_code,
                           quartier, point_repere, telephone_contact, indications, date_souhaitee, creneau_id, type_tarif, motif_tarif)
    VALUES (c.entreprise_id, c.agence_id, c.id, p_zone, btrim(p_adresse), v_prix, v_devise,
            NULLIF(btrim(p_quartier), ''), NULLIF(btrim(p_point_repere), ''), NULLIF(btrim(p_telephone), ''),
            NULLIF(btrim(p_indications), ''), p_date_souhaitee, p_creneau, v_type, v_motif)
    RETURNING id INTO v_id;
    RETURN v_id;
END $$;

CREATE FUNCTION public.demarrer_livraison(p_livraison bigint) RETURNS void
    LANGUAGE plpgsql
    AS $$
DECLARE l livraison%ROWTYPE; c commande%ROWTYPE;
BEGIN
    SELECT * INTO l FROM livraison WHERE id = p_livraison FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Livraison introuvable.'; END IF;
    IF l.statut <> 'ASSIGNEE' THEN RAISE EXCEPTION 'Seule une livraison assignée à un livreur peut démarrer.'; END IF;
    IF l.depart_le IS NOT NULL THEN RAISE EXCEPTION 'Cette livraison est déjà en cours.'; END IF;
    SELECT * INTO c FROM commande WHERE id = l.commande_id;
    IF c.statut <> 'TERMINEE' THEN RAISE EXCEPTION 'La commande n''est pas prête : la livraison ne peut pas démarrer.'; END IF;
    UPDATE livraison SET depart_le = now(), modifie_le = now() WHERE id = l.id;
END $$;

CREATE FUNCTION public.email_marquer_echec(p_id bigint, p_erreur text) RETURNS void
    LANGUAGE plpgsql
    AS $$
DECLARE e email_sortant%ROWTYPE; v_max integer; v_n integer;
BEGIN
    SELECT * INTO e FROM email_sortant WHERE id = p_id FOR UPDATE;
    IF NOT FOUND THEN RETURN; END IF;
    v_max := parametre_entier(e.entreprise_id, e.agence_id, 'email_max_tentatives', 5);
    v_n := e.tentatives + 1;
    UPDATE email_sortant
       SET tentatives          = v_n,
           derniere_erreur     = left(p_erreur, 1000),
           statut              = CASE WHEN v_n >= v_max THEN 'ECHEC' ELSE 'EN_ATTENTE' END,
           prochaine_tentative = now() + make_interval(mins => (ARRAY[1, 5, 15, 60, 360])[LEAST(v_n, 5)])
     WHERE id = p_id;
END $$;

CREATE FUNCTION public.email_marquer_envoye(p_id bigint) RETURNS void
    LANGUAGE sql
    AS $$
    UPDATE email_sortant
       SET statut = 'ENVOYE', envoye_le = now(), derniere_erreur = NULL,
           donnees = donnees - 'code' - 'qr'
     WHERE id = p_id
$$;

CREATE FUNCTION public.email_mettre_en_file(p_entreprise bigint, p_agence bigint, p_type text, p_email text, p_nom text, p_commande bigint, p_client bigint, p_livraison bigint, p_donnees jsonb) RETURNS bigint
    LANGUAGE plpgsql
    AS $$
DECLARE v_id bigint; v_ok boolean;
BEGIN
    IF p_email IS NULL OR btrim(p_email) = '' THEN
        RETURN NULL;
    END IF;
    IF p_client IS NOT NULL THEN
        SELECT consentement_email INTO v_ok FROM client WHERE id = p_client;
        IF v_ok IS NOT TRUE THEN
            RETURN NULL;   -- pas de consentement : aucun e-mail
        END IF;
    END IF;
    INSERT INTO email_sortant (entreprise_id, agence_id, type_email, destinataire_email, destinataire_nom,
                               commande_id, client_id, livraison_id, donnees)
    VALUES (p_entreprise, p_agence, p_type, btrim(p_email), p_nom, p_commande, p_client, p_livraison,
            COALESCE(p_donnees, '{}'::jsonb))
    ON CONFLICT DO NOTHING
    RETURNING id INTO v_id;
    RETURN v_id;
END $$;

CREATE FUNCTION public.email_renvoyer(p_id bigint) RETURNS void
    LANGUAGE plpgsql
    AS $$
BEGIN
    UPDATE email_sortant
       SET statut = 'EN_ATTENTE', tentatives = 0, prochaine_tentative = now(), derniere_erreur = NULL
     WHERE id = p_id AND statut = 'ECHEC';
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Seul un e-mail en échec peut être renvoyé manuellement.';
    END IF;
END $$;

CREATE FUNCTION public.email_reporter(p_id bigint, p_minutes integer, p_raison text) RETURNS void
    LANGUAGE sql
    AS $$
    UPDATE email_sortant
       SET prochaine_tentative = now() + make_interval(mins => GREATEST(COALESCE(p_minutes, 1), 1)),
           derniere_erreur     = left(p_raison, 1000)
     WHERE id = p_id AND statut = 'EN_ATTENTE'
$$;

CREATE FUNCTION public.entreprise_apres_creation() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
BEGIN
    PERFORM initialiser_entreprise(NEW.id);
    RETURN NULL;
END;
$$;

CREATE FUNCTION public.expirer_livraisons() RETURNS integer
    LANGUAGE plpgsql
    AS $$
DECLARE n integer;
BEGIN
    UPDATE livraison l
       SET statut = 'NON_LIVREE', motif_echec = 'EXPIREE : non confirmée dans le délai', motif_echec_code = 'EXPIREE',
           code_hash = NULL, modifie_le = now()
     WHERE l.statut = 'ASSIGNEE'
       AND l.assignee_le + make_interval(hours => parametre_entier(l.entreprise_id, l.agence_id, 'livraison_delai_heures', 24)) <= now();
    GET DIAGNOSTICS n = ROW_COUNT;
    RETURN n;
END $$;

CREATE FUNCTION public.expirer_recompenses() RETURNS integer
    LANGUAGE plpgsql
    AS $$
DECLARE n integer;
BEGIN
    UPDATE recompense_client SET statut = 'EXPIREE' WHERE statut = 'DISPONIBLE' AND expire_le <= now();
    GET DIAGNOSTICS n = ROW_COUNT;
    RETURN n;
END $$;

CREATE FUNCTION public.fidelite_evaluer_commande(p_commande bigint) RETURNS void
    LANGUAGE plpgsql
    AS $$
DECLARE c commande%ROWTYPE; r regle_fidelite%ROWTYPE; v_net numeric; v_reste numeric; v_gain boolean; v_annul boolean;
BEGIN
    SELECT * INTO c FROM commande WHERE id = p_commande;
    IF NOT FOUND OR c.client_id IS NULL THEN RETURN; END IF;
    PERFORM 1 FROM client WHERE id = c.client_id FOR UPDATE;
    SELECT net_paye, solde_restant INTO v_net, v_reste FROM v_commande_solde WHERE numero = c.numero;
    SELECT EXISTS (SELECT 1 FROM mouvement_fidelite WHERE commande_id = c.id AND type_mouvement = 'GAIN') INTO v_gain;
    SELECT EXISTS (SELECT 1 FROM mouvement_fidelite WHERE commande_id = c.id AND type_mouvement = 'ANNULATION') INTO v_annul;

    IF v_gain AND NOT v_annul THEN
        IF c.statut = 'ANNULEE' OR COALESCE(v_net, 0) <= 0 THEN
            INSERT INTO mouvement_fidelite (entreprise_id, client_id, commande_id, agence_id, type_mouvement, points, motif)
            VALUES (c.entreprise_id, c.client_id, c.id, c.agence_id, 'ANNULATION', -1,
                    'Commande annulée ou intégralement remboursée');
            UPDATE recompense_client
               SET statut = 'ANNULEE', motif_annulation = 'Commande ' || c.numero || ' annulée ou remboursée'
             WHERE commande_declencheur_id = c.id AND statut = 'DISPONIBLE';
        END IF;
    ELSIF NOT v_gain AND c.statut = 'LIVREE' AND COALESCE(v_reste, 0) <= 0 AND COALESCE(v_net, 0) > 0 THEN
        SELECT * INTO r FROM regle_fidelite WHERE entreprise_id = c.entreprise_id AND actif;
        IF FOUND AND (r.montant_minimum IS NULL OR c.montant_total >= r.montant_minimum) THEN
            INSERT INTO mouvement_fidelite (entreprise_id, client_id, commande_id, agence_id, type_mouvement, points)
            VALUES (c.entreprise_id, c.client_id, c.id, c.agence_id, 'GAIN', 1);
            PERFORM attribuer_recompenses_client(c.client_id, c.id);
        END IF;
    END IF;

    -- EF-113 : une commande annulée libère la récompense qu'elle utilisait (si non expirée).
    IF c.statut = 'ANNULEE' THEN
        UPDATE recompense_client
           SET statut = CASE WHEN expire_le > now() THEN 'DISPONIBLE' ELSE 'EXPIREE' END,
               utilisee_le = NULL, commande_utilisation_id = NULL, agence_utilisation_id = NULL
         WHERE commande_utilisation_id = c.id AND statut = 'UTILISEE';
    END IF;
END $$;

CREATE FUNCTION public.fidelite_progression(p_client bigint) RETURNS TABLE(progression integer, seuil integer, recompenses_disponibles integer)
    LANGUAGE sql STABLE
    AS $$
    SELECT (GREATEST(COALESCE((SELECT sum(points) FROM mouvement_fidelite WHERE client_id = p_client), 0), 0)
            % r.seuil_commandes)::integer,
           r.seuil_commandes,
           (SELECT count(*)::integer FROM recompense_client
             WHERE client_id = p_client AND statut = 'DISPONIBLE' AND expire_le > now())
    FROM client cl JOIN regle_fidelite r ON r.entreprise_id = cl.entreprise_id AND r.actif
    WHERE cl.id = p_client
$$;

CREATE FUNCTION public.generer_derniers_avertissements() RETURNS integer
    LANGUAGE plpgsql
    AS $$
DECLARE r record; v_id bigint; n integer := 0;
BEGIN
    FOR r IN
        SELECT c.id, c.entreprise_id, c.agence_id, c.numero, c.date_retrait_prevue, c.date_depot,
               cl.id AS client_id, cl.email, cl.prenom, cl.nom, a.nom AS agence_nom, a.telephone
        FROM commande c
        JOIN client cl ON cl.id = c.client_id
        JOIN agence a ON a.id = c.agence_id
        WHERE c.statut = 'TERMINEE'
          AND COALESCE(c.date_retrait_prevue, c.date_depot)
              + make_interval(days => parametre_entier(c.entreprise_id, c.agence_id, 'delai_dernier_avertissement_jours', 15))
              <= now()
    LOOP
        v_id := email_mettre_en_file(r.entreprise_id, r.agence_id, 'DERNIER_AVERTISSEMENT', r.email,
            trim(concat_ws(' ', r.prenom, r.nom)), r.id, r.client_id, NULL,
            jsonb_build_object('numero', r.numero, 'agence', r.agence_nom, 'agence_telephone', r.telephone,
                               'jours', parametre_entier(r.entreprise_id, r.agence_id, 'delai_dernier_avertissement_jours', 15)));
        IF v_id IS NOT NULL THEN n := n + 1; END IF;
    END LOOP;
    RETURN n;
END $$;

CREATE FUNCTION public.generer_notifications(p_entreprise_id bigint DEFAULT NULL::bigint) RETURNS integer
    LANGUAGE plpgsql
    AS $$
DECLARE
    v_nb  integer := 0;
    v_tmp integer;
BEGIN
    INSERT INTO notification (entreprise_id, agence_id, type_notification, niveau, titre, message, commande_id)
    SELECT c.entreprise_id, c.agence_id, 'COMMANDE_EN_RETARD', 'ATTENTION',
           'Commande en retard',
           'La commande ' || c.numero || ' devait être retirée le '
               || to_char(c.date_retrait_prevue, 'DD/MM/YYYY') || '.',
           c.id
      FROM v_commande_en_retard c
     WHERE p_entreprise_id IS NULL OR c.entreprise_id = p_entreprise_id
    ON CONFLICT DO NOTHING;
    GET DIAGNOSTICS v_tmp = ROW_COUNT;
    v_nb := v_nb + v_tmp;

    INSERT INTO notification (entreprise_id, agence_id, type_notification, niveau, titre, message, commande_id)
    SELECT s.entreprise_id, s.agence_id, 'PAIEMENT_INCOMPLET', 'ATTENTION',
           'Paiement incomplet',
           'La commande ' || s.numero || ' est prête mais il reste '
               || s.solde_restant::text || ' ' || s.devise_code || ' à régler.',
           s.commande_id
      FROM v_commande_solde s
     WHERE s.statut_commande = 'TERMINEE'
       AND s.solde_restant > 0
       AND (p_entreprise_id IS NULL OR s.entreprise_id = p_entreprise_id)
    ON CONFLICT DO NOTHING;
    GET DIAGNOSTICS v_tmp = ROW_COUNT;
    v_nb := v_nb + v_tmp;

    RETURN v_nb;
END;
$$;

CREATE FUNCTION public.generer_numero_commande(p_agence_id bigint) RETURNS character varying
    LANGUAGE plpgsql
    AS $$
DECLARE
    v_code  varchar;
    v_annee integer := EXTRACT(YEAR FROM now())::integer;
    v_val   bigint;
BEGIN
    SELECT code INTO v_code FROM agence WHERE id = p_agence_id;
    IF v_code IS NULL THEN
        RAISE EXCEPTION 'Agence % introuvable', p_agence_id;
    END IF;

    INSERT INTO compteur_commande (agence_id, annee, derniere_valeur)
    VALUES (p_agence_id, v_annee, 1)
    ON CONFLICT (agence_id, annee)
    DO UPDATE SET derniere_valeur = compteur_commande.derniere_valeur + 1
    RETURNING derniere_valeur INTO v_val;

    RETURN v_code || '-' || v_annee || '-' || lpad(v_val::text, 6, '0');
END;
$$;

CREATE FUNCTION public.generer_numero_recu(p_agence_id bigint) RETURNS character varying
    LANGUAGE plpgsql
    AS $$
DECLARE
    v_code  varchar;
    v_annee integer := EXTRACT(YEAR FROM now())::integer;
    v_val   bigint;
BEGIN
    SELECT code INTO v_code FROM agence WHERE id = p_agence_id;
    IF v_code IS NULL THEN
        RAISE EXCEPTION 'Agence % introuvable', p_agence_id;
    END IF;

    INSERT INTO compteur_recu (agence_id, annee, derniere_valeur)
    VALUES (p_agence_id, v_annee, 1)
    ON CONFLICT (agence_id, annee)
    DO UPDATE SET derniere_valeur = compteur_recu.derniere_valeur + 1
    RETURNING derniere_valeur INTO v_val;

    RETURN v_code || '-R-' || v_annee || '-' || lpad(v_val::text, 6, '0');
END;
$$;

CREATE FUNCTION public.impression_numeroter() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
BEGIN
    SELECT COALESCE(MAX(numero_impression), 0) + 1
      INTO NEW.numero_impression
      FROM impression_document
     WHERE entreprise_id = NEW.entreprise_id
       AND type_document = NEW.type_document
       AND commande_id       IS NOT DISTINCT FROM NEW.commande_id
       AND paiement_id       IS NOT DISTINCT FROM NEW.paiement_id
       AND session_caisse_id IS NOT DISTINCT FROM NEW.session_caisse_id;
    NEW.est_reimpression := NEW.numero_impression > 1;
    RETURN NEW;
END;
$$;

CREATE FUNCTION public.initialiser_entreprise(p_entreprise_id bigint) RETURNS void
    LANGUAGE plpgsql
    AS $$
BEGIN
    INSERT INTO moyen_paiement (entreprise_id, code, libelle, est_especes, ordre) VALUES
        (p_entreprise_id, 'ESPECES',      'Espèces',        true,  1),
        (p_entreprise_id, 'MOBILE_MONEY', 'Mobile Money',   false, 2),
        (p_entreprise_id, 'CARTE',        'Carte bancaire', false, 3),
        (p_entreprise_id, 'VIREMENT',     'Virement',       false, 4)
    ON CONFLICT DO NOTHING;

    INSERT INTO etape_production (entreprise_id, code, libelle, ordre) VALUES
        (p_entreprise_id, 'RECEPTION',  'Réception',           1),
        (p_entreprise_id, 'TRI',        'Tri',                 2),
        (p_entreprise_id, 'LAVAGE',     'Lavage',              3),
        (p_entreprise_id, 'SECHAGE',    'Séchage',             4),
        (p_entreprise_id, 'REPASSAGE',  'Repassage',           5),
        (p_entreprise_id, 'EMBALLAGE',  'Emballage',           6),
        (p_entreprise_id, 'DISPONIBLE', 'Mise à disposition',  7)
    ON CONFLICT DO NOTHING;

    INSERT INTO article (entreprise_id, nom, ordre_affichage) VALUES
        (p_entreprise_id, 'Chemise',  1), (p_entreprise_id, 'Pantalon', 2),
        (p_entreprise_id, 'Veste',    3), (p_entreprise_id, 'Costume',  4),
        (p_entreprise_id, 'Robe',     5), (p_entreprise_id, 'Jupe',     6),
        (p_entreprise_id, 'Drap',     7), (p_entreprise_id, 'Couette',  8),
        (p_entreprise_id, 'Rideau',   9), (p_entreprise_id, 'Tapis',   10)
    ON CONFLICT DO NOTHING;

    INSERT INTO prestation (entreprise_id, nom, ordre_affichage) VALUES
        (p_entreprise_id, 'Lavage classique',    1),
        (p_entreprise_id, 'Nettoyage à sec',     2),
        (p_entreprise_id, 'Repassage',           3),
        (p_entreprise_id, 'Lavage et repassage', 4)
    ON CONFLICT DO NOTHING;

    INSERT INTO parametre (entreprise_id, agence_id, cle, valeur) VALUES
        (p_entreprise_id, NULL, 'commande.delai_retrait_jours',   '3'),
        (p_entreprise_id, NULL, 'commande.taux_taxe_pourcent',    '0'),
        (p_entreprise_id, NULL, 'recu.pied_de_page',              'Merci de votre confiance'),
        (p_entreprise_id, NULL, 'recu.afficher_logo',             'true')
    ON CONFLICT DO NOTHING;

    INSERT INTO modele_impression (entreprise_id, agence_id, type_document, format, pied_page) VALUES
        (p_entreprise_id, NULL, 'TICKET_DEPOT',   'THERMIQUE_80', 'Merci de votre confiance'),
        (p_entreprise_id, NULL, 'RECU_PAIEMENT',  'THERMIQUE_80', 'Merci de votre confiance'),
        (p_entreprise_id, NULL, 'FACTURE_A4',     'A4',           NULL),
        (p_entreprise_id, NULL, 'RAPPORT_CAISSE', 'A4',           NULL)
    ON CONFLICT DO NOTHING;

    -- Licence d'essai (limites NULL = illimité pendant le développement)
    IF NOT EXISTS (SELECT 1 FROM licence WHERE entreprise_id = p_entreprise_id) THEN
        INSERT INTO licence (entreprise_id, cle_licence, type_licence, date_debut, date_fin)
        VALUES (p_entreprise_id,
                'ESSAI-' || upper(left(replace(gen_random_uuid()::text, '-', ''), 12)),
                'ESSAI', CURRENT_DATE, CURRENT_DATE + 30);
    END IF;
END;
$$;

CREATE FUNCTION public.interdire_modification() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
BEGIN
    RAISE EXCEPTION 'Table % en écriture seule : aucune modification ni suppression (corrigez par une nouvelle écriture)', TG_TABLE_NAME;
END;
$$;

CREATE FUNCTION public.interdire_suppression() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
BEGIN
    RAISE EXCEPTION 'Suppression interdite sur la table % (conservation de la traçabilité)', TG_TABLE_NAME;
END;
$$;

CREATE FUNCTION public.licence_verifier_limites() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
DECLARE
    v_max integer;
    v_nb  bigint;
BEGIN
    IF NEW.entreprise_id IS NULL THEN RETURN NEW; END IF;

    IF TG_TABLE_NAME = 'agence' THEN
        SELECT nb_agences_max INTO v_max FROM v_licence_entreprise WHERE entreprise_id = NEW.entreprise_id;
        SELECT count(*) INTO v_nb FROM agence WHERE entreprise_id = NEW.entreprise_id AND actif;
    ELSE
        SELECT nb_utilisateurs_max INTO v_max FROM v_licence_entreprise WHERE entreprise_id = NEW.entreprise_id;
        SELECT count(*) INTO v_nb FROM utilisateur WHERE entreprise_id = NEW.entreprise_id AND actif;
    END IF;

    IF v_max IS NOT NULL AND v_nb >= v_max THEN
        RAISE EXCEPTION 'Limite de la licence atteinte (% maximum) pour : %', v_max, TG_TABLE_NAME;
    END IF;
    RETURN NEW;
END;
$$;

CREATE FUNCTION public.ligne_commande_recalculer() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
DECLARE
    v_id bigint;
BEGIN
    IF TG_OP = 'DELETE' THEN v_id := OLD.commande_id; ELSE v_id := NEW.commande_id; END IF;

    UPDATE commande
       SET sous_total = COALESCE((SELECT SUM(total_ligne) FROM ligne_commande WHERE commande_id = v_id), 0)
     WHERE id = v_id;

    RETURN NULL;
END;
$$;

CREATE FUNCTION public.ligne_commande_verifier() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
DECLARE
    v_id     bigint;
    v_statut varchar;
BEGIN
    IF TG_OP = 'DELETE' THEN v_id := OLD.commande_id; ELSE v_id := NEW.commande_id; END IF;

    IF TG_OP = 'UPDATE' AND NEW.commande_id <> OLD.commande_id THEN
        RAISE EXCEPTION 'Une ligne ne peut pas être déplacée vers une autre commande';
    END IF;

    SELECT statut INTO v_statut FROM commande WHERE id = v_id;
    IF v_statut IN ('LIVREE','ANNULEE') THEN
        RAISE EXCEPTION 'Commande % (%) : modification des lignes interdite', v_id, v_statut;
    END IF;

    IF TG_OP = 'DELETE' THEN RETURN OLD; ELSE RETURN NEW; END IF;
END;
$$;

CREATE FUNCTION public.livraison_historique_ecriture_seule() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
BEGIN
    RAISE EXCEPTION 'L''historique des livraisons ne peut être ni modifié ni supprimé.';
END $$;

CREATE FUNCTION public.livraison_historiser() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
DECLARE v_evt text; v_com text;
        v_user bigint := NULLIF(current_setting('app.utilisateur_id', true), '')::bigint;
        v_poste text := NULLIF(current_setting('app.nom_poste', true), '');
BEGIN
    IF TG_OP = 'INSERT' THEN
        v_evt := 'CREATION'; v_com := NULL;
        INSERT INTO livraison_historique (livraison_id, entreprise_id, evenement, statut_ancien, statut_nouveau, utilisateur_id, nom_poste, commentaire)
        VALUES (NEW.id, NEW.entreprise_id, v_evt, NULL, NEW.statut, v_user, v_poste, v_com);
        RETURN NEW;
    END IF;

    IF NEW.statut IS DISTINCT FROM OLD.statut THEN
        IF NEW.statut = 'LIVREE' THEN v_evt := 'LIVREE'; v_com := 'Réceptionnaire : ' || COALESCE(NEW.nom_receptionnaire, '?');
        ELSIF NEW.statut = 'NON_LIVREE' THEN
            v_evt := CASE WHEN NEW.motif_echec_code = 'EXPIREE' THEN 'EXPIREE' ELSE 'ECHEC' END; v_com := NEW.motif_echec;
        ELSIF NEW.statut = 'ANNULEE' THEN v_evt := 'ANNULATION'; v_com := NEW.motif_annulation;
        ELSIF NEW.statut = 'DEMANDEE' AND OLD.statut = 'NON_LIVREE' THEN v_evt := 'REPLANIFICATION'; v_com := 'Tentative ' || NEW.numero_tentative;
        ELSIF NEW.statut = 'ASSIGNEE' THEN v_evt := 'AFFECTATION'; v_com := NULL;
        ELSE v_evt := 'CHANGEMENT'; v_com := NULL;
        END IF;
    ELSIF NEW.statut = 'ASSIGNEE' AND NEW.livreur_id IS DISTINCT FROM OLD.livreur_id THEN
        v_evt := 'AFFECTATION'; v_com := 'Réaffectation';
    ELSIF NEW.depart_le IS NOT NULL AND OLD.depart_le IS NULL THEN
        v_evt := 'DEPART'; v_com := NULL;
    ELSE
        RETURN NEW;
    END IF;

    INSERT INTO livraison_historique (livraison_id, entreprise_id, evenement, statut_ancien, statut_nouveau, utilisateur_id, nom_poste, commentaire)
    VALUES (NEW.id, NEW.entreprise_id, v_evt, OLD.statut, NEW.statut, v_user, v_poste, v_com);
    RETURN NEW;
END $$;

CREATE FUNCTION public.livraison_raz_depart() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
BEGIN
    IF NEW.livreur_id IS DISTINCT FROM OLD.livreur_id OR NEW.statut = 'DEMANDEE' THEN NEW.depart_le := NULL; END IF;
    RETURN NEW;
END $$;

CREATE FUNCTION public.livraisons_du_jour_livreur(p_utilisateur bigint, p_date date DEFAULT CURRENT_DATE) RETURNS TABLE(livraison_id bigint, numero_commande text, client text, adresse text, quartier text, point_repere text, telephone_contact text, indications text, creneau text, statut_cdc text, solde_restant numeric)
    LANGUAGE sql STABLE
    AS $$
    SELECT l.id, c.numero::text, trim(concat_ws(' ', cl.prenom, cl.nom)), l.adresse::text, l.quartier::text, l.point_repere::text,
           l.telephone_contact::text, l.indications::text, cr.libelle::text, e.statut_cdc::text, COALESCE(s.solde_restant, 0)
      FROM livraison l
      JOIN livreur lv ON lv.id = l.livreur_id AND lv.utilisateur_id = p_utilisateur
      JOIN v_livraison_etat e ON e.id = l.id
      JOIN commande c ON c.id = l.commande_id
      JOIN client cl ON cl.id = c.client_id
 LEFT JOIN creneau_livraison cr ON cr.id = l.creneau_id
 LEFT JOIN v_commande_solde s ON s.numero = c.numero
     WHERE l.statut = 'ASSIGNEE' AND COALESCE(l.date_souhaitee, l.assignee_le::date) = p_date
     ORDER BY cr.heure_debut NULLS LAST, l.id
$$;

CREATE FUNCTION public.livreur_agence_definir(p_livreur bigint, p_agence bigint, p_affecte boolean) RETURNS void
    LANGUAGE plpgsql
    AS $$
DECLARE lv livreur%ROWTYPE; ag agence%ROWTYPE;
BEGIN
    SELECT * INTO lv FROM livreur WHERE id = p_livreur;
    IF NOT FOUND THEN RAISE EXCEPTION 'Livreur introuvable.'; END IF;
    SELECT * INTO ag FROM agence WHERE id = p_agence;
    IF NOT FOUND OR ag.entreprise_id <> lv.entreprise_id THEN RAISE EXCEPTION 'Agence invalide pour ce livreur.'; END IF;
    IF p_affecte THEN
        INSERT INTO livreur_agence (livreur_id, agence_id) VALUES (p_livreur, p_agence) ON CONFLICT DO NOTHING;
    ELSE
        IF EXISTS (SELECT 1 FROM livraison WHERE livreur_id = p_livreur AND agence_id = p_agence AND statut = 'ASSIGNEE') THEN
            RAISE EXCEPTION 'Ce livreur a une livraison en cours dans cette agence : impossible de le retirer.';
        END IF;
        DELETE FROM livreur_agence WHERE livreur_id = p_livreur AND agence_id = p_agence;
    END IF;
END $$;

CREATE FUNCTION public.maj_modifie_le() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
BEGIN
    NEW.modifie_le = now();
    RETURN NEW;
END;
$$;

CREATE FUNCTION public.modele_email_enregistrer(p_entreprise bigint, p_type text, p_sujet text, p_html text, p_texte text, p_utilisateur bigint DEFAULT NULL::bigint) RETURNS bigint
    LANGUAGE plpgsql
    AS $$
DECLARE v_inconnues text[]; v_id bigint;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM modele_email_variable WHERE type_email = p_type) THEN
        RAISE EXCEPTION 'Type d''e-mail inconnu : %.', p_type;
    END IF;
    IF p_sujet IS NULL OR btrim(p_sujet) = '' OR p_html IS NULL OR btrim(p_html) = '' THEN
        RAISE EXCEPTION 'Le sujet et le contenu du message sont obligatoires.';
    END IF;
    IF length(p_sujet) > 200 THEN RAISE EXCEPTION 'Le sujet est trop long (200 caractères au plus).'; END IF;
    IF length(p_html) > 100000 OR length(COALESCE(p_texte, '')) > 100000 THEN RAISE EXCEPTION 'Le message est trop long.'; END IF;
    IF p_html ~* '<\s*(script|iframe|object|embed)' OR p_html ~* 'javascript\s*:' OR p_html ~* '\son[a-z]+\s*=' THEN
        RAISE EXCEPTION 'Le contenu contient un élément interdit (script, cadre, lien javascript ou gestionnaire d''événement).';
    END IF;
    v_inconnues := modele_email_variables_inconnues(p_type, p_sujet) || modele_email_variables_inconnues(p_type, p_html)
                   || modele_email_variables_inconnues(p_type, p_texte);
    IF array_length(v_inconnues, 1) > 0 THEN
        RAISE EXCEPTION 'Variable(s) inconnue(s) pour ce type d''e-mail : %.', array_to_string(v_inconnues, ', ');
    END IF;
    IF p_type = 'LIVRAISON_QR_CLIENT' AND p_html !~ '\{\{\s*(code|qr)\s*\}\}' THEN
        RAISE EXCEPTION 'Le message de livraison doit contenir {{code}} ou {{qr}} : sans cela, le client ne peut pas confirmer la réception.';
    END IF;

    INSERT INTO modele_email (entreprise_id, type_email, sujet, corps_html, corps_texte, modifie_par, modifie_le)
    VALUES (p_entreprise, p_type, btrim(p_sujet), p_html, p_texte, p_utilisateur, now())
    ON CONFLICT (entreprise_id, type_email)
    DO UPDATE SET sujet = EXCLUDED.sujet, corps_html = EXCLUDED.corps_html, corps_texte = EXCLUDED.corps_texte,
                  actif = true, modifie_par = EXCLUDED.modifie_par, modifie_le = now()
    RETURNING id INTO v_id;
    RETURN v_id;
END $$;

CREATE FUNCTION public.modele_email_reinitialiser(p_entreprise bigint, p_type text) RETURNS void
    LANGUAGE sql
    AS $$
    DELETE FROM modele_email WHERE entreprise_id = p_entreprise AND type_email = p_type
$$;

CREATE FUNCTION public.modele_email_variables_inconnues(p_type text, p_texte text) RETURNS text[]
    LANGUAGE sql STABLE
    AS $$
    SELECT COALESCE(array_agg(DISTINCT m[1]), ARRAY[]::text[])
      FROM regexp_matches(COALESCE(p_texte, ''), '\{\{\s*([A-Za-z0-9_]+)\s*\}\}', 'g') AS m
     WHERE NOT EXISTS (SELECT 1 FROM modele_email_variable v WHERE v.type_email = p_type AND v.variable = m[1])
$$;

CREATE FUNCTION public.mouvement_fidelite_ecriture_seule() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
BEGIN
    RAISE EXCEPTION 'L''historique de fidélité ne peut être ni modifié ni supprimé.';
END $$;

CREATE FUNCTION public.notifier_commande_prete() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
BEGIN
    INSERT INTO notification (entreprise_id, agence_id, type_notification, niveau, titre, message, commande_id)
    VALUES (NEW.entreprise_id, NEW.agence_id, 'COMMANDE_PRETE', 'INFO',
            'Commande prête à être récupérée',
            'La commande ' || NEW.numero || ' est prête à être récupérée.',
            NEW.id)
    ON CONFLICT DO NOTHING;
    RETURN NULL;
END;
$$;

CREATE FUNCTION public.paiement_fidelite() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
BEGIN
    PERFORM fidelite_evaluer_commande(NEW.commande_id);
    RETURN NULL;
END $$;

CREATE FUNCTION public.paiement_valider() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
DECLARE
    v_cmd            commande%ROWTYPE;
    v_net            numeric;
    v_origine        paiement%ROWTYPE;
    v_deja_rembourse numeric;
    v_especes        boolean;
    v_sess           session_caisse%ROWTYPE;
BEGIN
    -- Verrou sur la commande : deux postes ne peuvent pas encaisser en même temps
    SELECT * INTO v_cmd FROM commande WHERE id = NEW.commande_id FOR UPDATE;

    IF v_cmd.agence_id <> NEW.agence_id THEN
        RAISE EXCEPTION 'L''agence du paiement ne correspond pas à celle de la commande';
    END IF;
    IF v_cmd.devise_code <> NEW.devise_code THEN
        RAISE EXCEPTION 'Devise du paiement (%) différente de celle de la commande (%)',
            NEW.devise_code, v_cmd.devise_code;
    END IF;

    IF NEW.type_operation = 'PAIEMENT' THEN
        IF v_cmd.statut = 'ANNULEE' THEN
            RAISE EXCEPTION 'Paiement impossible : commande annulée';
        END IF;
        SELECT COALESCE(SUM(CASE WHEN type_operation = 'PAIEMENT' THEN montant ELSE -montant END), 0)
          INTO v_net FROM paiement WHERE commande_id = NEW.commande_id;
        IF v_net + NEW.montant > v_cmd.montant_total THEN
            RAISE EXCEPTION 'Le paiement dépasse le solde restant (%)', v_cmd.montant_total - v_net;
        END IF;
    ELSE
        SELECT * INTO v_origine FROM paiement WHERE id = NEW.paiement_origine_id;
        IF NOT FOUND OR v_origine.type_operation <> 'PAIEMENT'
           OR v_origine.commande_id <> NEW.commande_id THEN
            RAISE EXCEPTION 'Le remboursement doit référencer un paiement de la même commande';
        END IF;
        SELECT COALESCE(SUM(montant), 0) INTO v_deja_rembourse
          FROM paiement WHERE paiement_origine_id = NEW.paiement_origine_id;
        IF v_deja_rembourse + NEW.montant > v_origine.montant THEN
            RAISE EXCEPTION 'Remboursement supérieur au montant du paiement d''origine';
        END IF;
    END IF;

    -- Règles de caisse
    SELECT est_especes INTO v_especes FROM moyen_paiement WHERE id = NEW.moyen_paiement_id;
    IF NEW.session_caisse_id IS NULL THEN
        IF v_especes THEN
            RAISE EXCEPTION 'Un mouvement en espèces nécessite une session de caisse ouverte';
        END IF;
    ELSE
        SELECT * INTO v_sess FROM session_caisse WHERE id = NEW.session_caisse_id FOR SHARE;
        IF v_sess.statut <> 'OUVERTE' THEN
            RAISE EXCEPTION 'La session de caisse % est clôturée', NEW.session_caisse_id;
        END IF;
        IF v_sess.agence_id <> NEW.agence_id THEN
            RAISE EXCEPTION 'La session de caisse appartient à une autre agence';
        END IF;
    END IF;

    IF NEW.numero_recu IS NULL THEN
        NEW.numero_recu := generer_numero_recu(NEW.agence_id);
    END IF;

    RETURN NEW;
END;
$$;

CREATE FUNCTION public.parametre_entier(p_entreprise bigint, p_agence bigint, p_cle text, p_defaut integer) RETURNS integer
    LANGUAGE sql STABLE
    AS $$
    SELECT COALESCE((
        SELECT NULLIF(btrim(valeur), '')::integer
        FROM parametre
        WHERE entreprise_id = p_entreprise
          AND cle = p_cle
          AND (agence_id = p_agence OR agence_id IS NULL)
        ORDER BY (agence_id IS NULL)
        LIMIT 1
    ), p_defaut)
$$;

CREATE FUNCTION public.prix_livraison_zone(p_zone bigint, p_date date DEFAULT CURRENT_DATE) RETURNS TABLE(prix numeric, devise_code character varying)
    LANGUAGE sql STABLE
    AS $$
    SELECT t.prix, t.devise_code
    FROM tarif_livraison t
    WHERE t.zone_id = p_zone AND t.date_debut <= p_date AND (t.date_fin IS NULL OR t.date_fin >= p_date)
    ORDER BY t.date_debut DESC, t.id DESC
    LIMIT 1
$$;

CREATE FUNCTION public.replanifier_livraison(p_livraison bigint) RETURNS void
    LANGUAGE plpgsql
    AS $$
DECLARE l livraison%ROWTYPE;
BEGIN
    SELECT * INTO l FROM livraison WHERE id = p_livraison FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Livraison introuvable.'; END IF;
    IF l.statut <> 'NON_LIVREE' THEN RAISE EXCEPTION 'Seule une livraison en échec peut être replanifiée.'; END IF;
    IF EXISTS (SELECT 1 FROM livraison x WHERE x.commande_id = l.commande_id AND x.id <> l.id
                  AND x.statut IN ('DEMANDEE','ASSIGNEE','LIVREE')) THEN
        RAISE EXCEPTION 'Cette commande a déjà une autre livraison active.';
    END IF;
    UPDATE livraison
       SET statut = 'DEMANDEE', livreur_id = NULL, code_hash = NULL, tentatives = 0, assignee_le = NULL, depart_le = NULL,
           motif_echec = NULL, motif_echec_code = NULL, numero_tentative = numero_tentative + 1, modifie_le = now()
     WHERE id = l.id;
END $$;

CREATE FUNCTION public.signaler_echec_livraison(p_livraison bigint, p_motif_code text, p_commentaire text DEFAULT NULL::text) RETURNS void
    LANGUAGE plpgsql
    AS $$
DECLARE l livraison%ROWTYPE;
BEGIN
    SELECT * INTO l FROM livraison WHERE id = p_livraison FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Livraison introuvable.'; END IF;
    IF l.statut <> 'ASSIGNEE' THEN RAISE EXCEPTION 'Seule une livraison assignée peut être déclarée en échec.'; END IF;
    IF p_motif_code IS NULL OR p_motif_code NOT IN ('CLIENT_ABSENT','ADRESSE_INTROUVABLE','REFUS','AUTRE') THEN
        RAISE EXCEPTION 'Motif d''échec invalide (client absent, adresse introuvable, refus ou autre).';
    END IF;
    IF p_motif_code = 'AUTRE' AND (p_commentaire IS NULL OR btrim(p_commentaire) = '') THEN
        RAISE EXCEPTION 'Précisez le motif de l''échec.';
    END IF;
    UPDATE livraison
       SET statut = 'NON_LIVREE', code_hash = NULL, motif_echec_code = p_motif_code,
           motif_echec = p_motif_code || COALESCE(' : ' || NULLIF(btrim(p_commentaire), ''), ''), modifie_le = now()
     WHERE id = l.id;
END $$;

CREATE FUNCTION public.tableau_bord(p_entreprise_id bigint, p_debut timestamp with time zone, p_fin timestamp with time zone) RETURNS TABLE(agence_id bigint, agence_nom character varying, devise_code character varying, nb_commandes_periode bigint, nb_en_attente bigint, nb_en_traitement bigint, nb_terminees bigint, nb_en_retard bigint, chiffre_affaires numeric, encaisse_net numeric, solde_a_percevoir numeric)
    LANGUAGE sql STABLE
    AS $$
WITH cmd AS (
    SELECT c.agence_id, c.devise_code,
           count(*) FILTER (WHERE c.date_depot >= p_debut AND c.date_depot < p_fin
                              AND c.statut <> 'ANNULEE')                          AS nb_periode,
           count(*) FILTER (WHERE c.statut = 'EN_ATTENTE')                        AS nb_attente,
           count(*) FILTER (WHERE c.statut = 'EN_TRAITEMENT')                     AS nb_traitement,
           count(*) FILTER (WHERE c.statut = 'TERMINEE')                          AS nb_terminees,
           count(*) FILTER (WHERE c.statut NOT IN ('LIVREE','ANNULEE')
                              AND c.date_retrait_prevue < now())                  AS nb_retard,
           COALESCE(sum(c.montant_total) FILTER (WHERE c.date_depot >= p_debut AND c.date_depot < p_fin
                              AND c.statut <> 'ANNULEE'), 0)                      AS ca
      FROM commande c
     WHERE c.entreprise_id = p_entreprise_id
     GROUP BY c.agence_id, c.devise_code
),
enc AS (
    SELECT p.agence_id, p.devise_code,
           sum(CASE WHEN p.type_operation = 'PAIEMENT' THEN p.montant ELSE -p.montant END) AS net
      FROM paiement p
     WHERE p.entreprise_id = p_entreprise_id
       AND p.date_paiement >= p_debut AND p.date_paiement < p_fin
     GROUP BY p.agence_id, p.devise_code
),
sol AS (
    SELECT s.agence_id, s.devise_code, sum(s.solde_restant) AS solde
      FROM v_commande_solde s
     WHERE s.entreprise_id = p_entreprise_id
       AND s.statut_commande <> 'ANNULEE'
       AND s.solde_restant > 0
     GROUP BY s.agence_id, s.devise_code
),
cles AS (
    SELECT agence_id, devise_code FROM cmd
    UNION SELECT agence_id, devise_code FROM enc
    UNION SELECT agence_id, devise_code FROM sol
)
SELECT k.agence_id, a.nom, k.devise_code,
       COALESCE(cmd.nb_periode, 0),
       COALESCE(cmd.nb_attente, 0),
       COALESCE(cmd.nb_traitement, 0),
       COALESCE(cmd.nb_terminees, 0),
       COALESCE(cmd.nb_retard, 0),
       COALESCE(cmd.ca, 0),
       COALESCE(enc.net, 0),
       COALESCE(sol.solde, 0)
  FROM cles k
  JOIN agence a ON a.id = k.agence_id
  LEFT JOIN cmd ON cmd.agence_id = k.agence_id AND cmd.devise_code = k.devise_code
  LEFT JOIN enc ON enc.agence_id = k.agence_id AND enc.devise_code = k.devise_code
  LEFT JOIN sol ON sol.agence_id = k.agence_id AND sol.devise_code = k.devise_code
 ORDER BY a.nom, k.devise_code;
$$;

CREATE FUNCTION public.tarif_livraison_courant(p_zone bigint, p_date date DEFAULT CURRENT_DATE) RETURNS TABLE(prix numeric, devise_code character varying, seuil_gratuite numeric)
    LANGUAGE sql STABLE
    AS $$
    SELECT t.prix, t.devise_code, t.seuil_gratuite
      FROM tarif_livraison t
     WHERE t.zone_id = p_zone AND t.date_debut <= p_date AND (t.date_fin IS NULL OR t.date_fin >= p_date)
     ORDER BY t.date_debut DESC, t.id DESC
     LIMIT 1
$$;

CREATE FUNCTION public.utilisateur_role_verifier() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
DECLARE
    v_ent_user bigint;
    v_plateforme boolean;
    v_ent_role bigint;
    v_code varchar;
BEGIN
    SELECT entreprise_id, est_admin_plateforme INTO v_ent_user, v_plateforme
      FROM utilisateur WHERE id = NEW.utilisateur_id;
    SELECT entreprise_id, code INTO v_ent_role, v_code
      FROM role WHERE id = NEW.role_id;

    IF v_ent_role IS NOT NULL AND v_ent_role IS DISTINCT FROM v_ent_user THEN
        RAISE EXCEPTION 'Ce rôle appartient à une autre entreprise';
    END IF;
    IF upper(v_code) = 'ADMIN_PLATEFORME' AND NOT v_plateforme THEN
        RAISE EXCEPTION 'Le rôle ADMIN_PLATEFORME est réservé aux administrateurs de la plateforme';
    END IF;
    RETURN NEW;
END;
$$;

CREATE FUNCTION public.utiliser_recompense(p_recompense bigint, p_commande bigint) RETURNS numeric
    LANGUAGE plpgsql
    AS $$
DECLARE rc recompense_client%ROWTYPE; c commande%ROWTYPE; rg regle_fidelite%ROWTYPE; v_remise numeric;
BEGIN
    SELECT * INTO rc FROM recompense_client WHERE id = p_recompense FOR UPDATE;
    IF NOT FOUND OR rc.statut <> 'DISPONIBLE' THEN RAISE EXCEPTION 'Récompense introuvable ou déjà utilisée.'; END IF;
    IF rc.expire_le <= now() THEN RAISE EXCEPTION 'Cette récompense a expiré.'; END IF;
    SELECT * INTO c FROM commande WHERE id = p_commande FOR UPDATE;
    IF NOT FOUND OR c.client_id <> rc.client_id THEN
        RAISE EXCEPTION 'Cette récompense n''appartient pas au client de la commande.';
    END IF;
    IF c.entreprise_id <> rc.entreprise_id THEN RAISE EXCEPTION 'Récompense d''une autre entreprise.'; END IF;
    IF c.statut IN ('LIVREE','ANNULEE') THEN
        RAISE EXCEPTION 'Une commande % ne peut plus recevoir de récompense.', lower(c.statut);
    END IF;
    IF EXISTS (SELECT 1 FROM recompense_client WHERE commande_utilisation_id = p_commande) THEN
        RAISE EXCEPTION 'Une seule récompense par commande (déjà utilisée sur cette commande).';
    END IF;
    IF rc.type_recompense = 'REMISE_MONTANT' AND rc.devise_code <> c.devise_code THEN
        RAISE EXCEPTION 'La devise de la récompense (%) diffère de celle de la commande (%).', rc.devise_code, c.devise_code;
    END IF;
    SELECT * INTO rg FROM regle_fidelite WHERE id = rc.regle_id;
    IF NOT COALESCE(rg.cumul_remise_exceptionnelle, false) AND COALESCE(c.montant_remise, 0) > 0 THEN
        RAISE EXCEPTION 'Cette récompense n''est pas cumulable avec une remise exceptionnelle.';
    END IF;
    v_remise := CASE rc.type_recompense
                    WHEN 'REMISE_POURCENT' THEN round(c.sous_total * rc.valeur / 100, 2)
                    ELSE least(rc.valeur, c.sous_total) END;
    UPDATE recompense_client
       SET statut = 'UTILISEE', utilisee_le = now(), commande_utilisation_id = p_commande,
           agence_utilisation_id = c.agence_id
     WHERE id = p_recompense;
    RETURN v_remise;
END $$;

CREATE TABLE public.agence (
    id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    code character varying(20) NOT NULL,
    nom character varying(150) NOT NULL,
    adresse text,
    telephone character varying(30),
    email character varying(150),
    devise_code character varying(3),
    actif boolean DEFAULT true NOT NULL,
    cree_le timestamp with time zone DEFAULT now() NOT NULL,
    modifie_le timestamp with time zone DEFAULT now() NOT NULL
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.agence TO pressing_app;

ALTER TABLE public.agence ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.agence_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.agence_id_seq TO pressing_app;

CREATE TABLE public.article (
    id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    nom character varying(100) NOT NULL,
    description text,
    ordre_affichage integer DEFAULT 0 NOT NULL,
    actif boolean DEFAULT true NOT NULL,
    cree_le timestamp with time zone DEFAULT now() NOT NULL,
    modifie_le timestamp with time zone DEFAULT now() NOT NULL
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.article TO pressing_app;

ALTER TABLE public.article ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.article_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.article_id_seq TO pressing_app;

CREATE TABLE public.client (
    id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    nom character varying(100) NOT NULL,
    prenom character varying(100),
    telephone character varying(30) NOT NULL,
    adresse text,
    email character varying(150),
    observations text,
    agence_creation_id bigint,
    cree_par_id bigint,
    actif boolean DEFAULT true NOT NULL,
    cree_le timestamp with time zone DEFAULT now() NOT NULL,
    modifie_le timestamp with time zone DEFAULT now() NOT NULL,
    consentement_email boolean DEFAULT false NOT NULL
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.client TO pressing_app;

ALTER TABLE public.client ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.client_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.client_id_seq TO pressing_app;

CREATE TABLE public.commande (
    id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    agence_id bigint NOT NULL,
    numero character varying(30) NOT NULL,
    client_id bigint NOT NULL,
    statut character varying(20) DEFAULT 'EN_ATTENTE'::character varying NOT NULL,
    date_depot timestamp with time zone DEFAULT now() NOT NULL,
    date_retrait_prevue timestamp with time zone,
    date_livraison timestamp with time zone,
    sous_total numeric(14,2) DEFAULT 0 NOT NULL,
    montant_remise numeric(14,2) DEFAULT 0 NOT NULL,
    montant_taxe numeric(14,2) DEFAULT 0 NOT NULL,
    montant_total numeric(14,2) DEFAULT 0 NOT NULL,
    devise_code character varying(3) NOT NULL,
    observations text,
    cree_par_id bigint,
    livre_par_id bigint,
    annulee_le timestamp with time zone,
    annulee_par_id bigint,
    motif_annulation text,
    cree_le timestamp with time zone DEFAULT now() NOT NULL,
    modifie_le timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT ck_commande_annulation CHECK ((((statut)::text <> 'ANNULEE'::text) OR ((annulee_le IS NOT NULL) AND (motif_annulation IS NOT NULL)))),
    CONSTRAINT ck_commande_dates CHECK (((date_retrait_prevue IS NULL) OR (date_retrait_prevue >= date_depot))),
    CONSTRAINT ck_commande_statut CHECK (((statut)::text = ANY (ARRAY[('EN_ATTENTE'::character varying)::text, ('EN_TRAITEMENT'::character varying)::text, ('TERMINEE'::character varying)::text, ('LIVREE'::character varying)::text, ('ANNULEE'::character varying)::text]))),
    CONSTRAINT ck_commande_total_positif CHECK ((montant_total >= (0)::numeric)),
    CONSTRAINT commande_montant_remise_check CHECK ((montant_remise >= (0)::numeric)),
    CONSTRAINT commande_montant_taxe_check CHECK ((montant_taxe >= (0)::numeric))
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.commande TO pressing_app;

ALTER TABLE public.commande ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.commande_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.commande_id_seq TO pressing_app;

CREATE TABLE public.compteur_commande (
    agence_id bigint NOT NULL,
    annee integer NOT NULL,
    derniere_valeur bigint DEFAULT 0 NOT NULL
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.compteur_commande TO pressing_app;

CREATE TABLE public.compteur_recu (
    agence_id bigint NOT NULL,
    annee integer NOT NULL,
    derniere_valeur bigint DEFAULT 0 NOT NULL
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.compteur_recu TO pressing_app;

CREATE TABLE public.configuration_smtp (
    entreprise_id bigint NOT NULL,
    hote character varying(255) NOT NULL,
    port integer NOT NULL,
    securite character varying(10) NOT NULL,
    identifiant character varying(255) NOT NULL,
    mot_de_passe_chiffre text NOT NULL,
    adresse_expediteur character varying(255) NOT NULL,
    nom_expediteur character varying(150) NOT NULL,
    adresse_reponse character varying(255),
    limite_par_heure integer DEFAULT 100 NOT NULL,
    actif boolean DEFAULT true NOT NULL,
    modifie_le timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT configuration_smtp_limite_par_heure_check CHECK ((limite_par_heure > 0)),
    CONSTRAINT configuration_smtp_port_check CHECK (((port >= 1) AND (port <= 65535))),
    CONSTRAINT configuration_smtp_securite_check CHECK (((securite)::text = ANY ((ARRAY['STARTTLS'::character varying, 'SSLTLS'::character varying])::text[])))
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.configuration_smtp TO pressing_app;

CREATE TABLE public.creneau_livraison (
    id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    libelle character varying(60) NOT NULL,
    heure_debut time without time zone NOT NULL,
    heure_fin time without time zone NOT NULL,
    actif boolean DEFAULT true NOT NULL,
    CONSTRAINT creneau_livraison_check CHECK ((heure_fin > heure_debut))
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.creneau_livraison TO pressing_app;

ALTER TABLE public.creneau_livraison ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.creneau_livraison_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.creneau_livraison_id_seq TO pressing_app;

CREATE TABLE public.depense (
    id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    agence_id bigint NOT NULL,
    session_caisse_id bigint,
    categorie character varying(60),
    motif text NOT NULL,
    montant numeric(14,2) NOT NULL,
    devise_code character varying(3) NOT NULL,
    date_depense date DEFAULT CURRENT_DATE NOT NULL,
    utilisateur_id bigint NOT NULL,
    justificatif_reference text,
    annulee boolean DEFAULT false NOT NULL,
    annulee_le timestamp with time zone,
    annulee_par_id bigint,
    motif_annulation text,
    cree_le timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT ck_depense_annulation CHECK (((NOT annulee) OR ((annulee_le IS NOT NULL) AND (motif_annulation IS NOT NULL)))),
    CONSTRAINT depense_montant_check CHECK ((montant > (0)::numeric))
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.depense TO pressing_app;

ALTER TABLE public.depense ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.depense_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.depense_id_seq TO pressing_app;

CREATE TABLE public.devise (
    code character varying(3) NOT NULL,
    nom character varying(60) NOT NULL,
    symbole character varying(10) NOT NULL,
    decimales smallint DEFAULT 0 NOT NULL,
    actif boolean DEFAULT true NOT NULL,
    CONSTRAINT devise_decimales_check CHECK (((decimales >= 0) AND (decimales <= 4)))
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.devise TO pressing_app;

CREATE TABLE public.email_sortant (
    id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    agence_id bigint,
    type_email character varying(40) NOT NULL,
    destinataire_email character varying(255) NOT NULL,
    destinataire_nom character varying(200),
    commande_id bigint,
    client_id bigint,
    livraison_id bigint,
    donnees jsonb DEFAULT '{}'::jsonb NOT NULL,
    statut character varying(12) DEFAULT 'EN_ATTENTE'::character varying NOT NULL,
    tentatives smallint DEFAULT 0 NOT NULL,
    prochaine_tentative timestamp with time zone DEFAULT now() NOT NULL,
    derniere_erreur text,
    cree_le timestamp with time zone DEFAULT now() NOT NULL,
    envoye_le timestamp with time zone,
    CONSTRAINT email_sortant_statut_check CHECK (((statut)::text = ANY ((ARRAY['EN_ATTENTE'::character varying, 'ENVOYE'::character varying, 'ECHEC'::character varying, 'ANNULE'::character varying])::text[]))),
    CONSTRAINT email_sortant_type_email_check CHECK (((type_email)::text = ANY ((ARRAY['COMMANDE_PRETE'::character varying, 'DERNIER_AVERTISSEMENT'::character varying, 'LIVRAISON_QR_CLIENT'::character varying, 'LIVRAISON_AFFECTATION_LIVREUR'::character varying, 'RECOMPENSE_FIDELITE'::character varying])::text[])))
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.email_sortant TO pressing_app;

ALTER TABLE public.email_sortant ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.email_sortant_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.email_sortant_id_seq TO pressing_app;

CREATE TABLE public.entreprise (
    id bigint NOT NULL,
    nom character varying(150) NOT NULL,
    telephone character varying(30),
    email character varying(150),
    adresse text,
    numero_fiscal character varying(50),
    logo bytea,
    devise_code character varying(3) DEFAULT 'XAF'::character varying NOT NULL,
    actif boolean DEFAULT true NOT NULL,
    cree_le timestamp with time zone DEFAULT now() NOT NULL,
    modifie_le timestamp with time zone DEFAULT now() NOT NULL
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.entreprise TO pressing_app;

ALTER TABLE public.entreprise ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.entreprise_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.entreprise_id_seq TO pressing_app;

CREATE TABLE public.etape_production (
    id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    code character varying(30) NOT NULL,
    libelle character varying(100) NOT NULL,
    ordre integer DEFAULT 0 NOT NULL,
    actif boolean DEFAULT true NOT NULL
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.etape_production TO pressing_app;

ALTER TABLE public.etape_production ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.etape_production_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.etape_production_id_seq TO pressing_app;

CREATE TABLE public.historique_statut_commande (
    id bigint NOT NULL,
    commande_id bigint NOT NULL,
    ancien_statut character varying(20),
    nouveau_statut character varying(20) NOT NULL,
    utilisateur_id bigint,
    commentaire text,
    date_heure timestamp with time zone DEFAULT now() NOT NULL
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.historique_statut_commande TO pressing_app;

ALTER TABLE public.historique_statut_commande ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.historique_statut_commande_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.historique_statut_commande_id_seq TO pressing_app;

CREATE TABLE public.impression_document (
    id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    agence_id bigint NOT NULL,
    type_document character varying(30) NOT NULL,
    format character varying(15) NOT NULL,
    commande_id bigint,
    paiement_id bigint,
    session_caisse_id bigint,
    numero_impression integer DEFAULT 1 NOT NULL,
    est_reimpression boolean DEFAULT false NOT NULL,
    motif_reimpression text,
    utilisateur_id bigint NOT NULL,
    date_heure timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT ck_impression_cible CHECK (((commande_id IS NOT NULL) OR (paiement_id IS NOT NULL) OR (session_caisse_id IS NOT NULL))),
    CONSTRAINT impression_document_format_check CHECK (((format)::text = ANY (ARRAY[('THERMIQUE_58'::character varying)::text, ('THERMIQUE_80'::character varying)::text, ('A4'::character varying)::text]))),
    CONSTRAINT impression_document_type_document_check CHECK (((type_document)::text = ANY (ARRAY[('TICKET_DEPOT'::character varying)::text, ('RECU_PAIEMENT'::character varying)::text, ('FACTURE_A4'::character varying)::text, ('RAPPORT_CAISSE'::character varying)::text, ('AUTRE'::character varying)::text])))
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.impression_document TO pressing_app;

ALTER TABLE public.impression_document ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.impression_document_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.impression_document_id_seq TO pressing_app;

CREATE TABLE public.journal_audit (
    id bigint NOT NULL,
    entreprise_id bigint,
    agence_id bigint,
    utilisateur_id bigint,
    action character varying(10) NOT NULL,
    table_nom character varying(60) NOT NULL,
    enregistrement_id text,
    anciennes_valeurs jsonb,
    nouvelles_valeurs jsonb,
    nom_poste character varying(100),
    date_heure timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT journal_audit_action_check CHECK (((action)::text = ANY (ARRAY[('INSERT'::character varying)::text, ('UPDATE'::character varying)::text, ('DELETE'::character varying)::text])))
);

GRANT SELECT,INSERT ON TABLE public.journal_audit TO pressing_app;

ALTER TABLE public.journal_audit ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.journal_audit_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.journal_audit_id_seq TO pressing_app;

CREATE TABLE public.journal_connexion (
    id bigint NOT NULL,
    utilisateur_id bigint,
    entreprise_id bigint,
    nom_utilisateur_saisi character varying(60) NOT NULL,
    succes boolean NOT NULL,
    motif_echec character varying(100),
    nom_poste character varying(100),
    adresse_ip character varying(45),
    date_heure timestamp with time zone DEFAULT now() NOT NULL
);

GRANT SELECT ON TABLE public.journal_connexion TO pressing_app;

ALTER TABLE public.journal_connexion ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.journal_connexion_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.journal_connexion_id_seq TO pressing_app;

CREATE TABLE public.licence (
    id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    cle_licence character varying(100) NOT NULL,
    type_licence character varying(20) DEFAULT 'ESSAI'::character varying NOT NULL,
    statut character varying(15) DEFAULT 'ACTIVE'::character varying NOT NULL,
    date_debut date DEFAULT CURRENT_DATE NOT NULL,
    date_fin date,
    nb_agences_max integer,
    nb_utilisateurs_max integer,
    observations text,
    cree_par_id bigint,
    cree_le timestamp with time zone DEFAULT now() NOT NULL,
    modifie_le timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT ck_licence_periode CHECK (((date_fin IS NULL) OR (date_fin > date_debut))),
    CONSTRAINT licence_nb_agences_max_check CHECK (((nb_agences_max IS NULL) OR (nb_agences_max > 0))),
    CONSTRAINT licence_nb_utilisateurs_max_check CHECK (((nb_utilisateurs_max IS NULL) OR (nb_utilisateurs_max > 0))),
    CONSTRAINT licence_statut_check CHECK (((statut)::text = ANY (ARRAY[('ACTIVE'::character varying)::text, ('SUSPENDUE'::character varying)::text, ('REVOQUEE'::character varying)::text]))),
    CONSTRAINT licence_type_licence_check CHECK (((type_licence)::text = ANY (ARRAY[('ESSAI'::character varying)::text, ('STANDARD'::character varying)::text, ('PREMIUM'::character varying)::text])))
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.licence TO pressing_app;

ALTER TABLE public.licence ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.licence_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.licence_id_seq TO pressing_app;

CREATE TABLE public.ligne_commande (
    id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    commande_id bigint NOT NULL,
    article_id bigint NOT NULL,
    prestation_id bigint NOT NULL,
    tarif_id bigint,
    designation_article character varying(100) NOT NULL,
    designation_prestation character varying(100) NOT NULL,
    quantite integer NOT NULL,
    prix_unitaire numeric(14,2) NOT NULL,
    remise_ligne numeric(14,2) DEFAULT 0 NOT NULL,
    total_ligne numeric(14,2) GENERATED ALWAYS AS ((((quantite)::numeric * prix_unitaire) - remise_ligne)) STORED,
    etiquette character varying(30),
    etat_initial text,
    observations text,
    cree_le timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT ck_ligne_total_positif CHECK (((((quantite)::numeric * prix_unitaire) - remise_ligne) >= (0)::numeric)),
    CONSTRAINT ligne_commande_prix_unitaire_check CHECK ((prix_unitaire >= (0)::numeric)),
    CONSTRAINT ligne_commande_quantite_check CHECK ((quantite > 0)),
    CONSTRAINT ligne_commande_remise_ligne_check CHECK ((remise_ligne >= (0)::numeric))
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.ligne_commande TO pressing_app;

ALTER TABLE public.ligne_commande ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.ligne_commande_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.ligne_commande_id_seq TO pressing_app;

CREATE TABLE public.livraison (
    id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    agence_id bigint NOT NULL,
    commande_id bigint NOT NULL,
    zone_id bigint NOT NULL,
    livreur_id bigint,
    adresse text NOT NULL,
    prix numeric(18,2) NOT NULL,
    devise_code character varying(10) NOT NULL,
    statut character varying(12) DEFAULT 'DEMANDEE'::character varying NOT NULL,
    assignee_le timestamp with time zone,
    livree_le timestamp with time zone,
    motif_echec text,
    cree_le timestamp with time zone DEFAULT now() NOT NULL,
    modifie_le timestamp with time zone DEFAULT now() NOT NULL,
    code_hash text,
    tentatives smallint DEFAULT 0 NOT NULL,
    nom_receptionnaire character varying(150),
    mode_confirmation character varying(10),
    signature bytea,
    motif_remise_solde text,
    motif_annulation text,
    annulee_le timestamp with time zone,
    depart_le timestamp with time zone,
    numero_tentative smallint DEFAULT 1 NOT NULL,
    motif_echec_code character varying(30),
    quartier character varying(120),
    point_repere text,
    telephone_contact character varying(30),
    indications text,
    date_souhaitee date,
    creneau_id bigint,
    type_tarif character varying(20) DEFAULT 'NORMAL'::character varying NOT NULL,
    motif_tarif text,
    CONSTRAINT livraison_mode_confirmation_check CHECK (((mode_confirmation)::text = ANY ((ARRAY['CODE'::character varying, 'SIGNATURE'::character varying])::text[]))),
    CONSTRAINT livraison_motif_echec_code_check CHECK (((motif_echec_code IS NULL) OR ((motif_echec_code)::text = ANY ((ARRAY['CLIENT_ABSENT'::character varying, 'ADRESSE_INTROUVABLE'::character varying, 'REFUS'::character varying, 'EXPIREE'::character varying, 'AUTRE'::character varying])::text[])))),
    CONSTRAINT livraison_prix_check CHECK ((prix >= (0)::numeric)),
    CONSTRAINT livraison_statut_check CHECK (((statut)::text = ANY ((ARRAY['DEMANDEE'::character varying, 'ASSIGNEE'::character varying, 'LIVREE'::character varying, 'NON_LIVREE'::character varying, 'ANNULEE'::character varying])::text[]))),
    CONSTRAINT livraison_type_tarif_check CHECK (((type_tarif)::text = ANY ((ARRAY['NORMAL'::character varying, 'GRATUIT_SEUIL'::character varying, 'EXCEPTIONNEL'::character varying])::text[])))
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.livraison TO pressing_app;

CREATE TABLE public.livraison_historique (
    id bigint NOT NULL,
    livraison_id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    evenement character varying(30) NOT NULL,
    statut_ancien character varying(12),
    statut_nouveau character varying(12) NOT NULL,
    utilisateur_id bigint,
    nom_poste character varying(100),
    commentaire text,
    cree_le timestamp with time zone DEFAULT now() NOT NULL
);

GRANT SELECT,INSERT ON TABLE public.livraison_historique TO pressing_app;

ALTER TABLE public.livraison_historique ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.livraison_historique_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.livraison_historique_id_seq TO pressing_app;

ALTER TABLE public.livraison ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.livraison_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.livraison_id_seq TO pressing_app;

CREATE TABLE public.livreur (
    id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    nom character varying(150) NOT NULL,
    email character varying(255) NOT NULL,
    actif boolean DEFAULT true NOT NULL,
    cree_le timestamp with time zone DEFAULT now() NOT NULL,
    telephone character varying(30),
    moyen_transport character varying(20),
    utilisateur_id bigint,
    CONSTRAINT livreur_moyen_transport_check CHECK (((moyen_transport IS NULL) OR ((moyen_transport)::text = ANY ((ARRAY['MOTO'::character varying, 'VELO'::character varying, 'VOITURE'::character varying, 'A_PIED'::character varying, 'AUTRE'::character varying])::text[]))))
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.livreur TO pressing_app;

CREATE TABLE public.livreur_agence (
    livreur_id bigint NOT NULL,
    agence_id bigint NOT NULL,
    cree_le timestamp with time zone DEFAULT now() NOT NULL
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.livreur_agence TO pressing_app;

ALTER TABLE public.livreur ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.livreur_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.livreur_id_seq TO pressing_app;

CREATE TABLE public.modele_email (
    id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    type_email character varying(40) NOT NULL,
    sujet character varying(200) NOT NULL,
    corps_html text NOT NULL,
    corps_texte text,
    actif boolean DEFAULT true NOT NULL,
    modifie_par bigint,
    modifie_le timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT modele_email_check CHECK (((btrim((sujet)::text) <> ''::text) AND (btrim(corps_html) <> ''::text)))
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.modele_email TO pressing_app;

ALTER TABLE public.modele_email ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.modele_email_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.modele_email_id_seq TO pressing_app;

CREATE TABLE public.modele_email_variable (
    type_email character varying(40) NOT NULL,
    variable character varying(40) NOT NULL,
    description text NOT NULL
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.modele_email_variable TO pressing_app;

CREATE TABLE public.modele_impression (
    id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    agence_id bigint,
    type_document character varying(30) NOT NULL,
    format character varying(15) NOT NULL,
    entete text,
    pied_page text,
    afficher_logo boolean DEFAULT true NOT NULL,
    actif boolean DEFAULT true NOT NULL,
    cree_le timestamp with time zone DEFAULT now() NOT NULL,
    modifie_le timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT modele_impression_format_check CHECK (((format)::text = ANY (ARRAY[('THERMIQUE_58'::character varying)::text, ('THERMIQUE_80'::character varying)::text, ('A4'::character varying)::text]))),
    CONSTRAINT modele_impression_type_document_check CHECK (((type_document)::text = ANY (ARRAY[('TICKET_DEPOT'::character varying)::text, ('RECU_PAIEMENT'::character varying)::text, ('FACTURE_A4'::character varying)::text, ('RAPPORT_CAISSE'::character varying)::text])))
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.modele_impression TO pressing_app;

ALTER TABLE public.modele_impression ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.modele_impression_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.modele_impression_id_seq TO pressing_app;

CREATE TABLE public.mouvement_caisse (
    id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    agence_id bigint NOT NULL,
    session_caisse_id bigint NOT NULL,
    type_mouvement character varying(10) NOT NULL,
    montant numeric(14,2) NOT NULL,
    devise_code character varying(3) NOT NULL,
    motif text NOT NULL,
    utilisateur_id bigint NOT NULL,
    date_mouvement timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT mouvement_caisse_montant_check CHECK ((montant > (0)::numeric)),
    CONSTRAINT mouvement_caisse_type_mouvement_check CHECK (((type_mouvement)::text = ANY (ARRAY[('ENTREE'::character varying)::text, ('SORTIE'::character varying)::text])))
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.mouvement_caisse TO pressing_app;

ALTER TABLE public.mouvement_caisse ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.mouvement_caisse_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.mouvement_caisse_id_seq TO pressing_app;

CREATE TABLE public.mouvement_fidelite (
    id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    client_id bigint NOT NULL,
    commande_id bigint,
    agence_id bigint,
    type_mouvement character varying(12) NOT NULL,
    points integer NOT NULL,
    motif text,
    cree_par_id bigint,
    cree_le timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT mouvement_fidelite_check CHECK ((((type_mouvement)::text <> 'AJUSTEMENT'::text) OR ((motif IS NOT NULL) AND (btrim(motif) <> ''::text)))),
    CONSTRAINT mouvement_fidelite_points_check CHECK ((points <> 0)),
    CONSTRAINT mouvement_fidelite_type_mouvement_check CHECK (((type_mouvement)::text = ANY ((ARRAY['GAIN'::character varying, 'ANNULATION'::character varying, 'AJUSTEMENT'::character varying])::text[])))
);

GRANT SELECT,INSERT ON TABLE public.mouvement_fidelite TO pressing_app;

ALTER TABLE public.mouvement_fidelite ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.mouvement_fidelite_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.mouvement_fidelite_id_seq TO pressing_app;

CREATE TABLE public.moyen_paiement (
    id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    code character varying(30) NOT NULL,
    libelle character varying(100) NOT NULL,
    est_especes boolean DEFAULT false NOT NULL,
    ordre integer DEFAULT 0 NOT NULL,
    actif boolean DEFAULT true NOT NULL
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.moyen_paiement TO pressing_app;

ALTER TABLE public.moyen_paiement ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.moyen_paiement_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.moyen_paiement_id_seq TO pressing_app;

CREATE TABLE public.notification (
    id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    agence_id bigint,
    type_notification character varying(30) NOT NULL,
    niveau character varying(10) DEFAULT 'INFO'::character varying NOT NULL,
    titre character varying(150) NOT NULL,
    message text NOT NULL,
    commande_id bigint,
    destinataire_id bigint,
    cree_le timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT notification_niveau_check CHECK (((niveau)::text = ANY (ARRAY[('INFO'::character varying)::text, ('ATTENTION'::character varying)::text, ('IMPORTANT'::character varying)::text]))),
    CONSTRAINT notification_type_notification_check CHECK (((type_notification)::text = ANY (ARRAY[('COMMANDE_PRETE'::character varying)::text, ('COMMANDE_EN_RETARD'::character varying)::text, ('PAIEMENT_INCOMPLET'::character varying)::text, ('SYSTEME'::character varying)::text])))
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.notification TO pressing_app;

ALTER TABLE public.notification ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.notification_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.notification_id_seq TO pressing_app;

CREATE TABLE public.notification_lecture (
    notification_id bigint NOT NULL,
    utilisateur_id bigint NOT NULL,
    lue_le timestamp with time zone DEFAULT now() NOT NULL
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.notification_lecture TO pressing_app;

CREATE TABLE public.paiement (
    id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    agence_id bigint NOT NULL,
    commande_id bigint NOT NULL,
    type_operation character varying(15) NOT NULL,
    montant numeric(14,2) NOT NULL,
    devise_code character varying(3) NOT NULL,
    moyen_paiement_id bigint NOT NULL,
    reference_externe character varying(100),
    numero_recu character varying(40) NOT NULL,
    date_paiement timestamp with time zone DEFAULT now() NOT NULL,
    utilisateur_id bigint NOT NULL,
    session_caisse_id bigint,
    paiement_origine_id bigint,
    motif text,
    cree_le timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT ck_paiement_coherence CHECK (((((type_operation)::text = 'PAIEMENT'::text) AND (paiement_origine_id IS NULL)) OR (((type_operation)::text = 'REMBOURSEMENT'::text) AND (paiement_origine_id IS NOT NULL) AND (motif IS NOT NULL)))),
    CONSTRAINT paiement_montant_check CHECK ((montant > (0)::numeric)),
    CONSTRAINT paiement_type_operation_check CHECK (((type_operation)::text = ANY (ARRAY[('PAIEMENT'::character varying)::text, ('REMBOURSEMENT'::character varying)::text])))
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.paiement TO pressing_app;

ALTER TABLE public.paiement ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.paiement_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.paiement_id_seq TO pressing_app;

CREATE TABLE public.parametre (
    id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    agence_id bigint,
    cle character varying(80) NOT NULL,
    valeur text,
    modifie_par_id bigint,
    modifie_le timestamp with time zone DEFAULT now() NOT NULL
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.parametre TO pressing_app;

ALTER TABLE public.parametre ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.parametre_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.parametre_id_seq TO pressing_app;

CREATE TABLE public.permission (
    id bigint NOT NULL,
    code character varying(60) NOT NULL,
    module character varying(40) NOT NULL,
    libelle character varying(150) NOT NULL
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.permission TO pressing_app;

ALTER TABLE public.permission ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.permission_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.permission_id_seq TO pressing_app;

CREATE TABLE public.prestation (
    id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    nom character varying(100) NOT NULL,
    description text,
    duree_indicative_minutes integer,
    ordre_affichage integer DEFAULT 0 NOT NULL,
    actif boolean DEFAULT true NOT NULL,
    cree_le timestamp with time zone DEFAULT now() NOT NULL,
    modifie_le timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT prestation_duree_indicative_minutes_check CHECK (((duree_indicative_minutes IS NULL) OR (duree_indicative_minutes > 0)))
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.prestation TO pressing_app;

ALTER TABLE public.prestation ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.prestation_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.prestation_id_seq TO pressing_app;

CREATE TABLE public.profil_employe (
    utilisateur_id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    matricule character varying(30),
    poste character varying(100),
    date_embauche date,
    date_depart date,
    adresse text,
    observations text,
    cree_le timestamp with time zone DEFAULT now() NOT NULL,
    modifie_le timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT ck_profil_dates CHECK (((date_depart IS NULL) OR (date_embauche IS NULL) OR (date_depart >= date_embauche)))
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.profil_employe TO pressing_app;

CREATE TABLE public.recompense_client (
    id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    client_id bigint NOT NULL,
    regle_id bigint NOT NULL,
    rang integer NOT NULL,
    type_recompense character varying(20) NOT NULL,
    valeur numeric(18,2) NOT NULL,
    devise_code character varying(10),
    statut character varying(12) DEFAULT 'DISPONIBLE'::character varying NOT NULL,
    obtenue_le timestamp with time zone DEFAULT now() NOT NULL,
    utilisee_le timestamp with time zone,
    commande_utilisation_id bigint,
    expire_le timestamp with time zone NOT NULL,
    motif_annulation text,
    commande_declencheur_id bigint,
    agence_obtention_id bigint,
    agence_utilisation_id bigint,
    CONSTRAINT recompense_client_statut_check CHECK (((statut)::text = ANY ((ARRAY['DISPONIBLE'::character varying, 'UTILISEE'::character varying, 'EXPIREE'::character varying, 'ANNULEE'::character varying])::text[])))
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.recompense_client TO pressing_app;

ALTER TABLE public.recompense_client ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.recompense_client_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.recompense_client_id_seq TO pressing_app;

CREATE TABLE public.regle_fidelite (
    id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    seuil_commandes integer NOT NULL,
    type_recompense character varying(20) NOT NULL,
    valeur numeric(18,2) NOT NULL,
    devise_code character varying(10),
    actif boolean DEFAULT true NOT NULL,
    cree_le timestamp with time zone DEFAULT now() NOT NULL,
    montant_minimum numeric(18,2),
    validite_jours integer DEFAULT 90 NOT NULL,
    cumul_remise_exceptionnelle boolean DEFAULT false NOT NULL,
    CONSTRAINT regle_fidelite_check CHECK ((((type_recompense)::text <> 'REMISE_POURCENT'::text) OR (valeur <= (100)::numeric))),
    CONSTRAINT regle_fidelite_check1 CHECK ((((type_recompense)::text <> 'REMISE_MONTANT'::text) OR (devise_code IS NOT NULL))),
    CONSTRAINT regle_fidelite_montant_minimum_check CHECK (((montant_minimum IS NULL) OR (montant_minimum >= (0)::numeric))),
    CONSTRAINT regle_fidelite_seuil_commandes_check CHECK ((seuil_commandes > 0)),
    CONSTRAINT regle_fidelite_type_recompense_check CHECK (((type_recompense)::text = ANY ((ARRAY['REMISE_POURCENT'::character varying, 'REMISE_MONTANT'::character varying])::text[]))),
    CONSTRAINT regle_fidelite_valeur_check CHECK ((valeur > (0)::numeric)),
    CONSTRAINT regle_fidelite_validite_jours_check CHECK ((validite_jours > 0))
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.regle_fidelite TO pressing_app;

ALTER TABLE public.regle_fidelite ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.regle_fidelite_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.regle_fidelite_id_seq TO pressing_app;

CREATE TABLE public.role (
    id bigint NOT NULL,
    entreprise_id bigint,
    code character varying(40) NOT NULL,
    libelle character varying(100) NOT NULL,
    description text,
    est_systeme boolean DEFAULT false NOT NULL,
    cree_le timestamp with time zone DEFAULT now() NOT NULL
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.role TO pressing_app;

ALTER TABLE public.role ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.role_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.role_id_seq TO pressing_app;

CREATE TABLE public.role_permission (
    role_id bigint NOT NULL,
    permission_id bigint NOT NULL
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.role_permission TO pressing_app;

CREATE TABLE public.session_caisse (
    id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    agence_id bigint NOT NULL,
    utilisateur_id bigint NOT NULL,
    statut character varying(10) DEFAULT 'OUVERTE'::character varying NOT NULL,
    devise_code character varying(3) NOT NULL,
    fond_initial numeric(14,2) DEFAULT 0 NOT NULL,
    ouverte_le timestamp with time zone DEFAULT now() NOT NULL,
    cloturee_le timestamp with time zone,
    cloture_par_id bigint,
    solde_theorique numeric(14,2),
    montant_compte numeric(14,2),
    ecart numeric(14,2) GENERATED ALWAYS AS ((montant_compte - solde_theorique)) STORED,
    observations_cloture text,
    CONSTRAINT ck_session_statut CHECK (((((statut)::text = 'OUVERTE'::text) AND (cloturee_le IS NULL)) OR (((statut)::text = 'CLOTUREE'::text) AND (cloturee_le IS NOT NULL) AND (montant_compte IS NOT NULL) AND (solde_theorique IS NOT NULL)))),
    CONSTRAINT session_caisse_fond_initial_check CHECK ((fond_initial >= (0)::numeric))
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.session_caisse TO pressing_app;

ALTER TABLE public.session_caisse ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.session_caisse_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.session_caisse_id_seq TO pressing_app;

CREATE TABLE public.suivi_production (
    id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    commande_id bigint NOT NULL,
    ligne_commande_id bigint NOT NULL,
    etape_id bigint NOT NULL,
    statut character varying(10) DEFAULT 'EN_COURS'::character varying NOT NULL,
    debut_le timestamp with time zone DEFAULT now() NOT NULL,
    fin_le timestamp with time zone,
    employe_id bigint NOT NULL,
    observations text,
    cree_le timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT ck_suivi_statut CHECK (((((statut)::text = 'EN_COURS'::text) AND (fin_le IS NULL)) OR (((statut)::text = 'TERMINEE'::text) AND (fin_le IS NOT NULL) AND (fin_le >= debut_le))))
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.suivi_production TO pressing_app;

ALTER TABLE public.suivi_production ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.suivi_production_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.suivi_production_id_seq TO pressing_app;

CREATE TABLE public.tarif (
    id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    article_id bigint NOT NULL,
    prestation_id bigint NOT NULL,
    agence_id bigint,
    prix numeric(14,2) NOT NULL,
    devise_code character varying(3) NOT NULL,
    date_debut date DEFAULT CURRENT_DATE NOT NULL,
    date_fin date,
    cree_par_id bigint,
    cree_le timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT ck_tarif_periode CHECK (((date_fin IS NULL) OR (date_fin > date_debut))),
    CONSTRAINT tarif_prix_check CHECK ((prix >= (0)::numeric))
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.tarif TO pressing_app;

ALTER TABLE public.tarif ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.tarif_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.tarif_id_seq TO pressing_app;

CREATE TABLE public.tarif_livraison (
    id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    zone_id bigint NOT NULL,
    prix numeric(18,2) NOT NULL,
    devise_code character varying(10) NOT NULL,
    date_debut date DEFAULT CURRENT_DATE NOT NULL,
    date_fin date,
    cree_le timestamp with time zone DEFAULT now() NOT NULL,
    seuil_gratuite numeric(18,2),
    CONSTRAINT tarif_livraison_check CHECK (((date_fin IS NULL) OR (date_fin >= date_debut))),
    CONSTRAINT tarif_livraison_prix_check CHECK ((prix >= (0)::numeric)),
    CONSTRAINT tarif_livraison_seuil_check CHECK (((seuil_gratuite IS NULL) OR (seuil_gratuite > (0)::numeric)))
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.tarif_livraison TO pressing_app;

ALTER TABLE public.tarif_livraison ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.tarif_livraison_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.tarif_livraison_id_seq TO pressing_app;

CREATE TABLE public.utilisateur (
    id bigint NOT NULL,
    entreprise_id bigint,
    nom_utilisateur character varying(60) NOT NULL,
    mot_de_passe_hash text NOT NULL,
    nom character varying(100) NOT NULL,
    prenom character varying(100),
    email character varying(150),
    telephone character varying(30),
    est_admin_plateforme boolean DEFAULT false NOT NULL,
    doit_changer_mot_de_passe boolean DEFAULT true NOT NULL,
    actif boolean DEFAULT true NOT NULL,
    nb_echecs_connexion integer DEFAULT 0 NOT NULL,
    verrouille_jusqua timestamp with time zone,
    derniere_connexion timestamp with time zone,
    cree_le timestamp with time zone DEFAULT now() NOT NULL,
    modifie_le timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT ck_utilisateur_portee CHECK ((est_admin_plateforme OR (entreprise_id IS NOT NULL)))
);

GRANT INSERT,DELETE,UPDATE ON TABLE public.utilisateur TO pressing_app;

GRANT SELECT(id) ON TABLE public.utilisateur TO pressing_app;

GRANT SELECT(entreprise_id) ON TABLE public.utilisateur TO pressing_app;

GRANT SELECT(nom_utilisateur) ON TABLE public.utilisateur TO pressing_app;

GRANT SELECT(nom) ON TABLE public.utilisateur TO pressing_app;

GRANT SELECT(prenom) ON TABLE public.utilisateur TO pressing_app;

GRANT SELECT(email) ON TABLE public.utilisateur TO pressing_app;

GRANT SELECT(telephone) ON TABLE public.utilisateur TO pressing_app;

GRANT SELECT(est_admin_plateforme) ON TABLE public.utilisateur TO pressing_app;

GRANT SELECT(doit_changer_mot_de_passe) ON TABLE public.utilisateur TO pressing_app;

GRANT SELECT(actif) ON TABLE public.utilisateur TO pressing_app;

GRANT SELECT(nb_echecs_connexion) ON TABLE public.utilisateur TO pressing_app;

GRANT SELECT(verrouille_jusqua) ON TABLE public.utilisateur TO pressing_app;

GRANT SELECT(derniere_connexion) ON TABLE public.utilisateur TO pressing_app;

GRANT SELECT(cree_le) ON TABLE public.utilisateur TO pressing_app;

GRANT SELECT(modifie_le) ON TABLE public.utilisateur TO pressing_app;

CREATE TABLE public.utilisateur_agence (
    utilisateur_id bigint NOT NULL,
    agence_id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    attribue_le timestamp with time zone DEFAULT now() NOT NULL
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.utilisateur_agence TO pressing_app;

ALTER TABLE public.utilisateur ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.utilisateur_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.utilisateur_id_seq TO pressing_app;

CREATE TABLE public.utilisateur_role (
    utilisateur_id bigint NOT NULL,
    role_id bigint NOT NULL,
    attribue_le timestamp with time zone DEFAULT now() NOT NULL
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.utilisateur_role TO pressing_app;

CREATE VIEW public.v_commande_en_retard AS
 SELECT id,
    entreprise_id,
    agence_id,
    numero,
    client_id,
    statut,
    date_depot,
    date_retrait_prevue,
    date_livraison,
    sous_total,
    montant_remise,
    montant_taxe,
    montant_total,
    devise_code,
    observations,
    cree_par_id,
    livre_par_id,
    annulee_le,
    annulee_par_id,
    motif_annulation,
    cree_le,
    modifie_le
   FROM public.commande c
  WHERE (((statut)::text <> ALL (ARRAY[('LIVREE'::character varying)::text, ('ANNULEE'::character varying)::text])) AND (date_retrait_prevue IS NOT NULL) AND (date_retrait_prevue < now()));

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.v_commande_en_retard TO pressing_app;

CREATE VIEW public.v_commande_solde AS
SELECT
    NULL::bigint AS commande_id,
    NULL::bigint AS entreprise_id,
    NULL::bigint AS agence_id,
    NULL::character varying(30) AS numero,
    NULL::character varying(20) AS statut_commande,
    NULL::numeric(14,2) AS montant_total,
    NULL::character varying(3) AS devise_code,
    NULL::numeric AS total_paye,
    NULL::numeric AS total_rembourse,
    NULL::numeric AS net_paye,
    NULL::numeric AS solde_restant,
    NULL::text AS statut_paiement;

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.v_commande_solde TO pressing_app;

CREATE VIEW public.v_email_journal AS
 SELECT id,
    entreprise_id,
    agence_id,
    type_email,
    destinataire_email,
    statut,
    tentatives,
    prochaine_tentative,
    derniere_erreur,
    cree_le,
    envoye_le,
    commande_id,
    client_id,
    livraison_id
   FROM public.email_sortant;

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.v_email_journal TO pressing_app;

CREATE VIEW public.v_licence_entreprise AS
 SELECT e.id AS entreprise_id,
    l.id AS licence_id,
    l.type_licence,
    l.statut,
    l.date_debut,
    l.date_fin,
    l.nb_agences_max,
    l.nb_utilisateurs_max,
        CASE
            WHEN (l.id IS NULL) THEN 'AUCUNE'::character varying
            WHEN ((l.statut)::text <> 'ACTIVE'::text) THEN l.statut
            WHEN ((l.date_fin IS NOT NULL) AND (l.date_fin <= CURRENT_DATE)) THEN 'EXPIREE'::character varying
            ELSE 'VALIDE'::character varying
        END AS etat
   FROM (public.entreprise e
     LEFT JOIN LATERAL ( SELECT l2.id,
            l2.entreprise_id,
            l2.cle_licence,
            l2.type_licence,
            l2.statut,
            l2.date_debut,
            l2.date_fin,
            l2.nb_agences_max,
            l2.nb_utilisateurs_max,
            l2.observations,
            l2.cree_par_id,
            l2.cree_le,
            l2.modifie_le
           FROM public.licence l2
          WHERE ((l2.entreprise_id = e.id) AND ((l2.statut)::text <> 'REVOQUEE'::text) AND (l2.date_debut <= CURRENT_DATE))
          ORDER BY l2.date_debut DESC
         LIMIT 1) l ON (true));

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.v_licence_entreprise TO pressing_app;

CREATE VIEW public.v_livraison_etat AS
 SELECT id,
    entreprise_id,
    agence_id,
    commande_id,
    zone_id,
    livreur_id,
    statut,
        CASE statut
            WHEN 'DEMANDEE'::text THEN 'A_AFFECTER'::text
            WHEN 'ASSIGNEE'::text THEN
            CASE
                WHEN (depart_le IS NULL) THEN 'PLANIFIEE'::text
                ELSE 'EN_COURS'::text
            END
            WHEN 'LIVREE'::text THEN 'LIVREE'::text
            WHEN 'NON_LIVREE'::text THEN 'ECHEC'::text
            WHEN 'ANNULEE'::text THEN 'ANNULEE'::text
            ELSE NULL::text
        END AS statut_cdc,
    numero_tentative,
    depart_le,
    assignee_le,
    livree_le,
    motif_echec,
    motif_echec_code,
    motif_annulation
   FROM public.livraison l;

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.v_livraison_etat TO pressing_app;

CREATE VIEW public.v_session_caisse_resume AS
 SELECT id AS session_id,
    entreprise_id,
    agence_id,
    utilisateur_id,
    statut,
    devise_code,
    fond_initial,
    ouverte_le,
    cloturee_le,
        CASE
            WHEN ((statut)::text = 'OUVERTE'::text) THEN public.calculer_solde_theorique(id)
            ELSE solde_theorique
        END AS solde_theorique,
    montant_compte,
    ecart
   FROM public.session_caisse s;

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.v_session_caisse_resume TO pressing_app;

CREATE TABLE public.zone_livraison (
    id bigint NOT NULL,
    entreprise_id bigint NOT NULL,
    nom character varying(120) NOT NULL,
    description text,
    actif boolean DEFAULT true NOT NULL,
    cree_le timestamp with time zone DEFAULT now() NOT NULL,
    agence_id bigint
);

GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.zone_livraison TO pressing_app;

ALTER TABLE public.zone_livraison ALTER COLUMN id ADD GENERATED ALWAYS AS IDENTITY (
    SEQUENCE NAME public.zone_livraison_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);

GRANT SELECT,USAGE ON SEQUENCE public.zone_livraison_id_seq TO pressing_app;

ALTER TABLE ONLY public.agence
    ADD CONSTRAINT agence_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.article
    ADD CONSTRAINT article_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.client
    ADD CONSTRAINT client_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.commande
    ADD CONSTRAINT commande_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.compteur_commande
    ADD CONSTRAINT compteur_commande_pkey PRIMARY KEY (agence_id, annee);

ALTER TABLE ONLY public.compteur_recu
    ADD CONSTRAINT compteur_recu_pkey PRIMARY KEY (agence_id, annee);

ALTER TABLE ONLY public.configuration_smtp
    ADD CONSTRAINT configuration_smtp_pkey PRIMARY KEY (entreprise_id);

ALTER TABLE ONLY public.creneau_livraison
    ADD CONSTRAINT creneau_livraison_entreprise_id_libelle_key UNIQUE (entreprise_id, libelle);

ALTER TABLE ONLY public.creneau_livraison
    ADD CONSTRAINT creneau_livraison_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.depense
    ADD CONSTRAINT depense_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.devise
    ADD CONSTRAINT devise_pkey PRIMARY KEY (code);

ALTER TABLE ONLY public.email_sortant
    ADD CONSTRAINT email_sortant_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.entreprise
    ADD CONSTRAINT entreprise_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.etape_production
    ADD CONSTRAINT etape_production_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.licence
    ADD CONSTRAINT ex_licence_chevauchement EXCLUDE USING gist (entreprise_id WITH =, daterange(date_debut, date_fin, '[)'::text) WITH &&) WHERE (((statut)::text <> 'REVOQUEE'::text));

ALTER TABLE ONLY public.tarif
    ADD CONSTRAINT ex_tarif_chevauchement EXCLUDE USING gist (entreprise_id WITH =, article_id WITH =, prestation_id WITH =, COALESCE(agence_id, (0)::bigint) WITH =, daterange(date_debut, date_fin, '[)'::text) WITH &&);

ALTER TABLE ONLY public.historique_statut_commande
    ADD CONSTRAINT historique_statut_commande_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.impression_document
    ADD CONSTRAINT impression_document_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.journal_audit
    ADD CONSTRAINT journal_audit_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.journal_connexion
    ADD CONSTRAINT journal_connexion_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.licence
    ADD CONSTRAINT licence_cle_licence_key UNIQUE (cle_licence);

ALTER TABLE ONLY public.licence
    ADD CONSTRAINT licence_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.ligne_commande
    ADD CONSTRAINT ligne_commande_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.livraison_historique
    ADD CONSTRAINT livraison_historique_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.livraison
    ADD CONSTRAINT livraison_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.livreur_agence
    ADD CONSTRAINT livreur_agence_pkey PRIMARY KEY (livreur_id, agence_id);

ALTER TABLE ONLY public.livreur
    ADD CONSTRAINT livreur_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.modele_email
    ADD CONSTRAINT modele_email_entreprise_id_type_email_key UNIQUE (entreprise_id, type_email);

ALTER TABLE ONLY public.modele_email
    ADD CONSTRAINT modele_email_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.modele_email_variable
    ADD CONSTRAINT modele_email_variable_pkey PRIMARY KEY (type_email, variable);

ALTER TABLE ONLY public.modele_impression
    ADD CONSTRAINT modele_impression_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.mouvement_caisse
    ADD CONSTRAINT mouvement_caisse_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.mouvement_fidelite
    ADD CONSTRAINT mouvement_fidelite_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.moyen_paiement
    ADD CONSTRAINT moyen_paiement_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.notification_lecture
    ADD CONSTRAINT notification_lecture_pkey PRIMARY KEY (notification_id, utilisateur_id);

ALTER TABLE ONLY public.notification
    ADD CONSTRAINT notification_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.paiement
    ADD CONSTRAINT paiement_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.parametre
    ADD CONSTRAINT parametre_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.permission
    ADD CONSTRAINT permission_code_key UNIQUE (code);

ALTER TABLE ONLY public.permission
    ADD CONSTRAINT permission_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.prestation
    ADD CONSTRAINT prestation_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.profil_employe
    ADD CONSTRAINT profil_employe_pkey PRIMARY KEY (utilisateur_id);

ALTER TABLE ONLY public.recompense_client
    ADD CONSTRAINT recompense_client_client_id_rang_key UNIQUE (client_id, rang);

ALTER TABLE ONLY public.recompense_client
    ADD CONSTRAINT recompense_client_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.regle_fidelite
    ADD CONSTRAINT regle_fidelite_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.role_permission
    ADD CONSTRAINT role_permission_pkey PRIMARY KEY (role_id, permission_id);

ALTER TABLE ONLY public.role
    ADD CONSTRAINT role_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.session_caisse
    ADD CONSTRAINT session_caisse_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.suivi_production
    ADD CONSTRAINT suivi_production_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.tarif_livraison
    ADD CONSTRAINT tarif_livraison_pas_de_chevauchement EXCLUDE USING gist (zone_id WITH =, daterange(date_debut, date_fin, '[]'::text) WITH &&);

ALTER TABLE ONLY public.tarif_livraison
    ADD CONSTRAINT tarif_livraison_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.tarif
    ADD CONSTRAINT tarif_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.utilisateur_agence
    ADD CONSTRAINT utilisateur_agence_pkey PRIMARY KEY (utilisateur_id, agence_id);

ALTER TABLE ONLY public.utilisateur
    ADD CONSTRAINT utilisateur_pkey PRIMARY KEY (id);

ALTER TABLE ONLY public.utilisateur_role
    ADD CONSTRAINT utilisateur_role_pkey PRIMARY KEY (utilisateur_id, role_id);

ALTER TABLE ONLY public.agence
    ADD CONSTRAINT ux_agence_code UNIQUE (entreprise_id, code);

ALTER TABLE ONLY public.agence
    ADD CONSTRAINT ux_agence_id_entreprise UNIQUE (id, entreprise_id);

ALTER TABLE ONLY public.article
    ADD CONSTRAINT ux_article_id_entreprise UNIQUE (id, entreprise_id);

ALTER TABLE ONLY public.client
    ADD CONSTRAINT ux_client_id_entreprise UNIQUE (id, entreprise_id);

ALTER TABLE ONLY public.commande
    ADD CONSTRAINT ux_commande_id_entreprise UNIQUE (id, entreprise_id);

ALTER TABLE ONLY public.commande
    ADD CONSTRAINT ux_commande_numero UNIQUE (agence_id, numero);

ALTER TABLE ONLY public.etape_production
    ADD CONSTRAINT ux_etape_id_entreprise UNIQUE (id, entreprise_id);

ALTER TABLE ONLY public.ligne_commande
    ADD CONSTRAINT ux_ligne_id_commande_entreprise UNIQUE (id, commande_id, entreprise_id);

ALTER TABLE ONLY public.moyen_paiement
    ADD CONSTRAINT ux_moyen_id_entreprise UNIQUE (id, entreprise_id);

ALTER TABLE ONLY public.paiement
    ADD CONSTRAINT ux_paiement_id_entreprise UNIQUE (id, entreprise_id);

ALTER TABLE ONLY public.paiement
    ADD CONSTRAINT ux_paiement_recu UNIQUE (agence_id, numero_recu);

ALTER TABLE ONLY public.prestation
    ADD CONSTRAINT ux_prestation_id_entreprise UNIQUE (id, entreprise_id);

ALTER TABLE ONLY public.session_caisse
    ADD CONSTRAINT ux_session_id_entreprise UNIQUE (id, entreprise_id);

ALTER TABLE ONLY public.tarif
    ADD CONSTRAINT ux_tarif_id_entreprise UNIQUE (id, entreprise_id);

ALTER TABLE ONLY public.utilisateur
    ADD CONSTRAINT ux_utilisateur_id_entreprise UNIQUE (id, entreprise_id);

ALTER TABLE ONLY public.zone_livraison
    ADD CONSTRAINT zone_livraison_entreprise_id_nom_key UNIQUE (entreprise_id, nom);

ALTER TABLE ONLY public.zone_livraison
    ADD CONSTRAINT zone_livraison_pkey PRIMARY KEY (id);

CREATE INDEX ix_agence_entreprise ON public.agence USING btree (entreprise_id);

CREATE INDEX ix_audit_entreprise ON public.journal_audit USING btree (entreprise_id, date_heure DESC);

CREATE INDEX ix_audit_table ON public.journal_audit USING btree (table_nom, enregistrement_id);

CREATE INDEX ix_audit_user ON public.journal_audit USING btree (utilisateur_id, date_heure DESC);

CREATE INDEX ix_client_nom ON public.client USING btree (entreprise_id, lower((nom)::text));

CREATE INDEX ix_client_nom_trgm ON public.client USING gin (lower((nom)::text) public.gin_trgm_ops);

CREATE INDEX ix_client_tel_trgm ON public.client USING gin (telephone public.gin_trgm_ops);

CREATE INDEX ix_client_telephone ON public.client USING btree (entreprise_id, telephone);

CREATE INDEX ix_commande_a_retirer ON public.commande USING btree (agence_id, date_retrait_prevue) WHERE ((statut)::text <> ALL (ARRAY[('LIVREE'::character varying)::text, ('ANNULEE'::character varying)::text]));

CREATE INDEX ix_commande_agence_statut ON public.commande USING btree (entreprise_id, agence_id, statut);

CREATE INDEX ix_commande_client ON public.commande USING btree (client_id);

CREATE INDEX ix_commande_date_depot ON public.commande USING btree (entreprise_id, agence_id, date_depot DESC);

CREATE INDEX ix_depense_agence ON public.depense USING btree (entreprise_id, agence_id, date_depense DESC);

CREATE INDEX ix_depense_session ON public.depense USING btree (session_caisse_id);

CREATE INDEX ix_email_a_envoyer ON public.email_sortant USING btree (prochaine_tentative) WHERE ((statut)::text = 'EN_ATTENTE'::text);

CREATE INDEX ix_hist_statut_commande ON public.historique_statut_commande USING btree (commande_id, date_heure);

CREATE INDEX ix_impression_commande ON public.impression_document USING btree (commande_id);

CREATE INDEX ix_impression_paiement ON public.impression_document USING btree (paiement_id);

CREATE INDEX ix_journal_connexion_entreprise ON public.journal_connexion USING btree (entreprise_id, date_heure DESC);

CREATE INDEX ix_journal_connexion_user ON public.journal_connexion USING btree (utilisateur_id, date_heure DESC);

CREATE INDEX ix_licence_entreprise ON public.licence USING btree (entreprise_id, date_debut DESC);

CREATE INDEX ix_ligne_article ON public.ligne_commande USING btree (article_id);

CREATE INDEX ix_ligne_commande ON public.ligne_commande USING btree (commande_id);

CREATE INDEX ix_livraison_historique ON public.livraison_historique USING btree (livraison_id, cree_le);

CREATE INDEX ix_mouvement_fidelite_client ON public.mouvement_fidelite USING btree (client_id);

CREATE INDEX ix_mouvement_session ON public.mouvement_caisse USING btree (session_caisse_id);

CREATE INDEX ix_notification_agence ON public.notification USING btree (entreprise_id, agence_id, cree_le DESC);

CREATE INDEX ix_paiement_agence ON public.paiement USING btree (entreprise_id, agence_id, date_paiement DESC);

CREATE INDEX ix_paiement_commande ON public.paiement USING btree (commande_id);

CREATE INDEX ix_paiement_origine ON public.paiement USING btree (paiement_origine_id);

CREATE INDEX ix_paiement_session ON public.paiement USING btree (session_caisse_id);

CREATE INDEX ix_role_permission_perm ON public.role_permission USING btree (permission_id);

CREATE INDEX ix_session_agence ON public.session_caisse USING btree (entreprise_id, agence_id, ouverte_le DESC);

CREATE INDEX ix_suivi_commande ON public.suivi_production USING btree (commande_id);

CREATE INDEX ix_suivi_ligne ON public.suivi_production USING btree (ligne_commande_id, debut_le);

CREATE INDEX ix_tarif_livraison_zone ON public.tarif_livraison USING btree (zone_id, date_debut DESC);

CREATE INDEX ix_tarif_recherche ON public.tarif USING btree (entreprise_id, article_id, prestation_id, agence_id, date_debut DESC);

CREATE INDEX ix_utilisateur_agence_agence ON public.utilisateur_agence USING btree (agence_id);

CREATE INDEX ix_utilisateur_entreprise ON public.utilisateur USING btree (entreprise_id);

CREATE INDEX ix_utilisateur_role_role ON public.utilisateur_role USING btree (role_id);

CREATE UNIQUE INDEX uq_email_une_fois_par_commande ON public.email_sortant USING btree (commande_id, type_email) WHERE ((type_email)::text = ANY ((ARRAY['COMMANDE_PRETE'::character varying, 'DERNIER_AVERTISSEMENT'::character varying])::text[]));

CREATE UNIQUE INDEX uq_livraison_active ON public.livraison USING btree (commande_id) WHERE ((statut)::text = ANY ((ARRAY['DEMANDEE'::character varying, 'ASSIGNEE'::character varying, 'LIVREE'::character varying])::text[]));

CREATE UNIQUE INDEX uq_livreur_email ON public.livreur USING btree (entreprise_id, lower((email)::text));

CREATE UNIQUE INDEX uq_livreur_utilisateur ON public.livreur USING btree (utilisateur_id) WHERE (utilisateur_id IS NOT NULL);

CREATE UNIQUE INDEX uq_mouvement_fidelite_commande ON public.mouvement_fidelite USING btree (commande_id, type_mouvement) WHERE ((type_mouvement)::text = ANY ((ARRAY['GAIN'::character varying, 'ANNULATION'::character varying])::text[]));

CREATE UNIQUE INDEX uq_recompense_une_par_commande ON public.recompense_client USING btree (commande_utilisation_id) WHERE (commande_utilisation_id IS NOT NULL);

CREATE UNIQUE INDEX uq_regle_fidelite_active ON public.regle_fidelite USING btree (entreprise_id) WHERE actif;

CREATE UNIQUE INDEX ux_article_nom ON public.article USING btree (entreprise_id, lower((nom)::text));

CREATE UNIQUE INDEX ux_entreprise_nom ON public.entreprise USING btree (lower((nom)::text));

CREATE UNIQUE INDEX ux_etape_code ON public.etape_production USING btree (entreprise_id, upper((code)::text));

CREATE UNIQUE INDEX ux_impression_numero ON public.impression_document USING btree (type_document, COALESCE(commande_id, (0)::bigint), COALESCE(paiement_id, (0)::bigint), COALESCE(session_caisse_id, (0)::bigint), numero_impression);

CREATE UNIQUE INDEX ux_ligne_etiquette ON public.ligne_commande USING btree (commande_id, etiquette) WHERE (etiquette IS NOT NULL);

CREATE UNIQUE INDEX ux_modele_impression ON public.modele_impression USING btree (entreprise_id, COALESCE(agence_id, (0)::bigint), type_document, format);

CREATE UNIQUE INDEX ux_moyen_code ON public.moyen_paiement USING btree (entreprise_id, upper((code)::text));

CREATE UNIQUE INDEX ux_notification_par_commande ON public.notification USING btree (commande_id, type_notification) WHERE ((commande_id IS NOT NULL) AND ((type_notification)::text = ANY (ARRAY[('COMMANDE_PRETE'::character varying)::text, ('COMMANDE_EN_RETARD'::character varying)::text, ('PAIEMENT_INCOMPLET'::character varying)::text])));

CREATE UNIQUE INDEX ux_parametre ON public.parametre USING btree (entreprise_id, COALESCE(agence_id, (0)::bigint), lower((cle)::text));

CREATE UNIQUE INDEX ux_prestation_nom ON public.prestation USING btree (entreprise_id, lower((nom)::text));

CREATE UNIQUE INDEX ux_profil_matricule ON public.profil_employe USING btree (entreprise_id, upper((matricule)::text)) WHERE (matricule IS NOT NULL);

CREATE UNIQUE INDEX ux_role_code ON public.role USING btree (COALESCE(entreprise_id, (0)::bigint), upper((code)::text));

CREATE UNIQUE INDEX ux_session_ouverte ON public.session_caisse USING btree (utilisateur_id) WHERE ((statut)::text = 'OUVERTE'::text);

CREATE UNIQUE INDEX ux_suivi_une_etape_en_cours ON public.suivi_production USING btree (ligne_commande_id) WHERE ((statut)::text = 'EN_COURS'::text);

CREATE UNIQUE INDEX ux_utilisateur_login ON public.utilisateur USING btree (lower((nom_utilisateur)::text));

CREATE OR REPLACE VIEW public.v_commande_solde AS
 SELECT commande_id,
    entreprise_id,
    agence_id,
    numero,
    statut_commande,
    montant_total,
    devise_code,
    total_paye,
    total_rembourse,
    net_paye,
    (montant_total - net_paye) AS solde_restant,
        CASE
            WHEN (net_paye <= (0)::numeric) THEN 'NON_PAYE'::text
            WHEN (net_paye < montant_total) THEN 'PARTIEL'::text
            ELSE 'SOLDE'::text
        END AS statut_paiement
   FROM ( SELECT c.id AS commande_id,
            c.entreprise_id,
            c.agence_id,
            c.numero,
            c.statut AS statut_commande,
            c.montant_total,
            c.devise_code,
            COALESCE(sum(p.montant) FILTER (WHERE ((p.type_operation)::text = 'PAIEMENT'::text)), (0)::numeric) AS total_paye,
            COALESCE(sum(p.montant) FILTER (WHERE ((p.type_operation)::text = 'REMBOURSEMENT'::text)), (0)::numeric) AS total_rembourse,
            COALESCE(sum(
                CASE
                    WHEN ((p.type_operation)::text = 'PAIEMENT'::text) THEN p.montant
                    ELSE (- p.montant)
                END), (0)::numeric) AS net_paye
           FROM (public.commande c
             LEFT JOIN public.paiement p ON ((p.commande_id = c.id)))
          GROUP BY c.id) x;

CREATE TRIGGER trg_agence_licence BEFORE INSERT ON public.agence FOR EACH ROW EXECUTE FUNCTION public.licence_verifier_limites();

CREATE TRIGGER trg_agence_modifie BEFORE UPDATE ON public.agence FOR EACH ROW EXECUTE FUNCTION public.maj_modifie_le();

CREATE TRIGGER trg_article_modifie BEFORE UPDATE ON public.article FOR EACH ROW EXECUTE FUNCTION public.maj_modifie_le();

CREATE TRIGGER trg_audit_agence AFTER INSERT OR DELETE OR UPDATE ON public.agence FOR EACH ROW EXECUTE FUNCTION public.audit_trace();

CREATE TRIGGER trg_audit_article AFTER INSERT OR DELETE OR UPDATE ON public.article FOR EACH ROW EXECUTE FUNCTION public.audit_trace();

CREATE TRIGGER trg_audit_client AFTER INSERT OR DELETE OR UPDATE ON public.client FOR EACH ROW EXECUTE FUNCTION public.audit_trace();

CREATE TRIGGER trg_audit_commande AFTER INSERT OR UPDATE OF statut, client_id, montant_remise, montant_taxe, date_retrait_prevue, observations, annulee_le ON public.commande FOR EACH ROW EXECUTE FUNCTION public.audit_trace();

CREATE TRIGGER trg_audit_depense AFTER INSERT OR DELETE OR UPDATE ON public.depense FOR EACH ROW EXECUTE FUNCTION public.audit_trace();

CREATE TRIGGER trg_audit_entreprise AFTER INSERT OR DELETE OR UPDATE ON public.entreprise FOR EACH ROW EXECUTE FUNCTION public.audit_trace();

CREATE TRIGGER trg_audit_etape_production AFTER INSERT OR DELETE OR UPDATE ON public.etape_production FOR EACH ROW EXECUTE FUNCTION public.audit_trace();

CREATE TRIGGER trg_audit_immuable BEFORE DELETE OR UPDATE ON public.journal_audit FOR EACH ROW EXECUTE FUNCTION public.interdire_modification();

CREATE TRIGGER trg_audit_licence AFTER INSERT OR DELETE OR UPDATE ON public.licence FOR EACH ROW EXECUTE FUNCTION public.audit_trace();

CREATE TRIGGER trg_audit_moyen_paiement AFTER INSERT OR DELETE OR UPDATE ON public.moyen_paiement FOR EACH ROW EXECUTE FUNCTION public.audit_trace();

CREATE TRIGGER trg_audit_parametre AFTER INSERT OR DELETE OR UPDATE ON public.parametre FOR EACH ROW EXECUTE FUNCTION public.audit_trace();

CREATE TRIGGER trg_audit_prestation AFTER INSERT OR DELETE OR UPDATE ON public.prestation FOR EACH ROW EXECUTE FUNCTION public.audit_trace();

CREATE TRIGGER trg_audit_profil_employe AFTER INSERT OR DELETE OR UPDATE ON public.profil_employe FOR EACH ROW EXECUTE FUNCTION public.audit_trace();

CREATE TRIGGER trg_audit_role AFTER INSERT OR DELETE OR UPDATE ON public.role FOR EACH ROW EXECUTE FUNCTION public.audit_trace();

CREATE TRIGGER trg_audit_role_permission AFTER INSERT OR DELETE OR UPDATE ON public.role_permission FOR EACH ROW EXECUTE FUNCTION public.audit_trace();

CREATE TRIGGER trg_audit_session_caisse AFTER INSERT OR DELETE OR UPDATE ON public.session_caisse FOR EACH ROW EXECUTE FUNCTION public.audit_trace();

CREATE TRIGGER trg_audit_tarif AFTER INSERT OR DELETE OR UPDATE ON public.tarif FOR EACH ROW EXECUTE FUNCTION public.audit_trace();

CREATE TRIGGER trg_audit_utilisateur AFTER INSERT OR DELETE OR UPDATE OF entreprise_id, nom_utilisateur, mot_de_passe_hash, nom, prenom, email, telephone, est_admin_plateforme, doit_changer_mot_de_passe, actif ON public.utilisateur FOR EACH ROW EXECUTE FUNCTION public.audit_trace();

CREATE TRIGGER trg_audit_utilisateur_agence AFTER INSERT OR DELETE OR UPDATE ON public.utilisateur_agence FOR EACH ROW EXECUTE FUNCTION public.audit_trace();

CREATE TRIGGER trg_audit_utilisateur_role AFTER INSERT OR DELETE OR UPDATE ON public.utilisateur_role FOR EACH ROW EXECUTE FUNCTION public.audit_trace();

CREATE TRIGGER trg_client_modifie BEFORE UPDATE ON public.client FOR EACH ROW EXECUTE FUNCTION public.maj_modifie_le();

CREATE TRIGGER trg_commande_fidelite AFTER UPDATE OF statut ON public.commande FOR EACH ROW WHEN ((((new.statut)::text = ANY ((ARRAY['LIVREE'::character varying, 'ANNULEE'::character varying])::text[])) AND ((old.statut)::text IS DISTINCT FROM (new.statut)::text))) EXECUTE FUNCTION public.commande_fidelite();

CREATE TRIGGER trg_commande_mail_prete AFTER UPDATE OF statut ON public.commande FOR EACH ROW WHEN ((((new.statut)::text = 'TERMINEE'::text) AND ((old.statut)::text IS DISTINCT FROM (new.statut)::text))) EXECUTE FUNCTION public.commande_mail_prete();

CREATE TRIGGER trg_commande_modifie BEFORE UPDATE ON public.commande FOR EACH ROW EXECUTE FUNCTION public.maj_modifie_le();

CREATE TRIGGER trg_commande_no_delete BEFORE DELETE ON public.commande FOR EACH ROW EXECUTE FUNCTION public.commande_interdire_suppression();

CREATE TRIGGER trg_commande_notifier_prete AFTER UPDATE OF statut ON public.commande FOR EACH ROW WHEN ((((new.statut)::text = 'TERMINEE'::text) AND ((old.statut)::text IS DISTINCT FROM 'TERMINEE'::text))) EXECUTE FUNCTION public.notifier_commande_prete();

CREATE TRIGGER trg_commande_total BEFORE INSERT OR UPDATE ON public.commande FOR EACH ROW EXECUTE FUNCTION public.commande_calculer_total();

CREATE TRIGGER trg_commande_verif_paiements BEFORE UPDATE ON public.commande FOR EACH ROW EXECUTE FUNCTION public.commande_verifier_paiements();

CREATE TRIGGER trg_depense_no_delete BEFORE DELETE ON public.depense FOR EACH ROW EXECUTE FUNCTION public.interdire_suppression();

CREATE TRIGGER trg_depense_session BEFORE INSERT OR UPDATE ON public.depense FOR EACH ROW EXECUTE FUNCTION public.caisse_verifier_session();

CREATE TRIGGER trg_entreprise_initialiser AFTER INSERT ON public.entreprise FOR EACH ROW EXECUTE FUNCTION public.entreprise_apres_creation();

CREATE TRIGGER trg_entreprise_modifie BEFORE UPDATE ON public.entreprise FOR EACH ROW EXECUTE FUNCTION public.maj_modifie_le();

CREATE TRIGGER trg_impression_immuable BEFORE DELETE OR UPDATE ON public.impression_document FOR EACH ROW EXECUTE FUNCTION public.interdire_modification();

CREATE TRIGGER trg_impression_numeroter BEFORE INSERT ON public.impression_document FOR EACH ROW EXECUTE FUNCTION public.impression_numeroter();

CREATE TRIGGER trg_licence_modifie BEFORE UPDATE ON public.licence FOR EACH ROW EXECUTE FUNCTION public.maj_modifie_le();

CREATE TRIGGER trg_ligne_recalcul AFTER INSERT OR DELETE OR UPDATE ON public.ligne_commande FOR EACH ROW EXECUTE FUNCTION public.ligne_commande_recalculer();

CREATE TRIGGER trg_ligne_verifier BEFORE INSERT OR DELETE OR UPDATE ON public.ligne_commande FOR EACH ROW EXECUTE FUNCTION public.ligne_commande_verifier();

CREATE TRIGGER trg_livraison_historique_immuable BEFORE DELETE OR UPDATE ON public.livraison_historique FOR EACH ROW EXECUTE FUNCTION public.livraison_historique_ecriture_seule();

CREATE TRIGGER trg_livraison_historiser AFTER INSERT OR UPDATE ON public.livraison FOR EACH ROW EXECUTE FUNCTION public.livraison_historiser();

CREATE TRIGGER trg_livraison_raz_depart BEFORE UPDATE ON public.livraison FOR EACH ROW EXECUTE FUNCTION public.livraison_raz_depart();

CREATE TRIGGER trg_modele_modifie BEFORE UPDATE ON public.modele_impression FOR EACH ROW EXECUTE FUNCTION public.maj_modifie_le();

CREATE TRIGGER trg_mouvement_fidelite_immuable BEFORE DELETE OR UPDATE ON public.mouvement_fidelite FOR EACH ROW EXECUTE FUNCTION public.mouvement_fidelite_ecriture_seule();

CREATE TRIGGER trg_mouvement_immuable BEFORE DELETE OR UPDATE ON public.mouvement_caisse FOR EACH ROW EXECUTE FUNCTION public.interdire_modification();

CREATE TRIGGER trg_mouvement_session BEFORE INSERT ON public.mouvement_caisse FOR EACH ROW EXECUTE FUNCTION public.caisse_verifier_session();

CREATE TRIGGER trg_paiement_fidelite AFTER INSERT ON public.paiement FOR EACH ROW EXECUTE FUNCTION public.paiement_fidelite();

CREATE TRIGGER trg_paiement_immuable BEFORE DELETE OR UPDATE ON public.paiement FOR EACH ROW EXECUTE FUNCTION public.interdire_modification();

CREATE TRIGGER trg_paiement_valider BEFORE INSERT ON public.paiement FOR EACH ROW EXECUTE FUNCTION public.paiement_valider();

CREATE TRIGGER trg_parametre_modifie BEFORE UPDATE ON public.parametre FOR EACH ROW EXECUTE FUNCTION public.maj_modifie_le();

CREATE TRIGGER trg_prestation_modifie BEFORE UPDATE ON public.prestation FOR EACH ROW EXECUTE FUNCTION public.maj_modifie_le();

CREATE TRIGGER trg_profil_modifie BEFORE UPDATE ON public.profil_employe FOR EACH ROW EXECUTE FUNCTION public.maj_modifie_le();

CREATE TRIGGER trg_session_no_delete BEFORE DELETE ON public.session_caisse FOR EACH ROW EXECUTE FUNCTION public.interdire_suppression();

CREATE TRIGGER trg_utilisateur_licence BEFORE INSERT ON public.utilisateur FOR EACH ROW EXECUTE FUNCTION public.licence_verifier_limites();

CREATE TRIGGER trg_utilisateur_modifie BEFORE UPDATE ON public.utilisateur FOR EACH ROW EXECUTE FUNCTION public.maj_modifie_le();

CREATE TRIGGER trg_utilisateur_role_verifier BEFORE INSERT OR UPDATE ON public.utilisateur_role FOR EACH ROW EXECUTE FUNCTION public.utilisateur_role_verifier();

ALTER TABLE ONLY public.agence
    ADD CONSTRAINT agence_devise_code_fkey FOREIGN KEY (devise_code) REFERENCES public.devise(code);

ALTER TABLE ONLY public.agence
    ADD CONSTRAINT agence_entreprise_id_fkey FOREIGN KEY (entreprise_id) REFERENCES public.entreprise(id);

ALTER TABLE ONLY public.article
    ADD CONSTRAINT article_entreprise_id_fkey FOREIGN KEY (entreprise_id) REFERENCES public.entreprise(id);

ALTER TABLE ONLY public.client
    ADD CONSTRAINT client_agence_creation_id_entreprise_id_fkey FOREIGN KEY (agence_creation_id, entreprise_id) REFERENCES public.agence(id, entreprise_id);

ALTER TABLE ONLY public.client
    ADD CONSTRAINT client_cree_par_id_fkey FOREIGN KEY (cree_par_id) REFERENCES public.utilisateur(id);

ALTER TABLE ONLY public.client
    ADD CONSTRAINT client_entreprise_id_fkey FOREIGN KEY (entreprise_id) REFERENCES public.entreprise(id);

ALTER TABLE ONLY public.commande
    ADD CONSTRAINT commande_agence_id_entreprise_id_fkey FOREIGN KEY (agence_id, entreprise_id) REFERENCES public.agence(id, entreprise_id);

ALTER TABLE ONLY public.commande
    ADD CONSTRAINT commande_annulee_par_id_fkey FOREIGN KEY (annulee_par_id) REFERENCES public.utilisateur(id);

ALTER TABLE ONLY public.commande
    ADD CONSTRAINT commande_client_id_entreprise_id_fkey FOREIGN KEY (client_id, entreprise_id) REFERENCES public.client(id, entreprise_id);

ALTER TABLE ONLY public.commande
    ADD CONSTRAINT commande_cree_par_id_fkey FOREIGN KEY (cree_par_id) REFERENCES public.utilisateur(id);

ALTER TABLE ONLY public.commande
    ADD CONSTRAINT commande_devise_code_fkey FOREIGN KEY (devise_code) REFERENCES public.devise(code);

ALTER TABLE ONLY public.commande
    ADD CONSTRAINT commande_entreprise_id_fkey FOREIGN KEY (entreprise_id) REFERENCES public.entreprise(id);

ALTER TABLE ONLY public.commande
    ADD CONSTRAINT commande_livre_par_id_fkey FOREIGN KEY (livre_par_id) REFERENCES public.utilisateur(id);

ALTER TABLE ONLY public.compteur_commande
    ADD CONSTRAINT compteur_commande_agence_id_fkey FOREIGN KEY (agence_id) REFERENCES public.agence(id);

ALTER TABLE ONLY public.compteur_recu
    ADD CONSTRAINT compteur_recu_agence_id_fkey FOREIGN KEY (agence_id) REFERENCES public.agence(id);

ALTER TABLE ONLY public.configuration_smtp
    ADD CONSTRAINT configuration_smtp_entreprise_id_fkey FOREIGN KEY (entreprise_id) REFERENCES public.entreprise(id);

ALTER TABLE ONLY public.creneau_livraison
    ADD CONSTRAINT creneau_livraison_entreprise_id_fkey FOREIGN KEY (entreprise_id) REFERENCES public.entreprise(id);

ALTER TABLE ONLY public.depense
    ADD CONSTRAINT depense_agence_id_entreprise_id_fkey FOREIGN KEY (agence_id, entreprise_id) REFERENCES public.agence(id, entreprise_id);

ALTER TABLE ONLY public.depense
    ADD CONSTRAINT depense_annulee_par_id_fkey FOREIGN KEY (annulee_par_id) REFERENCES public.utilisateur(id);

ALTER TABLE ONLY public.depense
    ADD CONSTRAINT depense_devise_code_fkey FOREIGN KEY (devise_code) REFERENCES public.devise(code);

ALTER TABLE ONLY public.depense
    ADD CONSTRAINT depense_session_caisse_id_entreprise_id_fkey FOREIGN KEY (session_caisse_id, entreprise_id) REFERENCES public.session_caisse(id, entreprise_id);

ALTER TABLE ONLY public.depense
    ADD CONSTRAINT depense_utilisateur_id_entreprise_id_fkey FOREIGN KEY (utilisateur_id, entreprise_id) REFERENCES public.utilisateur(id, entreprise_id);

ALTER TABLE ONLY public.email_sortant
    ADD CONSTRAINT email_sortant_agence_id_fkey FOREIGN KEY (agence_id) REFERENCES public.agence(id);

ALTER TABLE ONLY public.email_sortant
    ADD CONSTRAINT email_sortant_client_id_fkey FOREIGN KEY (client_id) REFERENCES public.client(id);

ALTER TABLE ONLY public.email_sortant
    ADD CONSTRAINT email_sortant_commande_id_fkey FOREIGN KEY (commande_id) REFERENCES public.commande(id);

ALTER TABLE ONLY public.email_sortant
    ADD CONSTRAINT email_sortant_entreprise_id_fkey FOREIGN KEY (entreprise_id) REFERENCES public.entreprise(id);

ALTER TABLE ONLY public.entreprise
    ADD CONSTRAINT entreprise_devise_code_fkey FOREIGN KEY (devise_code) REFERENCES public.devise(code);

ALTER TABLE ONLY public.etape_production
    ADD CONSTRAINT etape_production_entreprise_id_fkey FOREIGN KEY (entreprise_id) REFERENCES public.entreprise(id);

ALTER TABLE ONLY public.email_sortant
    ADD CONSTRAINT fk_email_livraison FOREIGN KEY (livraison_id) REFERENCES public.livraison(id);

ALTER TABLE ONLY public.historique_statut_commande
    ADD CONSTRAINT historique_statut_commande_commande_id_fkey FOREIGN KEY (commande_id) REFERENCES public.commande(id);

ALTER TABLE ONLY public.historique_statut_commande
    ADD CONSTRAINT historique_statut_commande_utilisateur_id_fkey FOREIGN KEY (utilisateur_id) REFERENCES public.utilisateur(id);

ALTER TABLE ONLY public.impression_document
    ADD CONSTRAINT impression_document_agence_id_entreprise_id_fkey FOREIGN KEY (agence_id, entreprise_id) REFERENCES public.agence(id, entreprise_id);

ALTER TABLE ONLY public.impression_document
    ADD CONSTRAINT impression_document_commande_id_entreprise_id_fkey FOREIGN KEY (commande_id, entreprise_id) REFERENCES public.commande(id, entreprise_id);

ALTER TABLE ONLY public.impression_document
    ADD CONSTRAINT impression_document_paiement_id_entreprise_id_fkey FOREIGN KEY (paiement_id, entreprise_id) REFERENCES public.paiement(id, entreprise_id);

ALTER TABLE ONLY public.impression_document
    ADD CONSTRAINT impression_document_session_caisse_id_entreprise_id_fkey FOREIGN KEY (session_caisse_id, entreprise_id) REFERENCES public.session_caisse(id, entreprise_id);

ALTER TABLE ONLY public.impression_document
    ADD CONSTRAINT impression_document_utilisateur_id_entreprise_id_fkey FOREIGN KEY (utilisateur_id, entreprise_id) REFERENCES public.utilisateur(id, entreprise_id);

ALTER TABLE ONLY public.journal_connexion
    ADD CONSTRAINT journal_connexion_entreprise_id_fkey FOREIGN KEY (entreprise_id) REFERENCES public.entreprise(id);

ALTER TABLE ONLY public.journal_connexion
    ADD CONSTRAINT journal_connexion_utilisateur_id_fkey FOREIGN KEY (utilisateur_id) REFERENCES public.utilisateur(id);

ALTER TABLE ONLY public.licence
    ADD CONSTRAINT licence_cree_par_id_fkey FOREIGN KEY (cree_par_id) REFERENCES public.utilisateur(id);

ALTER TABLE ONLY public.licence
    ADD CONSTRAINT licence_entreprise_id_fkey FOREIGN KEY (entreprise_id) REFERENCES public.entreprise(id);

ALTER TABLE ONLY public.ligne_commande
    ADD CONSTRAINT ligne_commande_article_id_entreprise_id_fkey FOREIGN KEY (article_id, entreprise_id) REFERENCES public.article(id, entreprise_id);

ALTER TABLE ONLY public.ligne_commande
    ADD CONSTRAINT ligne_commande_commande_id_entreprise_id_fkey FOREIGN KEY (commande_id, entreprise_id) REFERENCES public.commande(id, entreprise_id);

ALTER TABLE ONLY public.ligne_commande
    ADD CONSTRAINT ligne_commande_prestation_id_entreprise_id_fkey FOREIGN KEY (prestation_id, entreprise_id) REFERENCES public.prestation(id, entreprise_id);

ALTER TABLE ONLY public.ligne_commande
    ADD CONSTRAINT ligne_commande_tarif_id_entreprise_id_fkey FOREIGN KEY (tarif_id, entreprise_id) REFERENCES public.tarif(id, entreprise_id);

ALTER TABLE ONLY public.livraison
    ADD CONSTRAINT livraison_agence_id_fkey FOREIGN KEY (agence_id) REFERENCES public.agence(id);

ALTER TABLE ONLY public.livraison
    ADD CONSTRAINT livraison_commande_id_fkey FOREIGN KEY (commande_id) REFERENCES public.commande(id);

ALTER TABLE ONLY public.livraison
    ADD CONSTRAINT livraison_creneau_id_fkey FOREIGN KEY (creneau_id) REFERENCES public.creneau_livraison(id);

ALTER TABLE ONLY public.livraison
    ADD CONSTRAINT livraison_entreprise_id_fkey FOREIGN KEY (entreprise_id) REFERENCES public.entreprise(id);

ALTER TABLE ONLY public.livraison_historique
    ADD CONSTRAINT livraison_historique_entreprise_id_fkey FOREIGN KEY (entreprise_id) REFERENCES public.entreprise(id);

ALTER TABLE ONLY public.livraison_historique
    ADD CONSTRAINT livraison_historique_livraison_id_fkey FOREIGN KEY (livraison_id) REFERENCES public.livraison(id);

ALTER TABLE ONLY public.livraison
    ADD CONSTRAINT livraison_livreur_id_fkey FOREIGN KEY (livreur_id) REFERENCES public.livreur(id);

ALTER TABLE ONLY public.livraison
    ADD CONSTRAINT livraison_zone_id_fkey FOREIGN KEY (zone_id) REFERENCES public.zone_livraison(id);

ALTER TABLE ONLY public.livreur_agence
    ADD CONSTRAINT livreur_agence_agence_id_fkey FOREIGN KEY (agence_id) REFERENCES public.agence(id);

ALTER TABLE ONLY public.livreur_agence
    ADD CONSTRAINT livreur_agence_livreur_id_fkey FOREIGN KEY (livreur_id) REFERENCES public.livreur(id);

ALTER TABLE ONLY public.livreur
    ADD CONSTRAINT livreur_entreprise_id_fkey FOREIGN KEY (entreprise_id) REFERENCES public.entreprise(id);

ALTER TABLE ONLY public.livreur
    ADD CONSTRAINT livreur_utilisateur_id_fkey FOREIGN KEY (utilisateur_id) REFERENCES public.utilisateur(id);

ALTER TABLE ONLY public.modele_email
    ADD CONSTRAINT modele_email_entreprise_id_fkey FOREIGN KEY (entreprise_id) REFERENCES public.entreprise(id);

ALTER TABLE ONLY public.modele_impression
    ADD CONSTRAINT modele_impression_agence_id_entreprise_id_fkey FOREIGN KEY (agence_id, entreprise_id) REFERENCES public.agence(id, entreprise_id);

ALTER TABLE ONLY public.modele_impression
    ADD CONSTRAINT modele_impression_entreprise_id_fkey FOREIGN KEY (entreprise_id) REFERENCES public.entreprise(id);

ALTER TABLE ONLY public.mouvement_caisse
    ADD CONSTRAINT mouvement_caisse_agence_id_entreprise_id_fkey FOREIGN KEY (agence_id, entreprise_id) REFERENCES public.agence(id, entreprise_id);

ALTER TABLE ONLY public.mouvement_caisse
    ADD CONSTRAINT mouvement_caisse_devise_code_fkey FOREIGN KEY (devise_code) REFERENCES public.devise(code);

ALTER TABLE ONLY public.mouvement_caisse
    ADD CONSTRAINT mouvement_caisse_session_caisse_id_entreprise_id_fkey FOREIGN KEY (session_caisse_id, entreprise_id) REFERENCES public.session_caisse(id, entreprise_id);

ALTER TABLE ONLY public.mouvement_caisse
    ADD CONSTRAINT mouvement_caisse_utilisateur_id_entreprise_id_fkey FOREIGN KEY (utilisateur_id, entreprise_id) REFERENCES public.utilisateur(id, entreprise_id);

ALTER TABLE ONLY public.mouvement_fidelite
    ADD CONSTRAINT mouvement_fidelite_agence_id_fkey FOREIGN KEY (agence_id) REFERENCES public.agence(id);

ALTER TABLE ONLY public.mouvement_fidelite
    ADD CONSTRAINT mouvement_fidelite_client_id_fkey FOREIGN KEY (client_id) REFERENCES public.client(id);

ALTER TABLE ONLY public.mouvement_fidelite
    ADD CONSTRAINT mouvement_fidelite_commande_id_fkey FOREIGN KEY (commande_id) REFERENCES public.commande(id);

ALTER TABLE ONLY public.mouvement_fidelite
    ADD CONSTRAINT mouvement_fidelite_entreprise_id_fkey FOREIGN KEY (entreprise_id) REFERENCES public.entreprise(id);

ALTER TABLE ONLY public.moyen_paiement
    ADD CONSTRAINT moyen_paiement_entreprise_id_fkey FOREIGN KEY (entreprise_id) REFERENCES public.entreprise(id);

ALTER TABLE ONLY public.notification
    ADD CONSTRAINT notification_agence_id_entreprise_id_fkey FOREIGN KEY (agence_id, entreprise_id) REFERENCES public.agence(id, entreprise_id);

ALTER TABLE ONLY public.notification
    ADD CONSTRAINT notification_commande_id_entreprise_id_fkey FOREIGN KEY (commande_id, entreprise_id) REFERENCES public.commande(id, entreprise_id);

ALTER TABLE ONLY public.notification
    ADD CONSTRAINT notification_destinataire_id_entreprise_id_fkey FOREIGN KEY (destinataire_id, entreprise_id) REFERENCES public.utilisateur(id, entreprise_id);

ALTER TABLE ONLY public.notification
    ADD CONSTRAINT notification_entreprise_id_fkey FOREIGN KEY (entreprise_id) REFERENCES public.entreprise(id);

ALTER TABLE ONLY public.notification_lecture
    ADD CONSTRAINT notification_lecture_notification_id_fkey FOREIGN KEY (notification_id) REFERENCES public.notification(id) ON DELETE CASCADE;

ALTER TABLE ONLY public.notification_lecture
    ADD CONSTRAINT notification_lecture_utilisateur_id_fkey FOREIGN KEY (utilisateur_id) REFERENCES public.utilisateur(id);

ALTER TABLE ONLY public.paiement
    ADD CONSTRAINT paiement_agence_id_entreprise_id_fkey FOREIGN KEY (agence_id, entreprise_id) REFERENCES public.agence(id, entreprise_id);

ALTER TABLE ONLY public.paiement
    ADD CONSTRAINT paiement_commande_id_entreprise_id_fkey FOREIGN KEY (commande_id, entreprise_id) REFERENCES public.commande(id, entreprise_id);

ALTER TABLE ONLY public.paiement
    ADD CONSTRAINT paiement_devise_code_fkey FOREIGN KEY (devise_code) REFERENCES public.devise(code);

ALTER TABLE ONLY public.paiement
    ADD CONSTRAINT paiement_moyen_paiement_id_entreprise_id_fkey FOREIGN KEY (moyen_paiement_id, entreprise_id) REFERENCES public.moyen_paiement(id, entreprise_id);

ALTER TABLE ONLY public.paiement
    ADD CONSTRAINT paiement_paiement_origine_id_fkey FOREIGN KEY (paiement_origine_id) REFERENCES public.paiement(id);

ALTER TABLE ONLY public.paiement
    ADD CONSTRAINT paiement_session_caisse_id_entreprise_id_fkey FOREIGN KEY (session_caisse_id, entreprise_id) REFERENCES public.session_caisse(id, entreprise_id);

ALTER TABLE ONLY public.paiement
    ADD CONSTRAINT paiement_utilisateur_id_entreprise_id_fkey FOREIGN KEY (utilisateur_id, entreprise_id) REFERENCES public.utilisateur(id, entreprise_id);

ALTER TABLE ONLY public.parametre
    ADD CONSTRAINT parametre_agence_id_entreprise_id_fkey FOREIGN KEY (agence_id, entreprise_id) REFERENCES public.agence(id, entreprise_id);

ALTER TABLE ONLY public.parametre
    ADD CONSTRAINT parametre_entreprise_id_fkey FOREIGN KEY (entreprise_id) REFERENCES public.entreprise(id);

ALTER TABLE ONLY public.parametre
    ADD CONSTRAINT parametre_modifie_par_id_fkey FOREIGN KEY (modifie_par_id) REFERENCES public.utilisateur(id);

ALTER TABLE ONLY public.prestation
    ADD CONSTRAINT prestation_entreprise_id_fkey FOREIGN KEY (entreprise_id) REFERENCES public.entreprise(id);

ALTER TABLE ONLY public.profil_employe
    ADD CONSTRAINT profil_employe_utilisateur_id_entreprise_id_fkey FOREIGN KEY (utilisateur_id, entreprise_id) REFERENCES public.utilisateur(id, entreprise_id) ON DELETE CASCADE;

ALTER TABLE ONLY public.recompense_client
    ADD CONSTRAINT recompense_client_agence_obtention_id_fkey FOREIGN KEY (agence_obtention_id) REFERENCES public.agence(id);

ALTER TABLE ONLY public.recompense_client
    ADD CONSTRAINT recompense_client_agence_utilisation_id_fkey FOREIGN KEY (agence_utilisation_id) REFERENCES public.agence(id);

ALTER TABLE ONLY public.recompense_client
    ADD CONSTRAINT recompense_client_client_id_fkey FOREIGN KEY (client_id) REFERENCES public.client(id);

ALTER TABLE ONLY public.recompense_client
    ADD CONSTRAINT recompense_client_commande_declencheur_id_fkey FOREIGN KEY (commande_declencheur_id) REFERENCES public.commande(id);

ALTER TABLE ONLY public.recompense_client
    ADD CONSTRAINT recompense_client_commande_utilisation_id_fkey FOREIGN KEY (commande_utilisation_id) REFERENCES public.commande(id);

ALTER TABLE ONLY public.recompense_client
    ADD CONSTRAINT recompense_client_entreprise_id_fkey FOREIGN KEY (entreprise_id) REFERENCES public.entreprise(id);

ALTER TABLE ONLY public.recompense_client
    ADD CONSTRAINT recompense_client_regle_id_fkey FOREIGN KEY (regle_id) REFERENCES public.regle_fidelite(id);

ALTER TABLE ONLY public.regle_fidelite
    ADD CONSTRAINT regle_fidelite_entreprise_id_fkey FOREIGN KEY (entreprise_id) REFERENCES public.entreprise(id);

ALTER TABLE ONLY public.role
    ADD CONSTRAINT role_entreprise_id_fkey FOREIGN KEY (entreprise_id) REFERENCES public.entreprise(id);

ALTER TABLE ONLY public.role_permission
    ADD CONSTRAINT role_permission_permission_id_fkey FOREIGN KEY (permission_id) REFERENCES public.permission(id) ON DELETE CASCADE;

ALTER TABLE ONLY public.role_permission
    ADD CONSTRAINT role_permission_role_id_fkey FOREIGN KEY (role_id) REFERENCES public.role(id) ON DELETE CASCADE;

ALTER TABLE ONLY public.session_caisse
    ADD CONSTRAINT session_caisse_agence_id_entreprise_id_fkey FOREIGN KEY (agence_id, entreprise_id) REFERENCES public.agence(id, entreprise_id);

ALTER TABLE ONLY public.session_caisse
    ADD CONSTRAINT session_caisse_cloture_par_id_fkey FOREIGN KEY (cloture_par_id) REFERENCES public.utilisateur(id);

ALTER TABLE ONLY public.session_caisse
    ADD CONSTRAINT session_caisse_devise_code_fkey FOREIGN KEY (devise_code) REFERENCES public.devise(code);

ALTER TABLE ONLY public.session_caisse
    ADD CONSTRAINT session_caisse_utilisateur_id_entreprise_id_fkey FOREIGN KEY (utilisateur_id, entreprise_id) REFERENCES public.utilisateur(id, entreprise_id);

ALTER TABLE ONLY public.suivi_production
    ADD CONSTRAINT suivi_production_employe_id_entreprise_id_fkey FOREIGN KEY (employe_id, entreprise_id) REFERENCES public.utilisateur(id, entreprise_id);

ALTER TABLE ONLY public.suivi_production
    ADD CONSTRAINT suivi_production_etape_id_entreprise_id_fkey FOREIGN KEY (etape_id, entreprise_id) REFERENCES public.etape_production(id, entreprise_id);

ALTER TABLE ONLY public.suivi_production
    ADD CONSTRAINT suivi_production_ligne_commande_id_commande_id_entreprise__fkey FOREIGN KEY (ligne_commande_id, commande_id, entreprise_id) REFERENCES public.ligne_commande(id, commande_id, entreprise_id);

ALTER TABLE ONLY public.tarif
    ADD CONSTRAINT tarif_agence_id_entreprise_id_fkey FOREIGN KEY (agence_id, entreprise_id) REFERENCES public.agence(id, entreprise_id);

ALTER TABLE ONLY public.tarif
    ADD CONSTRAINT tarif_article_id_entreprise_id_fkey FOREIGN KEY (article_id, entreprise_id) REFERENCES public.article(id, entreprise_id);

ALTER TABLE ONLY public.tarif
    ADD CONSTRAINT tarif_cree_par_id_fkey FOREIGN KEY (cree_par_id) REFERENCES public.utilisateur(id);

ALTER TABLE ONLY public.tarif
    ADD CONSTRAINT tarif_devise_code_fkey FOREIGN KEY (devise_code) REFERENCES public.devise(code);

ALTER TABLE ONLY public.tarif
    ADD CONSTRAINT tarif_entreprise_id_fkey FOREIGN KEY (entreprise_id) REFERENCES public.entreprise(id);

ALTER TABLE ONLY public.tarif_livraison
    ADD CONSTRAINT tarif_livraison_entreprise_id_fkey FOREIGN KEY (entreprise_id) REFERENCES public.entreprise(id);

ALTER TABLE ONLY public.tarif_livraison
    ADD CONSTRAINT tarif_livraison_zone_id_fkey FOREIGN KEY (zone_id) REFERENCES public.zone_livraison(id);

ALTER TABLE ONLY public.tarif
    ADD CONSTRAINT tarif_prestation_id_entreprise_id_fkey FOREIGN KEY (prestation_id, entreprise_id) REFERENCES public.prestation(id, entreprise_id);

ALTER TABLE ONLY public.utilisateur_agence
    ADD CONSTRAINT utilisateur_agence_agence_id_entreprise_id_fkey FOREIGN KEY (agence_id, entreprise_id) REFERENCES public.agence(id, entreprise_id);

ALTER TABLE ONLY public.utilisateur_agence
    ADD CONSTRAINT utilisateur_agence_utilisateur_id_entreprise_id_fkey FOREIGN KEY (utilisateur_id, entreprise_id) REFERENCES public.utilisateur(id, entreprise_id) ON DELETE CASCADE;

ALTER TABLE ONLY public.utilisateur
    ADD CONSTRAINT utilisateur_entreprise_id_fkey FOREIGN KEY (entreprise_id) REFERENCES public.entreprise(id);

ALTER TABLE ONLY public.utilisateur_role
    ADD CONSTRAINT utilisateur_role_role_id_fkey FOREIGN KEY (role_id) REFERENCES public.role(id);

ALTER TABLE ONLY public.utilisateur_role
    ADD CONSTRAINT utilisateur_role_utilisateur_id_fkey FOREIGN KEY (utilisateur_id) REFERENCES public.utilisateur(id) ON DELETE CASCADE;

ALTER TABLE ONLY public.zone_livraison
    ADD CONSTRAINT zone_livraison_agence_id_fkey FOREIGN KEY (agence_id) REFERENCES public.agence(id);

ALTER TABLE ONLY public.zone_livraison
    ADD CONSTRAINT zone_livraison_entreprise_id_fkey FOREIGN KEY (entreprise_id) REFERENCES public.entreprise(id);

-- Droits sur la base et le schéma
GRANT CONNECT ON DATABASE pressing TO pressing_app;
GRANT CONNECT ON DATABASE pressing TO pressing_service;
GRANT USAGE ON SCHEMA public TO pressing_app;
GRANT USAGE ON SCHEMA public TO pressing_service;
ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA public GRANT SELECT,USAGE ON SEQUENCES TO pressing_app;
ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA public GRANT SELECT,INSERT,DELETE,UPDATE ON TABLES TO pressing_app;

-- Suivi des migrations appliquées (voir database/migrations/LISEZ_MOI.md)
CREATE TABLE public.schema_version (
    version    integer PRIMARY KEY,
    nom        text NOT NULL,
    applique_le timestamptz NOT NULL DEFAULT now()
);
GRANT SELECT ON public.schema_version TO pressing_app;
INSERT INTO public.schema_version (version, nom) VALUES (0, 'Schéma initial (sauvegarde du 29/11/2026)');

COMMIT;
