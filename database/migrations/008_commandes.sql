-- =====================================================================
-- Migration 008 : gestion des commandes
-- Auteur : Membre 3         Branche : feature/clients-commandes
-- Références CDC : §4.6.1 à §4.6.4, EF-45, EF-50 à EF-57
--
--   - le poste n'envoie jamais de prix : commande_creer lit les tarifs en vigueur et calcule tout (§4.6.2) ;
--   - date de retrait proposée d'après le plus long délai des prestations (EF-51) ;
--   - lignes modifiables seulement « en attente » et sans paiement (EF-53) ;
--   - remise exceptionnelle avec motif et auteur (EF-54), récompense de fidélité, non cumulables par défaut ;
--   - statuts et transitions contrôlés par la base (§4.6.3), historique automatique ;
--   - remise au client (EF-57) et annulation avec motif (EF-55).
--   Nouveau statut final ABANDONNEE pour les articles non réclamés (migration 009).
-- =====================================================================

-- ---------------------------------------------------------------------
-- 1. Colonnes et statuts
-- ---------------------------------------------------------------------
ALTER TABLE commande ADD COLUMN mode_remise varchar(10) NOT NULL DEFAULT 'AGENCE' CHECK (mode_remise IN ('AGENCE', 'LIVRAISON'));
ALTER TABLE commande ADD COLUMN remise_type varchar(8) CHECK (remise_type IN ('MONTANT', 'POURCENT'));
ALTER TABLE commande ADD COLUMN remise_valeur numeric(14,2) CHECK (remise_valeur IS NULL OR remise_valeur > 0);
ALTER TABLE commande ADD COLUMN remise_exceptionnelle numeric(14,2) NOT NULL DEFAULT 0 CHECK (remise_exceptionnelle >= 0);
ALTER TABLE commande ADD COLUMN remise_fidelite numeric(14,2) NOT NULL DEFAULT 0 CHECK (remise_fidelite >= 0);
ALTER TABLE commande ADD COLUMN remise_motif text;
ALTER TABLE commande ADD COLUMN remise_par_id bigint REFERENCES utilisateur(id);
ALTER TABLE commande ADD CONSTRAINT ck_commande_remise_motif
    CHECK (remise_type IS NULL OR (remise_valeur IS NOT NULL AND remise_motif IS NOT NULL));

ALTER TABLE commande DROP CONSTRAINT ck_commande_statut;
ALTER TABLE commande ADD CONSTRAINT ck_commande_statut
    CHECK (statut IN ('EN_ATTENTE', 'EN_TRAITEMENT', 'TERMINEE', 'LIVREE', 'ANNULEE', 'ABANDONNEE'));

-- Arrondi selon les décimales de la devise (XAF : 0 décimale)
CREATE FUNCTION public.arrondir_devise(p_montant numeric, p_devise varchar) RETURNS numeric
    LANGUAGE sql STABLE
    AS $$ SELECT round(p_montant, COALESCE((SELECT decimales FROM devise WHERE code = p_devise), 2)) $$;

-- ---------------------------------------------------------------------
-- 2. Calcul des montants (§4.6.2), à chaque modification de la commande
--    total = prestations et suppléments − remises (plafonnées) + taxe
-- ---------------------------------------------------------------------
CREATE OR REPLACE FUNCTION public.commande_calculer_total() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
DECLARE v_taux numeric;
BEGIN
    IF NEW.remise_type = 'POURCENT' THEN
        NEW.remise_exceptionnelle := arrondir_devise(NEW.sous_total * NEW.remise_valeur / 100, NEW.devise_code);
    ELSIF NEW.remise_type = 'MONTANT' THEN
        NEW.remise_exceptionnelle := NEW.remise_valeur;
    ELSE
        NEW.remise_exceptionnelle := 0;
    END IF;
    NEW.montant_remise := LEAST(NEW.remise_exceptionnelle + NEW.remise_fidelite, NEW.sous_total);
    v_taux := COALESCE(NULLIF(parametre_texte(NEW.entreprise_id, NEW.agence_id, 'commande.taux_taxe_pourcent', '0'), '')::numeric, 0);
    NEW.montant_taxe := arrondir_devise((NEW.sous_total - NEW.montant_remise) * v_taux / 100, NEW.devise_code);
    NEW.montant_total := NEW.sous_total - NEW.montant_remise + NEW.montant_taxe;
    RETURN NEW;
END $$;

-- Lignes figées une fois la commande terminée, remise, annulée ou abandonnée
CREATE OR REPLACE FUNCTION public.ligne_commande_verifier() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
DECLARE v_id bigint; v_statut varchar;
BEGIN
    IF TG_OP = 'DELETE' THEN v_id := OLD.commande_id; ELSE v_id := NEW.commande_id; END IF;
    IF TG_OP = 'UPDATE' AND NEW.commande_id <> OLD.commande_id THEN
        RAISE EXCEPTION 'Une ligne ne peut pas être déplacée vers une autre commande';
    END IF;
    SELECT statut INTO v_statut FROM commande WHERE id = v_id;
    IF v_statut IN ('LIVREE', 'ANNULEE', 'ABANDONNEE') THEN
        RAISE EXCEPTION 'Commande % (%) : modification des lignes interdite', v_id, v_statut;
    END IF;
    IF TG_OP = 'DELETE' THEN RETURN OLD; ELSE RETURN NEW; END IF;
END $$;

-- ---------------------------------------------------------------------
-- 3. Transitions de statut (§4.6.3) et historique
-- ---------------------------------------------------------------------
CREATE FUNCTION public.commande_controler_statut() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
BEGIN
    IF NEW.statut IS NOT DISTINCT FROM OLD.statut THEN RETURN NEW; END IF;
    IF NOT ((OLD.statut = 'EN_ATTENTE'    AND NEW.statut IN ('EN_TRAITEMENT', 'ANNULEE'))
         OR (OLD.statut = 'EN_TRAITEMENT' AND NEW.statut IN ('TERMINEE', 'ANNULEE'))
         OR (OLD.statut = 'TERMINEE'      AND NEW.statut IN ('LIVREE', 'ABANDONNEE'))) THEN
        RAISE EXCEPTION 'Passage de la commande % de « % » à « % » impossible.', OLD.numero,
            lower(replace(OLD.statut, '_', ' ')), lower(replace(NEW.statut, '_', ' '));
    END IF;
    IF NEW.statut = 'LIVREE' AND NEW.date_livraison IS NULL THEN NEW.date_livraison := now(); END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER trg_commande_controler_statut BEFORE UPDATE OF statut ON commande
    FOR EACH ROW EXECUTE FUNCTION commande_controler_statut();

CREATE FUNCTION public.commande_historiser() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
BEGIN
    IF TG_OP = 'INSERT' THEN
        INSERT INTO historique_statut_commande (commande_id, ancien_statut, nouveau_statut, utilisateur_id, commentaire)
        VALUES (NEW.id, NULL, NEW.statut, app_utilisateur(), 'Création');
    ELSIF NEW.statut IS DISTINCT FROM OLD.statut THEN
        INSERT INTO historique_statut_commande (commande_id, ancien_statut, nouveau_statut, utilisateur_id, commentaire)
        VALUES (NEW.id, OLD.statut, NEW.statut, app_utilisateur(), NULLIF(current_setting('app.commentaire_statut', true), ''));
    END IF;
    RETURN NULL;
END $$;
CREATE TRIGGER trg_commande_historiser AFTER INSERT OR UPDATE OF statut ON commande
    FOR EACH ROW EXECUTE FUNCTION commande_historiser();

-- Les commandes abandonnées ne sont pas « en retard » (vue et tableau de bord)
CREATE OR REPLACE VIEW public.v_commande_en_retard WITH (security_invoker = true) AS
 SELECT id, entreprise_id, agence_id, numero, client_id, statut, date_depot, date_retrait_prevue, date_livraison,
        sous_total, montant_remise, montant_taxe, montant_total, devise_code, observations, cree_par_id, livre_par_id,
        annulee_le, annulee_par_id, motif_annulation, cree_le, modifie_le
   FROM public.commande c
  WHERE statut NOT IN ('LIVREE', 'ANNULEE', 'ABANDONNEE') AND date_retrait_prevue IS NOT NULL AND date_retrait_prevue < now();

CREATE OR REPLACE FUNCTION public.tableau_bord(p_entreprise_id bigint, p_debut timestamp with time zone, p_fin timestamp with time zone)
    RETURNS TABLE(agence_id bigint, agence_nom character varying, devise_code character varying, nb_commandes_periode bigint,
                  nb_en_attente bigint, nb_en_traitement bigint, nb_terminees bigint, nb_en_retard bigint,
                  chiffre_affaires numeric, encaisse_net numeric, solde_a_percevoir numeric)
    LANGUAGE sql STABLE
    AS $$
WITH cmd AS (
    SELECT c.agence_id, c.devise_code,
           count(*) FILTER (WHERE c.date_depot >= p_debut AND c.date_depot < p_fin AND c.statut <> 'ANNULEE') AS nb_periode,
           count(*) FILTER (WHERE c.statut = 'EN_ATTENTE') AS nb_attente,
           count(*) FILTER (WHERE c.statut = 'EN_TRAITEMENT') AS nb_traitement,
           count(*) FILTER (WHERE c.statut = 'TERMINEE') AS nb_terminees,
           count(*) FILTER (WHERE c.statut NOT IN ('LIVREE','ANNULEE','ABANDONNEE') AND c.date_retrait_prevue < now()) AS nb_retard,
           COALESCE(sum(c.montant_total) FILTER (WHERE c.date_depot >= p_debut AND c.date_depot < p_fin AND c.statut <> 'ANNULEE'), 0) AS ca
      FROM commande c WHERE c.entreprise_id = p_entreprise_id GROUP BY c.agence_id, c.devise_code
), enc AS (
    SELECT p.agence_id, p.devise_code, sum(CASE WHEN p.type_operation = 'PAIEMENT' THEN p.montant ELSE -p.montant END) AS net
      FROM paiement p WHERE p.entreprise_id = p_entreprise_id AND p.date_paiement >= p_debut AND p.date_paiement < p_fin
     GROUP BY p.agence_id, p.devise_code
), sol AS (
    SELECT s.agence_id, s.devise_code, sum(s.solde_restant) AS solde
      FROM v_commande_solde s
     WHERE s.entreprise_id = p_entreprise_id AND s.statut_commande NOT IN ('ANNULEE', 'ABANDONNEE') AND s.solde_restant > 0
     GROUP BY s.agence_id, s.devise_code
), cles AS (
    SELECT agence_id, devise_code FROM cmd UNION SELECT agence_id, devise_code FROM enc UNION SELECT agence_id, devise_code FROM sol
)
SELECT k.agence_id, a.nom, k.devise_code, COALESCE(cmd.nb_periode, 0), COALESCE(cmd.nb_attente, 0), COALESCE(cmd.nb_traitement, 0),
       COALESCE(cmd.nb_terminees, 0), COALESCE(cmd.nb_retard, 0), COALESCE(cmd.ca, 0), COALESCE(enc.net, 0), COALESCE(sol.solde, 0)
  FROM cles k JOIN agence a ON a.id = k.agence_id
  LEFT JOIN cmd ON cmd.agence_id = k.agence_id AND cmd.devise_code = k.devise_code
  LEFT JOIN enc ON enc.agence_id = k.agence_id AND enc.devise_code = k.devise_code
  LEFT JOIN sol ON sol.agence_id = k.agence_id AND sol.devise_code = k.devise_code
 ORDER BY a.nom, k.devise_code;
$$;

DROP FUNCTION public.rapport_activite_commandes(timestamptz, timestamptz, bigint);
CREATE FUNCTION public.rapport_activite_commandes(p_debut timestamptz, p_fin timestamptz, p_agence bigint DEFAULT NULL)
    RETURNS TABLE(agence_id bigint, agence_code varchar, deposees bigint, en_attente bigint, en_traitement bigint,
                  terminees bigint, livrees bigint, annulees bigint, abandonnees bigint, en_retard bigint)
    LANGUAGE sql STABLE
    AS $$
    SELECT a.id, a.code,
           count(c.id) FILTER (WHERE c.date_depot >= p_debut AND c.date_depot < p_fin),
           count(c.id) FILTER (WHERE c.statut = 'EN_ATTENTE'),
           count(c.id) FILTER (WHERE c.statut = 'EN_TRAITEMENT'),
           count(c.id) FILTER (WHERE c.statut = 'TERMINEE'),
           count(c.id) FILTER (WHERE c.statut = 'LIVREE' AND c.date_livraison >= p_debut AND c.date_livraison < p_fin),
           count(c.id) FILTER (WHERE c.statut = 'ANNULEE' AND c.annulee_le >= p_debut AND c.annulee_le < p_fin),
           count(c.id) FILTER (WHERE c.statut = 'ABANDONNEE' AND c.modifie_le >= p_debut AND c.modifie_le < p_fin),
           count(c.id) FILTER (WHERE c.statut NOT IN ('LIVREE', 'ANNULEE', 'ABANDONNEE') AND c.date_retrait_prevue < now())
      FROM agence a
      LEFT JOIN commande c ON c.agence_id = a.id
     WHERE a.id IN (SELECT rapport_agences(p_agence))
     GROUP BY a.id, a.code
     ORDER BY a.code
$$;

-- ---------------------------------------------------------------------
-- 4. Lignes : prix lus dans les tarifs, suppléments calculés, étiquettes (EF-45, EF-126)
--    Format attendu de p_lignes (JSON) :
--    [{"article_id":1, "prestation_id":2, "quantite":3, "instructions":"Sans amidon", "supplements":[5,6]}, ...]
-- ---------------------------------------------------------------------
CREATE FUNCTION public.commande_ajouter_lignes(p_commande bigint, p_lignes jsonb) RETURNS integer
    LANGUAGE plpgsql
    AS $$
DECLARE c commande%ROWTYPE; l jsonb; a article%ROWTYPE; p prestation%ROWTYPE; t record; s supplement%ROWTYPE;
        v_q numeric; v_ligne bigint; v_n integer; v_sup jsonb; v_montant numeric;
BEGIN
    SELECT * INTO c FROM commande WHERE id = p_commande;
    IF p_lignes IS NULL OR jsonb_typeof(p_lignes) <> 'array' OR jsonb_array_length(p_lignes) = 0 THEN
        RAISE EXCEPTION 'La commande doit contenir au moins un article.';
    END IF;
    IF jsonb_array_length(p_lignes) > 200 THEN RAISE EXCEPTION 'Trop de lignes dans une même commande (200 au plus).'; END IF;
    SELECT COALESCE(count(*), 0) INTO v_n FROM ligne_commande WHERE commande_id = p_commande;

    FOR l IN SELECT * FROM jsonb_array_elements(p_lignes) LOOP
        SELECT * INTO a FROM article WHERE id = (l->>'article_id')::bigint AND actif;
        IF NOT FOUND THEN RAISE EXCEPTION 'Article introuvable ou désactivé.'; END IF;
        SELECT * INTO p FROM prestation WHERE id = (l->>'prestation_id')::bigint AND actif;
        IF NOT FOUND THEN RAISE EXCEPTION 'Prestation introuvable ou désactivée.'; END IF;
        v_q := (l->>'quantite')::numeric;
        IF v_q IS NULL OR v_q <= 0 THEN RAISE EXCEPTION 'Quantité invalide pour « % ».', a.nom; END IF;
        IF a.unite = 'PIECE' AND v_q <> trunc(v_q) THEN
            RAISE EXCEPTION '« % » se compte à la pièce : la quantité doit être un nombre entier.', a.nom;
        END IF;
        SELECT * INTO t FROM tarif_en_vigueur(a.id, p.id, c.agence_id);
        IF t.tarif_id IS NULL THEN
            RAISE EXCEPTION 'Aucun prix en vigueur pour « % – % » dans cette agence.', a.nom, p.nom;
        END IF;
        IF t.devise_code <> c.devise_code THEN
            RAISE EXCEPTION 'Le prix de « % – % » est en % alors que la commande est en %.', a.nom, p.nom, t.devise_code, c.devise_code;
        END IF;

        v_n := v_n + 1;
        INSERT INTO ligne_commande (entreprise_id, commande_id, article_id, prestation_id, tarif_id, designation_article,
                                    designation_prestation, quantite, prix_unitaire, etiquette, observations)
        VALUES (c.entreprise_id, c.id, a.id, p.id, t.tarif_id, a.nom, p.nom, v_q, t.prix,
                c.numero || '-' || lpad(v_n::text, 2, '0'), NULLIF(btrim(l->>'instructions'), ''))
        RETURNING id INTO v_ligne;

        -- Suppléments : montant fixe par unité, ou pourcentage du prix de la ligne
        IF jsonb_typeof(l->'supplements') = 'array' THEN
            FOR v_sup IN SELECT * FROM jsonb_array_elements(l->'supplements') LOOP
                SELECT * INTO s FROM supplement WHERE id = (v_sup #>> '{}')::bigint AND actif;
                IF NOT FOUND THEN RAISE EXCEPTION 'Supplément introuvable ou désactivé.'; END IF;
                v_montant := CASE s.type_valeur WHEN 'FIXE' THEN s.valeur * v_q ELSE v_q * t.prix * s.valeur / 100 END;
                INSERT INTO ligne_supplement (entreprise_id, ligne_commande_id, supplement_id, libelle, type_valeur, valeur, montant)
                VALUES (c.entreprise_id, v_ligne, s.id, s.nom, s.type_valeur, s.valeur, arrondir_devise(v_montant, c.devise_code))
                ON CONFLICT (ligne_commande_id, supplement_id) DO NOTHING;
            END LOOP;
        END IF;
    END LOOP;
    RETURN v_n;
END $$;
REVOKE ALL ON FUNCTION public.commande_ajouter_lignes(bigint, jsonb) FROM PUBLIC;   -- usage interne
GRANT EXECUTE ON FUNCTION public.commande_ajouter_lignes(bigint, jsonb) TO pressing_app;

-- ---------------------------------------------------------------------
-- 5. Création d'une commande (EF-50 à EF-52)
-- ---------------------------------------------------------------------
CREATE FUNCTION public.commande_creer(p_client bigint, p_lignes jsonb, p_date_retrait timestamptz DEFAULT NULL,
        p_mode_remise text DEFAULT 'AGENCE', p_observations text DEFAULT NULL)
    RETURNS bigint
    LANGUAGE plpgsql
    AS $$
DECLARE v_agence bigint := app_agence(); v_id bigint; v_devise varchar; v_delai integer; v_retrait timestamptz; v_ent bigint;
BEGIN
    IF v_agence IS NULL THEN RAISE EXCEPTION 'Choisissez d''abord votre agence de travail.'; END IF;
    PERFORM exiger_permission('COMMANDE_CREER', v_agence);
    IF NOT EXISTS (SELECT 1 FROM client WHERE id = p_client AND actif) THEN RAISE EXCEPTION 'Client introuvable ou désactivé.'; END IF;
    IF upper(COALESCE(p_mode_remise, 'AGENCE')) NOT IN ('AGENCE', 'LIVRAISON') THEN RAISE EXCEPTION 'Mode de remise invalide.'; END IF;
    SELECT a.entreprise_id, COALESCE(a.devise_code, e.devise_code) INTO v_ent, v_devise
      FROM agence a JOIN entreprise e ON e.id = a.entreprise_id WHERE a.id = v_agence AND a.actif;
    IF NOT FOUND THEN RAISE EXCEPTION 'Agence introuvable ou désactivée.'; END IF;

    -- EF-51 : date de retrait = plus long délai standard des prestations choisies (sinon paramètre, 3 jours)
    SELECT max(p.delai_jours) INTO v_delai
      FROM jsonb_array_elements(COALESCE(p_lignes, '[]'::jsonb)) l JOIN prestation p ON p.id = (l->>'prestation_id')::bigint;
    v_retrait := COALESCE(p_date_retrait,
        date_trunc('day', now()) + make_interval(days => COALESCE(v_delai,
            parametre_entier(v_ent, v_agence, 'commande.delai_retrait_jours', 3))) + interval '17 hours');
    IF v_retrait < now() THEN RAISE EXCEPTION 'La date de retrait ne peut pas être dans le passé.'; END IF;

    INSERT INTO commande (entreprise_id, agence_id, numero, client_id, devise_code, date_retrait_prevue, mode_remise,
                          observations, cree_par_id)
    VALUES (v_ent, v_agence, generer_numero_commande(v_agence), p_client, v_devise, v_retrait, upper(COALESCE(p_mode_remise, 'AGENCE')),
            NULLIF(btrim(p_observations), ''), app_utilisateur())
    RETURNING id INTO v_id;

    PERFORM commande_ajouter_lignes(v_id, p_lignes);
    RETURN v_id;
END $$;

-- Remplacement des lignes : seulement « en attente » et avant tout paiement (EF-53)
CREATE FUNCTION public.commande_remplacer_lignes(p_commande bigint, p_lignes jsonb) RETURNS void
    LANGUAGE plpgsql
    AS $$
DECLARE c commande%ROWTYPE;
BEGIN
    SELECT * INTO c FROM commande WHERE id = p_commande FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Commande introuvable.'; END IF;
    PERFORM exiger_permission('COMMANDE_MODIFIER', c.agence_id);
    IF c.statut <> 'EN_ATTENTE' THEN RAISE EXCEPTION 'Seule une commande en attente peut être modifiée : annulez-la si besoin.'; END IF;
    IF EXISTS (SELECT 1 FROM paiement WHERE commande_id = c.id) THEN
        RAISE EXCEPTION 'Un paiement a déjà été enregistré : la commande ne peut plus être modifiée (EF-53).';
    END IF;
    IF c.remise_fidelite > 0 THEN
        RAISE EXCEPTION 'Une récompense de fidélité est appliquée : annulez la commande pour la refaire.';
    END IF;
    DELETE FROM ligne_commande WHERE commande_id = c.id;
    PERFORM commande_ajouter_lignes(c.id, p_lignes);
END $$;

-- ---------------------------------------------------------------------
-- 6. Remises (EF-54) et récompense de fidélité
-- ---------------------------------------------------------------------
-- p_type nul : retire la remise exceptionnelle
CREATE FUNCTION public.commande_appliquer_remise(p_commande bigint, p_type text, p_valeur numeric, p_motif text) RETURNS void
    LANGUAGE plpgsql
    AS $$
DECLARE c commande%ROWTYPE; v_cumul boolean;
BEGIN
    SELECT * INTO c FROM commande WHERE id = p_commande FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Commande introuvable.'; END IF;
    PERFORM exiger_permission('REMISE_EXCEPTIONNELLE', c.agence_id);
    IF c.statut NOT IN ('EN_ATTENTE', 'EN_TRAITEMENT', 'TERMINEE') THEN
        RAISE EXCEPTION 'Une commande % ne peut plus recevoir de remise.', lower(c.statut);
    END IF;
    IF p_type IS NULL THEN
        UPDATE commande SET remise_type = NULL, remise_valeur = NULL, remise_motif = NULL, remise_par_id = NULL WHERE id = c.id;
        RETURN;
    END IF;
    IF upper(p_type) NOT IN ('MONTANT', 'POURCENT') THEN RAISE EXCEPTION 'Type de remise invalide (montant ou pourcentage).'; END IF;
    IF p_valeur IS NULL OR p_valeur <= 0 THEN RAISE EXCEPTION 'La remise doit être positive.'; END IF;
    IF upper(p_type) = 'POURCENT' AND p_valeur > 100 THEN RAISE EXCEPTION 'Une remise ne peut pas dépasser 100 %%.'; END IF;
    IF upper(p_type) = 'MONTANT' AND p_valeur > c.sous_total THEN RAISE EXCEPTION 'La remise dépasse le montant des prestations.'; END IF;
    IF p_motif IS NULL OR btrim(p_motif) = '' THEN RAISE EXCEPTION 'Le motif de la remise est obligatoire.'; END IF;
    IF c.remise_fidelite > 0 THEN
        SELECT rg.cumul_remise_exceptionnelle INTO v_cumul
          FROM recompense_client rc JOIN regle_fidelite rg ON rg.id = rc.regle_id WHERE rc.commande_utilisation_id = c.id;
        IF NOT COALESCE(v_cumul, false) THEN
            RAISE EXCEPTION 'Une récompense de fidélité est déjà appliquée : elle n''est pas cumulable avec une remise exceptionnelle.';
        END IF;
    END IF;
    -- Le trigger commande_verifier_paiements refuse un total inférieur au montant déjà encaissé.
    UPDATE commande SET remise_type = upper(p_type), remise_valeur = p_valeur, remise_motif = btrim(p_motif),
           remise_par_id = app_utilisateur()
     WHERE id = c.id;
END $$;

CREATE FUNCTION public.commande_appliquer_recompense(p_commande bigint, p_recompense bigint) RETURNS numeric
    LANGUAGE plpgsql
    AS $$
DECLARE c commande%ROWTYPE; v_remise numeric;
BEGIN
    SELECT * INTO c FROM commande WHERE id = p_commande FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Commande introuvable.'; END IF;
    IF NOT (a_permission('COMMANDE_CREER', c.agence_id) OR a_permission('COMMANDE_MODIFIER', c.agence_id)) THEN
        PERFORM exiger_permission('COMMANDE_MODIFIER', c.agence_id);
    END IF;
    v_remise := utiliser_recompense(p_recompense, p_commande);   -- règles de la fidélité (RG-65, RG-66)
    UPDATE commande SET remise_fidelite = arrondir_devise(v_remise, c.devise_code) WHERE id = c.id;
    RETURN v_remise;
END $$;

-- ---------------------------------------------------------------------
-- 7. Production (statut), remise au client (EF-57), annulation (EF-55)
-- ---------------------------------------------------------------------
-- En attente -> En traitement -> Terminée. Utilisé par l'atelier (étapes de production).
CREATE FUNCTION public.commande_avancer(p_commande bigint, p_statut text, p_commentaire text DEFAULT NULL) RETURNS void
    LANGUAGE plpgsql
    AS $$
DECLARE c commande%ROWTYPE;
BEGIN
    SELECT * INTO c FROM commande WHERE id = p_commande FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Commande introuvable.'; END IF;
    PERFORM exiger_permission('PRODUCTION_METTRE_A_JOUR', c.agence_id);
    IF upper(p_statut) NOT IN ('EN_TRAITEMENT', 'TERMINEE') THEN
        RAISE EXCEPTION 'Utilisez la remise ou l''annulation pour ce changement.';
    END IF;
    PERFORM set_config('app.commentaire_statut', COALESCE(btrim(p_commentaire), ''), true);
    UPDATE commande SET statut = upper(p_statut) WHERE id = c.id;
END $$;

CREATE FUNCTION public.commande_remettre(p_commande bigint, p_autoriser_solde boolean DEFAULT false, p_motif text DEFAULT NULL)
    RETURNS void
    LANGUAGE plpgsql
    AS $$
DECLARE c commande%ROWTYPE; v_reste numeric;
BEGIN
    SELECT * INTO c FROM commande WHERE id = p_commande FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Commande introuvable.'; END IF;
    PERFORM exiger_permission('COMMANDE_REMETTRE', c.agence_id);
    IF c.statut <> 'TERMINEE' THEN RAISE EXCEPTION 'La commande % n''est pas prête.', c.numero; END IF;
    IF EXISTS (SELECT 1 FROM livraison WHERE commande_id = c.id AND statut IN ('DEMANDEE', 'ASSIGNEE')) THEN
        RAISE EXCEPTION 'Une livraison est en cours pour cette commande : la remise se confirme dans le module Livraisons.';
    END IF;
    SELECT solde_restant INTO v_reste FROM v_commande_solde WHERE commande_id = c.id;
    IF COALESCE(v_reste, 0) > 0 THEN
        IF NOT p_autoriser_solde THEN
            RAISE EXCEPTION 'Il reste % % à régler sur la commande %.', v_reste, c.devise_code, c.numero
                USING DETAIL = 'SOLDE_NON_REGLE';
        END IF;
        PERFORM exiger_permission('COMMANDE_REMETTRE_AVEC_SOLDE', c.agence_id);
        IF p_motif IS NULL OR btrim(p_motif) = '' THEN
            RAISE EXCEPTION 'Le motif est obligatoire pour remettre une commande non soldée.';
        END IF;
    END IF;
    PERFORM set_config('app.commentaire_statut',
        CASE WHEN COALESCE(v_reste, 0) > 0 THEN 'Remise avec solde de ' || v_reste || ' ' || c.devise_code || ' : ' || btrim(p_motif)
             ELSE 'Remise en agence' END, true);
    UPDATE commande SET statut = 'LIVREE', date_livraison = now(), livre_par_id = app_utilisateur() WHERE id = c.id;
END $$;

CREATE FUNCTION public.commande_annuler(p_commande bigint, p_motif text) RETURNS void
    LANGUAGE plpgsql
    AS $$
DECLARE c commande%ROWTYPE;
BEGIN
    SELECT * INTO c FROM commande WHERE id = p_commande FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Commande introuvable.'; END IF;
    IF c.statut = 'EN_ATTENTE' THEN
        PERFORM exiger_permission('COMMANDE_ANNULER', c.agence_id);
    ELSIF c.statut = 'EN_TRAITEMENT' THEN
        PERFORM exiger_permission('COMMANDE_ANNULER_EN_TRAITEMENT', c.agence_id);
    ELSE
        RAISE EXCEPTION 'Une commande % ne peut pas être annulée.', lower(c.statut);
    END IF;
    IF p_motif IS NULL OR btrim(p_motif) = '' THEN RAISE EXCEPTION 'Le motif d''annulation est obligatoire.'; END IF;
    PERFORM set_config('app.commentaire_statut', btrim(p_motif), true);
    -- Paiements existants : refus par commande_verifier_paiements (rembourser d'abord, EF-55)
    UPDATE commande SET statut = 'ANNULEE', annulee_le = now(), annulee_par_id = app_utilisateur(), motif_annulation = btrim(p_motif)
     WHERE id = c.id;
END $$;

-- ---------------------------------------------------------------------
-- 8. Consultation
-- ---------------------------------------------------------------------
-- Recherche par numéro de commande, nom, téléphone ou numéro client. Agence de travail (toutes pour le propriétaire).
CREATE FUNCTION public.commandes_rechercher(p_texte text DEFAULT NULL, p_statut text DEFAULT NULL, p_limite integer DEFAULT 50)
    RETURNS TABLE(commande_id bigint, numero varchar, agence_code varchar, client_id bigint, client text, telephone varchar,
                  statut varchar, date_depot timestamptz, date_retrait_prevue timestamptz, montant_total numeric,
                  net_paye numeric, solde_restant numeric, devise_code varchar, en_retard boolean)
    LANGUAGE plpgsql STABLE
    AS $$
DECLARE v_txt text := lower(btrim(COALESCE(p_texte, ''))); v_chiffres text := regexp_replace(COALESCE(p_texte, ''), '[^0-9]', '', 'g');
BEGIN
    PERFORM exiger_permission('COMMANDE_CONSULTER', app_agence());
    RETURN QUERY
        SELECT k.id, k.numero, a.code, cl.id, trim(concat_ws(' ', cl.prenom, cl.nom)), cl.telephone, k.statut, k.date_depot,
               k.date_retrait_prevue, k.montant_total, s.net_paye, s.solde_restant, k.devise_code,
               (k.statut NOT IN ('LIVREE', 'ANNULEE', 'ABANDONNEE') AND k.date_retrait_prevue < now())
          FROM commande k
          JOIN agence a ON a.id = k.agence_id
          JOIN client cl ON cl.id = k.client_id
          JOIN v_commande_solde s ON s.commande_id = k.id
         WHERE (app_agence() IS NULL OR k.agence_id = app_agence())
           AND (p_statut IS NULL OR k.statut = upper(p_statut))
           AND (v_txt = '' OR lower(k.numero) LIKE '%' || v_txt || '%' OR lower(cl.numero) = v_txt
                OR lower(COALESCE(cl.prenom, '') || ' ' || cl.nom) LIKE '%' || v_txt || '%'
                OR (length(v_chiffres) >= 4 AND cl.telephone_normalise LIKE '%' || v_chiffres || '%'))
         ORDER BY k.date_depot DESC
         LIMIT GREATEST(LEAST(COALESCE(p_limite, 50), 500), 1);
END $$;

CREATE FUNCTION public.commande_lignes(p_commande bigint)
    RETURNS TABLE(ligne_id bigint, etiquette varchar, article varchar, prestation varchar, quantite numeric, prix_unitaire numeric,
                  montant_supplements numeric, total_ligne numeric, supplements text, instructions text)
    LANGUAGE plpgsql STABLE
    AS $$
BEGIN
    PERFORM exiger_permission('COMMANDE_CONSULTER', app_agence());
    RETURN QUERY
        SELECT l.id, l.etiquette, l.designation_article, l.designation_prestation, l.quantite, l.prix_unitaire,
               l.montant_supplements, l.total_ligne,
               (SELECT string_agg(s.libelle, ', ' ORDER BY s.id) FROM ligne_supplement s WHERE s.ligne_commande_id = l.id),
               l.observations
          FROM ligne_commande l WHERE l.commande_id = p_commande ORDER BY l.id;
END $$;

CREATE FUNCTION public.commande_historique_statuts(p_commande bigint)
    RETURNS TABLE(date_heure timestamptz, ancien_statut varchar, nouveau_statut varchar, utilisateur text, commentaire text)
    LANGUAGE sql STABLE
    AS $$
    SELECT h.date_heure, h.ancien_statut, h.nouveau_statut, trim(concat_ws(' ', u.prenom, u.nom)), h.commentaire
      FROM historique_statut_commande h LEFT JOIN utilisateur u ON u.id = h.utilisateur_id
     WHERE h.commande_id = p_commande ORDER BY h.date_heure, h.id
$$;

INSERT INTO schema_version (version, nom) VALUES (8, 'Gestion des commandes');
