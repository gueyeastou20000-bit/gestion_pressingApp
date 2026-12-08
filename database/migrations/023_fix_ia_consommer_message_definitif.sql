-- =====================================================================
-- Migration 023 : Correction définitive de la fonction IA.
-- Évite les ambiguïtés PostgreSQL entre les colonnes de résultat
-- (est_message_sup, solde_messages_sup) et les colonnes des tables.
-- =====================================================================

CREATE OR REPLACE FUNCTION public.ia_consommer_message(
    p_fournisseur text,
    p_tokens integer DEFAULT 0
)
RETURNS TABLE (
    autorise boolean,
    est_message_sup boolean,
    cout_applique numeric,
    messages_restants_inclus integer,
    solde_messages_sup integer
)
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path TO 'public', 'pg_temp'
AS $$
#variable_conflict use_column
DECLARE
    v_ent bigint := app_entreprise();
    v_user bigint := app_utilisateur();
    v_fourn text := upper(btrim(COALESCE(p_fournisseur, 'LOCAL_QWEN')));
    v_mois text := to_char(now(), 'YYYY-MM');
    v_lic public.licence%ROWTYPE;
    v_utilises integer;
    v_sup boolean := false;
    v_cout numeric(10,2) := 0;
    v_restants integer;
BEGIN
    IF v_ent IS NULL OR v_user IS NULL THEN
        RAISE EXCEPTION 'Session entreprise requise pour utiliser l''assistant IA.';
    END IF;

    IF v_fourn NOT IN ('LOCAL_QWEN', 'GEMINI') THEN
        RAISE EXCEPTION 'Fournisseur IA inconnu : %.', v_fourn;
    END IF;

    SELECT l.* INTO v_lic
      FROM public.licence AS l
     WHERE l.entreprise_id = v_ent
       AND l.statut = 'ACTIVE'
       AND l.date_debut <= CURRENT_DATE
       AND (l.date_fin IS NULL OR l.date_fin > CURRENT_DATE)
     ORDER BY l.date_debut DESC, l.id DESC
     LIMIT 1
     FOR UPDATE;

    IF NOT FOUND THEN
        RAISE EXCEPTION 'Votre licence est absente ou expirée.';
    END IF;

    IF v_fourn = 'LOCAL_QWEN' AND NOT v_lic.ia_locale_autorisee THEN
        RAISE EXCEPTION 'L''IA locale n''est pas activée sur votre licence (%).', v_lic.type_licence;
    END IF;

    IF v_fourn = 'GEMINI' AND NOT v_lic.ia_en_ligne_autorisee THEN
        RAISE EXCEPTION 'L''IA en ligne (Gemini) n''est pas disponible sur le plan %. Passez à MAX ou PREMIUM.', v_lic.type_licence;
    END IF;

    SELECT count(*)::integer INTO v_utilises
      FROM public.ia_consommation_message AS m
     WHERE m.entreprise_id = v_ent
       AND m.mois_annee = v_mois
       AND NOT m.est_message_sup;

    IF v_lic.nb_messages_ia_max IS NOT NULL
       AND v_utilises >= v_lic.nb_messages_ia_max THEN
        IF v_lic.messages_payants_autorises AND v_lic.solde_messages_sup > 0 THEN
            v_sup := true;
            v_cout := v_lic.prix_message_sup;

            UPDATE public.licence AS l
               SET solde_messages_sup = l.solde_messages_sup - 1
             WHERE l.id = v_lic.id
            RETURNING l.solde_messages_sup INTO v_lic.solde_messages_sup;
        ELSIF v_lic.messages_payants_autorises THEN
            RAISE EXCEPTION 'Quota mensuel MAX atteint (%/%). Rechargez votre solde de messages supplémentaires ou passez au plan PREMIUM.',
                v_utilises, v_lic.nb_messages_ia_max;
        ELSE
            RAISE EXCEPTION 'Limite mensuelle du plan % atteinte (%/% messages). Passez à MAX ou PREMIUM pour continuer.',
                v_lic.type_licence, v_utilises, v_lic.nb_messages_ia_max;
        END IF;
    END IF;

    INSERT INTO public.ia_consommation_message
        (entreprise_id, utilisateur_id, mois_annee, fournisseur,
         est_message_sup, cout_unitaire, tokens_estimes)
    VALUES
        (v_ent, v_user, v_mois, v_fourn,
         v_sup, v_cout, GREATEST(COALESCE(p_tokens, 0), 0));

    IF v_lic.nb_messages_ia_max IS NULL THEN
        v_restants := NULL;
    ELSIF v_sup THEN
        v_restants := 0;
    ELSE
        v_restants := GREATEST(v_lic.nb_messages_ia_max - (v_utilises + 1), 0);
    END IF;

    RETURN QUERY
    SELECT true,
           v_sup,
           v_cout,
           v_restants,
           COALESCE(v_lic.solde_messages_sup, 0);
END
$$;

INSERT INTO public.schema_version (version, nom)
VALUES (23, 'Correction definitive ambiguite ia_consommer_message')
ON CONFLICT (version) DO UPDATE SET nom = EXCLUDED.nom;
