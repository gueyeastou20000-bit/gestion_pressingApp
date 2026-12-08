-- =====================================================================
-- Migration 005 : journal des sauvegardes, sauvegarde manuelle, alerte en cas d'échec
-- Auteur : Membre 2         Branche : feature/base-commune
-- Références CDC : §5.3, §7.10 (déclenchement manuel, historique, alertes), permission SAUVEGARDE_GERER
--
-- La sauvegarde elle-même est faite sur le serveur par database/sauvegarde/sauvegarder.ps1
-- (tâche planifiée). Cette migration permet à l'application de :
--   - consulter l'historique (sauvegardes_lister) ;
--   - demander une sauvegarde immédiate (sauvegarde_demander), exécutée par la tâche
--     qui vérifie les demandes toutes les 15 minutes ;
--   - être prévenue d'un échec (notification SAUVEGARDE_ECHEC au propriétaire).
-- La restauration, elle, ne se fait jamais depuis l'application (§7.10).
-- =====================================================================

CREATE TABLE public.sauvegarde_journal (
    id           bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    debut_le     timestamptz NOT NULL,
    fin_le       timestamptz NOT NULL DEFAULT now(),
    statut       varchar(10) NOT NULL CHECK (statut IN ('REUSSIE', 'ECHEC')),
    type         varchar(12) NOT NULL CHECK (type IN ('NOCTURNE', 'MANUELLE')),
    fichier      text,
    taille_octets bigint,
    copie_externe boolean NOT NULL DEFAULT false,
    message      text,
    serveur      varchar(100)
);
CREATE INDEX ix_sauvegarde_journal_date ON public.sauvegarde_journal (debut_le DESC);

CREATE TABLE public.sauvegarde_demande (
    id            bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    demandee_le   timestamptz NOT NULL DEFAULT now(),
    demandee_par  bigint NOT NULL REFERENCES utilisateur(id),
    traitee_le    timestamptz,
    journal_id    bigint REFERENCES sauvegarde_journal(id)
);
CREATE UNIQUE INDEX ux_sauvegarde_demande_en_attente ON public.sauvegarde_demande ((true)) WHERE traitee_le IS NULL;

-- Ces tables concernent tout le serveur : aucun accès direct pour l'application, seulement par les fonctions.
REVOKE ALL ON public.sauvegarde_journal, public.sauvegarde_demande FROM pressing_app;

-- Appelée par le script de sauvegarde (compte pressing_sauvegarde)
CREATE FUNCTION public.sauvegarde_enregistrer(p_debut timestamptz, p_statut text, p_type text, p_fichier text,
        p_taille bigint, p_copie_externe boolean, p_message text, p_serveur text)
    RETURNS bigint
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
DECLARE v_id bigint; e record;
BEGIN
    INSERT INTO sauvegarde_journal (debut_le, statut, type, fichier, taille_octets, copie_externe, message, serveur)
    VALUES (p_debut, p_statut, p_type, p_fichier, p_taille, p_copie_externe, left(p_message, 2000), left(p_serveur, 100))
    RETURNING id INTO v_id;

    UPDATE sauvegarde_demande SET traitee_le = now(), journal_id = v_id WHERE traitee_le IS NULL AND p_type = 'MANUELLE';

    IF p_statut = 'ECHEC' THEN
        FOR e IN SELECT id FROM entreprise WHERE actif LOOP
            PERFORM notifier(e.id, NULL, 'SAUVEGARDE_ECHEC', 'IMPORTANT', 'Échec de la sauvegarde',
                'La sauvegarde du ' || to_char(p_debut, 'DD/MM/YYYY à HH24:MI') || ' a échoué : '
                    || COALESCE(left(p_message, 300), 'erreur inconnue') || '. Prévenez l''administrateur du serveur.',
                NULL, 'PROPRIETAIRE', NULL, NULL, 'SAUVEGARDE:' || v_id);
        END LOOP;
    END IF;
    RETURN v_id;
END $$;

CREATE FUNCTION public.sauvegarde_demande_en_attente() RETURNS boolean
    LANGUAGE sql STABLE SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$ SELECT EXISTS (SELECT 1 FROM sauvegarde_demande WHERE traitee_le IS NULL) $$;

-- Appelées par l'application (permission SAUVEGARDE_GERER)
CREATE FUNCTION public.sauvegarde_demander() RETURNS void
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
BEGIN
    PERFORM exiger_permission('SAUVEGARDE_GERER', NULL);
    INSERT INTO sauvegarde_demande (demandee_par) VALUES (app_utilisateur()) ON CONFLICT DO NOTHING;
END $$;

CREATE FUNCTION public.sauvegardes_lister(p_limite integer DEFAULT 30) RETURNS TABLE(
        id bigint, debut_le timestamptz, fin_le timestamptz, statut varchar, type varchar, fichier text,
        taille_octets bigint, copie_externe boolean, message text)
    LANGUAGE plpgsql STABLE SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
BEGIN
    PERFORM exiger_permission('SAUVEGARDE_GERER', NULL);
    RETURN QUERY
        SELECT j.id, j.debut_le, j.fin_le, j.statut, j.type, j.fichier, j.taille_octets, j.copie_externe, j.message
          FROM sauvegarde_journal j ORDER BY j.debut_le DESC LIMIT GREATEST(LEAST(COALESCE(p_limite, 30), 365), 1);
END $$;

REVOKE ALL ON FUNCTION public.sauvegarde_enregistrer(timestamptz, text, text, text, bigint, boolean, text, text),
    public.sauvegarde_demande_en_attente(), public.sauvegarde_demander(), public.sauvegardes_lister(integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.sauvegarde_enregistrer(timestamptz, text, text, text, bigint, boolean, text, text),
    public.sauvegarde_demande_en_attente() TO pressing_sauvegarde;
GRANT EXECUTE ON FUNCTION public.sauvegarde_demander(), public.sauvegardes_lister(integer) TO pressing_app;

INSERT INTO schema_version (version, nom) VALUES (5, 'Journal des sauvegardes');
