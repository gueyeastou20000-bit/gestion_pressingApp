-- Migration 024 : émission et activation sécurisées de clés d’abonnement.
-- Les clés en clair ne sont rendues qu’à l’émission; seule leur empreinte SHA-256 est stockée.
-- L’application lit ensuite les droits depuis licence_statut_courant(); la base reste l’autorité.

CREATE TABLE IF NOT EXISTS public.licence_cle_activation (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    empreinte_cle bytea NOT NULL UNIQUE,
    type_licence varchar(20) NOT NULL CHECK (type_licence IN ('FREE', 'MAX', 'PREMIUM')),
    duree_jours integer,
    expire_le timestamptz,
    statut varchar(12) NOT NULL DEFAULT 'DISPONIBLE'
        CHECK (statut IN ('DISPONIBLE', 'UTILISEE', 'REVOQUEE')),
    cree_par_id bigint REFERENCES public.utilisateur(id),
    cree_le timestamptz NOT NULL DEFAULT now(),
    active_par_entreprise_id bigint REFERENCES public.entreprise(id),
    active_par_utilisateur_id bigint REFERENCES public.utilisateur(id),
    active_le timestamptz,
    licence_id bigint REFERENCES public.licence(id),
    CONSTRAINT licence_cle_duree_check CHECK (
        (type_licence = 'FREE' AND duree_jours IS NULL)
        OR (type_licence IN ('MAX', 'PREMIUM') AND duree_jours IS NOT NULL AND duree_jours BETWEEN 30 AND 3650)
    ),
    CONSTRAINT licence_cle_activation_etat_check CHECK (
        (statut = 'DISPONIBLE' AND active_par_entreprise_id IS NULL AND active_le IS NULL AND licence_id IS NULL)
        OR (statut = 'UTILISEE' AND active_par_entreprise_id IS NOT NULL AND active_le IS NOT NULL AND licence_id IS NOT NULL)
        OR statut = 'REVOQUEE'
    )
);

CREATE INDEX IF NOT EXISTS ix_licence_cle_activation_disponible
    ON public.licence_cle_activation (expire_le) WHERE statut = 'DISPONIBLE';

ALTER TABLE public.licence_cle_activation ENABLE ROW LEVEL SECURITY;
REVOKE ALL ON public.licence_cle_activation FROM PUBLIC, pressing_app;
REVOKE ALL ON SEQUENCE public.licence_cle_activation_id_seq FROM PUBLIC, pressing_app;

-- Émission réservée à un administrateur plateforme connecté.
-- 32 octets aléatoires donnent une clé opaque de 256 bits, non dérivable du plan.
-- Pour FREE, la durée est sans échéance; p_expire_le peut limiter la validité de vente.
CREATE OR REPLACE FUNCTION public.plateforme_generer_cle_licence(
    p_type text,
    p_duree_jours integer DEFAULT 365,
    p_expire_le timestamptz DEFAULT NULL
) RETURNS text
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path TO 'public', 'pg_temp'
AS $$
DECLARE
    v_plan text := upper(btrim(COALESCE(p_type, '')));
    v_duree integer;
    v_hex text;
    v_cle text;
    v_hash bytea;
BEGIN
    PERFORM plateforme_verifier();

    IF v_plan NOT IN ('FREE', 'MAX', 'PREMIUM') THEN
        RAISE EXCEPTION 'Plan invalide. Choisissez FREE, MAX ou PREMIUM.';
    END IF;
    IF p_expire_le IS NOT NULL AND p_expire_le <= now() THEN
        RAISE EXCEPTION 'La date limite d''activation doit être dans le futur.';
    END IF;

    IF v_plan = 'FREE' THEN
        v_duree := NULL;
    ELSE
        IF p_duree_jours IS NULL OR p_duree_jours NOT BETWEEN 30 AND 3650 THEN
            RAISE EXCEPTION 'La durée MAX/PREMIUM doit être comprise entre 30 et 3650 jours.';
        END IF;
        v_duree := p_duree_jours;
    END IF;

    v_hex := upper(encode(public.gen_random_bytes(32), 'hex'));
    v_cle := 'PM-' || substring(v_hex, 1, 8) || '-' || substring(v_hex, 9, 8) || '-' ||
             substring(v_hex, 17, 8) || '-' || substring(v_hex, 25, 8) || '-' ||
             substring(v_hex, 33, 8) || '-' || substring(v_hex, 41, 8) || '-' ||
             substring(v_hex, 49, 8) || '-' || substring(v_hex, 57, 8);
    v_hash := public.digest(convert_to(regexp_replace(v_cle, '[^A-Z0-9]', '', 'g'), 'UTF8'), 'sha256');

    INSERT INTO public.licence_cle_activation (empreinte_cle, type_licence, duree_jours, expire_le, cree_par_id)
    VALUES (v_hash, v_plan, v_duree, p_expire_le, app_utilisateur());

    RETURN v_cle;
END $$;

-- L'activation est atomique : verrouillage de la clé, consommation unique, attribution
-- des droits et création de la licence d'entreprise dans la même transaction.
CREATE OR REPLACE FUNCTION public.licence_activer_cle(p_cle text) RETURNS bigint
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path TO 'public', 'pg_temp'
AS $$
DECLARE
    v_entreprise bigint := app_entreprise();
    v_utilisateur bigint := app_utilisateur();
    v_code text := regexp_replace(upper(btrim(COALESCE(p_cle, ''))), '[^A-Z0-9]', '', 'g');
    v_activation public.licence_cle_activation%ROWTYPE;
    v_nb_agences integer;
    v_nb_utilisateurs integer;
    v_nb_messages integer;
    v_contexte integer;
    v_ia_ligne boolean;
    v_fiches boolean;
    v_emails boolean;
    v_payants boolean;
    v_prix numeric(10,2);
    v_solde integer := 0;
    v_fin date;
    v_licence_id bigint;
BEGIN
    IF v_entreprise IS NULL OR v_utilisateur IS NULL THEN
        RAISE EXCEPTION 'Une session utilisateur rattachée à une entreprise est nécessaire pour activer une clé.';
    END IF;
    IF length(v_code) <> 66 OR left(v_code, 2) <> 'PM' OR substring(v_code FROM 3) !~ '^[0-9A-F]{64}$' THEN
        RAISE EXCEPTION 'Format de clé invalide.';
    END IF;

    SELECT * INTO v_activation
      FROM public.licence_cle_activation
     WHERE empreinte_cle = public.digest(convert_to(v_code, 'UTF8'), 'sha256')
     FOR UPDATE;
    IF NOT FOUND OR v_activation.statut <> 'DISPONIBLE' THEN
        RAISE EXCEPTION 'Clé inconnue, déjà utilisée ou révoquée.';
    END IF;
    IF v_activation.expire_le IS NOT NULL AND v_activation.expire_le <= now() THEN
        RAISE EXCEPTION 'Cette clé a dépassé sa date limite d''activation.';
    END IF;

    SELECT COALESCE(l.solde_messages_sup, 0) INTO v_solde
      FROM public.licence l
     WHERE l.entreprise_id = v_entreprise AND l.statut = 'ACTIVE'
     ORDER BY l.date_debut DESC, l.id DESC
     LIMIT 1;

    IF v_activation.type_licence = 'FREE' THEN
        v_nb_agences := 1; v_nb_utilisateurs := 3; v_nb_messages := 15; v_contexte := 25000;
        v_ia_ligne := false; v_fiches := false; v_emails := false; v_payants := false; v_prix := 0; v_fin := NULL;
    ELSIF v_activation.type_licence = 'MAX' THEN
        v_nb_agences := 3; v_nb_utilisateurs := 15; v_nb_messages := 200; v_contexte := 32000;
        v_ia_ligne := true; v_fiches := true; v_emails := true; v_payants := true; v_prix := 25;
        v_fin := CURRENT_DATE + v_activation.duree_jours;
    ELSE
        v_nb_agences := NULL; v_nb_utilisateurs := NULL; v_nb_messages := NULL; v_contexte := 40000;
        v_ia_ligne := true; v_fiches := true; v_emails := true; v_payants := false; v_prix := 0;
        v_fin := CURRENT_DATE + v_activation.duree_jours;
    END IF;

    UPDATE public.licence
       SET statut = 'REVOQUEE',
           date_fin = CASE WHEN date_debut < CURRENT_DATE THEN CURRENT_DATE ELSE date_debut + 1 END
     WHERE entreprise_id = v_entreprise AND statut = 'ACTIVE';

    INSERT INTO public.licence (
        entreprise_id, cle_licence, type_licence, statut, date_debut, date_fin,
        nb_agences_max, nb_utilisateurs_max, nb_messages_ia_max, contexte_ia_max,
        ia_locale_autorisee, ia_en_ligne_autorisee, ia_fiches_autorisees,
        ia_emails_programmes_autorises, messages_payants_autorises,
        prix_message_sup, solde_messages_sup, cree_par_id
    ) VALUES (
        v_entreprise, 'ACT-' || upper(replace(gen_random_uuid()::text, '-', '')),
        v_activation.type_licence, 'ACTIVE', CURRENT_DATE, v_fin,
        v_nb_agences, v_nb_utilisateurs, v_nb_messages, v_contexte,
        true, v_ia_ligne, v_fiches, v_emails, v_payants,
        v_prix, CASE WHEN v_activation.type_licence = 'MAX' THEN COALESCE(v_solde, 0) ELSE 0 END,
        v_utilisateur
    ) RETURNING id INTO v_licence_id;

    UPDATE public.licence_cle_activation
       SET statut = 'UTILISEE', active_par_entreprise_id = v_entreprise,
           active_par_utilisateur_id = v_utilisateur, active_le = now(), licence_id = v_licence_id
     WHERE id = v_activation.id;

    RETURN v_licence_id;
END $$;

-- Retire aux comptes applicatifs toute écriture directe de droits ou d'abonnements.
-- Les mutations passent désormais par les fonctions SECURITY DEFINER contrôlées.
REVOKE INSERT, UPDATE, DELETE ON public.licence FROM pressing_app;
REVOKE INSERT, UPDATE, DELETE ON public.v_licence_entreprise FROM pressing_app;
REVOKE ALL ON FUNCTION public.licence_changer_plan(text, bigint, integer) FROM PUBLIC, pressing_app;

REVOKE ALL ON FUNCTION public.plateforme_generer_cle_licence(text, integer, timestamptz) FROM PUBLIC;
REVOKE ALL ON FUNCTION public.licence_activer_cle(text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.plateforme_generer_cle_licence(text, integer, timestamptz) TO pressing_app;
GRANT EXECUTE ON FUNCTION public.licence_activer_cle(text) TO pressing_app;

INSERT INTO public.schema_version (version, nom)
VALUES (24, 'Clés d’abonnement à usage unique, activation côté serveur et droits contrôlés');
