-- =====================================================================
-- Migration 024 : Licence réelle activée par clé
-- Les plans ne peuvent plus être changés directement depuis l'application.
-- =====================================================================

CREATE TABLE IF NOT EXISTS public.licence_cle_activation (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    code_hash character(64) NOT NULL UNIQUE,
    entreprise_cible_id bigint REFERENCES public.entreprise(id),
    entreprise_activee_id bigint REFERENCES public.entreprise(id),
    type_plan character varying(20) NOT NULL,
    duree_jours integer NOT NULL CHECK (duree_jours > 0),
    expiree_le date,
    activee_le timestamp with time zone,
    revoquee boolean NOT NULL DEFAULT false,
    cree_par_id bigint REFERENCES public.utilisateur(id),
    cree_le timestamp with time zone NOT NULL DEFAULT now(),
    CONSTRAINT licence_cle_plan_check CHECK (type_plan IN ('FREE','MAX','PREMIUM'))
);

GRANT SELECT ON TABLE public.licence_cle_activation TO pressing_app;

CREATE OR REPLACE FUNCTION public.licence_activer_cle(p_cle text)
RETURNS bigint
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path TO 'public', 'pg_temp'
AS $$
DECLARE
    v_ent bigint := app_entreprise();
    v_user bigint := app_utilisateur();
    v_hash text;
    v_cle public.licence_cle_activation%ROWTYPE;
    v_plan text;
    v_agences integer;
    v_users integer;
    v_msgs integer;
    v_ctx integer;
    v_en_ligne boolean;
    v_fiches boolean;
    v_emails boolean;
    v_payants boolean;
    v_prix numeric(10,2);
    v_fin date;
    v_id bigint;
BEGIN
    IF v_ent IS NULL OR v_user IS NULL THEN
        RAISE EXCEPTION 'Session entreprise requise pour activer une licence.';
    END IF;

    v_hash := encode(digest(upper(regexp_replace(btrim(COALESCE(p_cle,'')), '[^A-Z0-9]', '', 'g')), 'sha256'), 'hex');

    SELECT k.* INTO v_cle
      FROM public.licence_cle_activation k
     WHERE k.code_hash = v_hash
     FOR UPDATE;

    IF NOT FOUND THEN
        RAISE EXCEPTION 'Clé de licence invalide.';
    END IF;
    IF v_cle.revoquee THEN
        RAISE EXCEPTION 'Cette clé de licence a été révoquée.';
    END IF;
    IF v_cle.activee_le IS NOT NULL THEN
        RAISE EXCEPTION 'Cette clé de licence a déjà été activée.';
    END IF;
    IF v_cle.expiree_le IS NOT NULL AND v_cle.expiree_le < CURRENT_DATE THEN
        RAISE EXCEPTION 'Cette clé de licence a expiré.';
    END IF;
    IF v_cle.entreprise_cible_id IS NOT NULL AND v_cle.entreprise_cible_id <> v_ent THEN
        RAISE EXCEPTION 'Cette clé de licence appartient à une autre entreprise.';
    END IF;

    PERFORM exiger_permission('ENTREPRISE_PARAMETRER');

    v_plan := v_cle.type_plan;
    IF v_plan = 'FREE' THEN
        v_agences := 1; v_users := 3; v_msgs := 15; v_ctx := 25000;
        v_en_ligne := false; v_fiches := false; v_emails := false; v_payants := false; v_prix := 0;
    ELSIF v_plan = 'MAX' THEN
        v_agences := 3; v_users := 15; v_msgs := 200; v_ctx := 32000;
        v_en_ligne := true; v_fiches := true; v_emails := true; v_payants := true; v_prix := 25;
    ELSE
        v_agences := NULL; v_users := NULL; v_msgs := NULL; v_ctx := 40000;
        v_en_ligne := true; v_fiches := true; v_emails := true; v_payants := false; v_prix := 0;
    END IF;

    v_fin := CURRENT_DATE + GREATEST(v_cle.duree_jours, 1);

    UPDATE public.licence
       SET statut = 'REVOQUEE',
           date_fin = CASE WHEN date_debut < CURRENT_DATE THEN CURRENT_DATE ELSE date_debut + 1 END
     WHERE entreprise_id = v_ent AND statut = 'ACTIVE';

    INSERT INTO public.licence (
        entreprise_id, cle_licence, type_licence, statut, date_debut, date_fin,
        nb_agences_max, nb_utilisateurs_max, nb_messages_ia_max, contexte_ia_max,
        ia_locale_autorisee, ia_en_ligne_autorisee, ia_fiches_autorisees,
        ia_emails_programmes_autorises, messages_payants_autorises, prix_message_sup,
        solde_messages_sup, cree_par_id
    ) VALUES (
        v_ent, upper(regexp_replace(btrim(p_cle), '[^A-Z0-9]', '', 'g')), v_plan,
        'ACTIVE', CURRENT_DATE, v_fin,
        v_agences, v_users, v_msgs, v_ctx,
        true, v_en_ligne, v_fiches, v_emails,
        v_payants, v_prix, 0, v_user
    ) RETURNING id INTO v_id;

    UPDATE public.licence_cle_activation
       SET entreprise_activee_id = v_ent, activee_le = now()
     WHERE id = v_cle.id;

    RETURN v_id;
END $$;

CREATE OR REPLACE FUNCTION public.licence_creer_cle(
    p_plan text,
    p_duree_jours integer DEFAULT 365,
    p_entreprise_cible bigint DEFAULT NULL,
    p_expiree_le date DEFAULT NULL
)
RETURNS text
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path TO 'public', 'pg_temp'
AS $$
DECLARE
    v_admin boolean := EXISTS (
        SELECT 1 FROM public.utilisateur u
        WHERE u.id = app_utilisateur() AND u.est_admin_plateforme AND u.actif
    );
    v_plan text := upper(btrim(COALESCE(p_plan,'')));
    v_cle text;
    v_hash text;
BEGIN
    IF NOT v_admin THEN
        RAISE EXCEPTION 'Seul l''administrateur plateforme peut créer une clé de licence.' USING ERRCODE='42501';
    END IF;
    IF v_plan NOT IN ('FREE','MAX','PREMIUM') THEN
        RAISE EXCEPTION 'Plan invalide : %. Choisissez FREE, MAX ou PREMIUM.', v_plan;
    END IF;

    v_cle := 'KP-' || v_plan || '-' || upper(substr(replace(gen_random_uuid()::text,'-',''),1,12))
                  || '-' || upper(substr(replace(gen_random_uuid()::text,'-',''),13,12));
    v_hash := encode(digest(regexp_replace(v_cle, '[^A-Z0-9]', '', 'g'), 'sha256'), 'hex');

    INSERT INTO public.licence_cle_activation
        (code_hash, entreprise_cible_id, type_plan, duree_jours, expiree_le, cree_par_id)
    VALUES
        (v_hash, p_entreprise_cible, v_plan, GREATEST(p_duree_jours, 1), p_expiree_le, app_utilisateur());

    RETURN v_cle;
END $$;

-- Désactive l'ancien changement direct depuis les écrans entreprise.
CREATE OR REPLACE FUNCTION public.licence_changer_plan(
    p_type text,
    p_entreprise_id bigint DEFAULT NULL,
    p_duree_jours integer DEFAULT 365
)
RETURNS bigint
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path TO 'public', 'pg_temp'
AS $$
BEGIN
    RAISE EXCEPTION 'Le changement de plan nécessite une clé de licence valide. Utilisez licence_activer_cle().';
END $$;

GRANT EXECUTE ON FUNCTION public.licence_activer_cle(text) TO pressing_app;
GRANT EXECUTE ON FUNCTION public.licence_creer_cle(text,integer,bigint,date) TO pressing_app;

INSERT INTO public.schema_version (version, nom)
VALUES (24, 'Activation des licences par cle')
ON CONFLICT (version) DO UPDATE SET nom = EXCLUDED.nom;
