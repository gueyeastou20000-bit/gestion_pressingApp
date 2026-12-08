-- =====================================================================
-- Migration 021 : Assistant IA (local Qwen 3.5 2B & en ligne Gemini),
--                 RAG, stockage compressé des conversations, e-mails
--                 programmés et licences d'abonnement (FREE / MAX / PREMIUM).
-- Pas de BEGIN / COMMIT : le script d'installation exécute le fichier
-- dans une seule transaction.
-- =====================================================================

-- ---------------------------------------------------------------------
-- 1. Évolution de la table licence : plans FREE, MAX, PREMIUM
-- ---------------------------------------------------------------------
ALTER TABLE public.licence DROP CONSTRAINT IF EXISTS licence_type_licence_check;
ALTER TABLE public.licence ADD CONSTRAINT licence_type_licence_check CHECK (
    (type_licence)::text = ANY (ARRAY[
        'FREE'::character varying,
        'MAX'::character varying,
        'PREMIUM'::character varying,
        'ESSAI'::character varying,
        'STANDARD'::character varying
    ]::text[])
);

ALTER TABLE public.licence
    ADD COLUMN IF NOT EXISTS nb_messages_ia_max integer,
    ADD COLUMN IF NOT EXISTS contexte_ia_max integer NOT NULL DEFAULT 40000,
    ADD COLUMN IF NOT EXISTS ia_locale_autorisee boolean NOT NULL DEFAULT true,
    ADD COLUMN IF NOT EXISTS ia_en_ligne_autorisee boolean NOT NULL DEFAULT true,
    ADD COLUMN IF NOT EXISTS ia_fiches_autorisees boolean NOT NULL DEFAULT true,
    ADD COLUMN IF NOT EXISTS ia_emails_programmes_autorises boolean NOT NULL DEFAULT true,
    ADD COLUMN IF NOT EXISTS messages_payants_autorises boolean NOT NULL DEFAULT false,
    ADD COLUMN IF NOT EXISTS prix_message_sup numeric(10,2) NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS solde_messages_sup integer NOT NULL DEFAULT 0;

ALTER TABLE public.licence DROP CONSTRAINT IF EXISTS licence_nb_messages_ia_max_check;
ALTER TABLE public.licence ADD CONSTRAINT licence_nb_messages_ia_max_check
    CHECK (nb_messages_ia_max IS NULL OR nb_messages_ia_max >= 0);

ALTER TABLE public.licence DROP CONSTRAINT IF EXISTS licence_contexte_ia_max_check;
ALTER TABLE public.licence ADD CONSTRAINT licence_contexte_ia_max_check
    CHECK (contexte_ia_max BETWEEN 4096 AND 40000);

ALTER TABLE public.licence DROP CONSTRAINT IF EXISTS licence_solde_messages_sup_check;
ALTER TABLE public.licence ADD CONSTRAINT licence_solde_messages_sup_check
    CHECK (solde_messages_sup >= 0);

ALTER TABLE public.licence DROP CONSTRAINT IF EXISTS licence_prix_message_sup_check;
ALTER TABLE public.licence ADD CONSTRAINT licence_prix_message_sup_check
    CHECK (prix_message_sup >= 0);

-- Vérifier la limite d'employés aussi lors de la réactivation d'un compte.
CREATE OR REPLACE FUNCTION public.licence_verifier_reactivation_utilisateur() RETURNS trigger
LANGUAGE plpgsql
AS $$
DECLARE
    v_max integer;
    v_nb  bigint;
BEGIN
    IF NEW.entreprise_id IS NULL THEN RETURN NEW; END IF;
    IF NEW.actif = true AND COALESCE(OLD.actif, false) = false THEN
        SELECT nb_utilisateurs_max INTO v_max FROM v_licence_entreprise WHERE entreprise_id = NEW.entreprise_id;
        SELECT count(*) INTO v_nb FROM utilisateur WHERE entreprise_id = NEW.entreprise_id AND actif AND id <> NEW.id;
        IF v_max IS NOT NULL AND v_nb >= v_max THEN
            RAISE EXCEPTION 'Limite de la licence atteinte (% employés maximum). Passez à MAX ou PREMIUM pour ajouter plus d''employés.', v_max;
        END IF;
    END IF;
    RETURN NEW;
END $$;

DROP TRIGGER IF EXISTS trg_utilisateur_licence_reactivation ON public.utilisateur;
CREATE TRIGGER trg_utilisateur_licence_reactivation
BEFORE UPDATE OF actif ON public.utilisateur
FOR EACH ROW EXECUTE FUNCTION public.licence_verifier_reactivation_utilisateur();

-- ---------------------------------------------------------------------
-- 2. Configuration IA par entreprise (Gemini chiffré + Ollama local)
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS public.ia_configuration (
    entreprise_id bigint PRIMARY KEY REFERENCES public.entreprise(id) ON DELETE CASCADE,
    mode_fournisseur character varying(20) NOT NULL DEFAULT 'AUTO',
    ollama_url character varying(255) NOT NULL DEFAULT 'http://localhost:11434',
    modele_local character varying(120) NOT NULL DEFAULT 'qwen3.5:2b-q4_K_M',
    modele_gemini character varying(120) NOT NULL DEFAULT 'gemini-3.5-flash-lite',
    cle_gemini_chiffree text,
    thinking_actif boolean NOT NULL DEFAULT false,
    limite_contexte integer NOT NULL DEFAULT 25000,
    temperature numeric(3,2) NOT NULL DEFAULT 0.25,
    modifie_par_id bigint REFERENCES public.utilisateur(id),
    modifie_le timestamp with time zone NOT NULL DEFAULT now(),
    CONSTRAINT ia_configuration_mode_check CHECK ((mode_fournisseur)::text = ANY (ARRAY['AUTO', 'LOCAL', 'GEMINI']::text[])),
    CONSTRAINT ia_configuration_ctx_check CHECK (limite_contexte BETWEEN 25000 AND 40000),
    CONSTRAINT ia_configuration_temp_check CHECK (temperature BETWEEN 0.00 AND 1.00)
);

ALTER TABLE public.ia_configuration ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS cloisonnement ON public.ia_configuration;
CREATE POLICY cloisonnement ON public.ia_configuration
    USING (entreprise_id = public.app_entreprise())
    WITH CHECK (entreprise_id = public.app_entreprise());
GRANT SELECT, INSERT, UPDATE ON TABLE public.ia_configuration TO pressing_app;

-- ---------------------------------------------------------------------
-- 3. Suivi de consommation IA & recharges de messages (plan MAX)
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS public.ia_consommation_message (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    entreprise_id bigint NOT NULL REFERENCES public.entreprise(id) ON DELETE CASCADE,
    utilisateur_id bigint NOT NULL REFERENCES public.utilisateur(id),
    mois_annee character(7) NOT NULL,
    fournisseur character varying(20) NOT NULL,
    est_message_sup boolean NOT NULL DEFAULT false,
    cout_unitaire numeric(10,2) NOT NULL DEFAULT 0,
    tokens_estimes integer NOT NULL DEFAULT 0,
    cree_le timestamp with time zone NOT NULL DEFAULT now(),
    CONSTRAINT ia_conso_fournisseur_check CHECK ((fournisseur)::text = ANY (ARRAY['LOCAL_QWEN', 'GEMINI']::text[]))
);

CREATE INDEX IF NOT EXISTS ix_ia_conso_entreprise_mois
    ON public.ia_consommation_message (entreprise_id, mois_annee, est_message_sup);

ALTER TABLE public.ia_consommation_message ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS cloisonnement ON public.ia_consommation_message;
CREATE POLICY cloisonnement ON public.ia_consommation_message
    USING (entreprise_id = public.app_entreprise())
    WITH CHECK (entreprise_id = public.app_entreprise());
GRANT SELECT, INSERT ON TABLE public.ia_consommation_message TO pressing_app;
GRANT SELECT, USAGE ON SEQUENCE public.ia_consommation_message_id_seq TO pressing_app;

CREATE TABLE IF NOT EXISTS public.ia_credit_compte (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    entreprise_id bigint NOT NULL REFERENCES public.entreprise(id) ON DELETE CASCADE,
    quantite_messages integer NOT NULL CHECK (quantite_messages > 0),
    montant_paye numeric(14,2) NOT NULL DEFAULT 0 CHECK (montant_paye >= 0),
    devise_code character varying(10) NOT NULL DEFAULT 'XAF',
    reference character varying(120),
    cree_par_id bigint REFERENCES public.utilisateur(id),
    cree_le timestamp with time zone NOT NULL DEFAULT now()
);

ALTER TABLE public.ia_credit_compte ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS cloisonnement ON public.ia_credit_compte;
CREATE POLICY cloisonnement ON public.ia_credit_compte
    USING (entreprise_id = public.app_entreprise())
    WITH CHECK (entreprise_id = public.app_entreprise());
GRANT SELECT, INSERT ON TABLE public.ia_credit_compte TO pressing_app;
GRANT SELECT, USAGE ON SEQUENCE public.ia_credit_compte_id_seq TO pressing_app;

-- ---------------------------------------------------------------------
-- 4. Stockage compressé des conversations IA (JSON GZip + résumé compact)
-- ---------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS public.ia_conversation_archive (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    entreprise_id bigint NOT NULL REFERENCES public.entreprise(id) ON DELETE CASCADE,
    utilisateur_id bigint NOT NULL REFERENCES public.utilisateur(id) ON DELETE CASCADE,
    cle_fil character varying(80) NOT NULL DEFAULT 'principal',
    resume_compact text,
    contenu_compresse bytea NOT NULL,
    nb_messages integer NOT NULL DEFAULT 0,
    tokens_estimes integer NOT NULL DEFAULT 0,
    modifie_le timestamp with time zone NOT NULL DEFAULT now(),
    CONSTRAINT uq_ia_conv_utilisateur UNIQUE (entreprise_id, utilisateur_id, cle_fil)
);

ALTER TABLE public.ia_conversation_archive ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS cloisonnement ON public.ia_conversation_archive;
CREATE POLICY cloisonnement ON public.ia_conversation_archive
    USING (entreprise_id = public.app_entreprise())
    WITH CHECK (entreprise_id = public.app_entreprise());
GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE public.ia_conversation_archive TO pressing_app;
GRANT SELECT, USAGE ON SEQUENCE public.ia_conversation_archive_id_seq TO pressing_app;

-- ---------------------------------------------------------------------
-- 5. Fonctions de gestion de licence et consommation IA
-- ---------------------------------------------------------------------
CREATE OR REPLACE FUNCTION public.licence_statut_courant()
RETURNS TABLE (
    licence_id bigint,
    entreprise_id bigint,
    type_licence text,
    etat text,
    date_debut date,
    date_fin date,
    nb_agences_max integer,
    nb_agences_actives bigint,
    nb_utilisateurs_max integer,
    nb_utilisateurs_actifs bigint,
    nb_messages_ia_max integer,
    messages_utilises_mois bigint,
    solde_messages_sup integer,
    contexte_ia_max integer,
    ia_locale_autorisee boolean,
    ia_en_ligne_autorisee boolean,
    ia_fiches_autorisees boolean,
    ia_emails_programmes_autorises boolean,
    messages_payants_autorises boolean,
    prix_message_sup numeric
)
LANGUAGE plpgsql
STABLE
SECURITY DEFINER
SET search_path TO 'public', 'pg_temp'
AS $$
DECLARE
    v_ent bigint := app_entreprise();
    v_mois text := to_char(now(), 'YYYY-MM');
BEGIN
    IF v_ent IS NULL THEN
        RETURN;
    END IF;

    RETURN QUERY
    SELECT
        l.id,
        e.id,
        COALESCE(l.type_licence, 'FREE')::text,
        CASE
            WHEN l.id IS NULL THEN 'AUCUNE'
            WHEN l.statut <> 'ACTIVE' THEN l.statut::text
            WHEN l.date_fin IS NOT NULL AND l.date_fin <= CURRENT_DATE THEN 'EXPIREE'
            ELSE 'VALIDE'
        END,
        l.date_debut,
        l.date_fin,
        l.nb_agences_max,
        (SELECT count(*) FROM agence a WHERE a.entreprise_id = e.id AND a.actif),
        l.nb_utilisateurs_max,
        (SELECT count(*) FROM utilisateur u WHERE u.entreprise_id = e.id AND u.actif),
        l.nb_messages_ia_max,
        (SELECT count(*) FROM ia_consommation_message m
          WHERE m.entreprise_id = e.id AND m.mois_annee = v_mois AND NOT m.est_message_sup),
        COALESCE(l.solde_messages_sup, 0),
        COALESCE(l.contexte_ia_max, 40000),
        COALESCE(l.ia_locale_autorisee, true),
        COALESCE(l.ia_en_ligne_autorisee, true),
        COALESCE(l.ia_fiches_autorisees, true),
        COALESCE(l.ia_emails_programmes_autorises, true),
        COALESCE(l.messages_payants_autorises, false),
        COALESCE(l.prix_message_sup, 0)
    FROM entreprise e
    LEFT JOIN LATERAL (
        SELECT l2.*
          FROM licence l2
         WHERE l2.entreprise_id = e.id
           AND l2.statut <> 'REVOQUEE'
           AND l2.date_debut <= CURRENT_DATE
         ORDER BY l2.date_debut DESC, l2.id DESC
         LIMIT 1
    ) l ON true
    WHERE e.id = v_ent;
END $$;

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
DECLARE
    v_plan text := upper(btrim(COALESCE(p_type, '')));
    v_ent bigint := COALESCE(p_entreprise_id, app_entreprise());
    v_est_admin boolean := EXISTS (
        SELECT 1 FROM utilisateur WHERE id = app_utilisateur() AND est_admin_plateforme AND actif
    );
    v_solde_existant integer := 0;
    v_nb_agences integer;
    v_nb_users integer;
    v_nb_msgs integer;
    v_ctx integer;
    v_en_ligne boolean;
    v_fiches boolean;
    v_emails boolean;
    v_payants boolean;
    v_prix numeric(10,2);
    v_fin date;
    v_id bigint;
BEGIN
    IF v_ent IS NULL THEN
        RAISE EXCEPTION 'Entreprise introuvable.';
    END IF;
    IF NOT v_est_admin THEN
        IF p_entreprise_id IS NOT NULL AND p_entreprise_id <> app_entreprise() THEN
            RAISE EXCEPTION 'Vous ne pouvez modifier que la licence de votre propre entreprise.' USING ERRCODE = '42501';
        END IF;
        PERFORM exiger_permission('ENTREPRISE_PARAMETRER');
    END IF;

    IF v_plan NOT IN ('FREE', 'MAX', 'PREMIUM') THEN
        RAISE EXCEPTION 'Plan invalide : %. Choisissez FREE, MAX ou PREMIUM.', v_plan;
    END IF;

    IF v_plan = 'FREE' THEN
        v_nb_agences := 1;
        v_nb_users   := 3;
        v_nb_msgs    := 15;
        v_ctx        := 25000;
        v_en_ligne   := false;
        v_fiches     := false;
        v_emails     := false;
        v_payants    := false;
        v_prix       := 0;
        v_fin        := NULL;
    ELSIF v_plan = 'MAX' THEN
        v_nb_agences := 3;
        v_nb_users   := 15;
        v_nb_msgs    := 200;
        v_ctx        := 32000;
        v_en_ligne   := true;
        v_fiches     := true;
        v_emails     := true;
        v_payants    := true;
        v_prix       := 25;
        v_fin        := CURRENT_DATE + GREATEST(COALESCE(p_duree_jours, 365), 30);
    ELSE -- PREMIUM : tout est possible
        v_nb_agences := NULL;
        v_nb_users   := NULL;
        v_nb_msgs    := NULL;
        v_ctx        := 40000;
        v_en_ligne   := true;
        v_fiches     := true;
        v_emails     := true;
        v_payants    := false;
        v_prix       := 0;
        v_fin        := CURRENT_DATE + GREATEST(COALESCE(p_duree_jours, 365), 30);
    END IF;

    SELECT COALESCE(l.solde_messages_sup, 0) INTO v_solde_existant
      FROM licence l
     WHERE l.entreprise_id = v_ent AND l.statut = 'ACTIVE'
     ORDER BY l.date_debut DESC, l.id DESC
     LIMIT 1;

    UPDATE licence
       SET statut = 'REVOQUEE',
           date_fin = CASE WHEN date_debut < CURRENT_DATE THEN CURRENT_DATE ELSE date_debut + 1 END
     WHERE entreprise_id = v_ent AND statut = 'ACTIVE';

    INSERT INTO licence (
        entreprise_id, cle_licence, type_licence, statut, date_debut, date_fin,
        nb_agences_max, nb_utilisateurs_max, nb_messages_ia_max, contexte_ia_max,
        ia_locale_autorisee, ia_en_ligne_autorisee, ia_fiches_autorisees, ia_emails_programmes_autorises,
        messages_payants_autorises, prix_message_sup, solde_messages_sup, cree_par_id
    ) VALUES (
        v_ent,
        v_plan || '-' || upper(left(replace(gen_random_uuid()::text, '-', ''), 12)),
        v_plan, 'ACTIVE', CURRENT_DATE, v_fin,
        v_nb_agences, v_nb_users, v_nb_msgs, v_ctx,
        true, v_en_ligne, v_fiches, v_emails,
        v_payants, v_prix, COALESCE(v_solde_existant, 0), app_utilisateur()
    )
    RETURNING id INTO v_id;

    RETURN v_id;
END $$;

CREATE OR REPLACE FUNCTION public.licence_crediter_messages(
    p_quantite integer,
    p_montant numeric DEFAULT 0,
    p_reference text DEFAULT NULL
)
RETURNS integer
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path TO 'public', 'pg_temp'
AS $$
DECLARE
    v_ent bigint := app_entreprise();
    v_lic licence%ROWTYPE;
    v_devise text;
    v_nouveau_solde integer;
BEGIN
    PERFORM exiger_permission('ENTREPRISE_PARAMETRER');
    IF p_quantite IS NULL OR p_quantite <= 0 THEN
        RAISE EXCEPTION 'La quantité de messages à créditer doit être supérieure à 0.';
    END IF;

    SELECT * INTO v_lic
      FROM licence
     WHERE entreprise_id = v_ent AND statut = 'ACTIVE' AND date_debut <= CURRENT_DATE
     ORDER BY date_debut DESC, id DESC
     LIMIT 1
     FOR UPDATE;

    IF NOT FOUND THEN
        RAISE EXCEPTION 'Aucune licence active trouvée.';
    END IF;
    IF NOT v_lic.messages_payants_autorises THEN
        RAISE EXCEPTION 'La recharge de messages payants au compte est réservée au plan MAX.';
    END IF;

    SELECT devise_code INTO v_devise FROM entreprise WHERE id = v_ent;

    UPDATE licence
       SET solde_messages_sup = solde_messages_sup + p_quantite
     WHERE id = v_lic.id
    RETURNING solde_messages_sup INTO v_nouveau_solde;

    INSERT INTO ia_credit_compte (entreprise_id, quantite_messages, montant_paye, devise_code, reference, cree_par_id)
    VALUES (
        v_ent, p_quantite,
        CASE WHEN COALESCE(p_montant, 0) > 0 THEN p_montant ELSE p_quantite * v_lic.prix_message_sup END,
        COALESCE(v_devise, 'XAF'),
        NULLIF(btrim(p_reference), ''),
        app_utilisateur()
    );

    RETURN v_nouveau_solde;
END $$;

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
    v_lic licence%ROWTYPE;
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
      FROM licence l
     WHERE l.entreprise_id = v_ent AND l.statut = 'ACTIVE' AND l.date_debut <= CURRENT_DATE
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
      FROM ia_consommation_message m
     WHERE m.entreprise_id = v_ent AND m.mois_annee = v_mois AND NOT m.est_message_sup;

    IF v_lic.nb_messages_ia_max IS NOT NULL AND v_utilises >= v_lic.nb_messages_ia_max THEN
        IF v_lic.messages_payants_autorises AND v_lic.solde_messages_sup > 0 THEN
            v_sup := true;
            v_cout := v_lic.prix_message_sup;
            UPDATE licence l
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

    INSERT INTO ia_consommation_message (entreprise_id, utilisateur_id, mois_annee, fournisseur, est_message_sup, cout_unitaire, tokens_estimes)
    VALUES (v_ent, v_user, v_mois, v_fourn, v_sup, v_cout, GREATEST(COALESCE(p_tokens, 0), 0));

    IF v_lic.nb_messages_ia_max IS NULL THEN
        v_restants := NULL;
    ELSIF v_sup THEN
        v_restants := 0;
    ELSE
        v_restants := GREATEST(v_lic.nb_messages_ia_max - (v_utilises + 1), 0);
    END IF;

    RETURN QUERY SELECT true, v_sup, v_cout, v_restants, COALESCE(v_lic.solde_messages_sup, 0);
END $$;

-- ---------------------------------------------------------------------
-- 6. Configuration IA & Conversations compressées
-- ---------------------------------------------------------------------
CREATE OR REPLACE FUNCTION public.ia_config_enregistrer(
    p_mode text,
    p_ollama_url text,
    p_modele_local text,
    p_modele_gemini text,
    p_cle_gemini_chiffree text DEFAULT NULL,
    p_thinking_actif boolean DEFAULT false,
    p_limite_contexte integer DEFAULT 25000,
    p_temperature numeric DEFAULT 0.25
)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_ent bigint := app_entreprise();
    v_ctx integer := LEAST(GREATEST(COALESCE(p_limite_contexte, 25000), 25000), 40000);
    v_mode text := upper(btrim(COALESCE(p_mode, 'AUTO')));
BEGIN
    PERFORM exiger_permission('ENTREPRISE_PARAMETRER');
    IF v_mode NOT IN ('AUTO', 'LOCAL', 'GEMINI') THEN
        RAISE EXCEPTION 'Mode fournisseur IA invalide : %.', v_mode;
    END IF;

    INSERT INTO ia_configuration (
        entreprise_id, mode_fournisseur, ollama_url, modele_local, modele_gemini,
        cle_gemini_chiffree, thinking_actif, limite_contexte, temperature, modifie_par_id, modifie_le
    ) VALUES (
        v_ent, v_mode, COALESCE(NULLIF(btrim(p_ollama_url), ''), 'http://localhost:11434'),
        COALESCE(NULLIF(btrim(p_modele_local), ''), 'qwen3.5:2b-q4_K_M'),
        COALESCE(NULLIF(btrim(p_modele_gemini), ''), 'gemini-3.5-flash-lite'),
        p_cle_gemini_chiffree, COALESCE(p_thinking_actif, false), v_ctx,
        LEAST(GREATEST(COALESCE(p_temperature, 0.25), 0.00), 1.00),
        app_utilisateur(), now()
    )
    ON CONFLICT (entreprise_id) DO UPDATE SET
        mode_fournisseur = EXCLUDED.mode_fournisseur,
        ollama_url = EXCLUDED.ollama_url,
        modele_local = EXCLUDED.modele_local,
        modele_gemini = EXCLUDED.modele_gemini,
        cle_gemini_chiffree = COALESCE(EXCLUDED.cle_gemini_chiffree, ia_configuration.cle_gemini_chiffree),
        thinking_actif = EXCLUDED.thinking_actif,
        limite_contexte = EXCLUDED.limite_contexte,
        temperature = EXCLUDED.temperature,
        modifie_par_id = app_utilisateur(),
        modifie_le = now();
END $$;

CREATE OR REPLACE FUNCTION public.ia_conversation_sauvegarder(
    p_cle_fil text,
    p_resume_compact text,
    p_contenu_compresse bytea,
    p_nb_messages integer,
    p_tokens_estimes integer
)
RETURNS void
LANGUAGE plpgsql
AS $$
BEGIN
    INSERT INTO ia_conversation_archive (
        entreprise_id, utilisateur_id, cle_fil, resume_compact, contenu_compresse,
        nb_messages, tokens_estimes, modifie_le
    ) VALUES (
        app_entreprise(), app_utilisateur(), COALESCE(NULLIF(btrim(p_cle_fil), ''), 'principal'),
        p_resume_compact, p_contenu_compresse, COALESCE(p_nb_messages, 0), COALESCE(p_tokens_estimes, 0), now()
    )
    ON CONFLICT (entreprise_id, utilisateur_id, cle_fil) DO UPDATE SET
        resume_compact = EXCLUDED.resume_compact,
        contenu_compresse = EXCLUDED.contenu_compresse,
        nb_messages = EXCLUDED.nb_messages,
        tokens_estimes = EXCLUDED.tokens_estimes,
        modifie_le = now();
END $$;

-- ---------------------------------------------------------------------
-- 7. E-mails programmés (assistant IA & planification)
-- ---------------------------------------------------------------------
ALTER TABLE public.email_sortant DROP CONSTRAINT IF EXISTS email_sortant_type_email_check;
ALTER TABLE public.email_sortant ADD CONSTRAINT email_sortant_type_email_check CHECK (
    type_email = ANY (ARRAY[
        'COMMANDE_PRETE', 'DERNIER_AVERTISSEMENT', 'LIVRAISON_QR_CLIENT',
        'LIVRAISON_AFFECTATION_LIVREUR', 'LIVRAISON_CONFIRME', 'RECOMPENSE_FIDELITE',
        'COMMANDE_ENREGISTREE', 'DEMANDE_PAIEMENT', 'PAIEMENT_RECU', 'REMBOURSEMENT',
        'RAPPORT_COMMANDE', 'MESSAGE_PROMOTION', 'MESSAGE_ASSISTANT', 'RELANCE_PROGRAMMEE'
    ])
);

CREATE OR REPLACE FUNCTION public.email_programmer(
    p_client bigint,
    p_date_envoi timestamp with time zone,
    p_objet text,
    p_message text,
    p_type text DEFAULT 'MESSAGE_ASSISTANT',
    p_commande bigint DEFAULT NULL
)
RETURNS bigint
LANGUAGE plpgsql
AS $$
DECLARE
    cl client%ROWTYPE;
    a agence%ROWTYPE;
    v_type text := upper(btrim(COALESCE(p_type, 'MESSAGE_ASSISTANT')));
    v_data jsonb;
    v_mail bigint;
    v_quand timestamptz := GREATEST(COALESCE(p_date_envoi, now()), now());
BEGIN
    PERFORM exiger_permission('EMAIL_PARAMETRER', app_agence());
    IF v_type NOT IN ('MESSAGE_ASSISTANT', 'RELANCE_PROGRAMMEE', 'MESSAGE_PROMOTION') THEN
        RAISE EXCEPTION 'Type d''e-mail programmé non autorisé : %.', v_type;
    END IF;

    SELECT * INTO cl FROM client WHERE id = p_client AND actif;
    IF NOT FOUND THEN RAISE EXCEPTION 'Client introuvable ou inactif.'; END IF;
    IF cl.email IS NULL OR btrim(cl.email) = '' THEN
        RAISE EXCEPTION 'Ce client n''a pas d''adresse e-mail enregistrée.';
    END IF;
    IF v_type = 'MESSAGE_PROMOTION' AND cl.consentement_email IS NOT TRUE THEN
        RAISE EXCEPTION 'Ce client n''a pas consenti aux e-mails promotionnels.';
    END IF;
    IF NULLIF(btrim(p_objet), '') IS NULL OR NULLIF(btrim(p_message), '') IS NULL THEN
        RAISE EXCEPTION 'L''objet et le message sont obligatoires.';
    END IF;

    SELECT * INTO a FROM agence WHERE id = COALESCE(app_agence(), cl.agence_creation_id);
    v_data := jsonb_build_object(
        'agence', a.nom,
        'agence_adresse', a.adresse,
        'agence_telephone', a.telephone,
        'agence_email', a.email,
        'objet', btrim(p_objet),
        'message', btrim(p_message),
        'programme_pour', to_char(v_quand AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"Z"')
    );

    INSERT INTO email_sortant (
        entreprise_id, agence_id, type_email, destinataire_email, destinataire_nom,
        commande_id, client_id, donnees, statut, prochaine_tentative
    ) VALUES (
        cl.entreprise_id,
        COALESCE(app_agence(), cl.agence_creation_id),
        v_type,
        btrim(cl.email),
        trim(concat_ws(' ', cl.prenom, cl.nom)),
        p_commande,
        cl.id,
        v_data,
        'EN_ATTENTE',
        v_quand
    )
    RETURNING id INTO v_mail;

    RETURN v_mail;
END $$;

CREATE OR REPLACE FUNCTION public.email_annuler_programme(p_id bigint)
RETURNS void
LANGUAGE plpgsql
AS $$
BEGIN
    PERFORM exiger_permission('EMAIL_PARAMETRER', app_agence());
    UPDATE email_sortant
       SET statut = 'ANNULE',
           derniere_erreur = 'Annulé avant envoi programmé'
     WHERE id = p_id AND entreprise_id = app_entreprise() AND statut = 'EN_ATTENTE';
    IF NOT FOUND THEN
        RAISE EXCEPTION 'E-mail en attente introuvable ou déjà traité.';
    END IF;
END $$;

GRANT EXECUTE ON FUNCTION
    public.licence_statut_courant(),
    public.licence_changer_plan(text, bigint, integer),
    public.licence_crediter_messages(integer, numeric, text),
    public.ia_consommer_message(text, integer),
    public.ia_config_enregistrer(text, text, text, text, text, boolean, integer, numeric),
    public.ia_conversation_sauvegarder(text, text, bytea, integer, integer),
    public.email_programmer(bigint, timestamp with time zone, text, text, text, bigint),
    public.email_annuler_programme(bigint)
    TO pressing_app;

INSERT INTO public.schema_version (version, nom)
VALUES (21, 'Assistant IA local/en ligne, RAG, messages compresses et licences Free/Max/Premium');
