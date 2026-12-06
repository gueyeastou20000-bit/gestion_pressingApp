-- =====================================================================
-- Migration 019 : enregistrement de l'entreprise (identité, devise, logo) et des paramètres métier
-- Pas de BEGIN / COMMIT : le script d'installation exécute le fichier dans une seule transaction.
-- =====================================================================

-- 1. Identité de l'entreprise (permission ENTREPRISE_PARAMETRER)
CREATE FUNCTION public.entreprise_enregistrer(p_nom text, p_telephone text DEFAULT NULL, p_email text DEFAULT NULL,
        p_adresse text DEFAULT NULL, p_numero_fiscal text DEFAULT NULL, p_devise text DEFAULT NULL)
    RETURNS void
    LANGUAGE plpgsql
    AS $$
DECLARE v_devise text := upper(NULLIF(btrim(p_devise), ''));
BEGIN
    PERFORM exiger_permission('ENTREPRISE_PARAMETRER');
    IF NULLIF(btrim(p_nom), '') IS NULL THEN RAISE EXCEPTION 'Le nom de l''entreprise est obligatoire.'; END IF;
    IF v_devise IS NOT NULL AND NOT EXISTS (SELECT 1 FROM devise WHERE code = v_devise) THEN
        RAISE EXCEPTION 'Devise inconnue : %.', v_devise;
    END IF;
    IF v_devise IS NOT NULL AND v_devise <> (SELECT devise_code FROM entreprise WHERE id = app_entreprise())
       AND EXISTS (SELECT 1 FROM commande WHERE entreprise_id = app_entreprise()) THEN
        RAISE EXCEPTION 'La devise ne peut plus être changée : des commandes existent déjà.';
    END IF;
    UPDATE entreprise
       SET nom = btrim(p_nom), telephone = NULLIF(btrim(p_telephone), ''), email = NULLIF(btrim(p_email), ''),
           adresse = NULLIF(btrim(p_adresse), ''), numero_fiscal = NULLIF(btrim(p_numero_fiscal), ''),
           devise_code = COALESCE(v_devise, devise_code), modifie_le = now()
     WHERE id = app_entreprise();
END $$;

-- 2. Logo (NULL = retirer ; 512 Ko maximum)
CREATE FUNCTION public.entreprise_logo_definir(p_logo bytea) RETURNS void
    LANGUAGE plpgsql
    AS $$
BEGIN
    PERFORM exiger_permission('ENTREPRISE_PARAMETRER');
    IF p_logo IS NOT NULL AND octet_length(p_logo) > 512000 THEN
        RAISE EXCEPTION 'Le logo dépasse 512 Ko.';
    END IF;
    UPDATE entreprise SET logo = p_logo, modifie_le = now() WHERE id = app_entreprise();
END $$;

-- 3. Paramètres : lecture (valeurs d'entreprise, agence nulle)
CREATE FUNCTION public.parametres_lister() RETURNS TABLE(cle text, valeur text)
    LANGUAGE sql STABLE
    AS $$
    SELECT p.cle::text, p.valeur FROM parametre p
     WHERE p.entreprise_id = app_entreprise() AND p.agence_id IS NULL
     ORDER BY p.cle
$$;

-- 4. Paramètres : écriture contrôlée (clés connues, valeurs valides)
CREATE FUNCTION public.parametre_enregistrer(p_cle text, p_valeur text) RETURNS void
    LANGUAGE plpgsql
    AS $$
DECLARE
    v_val text := btrim(COALESCE(p_valeur, ''));
    v_entier text[] := ARRAY['commande.delai_retrait_jours', 'non_reclame.delai_decision_jours',
        'delai_dernier_avertissement_jours', 'client.regulier_jours', 'client.regulier_nb_commandes',
        'livraison_delai_heures', 'livraison_max_tentatives', 'email_max_tentatives',
        'auth_max_echecs', 'auth_verrouillage_minutes'];
BEGIN
    PERFORM exiger_permission('ENTREPRISE_PARAMETRER');
    IF p_cle = ANY (v_entier) THEN
        IF v_val !~ '^[0-9]{1,5}$' OR v_val::integer < 1 THEN
            RAISE EXCEPTION 'Le paramètre % doit être un nombre entier supérieur à 0.', p_cle;
        END IF;
    ELSIF p_cle = 'commande.taux_taxe_pourcent' THEN
        IF v_val !~ '^[0-9]{1,3}([.,][0-9]{1,2})?$' OR replace(v_val, ',', '.')::numeric > 100 THEN
            RAISE EXCEPTION 'Le taux de taxe doit être compris entre 0 et 100.';
        END IF;
        v_val := replace(v_val, ',', '.');
    ELSIF p_cle = 'recu.afficher_logo' THEN
        IF lower(v_val) NOT IN ('true', 'false') THEN RAISE EXCEPTION 'Valeur invalide pour l''affichage du logo.'; END IF;
        v_val := lower(v_val);
    ELSIF p_cle = 'client.indicatif_pays' THEN
        IF v_val !~ '^[0-9]{1,4}$' THEN RAISE EXCEPTION 'L''indicatif pays doit contenir de 1 à 4 chiffres (ex. 237).'; END IF;
    ELSIF p_cle = 'recu.pied_de_page' THEN
        IF length(v_val) > 200 THEN RAISE EXCEPTION 'Le pied de reçu est limité à 200 caractères.'; END IF;
    ELSE
        RAISE EXCEPTION 'Paramètre inconnu : %.', p_cle;
    END IF;

    UPDATE parametre SET valeur = v_val, modifie_par_id = app_utilisateur(), modifie_le = now()
     WHERE entreprise_id = app_entreprise() AND agence_id IS NULL AND cle = p_cle;
    IF NOT FOUND THEN
        INSERT INTO parametre (entreprise_id, agence_id, cle, valeur, modifie_par_id)
        VALUES (app_entreprise(), NULL, p_cle, v_val, app_utilisateur());
    END IF;
END $$;

GRANT EXECUTE ON FUNCTION public.entreprise_enregistrer(text, text, text, text, text, text),
    public.entreprise_logo_definir(bytea), public.parametres_lister(), public.parametre_enregistrer(text, text)
    TO pressing_app;

INSERT INTO schema_version (version, nom) VALUES (19, 'parametres entreprise et regles metier');
