-- =====================================================================
-- Migration 006 : gestion des clients
-- Auteur : Membre 3         Branche : feature/clients-commandes
-- Références CDC : §4.4 (fiche client), EF-30 à EF-34
--
--   - numéro client lisible CL-000001 par entreprise ;
--   - téléphone normalisé (indicatif + chiffres) : un même numéro = un seul client actif (EF-32, bloquant) ;
--   - recherche dès 3 caractères par nom, prénom, téléphone ou numéro (EF-31) ;
--   - noms très proches signalés sans bloquer (EF-32) ;
--   - fusion de deux fiches avec transfert des commandes et cumul de la fidélité (EF-33) ;
--   - historique toutes agences (EF-34) et « client régulier » (§4.4.1).
-- =====================================================================

-- ---------------------------------------------------------------------
-- 1. Paramètre texte (complète parametre_entier)
-- ---------------------------------------------------------------------
CREATE FUNCTION public.parametre_texte(p_entreprise bigint, p_agence bigint, p_cle text, p_defaut text)
    RETURNS text
    LANGUAGE sql STABLE
    AS $$
    SELECT COALESCE((
        SELECT NULLIF(btrim(valeur), '') FROM parametre
         WHERE entreprise_id = p_entreprise AND cle = p_cle AND (agence_id = p_agence OR agence_id IS NULL)
         ORDER BY (agence_id IS NULL) LIMIT 1
    ), p_defaut)
$$;

-- ---------------------------------------------------------------------
-- 2. Téléphone normalisé : chiffres seuls avec l'indicatif du pays
--    « 6 99 12 34 56 », « +237 699123456 », « 00237-699-12-34-56 » -> 237699123456
-- ---------------------------------------------------------------------
CREATE FUNCTION public.normaliser_telephone(p_telephone text, p_indicatif text DEFAULT '237') RETURNS text
    LANGUAGE plpgsql IMMUTABLE
    AS $$
DECLARE v text := regexp_replace(COALESCE(p_telephone, ''), '[^0-9+]', '', 'g');
        v_ind text := regexp_replace(COALESCE(p_indicatif, ''), '[^0-9]', '', 'g');
BEGIN
    IF v LIKE '+%' THEN
        v := substr(v, 2);
    ELSIF v LIKE '00%' THEN
        v := substr(v, 3);
    ELSIF v_ind <> '' AND v LIKE '0%' AND length(v) >= 9 THEN
        v := v_ind || substr(v, 2);                 -- numéro national avec 0 initial (autres pays)
    ELSIF v_ind <> '' AND length(v) BETWEEN 8 AND 9 AND v NOT LIKE v_ind || '%' THEN
        v := v_ind || v;                            -- numéro local (Cameroun : 9 chiffres)
    END IF;
    v := regexp_replace(v, '[^0-9]', '', 'g');
    RETURN NULLIF(v, '');
END $$;

ALTER TABLE client ADD COLUMN telephone_normalise varchar(20);
ALTER TABLE client ADD COLUMN numero varchar(20);
ALTER TABLE client ADD COLUMN est_regulier_manuel boolean NOT NULL DEFAULT false;

-- ---------------------------------------------------------------------
-- 3. Numéro client CL-000001, par entreprise
-- ---------------------------------------------------------------------
CREATE TABLE public.compteur_client (
    entreprise_id   bigint PRIMARY KEY REFERENCES entreprise(id),
    derniere_valeur bigint NOT NULL DEFAULT 0
);
ALTER TABLE public.compteur_client ENABLE ROW LEVEL SECURITY;
CREATE POLICY cloisonnement ON public.compteur_client
    USING (entreprise_id = app_entreprise()) WITH CHECK (entreprise_id = app_entreprise());
GRANT SELECT, INSERT, UPDATE ON public.compteur_client TO pressing_app;

CREATE FUNCTION public.client_preparer() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
DECLARE v_val bigint;
BEGIN
    IF TG_OP = 'INSERT' OR NEW.telephone IS DISTINCT FROM OLD.telephone THEN
        NEW.telephone_normalise := normaliser_telephone(NEW.telephone,
            parametre_texte(NEW.entreprise_id, NULL, 'client.indicatif_pays', '237'));
    END IF;
    IF TG_OP = 'INSERT' AND NEW.numero IS NULL THEN
        INSERT INTO compteur_client (entreprise_id, derniere_valeur) VALUES (NEW.entreprise_id, 1)
        ON CONFLICT (entreprise_id) DO UPDATE SET derniere_valeur = compteur_client.derniere_valeur + 1
        RETURNING derniere_valeur INTO v_val;
        NEW.numero := 'CL-' || lpad(v_val::text, 6, '0');
    END IF;
    IF TG_OP = 'UPDATE' AND NEW.numero IS DISTINCT FROM OLD.numero THEN
        RAISE EXCEPTION 'Le numéro client ne peut pas être modifié.';
    END IF;
    RETURN NEW;
END $$;

CREATE TRIGGER trg_client_preparer BEFORE INSERT OR UPDATE ON client
    FOR EACH ROW EXECUTE FUNCTION client_preparer();

-- Clients déjà présents : téléphone normalisé et numéro dans l'ordre de création
UPDATE client c SET telephone_normalise = normaliser_telephone(c.telephone,
    parametre_texte(c.entreprise_id, NULL, 'client.indicatif_pays', '237'));
UPDATE client c SET numero = x.num
  FROM (SELECT id, 'CL-' || lpad(row_number() OVER (PARTITION BY entreprise_id ORDER BY id)::text, 6, '0') AS num
          FROM client) x
 WHERE c.id = x.id;
INSERT INTO compteur_client (entreprise_id, derniere_valeur)
SELECT entreprise_id, count(*) FROM client GROUP BY entreprise_id;

ALTER TABLE client ALTER COLUMN numero SET NOT NULL;
CREATE UNIQUE INDEX ux_client_numero ON client (entreprise_id, numero);

-- Doublons de téléphone déjà présents : la migration s'arrête et dit lesquels fusionner d'abord.
DO $$
DECLARE v text;
BEGIN
    SELECT string_agg(numeros, ' ; ') INTO v FROM (
        SELECT string_agg(numero, ', ' ORDER BY numero) AS numeros
          FROM client WHERE actif AND telephone_normalise IS NOT NULL
         GROUP BY entreprise_id, telephone_normalise HAVING count(*) > 1) d;
    IF v IS NOT NULL THEN
        RAISE EXCEPTION 'Clients en double (même téléphone) à fusionner ou désactiver avant cette migration : %', v;
    END IF;
END $$;
CREATE UNIQUE INDEX ux_client_telephone ON client (entreprise_id, telephone_normalise) WHERE actif;
CREATE INDEX ix_client_tel_norm_trgm ON client USING gin (telephone_normalise gin_trgm_ops);
CREATE INDEX ix_client_nom_complet_trgm ON client
    USING gin ((lower(COALESCE(prenom, '') || ' ' || nom)) gin_trgm_ops);

-- ---------------------------------------------------------------------
-- 4. Client régulier : manuel, ou N commandes sur les X derniers jours (paramétrable)
-- ---------------------------------------------------------------------
CREATE FUNCTION public.client_est_regulier(p_client bigint) RETURNS boolean
    LANGUAGE sql STABLE
    AS $$
    SELECT c.est_regulier_manuel OR (
        SELECT count(*) FROM commande k
         WHERE k.client_id = c.id AND k.statut <> 'ANNULEE'
           AND k.date_depot >= now() - make_interval(days => parametre_entier(c.entreprise_id, NULL, 'client.regulier_jours', 90))
    ) >= parametre_entier(c.entreprise_id, NULL, 'client.regulier_nb_commandes', 5)
      FROM client c WHERE c.id = p_client
$$;

-- ---------------------------------------------------------------------
-- 5. Recherche instantanée (EF-31)
-- ---------------------------------------------------------------------
CREATE FUNCTION public.client_rechercher(p_texte text, p_limite integer DEFAULT 20)
    RETURNS TABLE(client_id bigint, numero varchar, nom varchar, prenom varchar, telephone varchar, email varchar,
                  consentement_email boolean, nb_commandes bigint, derniere_commande timestamptz,
                  solde_du numeric, est_regulier boolean)
    LANGUAGE plpgsql STABLE
    AS $$
DECLARE v_txt text := lower(btrim(COALESCE(p_texte, '')));
        v_chiffres text := regexp_replace(COALESCE(p_texte, ''), '[^0-9]', '', 'g');
BEGIN
    PERFORM exiger_permission('CLIENT_CONSULTER', app_agence());
    IF length(v_txt) < 3 THEN RETURN; END IF;
    RETURN QUERY
        SELECT c.id, c.numero, c.nom, c.prenom, c.telephone, c.email, c.consentement_email,
               (SELECT count(*) FROM commande k WHERE k.client_id = c.id),
               (SELECT max(k.date_depot) FROM commande k WHERE k.client_id = c.id),
               COALESCE((SELECT sum(s.solde_restant) FROM v_commande_solde s JOIN commande k ON k.id = s.commande_id
                          WHERE k.client_id = c.id AND s.statut_commande NOT IN ('ANNULEE') AND s.solde_restant > 0), 0),
               client_est_regulier(c.id)
          FROM client c
         WHERE c.actif
           AND (   lower(c.numero) LIKE v_txt || '%'
                OR lower(c.nom) LIKE '%' || v_txt || '%'
                OR lower(COALESCE(c.prenom, '') || ' ' || c.nom) LIKE '%' || v_txt || '%'
                OR lower(c.nom || ' ' || COALESCE(c.prenom, '')) LIKE '%' || v_txt || '%'
                OR (length(v_chiffres) >= 3 AND c.telephone_normalise LIKE '%' || v_chiffres || '%'))
         ORDER BY (length(v_chiffres) >= 8 AND c.telephone_normalise LIKE '%' || v_chiffres) DESC,
                  similarity(lower(COALESCE(c.prenom, '') || ' ' || c.nom), v_txt) DESC, c.nom, c.prenom
         LIMIT GREATEST(LEAST(COALESCE(p_limite, 20), 100), 1);
END $$;

-- ---------------------------------------------------------------------
-- 6. Doublons (EF-32) : TELEPHONE = bloquant, NOM_PROCHE = simple alerte
-- ---------------------------------------------------------------------
CREATE FUNCTION public.client_verifier_doublons(p_telephone text, p_nom text, p_prenom text DEFAULT NULL,
        p_exclure bigint DEFAULT NULL)
    RETURNS TABLE(client_id bigint, numero varchar, nom_complet text, telephone varchar, type_doublon text, similarite real)
    LANGUAGE sql STABLE
    AS $$
    SELECT c.id, c.numero, trim(concat_ws(' ', c.prenom, c.nom)), c.telephone, 'TELEPHONE', 1::real
      FROM client c
     WHERE c.actif AND c.id IS DISTINCT FROM p_exclure
       AND c.telephone_normalise = normaliser_telephone(p_telephone,
             parametre_texte(app_entreprise(), NULL, 'client.indicatif_pays', '237'))
    UNION ALL
    SELECT * FROM (
        SELECT c.id, c.numero, trim(concat_ws(' ', c.prenom, c.nom)), c.telephone, 'NOM_PROCHE',
               similarity(lower(COALESCE(c.prenom, '') || ' ' || c.nom), lower(COALESCE(p_prenom, '') || ' ' || p_nom))
          FROM client c
         WHERE c.actif AND c.id IS DISTINCT FROM p_exclure AND p_nom IS NOT NULL
           AND similarity(lower(COALESCE(c.prenom, '') || ' ' || c.nom), lower(COALESCE(p_prenom, '') || ' ' || p_nom)) >= 0.6
           AND c.telephone_normalise IS DISTINCT FROM normaliser_telephone(p_telephone,
                 parametre_texte(app_entreprise(), NULL, 'client.indicatif_pays', '237'))
         ORDER BY 6 DESC LIMIT 5) proches
$$;

-- ---------------------------------------------------------------------
-- 7. Création et modification (EF-30) — depuis n'importe quelle agence de l'entreprise
-- ---------------------------------------------------------------------
CREATE FUNCTION public.client_enregistrer(p_id bigint, p_nom text, p_prenom text, p_telephone text,
        p_adresse text DEFAULT NULL, p_email text DEFAULT NULL, p_consentement_email boolean DEFAULT false,
        p_observations text DEFAULT NULL, p_regulier_manuel boolean DEFAULT false)
    RETURNS bigint
    LANGUAGE plpgsql
    AS $$
DECLARE v_id bigint; v_doublon record; v_norm text; v_email text := NULLIF(lower(btrim(COALESCE(p_email, ''))), '');
BEGIN
    IF p_id IS NULL THEN
        PERFORM exiger_permission('CLIENT_CREER', app_agence());
    ELSE
        PERFORM exiger_permission('CLIENT_MODIFIER', app_agence());
    END IF;
    IF p_nom IS NULL OR btrim(p_nom) = '' THEN RAISE EXCEPTION 'Le nom du client est obligatoire.'; END IF;
    v_norm := normaliser_telephone(p_telephone, parametre_texte(app_entreprise(), NULL, 'client.indicatif_pays', '237'));
    IF v_norm IS NULL OR length(v_norm) < 8 OR length(v_norm) > 15 THEN
        RAISE EXCEPTION 'Numéro de téléphone invalide.';
    END IF;
    IF v_email IS NOT NULL AND v_email !~ '^[^@\s]+@[^@\s]+\.[a-z]{2,}$' THEN
        RAISE EXCEPTION 'Adresse e-mail invalide.';
    END IF;
    IF p_consentement_email AND v_email IS NULL THEN
        RAISE EXCEPTION 'Le consentement aux e-mails nécessite une adresse e-mail.';
    END IF;

    SELECT * INTO v_doublon FROM client_verifier_doublons(p_telephone, p_nom, p_prenom, p_id) d
     WHERE d.type_doublon = 'TELEPHONE' LIMIT 1;
    IF FOUND THEN
        RAISE EXCEPTION 'Ce numéro de téléphone appartient déjà au client % (%).', v_doublon.nom_complet, v_doublon.numero
            USING DETAIL = 'CLIENT_DOUBLON:' || v_doublon.client_id;
    END IF;

    IF p_id IS NULL THEN
        INSERT INTO client (entreprise_id, nom, prenom, telephone, adresse, email, consentement_email, observations,
                            est_regulier_manuel, agence_creation_id, cree_par_id)
        VALUES (app_entreprise(), btrim(p_nom), NULLIF(btrim(p_prenom), ''), btrim(p_telephone), NULLIF(btrim(p_adresse), ''),
                v_email, COALESCE(p_consentement_email, false), NULLIF(btrim(p_observations), ''),
                COALESCE(p_regulier_manuel, false), app_agence(), app_utilisateur())
        RETURNING id INTO v_id;
    ELSE
        UPDATE client SET nom = btrim(p_nom), prenom = NULLIF(btrim(p_prenom), ''), telephone = btrim(p_telephone),
               adresse = NULLIF(btrim(p_adresse), ''), email = v_email,
               consentement_email = COALESCE(p_consentement_email, false),
               observations = NULLIF(btrim(p_observations), ''), est_regulier_manuel = COALESCE(p_regulier_manuel, false)
         WHERE id = p_id AND actif
         RETURNING id INTO v_id;
        IF v_id IS NULL THEN RAISE EXCEPTION 'Client introuvable ou désactivé.'; END IF;
    END IF;
    RETURN v_id;
END $$;

-- ---------------------------------------------------------------------
-- 8. Fusion de deux fiches (EF-33) : la fiche « absorbée » est désactivée, jamais supprimée
-- ---------------------------------------------------------------------
CREATE FUNCTION public.client_fusionner(p_garde bigint, p_absorbe bigint, p_motif text) RETURNS void
    LANGUAGE plpgsql
    AS $$
DECLARE g client%ROWTYPE; a client%ROWTYPE; v_points integer; v_rang integer; v_cmd integer;
BEGIN
    PERFORM exiger_permission('CLIENT_FUSIONNER', app_agence());
    IF p_garde = p_absorbe THEN RAISE EXCEPTION 'Choisissez deux fiches différentes.'; END IF;
    IF p_motif IS NULL OR btrim(p_motif) = '' THEN RAISE EXCEPTION 'Le motif de la fusion est obligatoire.'; END IF;
    SELECT * INTO g FROM client WHERE id = p_garde AND actif FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Fiche à conserver introuvable ou désactivée.'; END IF;
    SELECT * INTO a FROM client WHERE id = p_absorbe AND actif FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Fiche à fusionner introuvable ou déjà désactivée.'; END IF;

    -- Commandes (chaque changement est inscrit au journal d'audit par trg_audit_commande)
    UPDATE commande SET client_id = g.id WHERE client_id = a.id;
    GET DIAGNOSTICS v_cmd = ROW_COUNT;

    -- Fidélité : le compteur est cumulé par deux mouvements d'ajustement (l'historique n'est jamais réécrit)
    SELECT COALESCE(sum(points), 0) INTO v_points FROM mouvement_fidelite WHERE client_id = a.id;
    IF v_points <> 0 THEN
        INSERT INTO mouvement_fidelite (entreprise_id, client_id, agence_id, type_mouvement, points, motif, cree_par_id)
        VALUES (a.entreprise_id, a.id, app_agence(), 'AJUSTEMENT', -v_points, 'Fusion dans ' || g.numero || ' : ' || btrim(p_motif), app_utilisateur()),
               (g.entreprise_id, g.id, app_agence(), 'AJUSTEMENT', v_points, 'Fusion de ' || a.numero || ' : ' || btrim(p_motif), app_utilisateur());
    END IF;
    SELECT COALESCE(max(rang), 0) INTO v_rang FROM recompense_client WHERE client_id = g.id;
    UPDATE recompense_client r SET client_id = g.id, rang = v_rang + x.rn
      FROM (SELECT id, row_number() OVER (ORDER BY rang) AS rn FROM recompense_client WHERE client_id = a.id) x
     WHERE r.id = x.id;
    UPDATE email_sortant SET client_id = g.id WHERE client_id = a.id;

    -- Fiche absorbée désactivée (son téléphone est libéré), informations manquantes reprises
    UPDATE client SET actif = false,
           observations = trim(concat_ws(' | ', 'Fusionné dans ' || g.numero || ' le ' || to_char(now(), 'DD/MM/YYYY'), observations))
     WHERE id = a.id;
    UPDATE client SET email = COALESCE(g.email, a.email),
           consentement_email = CASE WHEN g.email IS NULL THEN a.consentement_email ELSE g.consentement_email END,
           adresse = COALESCE(g.adresse, a.adresse),
           observations = NULLIF(trim(concat_ws(' | ', g.observations, a.observations)), '')
     WHERE id = g.id;

    INSERT INTO journal_audit (entreprise_id, agence_id, utilisateur_id, action, table_nom, enregistrement_id,
                               anciennes_valeurs, nouvelles_valeurs, nom_poste)
    VALUES (g.entreprise_id, app_agence(), app_utilisateur(), 'UPDATE', 'client_fusion', g.id::text,
            jsonb_build_object('client_absorbe', a.numero, 'telephone', a.telephone),
            jsonb_build_object('client_garde', g.numero, 'commandes_transferees', v_cmd, 'points_fidelite', v_points,
                               'motif', btrim(p_motif)),
            NULLIF(current_setting('app.nom_poste', true), ''));

    PERFORM attribuer_recompenses_client(g.id, NULL);
END $$;

-- ---------------------------------------------------------------------
-- 9. Historique complet du client, toutes agences (EF-34)
-- ---------------------------------------------------------------------
CREATE FUNCTION public.client_historique(p_client bigint)
    RETURNS TABLE(commande_id bigint, numero varchar, agence_code varchar, date_depot timestamptz,
                  date_retrait_prevue timestamptz, statut varchar, montant_total numeric, net_paye numeric,
                  solde_restant numeric, devise_code varchar)
    LANGUAGE plpgsql STABLE
    AS $$
BEGIN
    PERFORM exiger_permission('CLIENT_CONSULTER', app_agence());
    RETURN QUERY
        SELECT k.id, k.numero, a.code, k.date_depot, k.date_retrait_prevue, k.statut, k.montant_total,
               s.net_paye, s.solde_restant, k.devise_code
          FROM commande k
          JOIN agence a ON a.id = k.agence_id
          JOIN v_commande_solde s ON s.commande_id = k.id
         WHERE k.client_id = p_client
         ORDER BY k.date_depot DESC;
END $$;

INSERT INTO schema_version (version, nom) VALUES (6, 'Gestion des clients');
