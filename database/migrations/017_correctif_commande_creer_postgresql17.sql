-- Correctif PostgreSQL 17 : éviter l'ambiguïté de l'alias agence dans commande_creer.
CREATE OR REPLACE FUNCTION public.commande_creer(
    p_client bigint,
    p_lignes jsonb,
    p_date_retrait timestamptz DEFAULT NULL,
    p_mode_remise text DEFAULT 'AGENCE',
    p_observations text DEFAULT NULL
) RETURNS bigint
LANGUAGE plpgsql
AS $$
DECLARE
    v_agence bigint := app_agence();
    v_id bigint;
    v_devise varchar;
    v_delai integer;
    v_retrait timestamptz;
    v_ent bigint;
BEGIN
    IF v_agence IS NULL THEN
        RAISE EXCEPTION 'Choisissez d''abord votre agence de travail.';
    END IF;
    PERFORM exiger_permission('COMMANDE_CREER', v_agence);
    IF NOT EXISTS (SELECT 1 FROM client cl WHERE cl.id = p_client AND cl.actif) THEN
        RAISE EXCEPTION 'Client introuvable ou désactivé.';
    END IF;
    IF upper(COALESCE(p_mode_remise, 'AGENCE')) NOT IN ('AGENCE', 'LIVRAISON') THEN
        RAISE EXCEPTION 'Mode de remise invalide.';
    END IF;

    SELECT ag.entreprise_id, COALESCE(ag.devise_code, ent.devise_code)
      INTO v_ent, v_devise
      FROM agence AS ag
      JOIN entreprise AS ent ON ent.id = ag.entreprise_id
     WHERE ag.id = v_agence AND ag.actif;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Agence introuvable ou désactivée.';
    END IF;

    SELECT max(pre.delai_jours)
      INTO v_delai
      FROM jsonb_array_elements(COALESCE(p_lignes, '[]'::jsonb)) AS lignes(element)
      JOIN prestation AS pre ON pre.id = (lignes.element->>'prestation_id')::bigint;

    v_retrait := COALESCE(
        p_date_retrait,
        date_trunc('day', now()) + make_interval(days => COALESCE(
            v_delai,
            parametre_entier(v_ent, v_agence, 'commande.delai_retrait_jours', 3)
        )) + interval '17 hours'
    );
    IF v_retrait < now() THEN
        RAISE EXCEPTION 'La date de retrait ne peut pas être dans le passé.';
    END IF;

    INSERT INTO commande (
        entreprise_id, agence_id, numero, client_id, devise_code,
        date_retrait_prevue, mode_remise, observations, cree_par_id
    )
    VALUES (
        v_ent, v_agence, generer_numero_commande(v_agence), p_client, v_devise,
        v_retrait, upper(COALESCE(p_mode_remise, 'AGENCE')),
        NULLIF(btrim(p_observations), ''), app_utilisateur()
    )
    RETURNING id INTO v_id;

    PERFORM commande_ajouter_lignes(v_id, p_lignes);
    RETURN v_id;
END;
$$;

INSERT INTO public.schema_version (version, nom)
VALUES (17, 'correctif commande_creer PostgreSQL 17');
