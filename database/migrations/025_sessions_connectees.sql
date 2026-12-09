-- Migration 025 : présence des comptes actuellement connectés.
-- Les sessions actives sont déterminées par un battement reçu dans les 75 dernières secondes.
-- Les écritures et lectures passent par des fonctions contrôlées; aucune donnée métier n'est modifiée.

CREATE TABLE IF NOT EXISTS public.session_application (
    session_id uuid PRIMARY KEY,
    entreprise_id bigint NOT NULL REFERENCES public.entreprise(id) ON DELETE CASCADE,
    utilisateur_id bigint NOT NULL REFERENCES public.utilisateur(id) ON DELETE RESTRICT,
    agence_id bigint REFERENCES public.agence(id) ON DELETE SET NULL,
    nom_poste text NOT NULL,
    demarree_le timestamptz NOT NULL DEFAULT clock_timestamp(),
    battement_le timestamptz NOT NULL DEFAULT clock_timestamp(),
    deconnectee_le timestamptz
);

CREATE INDEX IF NOT EXISTS ix_session_application_entreprise_battement
    ON public.session_application (entreprise_id, battement_le DESC)
    WHERE deconnectee_le IS NULL;

ALTER TABLE public.session_application ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.session_application FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS session_application_cloisonnement ON public.session_application;
CREATE POLICY session_application_cloisonnement ON public.session_application
    USING (entreprise_id = public.app_entreprise())
    WITH CHECK (entreprise_id = public.app_entreprise());
REVOKE ALL ON public.session_application FROM PUBLIC, pressing_app;

CREATE OR REPLACE FUNCTION public.session_app_demarrer(p_session_id uuid, p_nom_poste text)
RETURNS void
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path TO 'public', 'pg_temp'
AS $$
DECLARE
    v_entreprise bigint := public.app_entreprise();
    v_utilisateur bigint := public.app_utilisateur();
    v_agence bigint := public.app_agence();
BEGIN
    IF v_entreprise IS NULL OR v_utilisateur IS NULL OR p_session_id IS NULL THEN
        RAISE EXCEPTION 'Une session applicative d''entreprise est nécessaire.';
    END IF;
    IF NOT EXISTS (
        SELECT 1 FROM public.utilisateur u
         WHERE u.id = v_utilisateur AND u.entreprise_id = v_entreprise AND u.actif
    ) THEN
        RAISE EXCEPTION 'Le compte est introuvable ou désactivé.';
    END IF;
    IF v_agence IS NOT NULL AND NOT EXISTS (
        SELECT 1 FROM public.agence a
         WHERE a.id = v_agence AND a.entreprise_id = v_entreprise AND a.actif
    ) THEN
        RAISE EXCEPTION 'L''agence de travail est introuvable ou inactive.';
    END IF;

    DELETE FROM public.session_application s
     WHERE s.entreprise_id = v_entreprise
       AND (s.deconnectee_le < clock_timestamp() - interval '30 days'
            OR s.battement_le < clock_timestamp() - interval '30 days');

    INSERT INTO public.session_application (
        session_id, entreprise_id, utilisateur_id, agence_id, nom_poste, demarree_le, battement_le, deconnectee_le
    ) VALUES (
        p_session_id, v_entreprise, v_utilisateur, v_agence,
        left(COALESCE(NULLIF(btrim(p_nom_poste), ''), 'Poste inconnu'), 255),
        clock_timestamp(), clock_timestamp(), NULL
    );
END $$;

CREATE OR REPLACE FUNCTION public.session_app_battement(p_session_id uuid)
RETURNS void
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path TO 'public', 'pg_temp'
AS $$
DECLARE
    v_entreprise bigint := public.app_entreprise();
    v_utilisateur bigint := public.app_utilisateur();
BEGIN
    IF v_entreprise IS NULL OR v_utilisateur IS NULL THEN RETURN; END IF;
    UPDATE public.session_application s
       SET battement_le = clock_timestamp(), agence_id = public.app_agence()
     WHERE s.session_id = p_session_id
       AND s.entreprise_id = v_entreprise
       AND s.utilisateur_id = v_utilisateur
       AND s.deconnectee_le IS NULL
       AND EXISTS (SELECT 1 FROM public.utilisateur u WHERE u.id = v_utilisateur AND u.actif);
END $$;

CREATE OR REPLACE FUNCTION public.session_app_terminer(p_session_id uuid)
RETURNS void
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path TO 'public', 'pg_temp'
AS $$
BEGIN
    IF public.app_entreprise() IS NULL OR public.app_utilisateur() IS NULL THEN RETURN; END IF;
    UPDATE public.session_application s
       SET deconnectee_le = clock_timestamp(), battement_le = clock_timestamp()
     WHERE s.session_id = p_session_id
       AND s.entreprise_id = public.app_entreprise()
       AND s.utilisateur_id = public.app_utilisateur()
       AND s.deconnectee_le IS NULL;
END $$;

CREATE OR REPLACE FUNCTION public.sessions_lister_actives(p_agence bigint DEFAULT NULL)
RETURNS TABLE (
    session_id uuid,
    utilisateur_id bigint,
    identifiant text,
    nom_complet text,
    agence_id bigint,
    agence_libelle text,
    nom_poste text,
    demarree_le timestamptz,
    battement_le timestamptz
)
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path TO 'public', 'pg_temp'
AS $$
DECLARE
    v_entreprise bigint := public.app_entreprise();
BEGIN
    IF v_entreprise IS NULL OR public.app_utilisateur() IS NULL THEN
        RAISE EXCEPTION 'Une session d''entreprise est nécessaire pour consulter les comptes connectés.';
    END IF;
    PERFORM public.exiger_permission('UTILISATEUR_GERER', p_agence);

    RETURN QUERY
    SELECT s.session_id,
           s.utilisateur_id,
           u.nom_utilisateur::text,
           btrim(concat_ws(' ', NULLIF(u.prenom, ''), u.nom))::text,
           s.agence_id,
           CASE WHEN a.id IS NULL THEN 'Toutes les agences' ELSE concat_ws(' — ', a.code, a.nom)::text END,
           s.nom_poste,
           s.demarree_le,
           s.battement_le
      FROM public.session_application s
      JOIN public.utilisateur u ON u.id = s.utilisateur_id
      LEFT JOIN public.agence a ON a.id = s.agence_id
     WHERE s.entreprise_id = v_entreprise
       AND s.deconnectee_le IS NULL
       AND s.battement_le >= clock_timestamp() - interval '75 seconds'
       AND (p_agence IS NULL OR s.agence_id = p_agence)
     ORDER BY s.battement_le DESC, u.nom_utilisateur;
END $$;

REVOKE ALL ON FUNCTION public.session_app_demarrer(uuid, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION public.session_app_battement(uuid) FROM PUBLIC;
REVOKE ALL ON FUNCTION public.session_app_terminer(uuid) FROM PUBLIC;
REVOKE ALL ON FUNCTION public.sessions_lister_actives(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.session_app_demarrer(uuid, text) TO pressing_app;
GRANT EXECUTE ON FUNCTION public.session_app_battement(uuid) TO pressing_app;
GRANT EXECUTE ON FUNCTION public.session_app_terminer(uuid) TO pressing_app;
GRANT EXECUTE ON FUNCTION public.sessions_lister_actives(bigint) TO pressing_app;

INSERT INTO public.schema_version (version, nom)
VALUES (25, 'Présence des comptes actuellement connectés')
ON CONFLICT (version) DO NOTHING;
