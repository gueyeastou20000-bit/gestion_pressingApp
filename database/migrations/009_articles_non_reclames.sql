-- =====================================================================
-- Migration 009 : articles non réclamés
-- Auteur : Membre 3         Branche : feature/clients-commandes
-- Références : e-mail DERNIER_AVERTISSEMENT déjà prévu (RG-74, generer_derniers_avertissements),
--              EF-56 (retards). Le CDC ne détaille pas la suite : règle proposée ci-dessous, à valider.
--
-- Déroulé, pour une commande prête (TERMINEE) que le client ne vient pas chercher :
--   1. « À avertir » : 15 jours après la date de retrait prévue (paramètre delai_dernier_avertissement_jours).
--      Avec e-mail et consentement, l'avertissement part tout seul ; sinon un employé appelle le client
--      et enregistre l'avertissement (téléphone, SMS, courrier, en personne).
--   2. « En délai » : le client a encore 30 jours pour venir (paramètre non_reclame.delai_decision_jours).
--      S'il vient, la commande est remise normalement.
--   3. « À décider » : le gérant choisit vente, don ou destruction, avec un motif.
--      La commande passe au statut final ABANDONNEE ; la décision est tracée.
-- =====================================================================

INSERT INTO permission (code, module, libelle) VALUES
    ('ARTICLE_NON_RECLAME_DECIDER', 'Commandes', 'Décider du sort des articles non réclamés (vente, don, destruction)')
ON CONFLICT (code) DO NOTHING;
INSERT INTO role_permission (role_id, permission_id)
SELECT r.id, p.id FROM role r, permission p
 WHERE r.code IN ('PROPRIETAIRE', 'GERANT') AND r.entreprise_id IS NULL AND r.est_systeme
   AND p.code = 'ARTICLE_NON_RECLAME_DECIDER'
ON CONFLICT DO NOTHING;

CREATE TABLE public.commande_non_reclamee (
    commande_id        bigint PRIMARY KEY REFERENCES commande(id),
    entreprise_id      bigint NOT NULL REFERENCES entreprise(id),
    agence_id          bigint NOT NULL REFERENCES agence(id),
    avertie_le         timestamptz NOT NULL DEFAULT now(),
    mode_avertissement varchar(12) NOT NULL CHECK (mode_avertissement IN ('EMAIL', 'TELEPHONE', 'SMS', 'COURRIER', 'EN_PERSONNE')),
    avertie_par_id     bigint REFERENCES utilisateur(id),
    observations       text,
    decision           varchar(12) CHECK (decision IN ('VENTE', 'DON', 'DESTRUCTION')),
    decision_le        timestamptz,
    decision_par_id    bigint REFERENCES utilisateur(id),
    decision_motif     text,
    montant_vente      numeric(14,2) CHECK (montant_vente IS NULL OR montant_vente >= 0),
    devise_code        varchar(3),
    beneficiaire       text,
    CHECK (decision IS NULL OR (decision_le IS NOT NULL AND decision_motif IS NOT NULL)),
    CHECK (decision IS DISTINCT FROM 'VENTE' OR montant_vente IS NOT NULL),
    CHECK (decision IS DISTINCT FROM 'DON' OR beneficiaire IS NOT NULL)
);
CREATE INDEX ix_non_reclamee_agence ON public.commande_non_reclamee (entreprise_id, agence_id) WHERE decision IS NULL;

ALTER TABLE public.commande_non_reclamee ENABLE ROW LEVEL SECURITY;
CREATE POLICY cloisonnement ON public.commande_non_reclamee
    USING (entreprise_id = app_entreprise()) WITH CHECK (entreprise_id = app_entreprise());
CREATE TRIGGER trg_audit_commande_non_reclamee AFTER INSERT OR DELETE OR UPDATE ON public.commande_non_reclamee
    FOR EACH ROW EXECUTE FUNCTION audit_trace();
GRANT SELECT, INSERT, UPDATE ON public.commande_non_reclamee TO pressing_app;
REVOKE DELETE ON public.commande_non_reclamee FROM pressing_app;
GRANT SELECT, INSERT ON public.commande_non_reclamee TO pressing_service;

-- L'e-mail « dernier avertissement » envoyé avec succès vaut avertissement
CREATE FUNCTION public.email_avertissement_envoye() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
BEGIN
    INSERT INTO commande_non_reclamee (commande_id, entreprise_id, agence_id, avertie_le, mode_avertissement, observations)
    SELECT c.id, c.entreprise_id, c.agence_id, COALESCE(NEW.envoye_le, now()), 'EMAIL', 'E-mail envoyé à ' || NEW.destinataire_email
      FROM commande c WHERE c.id = NEW.commande_id
    ON CONFLICT (commande_id) DO NOTHING;
    RETURN NULL;
END $$;
CREATE TRIGGER trg_email_avertissement_envoye AFTER UPDATE OF statut ON email_sortant
    FOR EACH ROW WHEN (NEW.type_email = 'DERNIER_AVERTISSEMENT' AND NEW.statut = 'ENVOYE' AND OLD.statut IS DISTINCT FROM 'ENVOYE')
    EXECUTE FUNCTION email_avertissement_envoye();

-- ---------------------------------------------------------------------
-- Repérage : commandes prêtes non retirées, à avertir, en délai ou à décider
-- ---------------------------------------------------------------------
CREATE FUNCTION public.non_reclames_lister(p_etape text DEFAULT NULL)
    RETURNS TABLE(commande_id bigint, numero varchar, agence_code varchar, client_id bigint, client text, telephone varchar,
                  email_possible boolean, date_retrait_prevue timestamptz, jours_depuis_retrait integer,
                  montant_total numeric, solde_restant numeric, devise_code varchar, etape text,
                  avertie_le timestamptz, mode_avertissement varchar, decision_possible_le date)
    LANGUAGE plpgsql STABLE
    AS $$
BEGIN
    PERFORM exiger_permission('COMMANDE_CONSULTER', app_agence());
    RETURN QUERY
    SELECT * FROM (
        SELECT k.id, k.numero, a.code, cl.id, trim(concat_ws(' ', cl.prenom, cl.nom)), cl.telephone,
               (cl.email IS NOT NULL AND cl.consentement_email),
               COALESCE(k.date_retrait_prevue, k.date_depot),
               (current_date - (COALESCE(k.date_retrait_prevue, k.date_depot))::date)::integer,
               k.montant_total, s.solde_restant, k.devise_code,
               CASE WHEN n.commande_id IS NULL THEN 'A_AVERTIR'
                    WHEN n.avertie_le + make_interval(days => parametre_entier(k.entreprise_id, k.agence_id,
                         'non_reclame.delai_decision_jours', 30)) > now() THEN 'EN_DELAI'
                    ELSE 'A_DECIDER' END AS etape_calculee,
               n.avertie_le, n.mode_avertissement,
               (n.avertie_le + make_interval(days => parametre_entier(k.entreprise_id, k.agence_id,
                    'non_reclame.delai_decision_jours', 30)))::date
          FROM commande k
          JOIN agence a ON a.id = k.agence_id
          JOIN client cl ON cl.id = k.client_id
          JOIN v_commande_solde s ON s.commande_id = k.id
          LEFT JOIN commande_non_reclamee n ON n.commande_id = k.id
         WHERE k.statut = 'TERMINEE'
           AND (app_agence() IS NULL OR k.agence_id = app_agence())
           AND COALESCE(k.date_retrait_prevue, k.date_depot) + make_interval(days => parametre_entier(k.entreprise_id, k.agence_id,
                   'delai_dernier_avertissement_jours', 15)) <= now()
    ) x
    WHERE p_etape IS NULL OR x.etape_calculee = upper(p_etape)
    ORDER BY x.etape_calculee DESC, 9 DESC;
END $$;

-- ---------------------------------------------------------------------
-- Avertissement enregistré par un employé (téléphone, SMS…) ou e-mail envoyé à la demande
-- ---------------------------------------------------------------------
CREATE FUNCTION public.non_reclame_avertir(p_commande bigint, p_mode text, p_observations text DEFAULT NULL) RETURNS void
    LANGUAGE plpgsql
    AS $$
DECLARE c commande%ROWTYPE; cl client%ROWTYPE; a agence%ROWTYPE; n commande_non_reclamee%ROWTYPE; v_mail bigint;
        v_mode text := upper(btrim(COALESCE(p_mode, '')));
BEGIN
    SELECT * INTO c FROM commande WHERE id = p_commande FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Commande introuvable.'; END IF;
    PERFORM exiger_permission('COMMANDE_MODIFIER', c.agence_id);
    IF c.statut <> 'TERMINEE' THEN RAISE EXCEPTION 'Seule une commande prête et non retirée peut faire l''objet d''un avertissement.'; END IF;
    IF COALESCE(c.date_retrait_prevue, c.date_depot) > now() THEN
        RAISE EXCEPTION 'La date de retrait prévue n''est pas encore passée.';
    END IF;
    IF v_mode NOT IN ('EMAIL', 'TELEPHONE', 'SMS', 'COURRIER', 'EN_PERSONNE') THEN
        RAISE EXCEPTION 'Mode d''avertissement invalide (e-mail, téléphone, SMS, courrier, en personne).';
    END IF;
    SELECT * INTO n FROM commande_non_reclamee WHERE commande_id = c.id;
    IF FOUND THEN
        RAISE EXCEPTION 'Le client a déjà été averti le % (%).', to_char(n.avertie_le, 'DD/MM/YYYY'), lower(n.mode_avertissement);
    END IF;
    IF v_mode <> 'EMAIL' AND (p_observations IS NULL OR btrim(p_observations) = '') THEN
        RAISE EXCEPTION 'Précisez ce qui a été dit au client (ex. « joint au 699…, passera samedi »).';
    END IF;

    IF v_mode = 'EMAIL' THEN
        SELECT * INTO cl FROM client WHERE id = c.client_id;
        SELECT * INTO a FROM agence WHERE id = c.agence_id;
        v_mail := email_mettre_en_file(c.entreprise_id, c.agence_id, 'DERNIER_AVERTISSEMENT', cl.email,
            trim(concat_ws(' ', cl.prenom, cl.nom)), c.id, cl.id, NULL,
            jsonb_build_object('numero', c.numero, 'agence', a.nom, 'agence_telephone', a.telephone,
                               'jours', parametre_entier(c.entreprise_id, c.agence_id, 'non_reclame.delai_decision_jours', 30)));
        IF v_mail IS NULL THEN
            RAISE EXCEPTION 'Pas d''e-mail possible (adresse absente, pas de consentement, ou avertissement déjà en file) : appelez le client.';
        END IF;
    END IF;

    INSERT INTO commande_non_reclamee (commande_id, entreprise_id, agence_id, mode_avertissement, avertie_par_id, observations)
    VALUES (c.id, c.entreprise_id, c.agence_id, v_mode, app_utilisateur(), NULLIF(btrim(p_observations), ''));
END $$;

-- ---------------------------------------------------------------------
-- Décision du gérant : vente, don ou destruction. La commande devient ABANDONNEE (statut final).
-- ---------------------------------------------------------------------
CREATE FUNCTION public.non_reclame_decider(p_commande bigint, p_decision text, p_motif text,
        p_montant_vente numeric DEFAULT NULL, p_beneficiaire text DEFAULT NULL)
    RETURNS void
    LANGUAGE plpgsql
    AS $$
DECLARE c commande%ROWTYPE; n commande_non_reclamee%ROWTYPE; v_dec text := upper(btrim(COALESCE(p_decision, '')));
        v_possible timestamptz;
BEGIN
    SELECT * INTO c FROM commande WHERE id = p_commande FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Commande introuvable.'; END IF;
    PERFORM exiger_permission('ARTICLE_NON_RECLAME_DECIDER', c.agence_id);
    IF c.statut <> 'TERMINEE' THEN RAISE EXCEPTION 'Cette commande n''est plus en attente de retrait (%).', lower(c.statut); END IF;
    SELECT * INTO n FROM commande_non_reclamee WHERE commande_id = c.id FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Le client doit d''abord recevoir un dernier avertissement.'; END IF;
    v_possible := n.avertie_le + make_interval(days => parametre_entier(c.entreprise_id, c.agence_id, 'non_reclame.delai_decision_jours', 30));
    IF v_possible > now() THEN
        RAISE EXCEPTION 'Le client a jusqu''au % pour venir chercher ses articles.', to_char(v_possible, 'DD/MM/YYYY');
    END IF;
    IF v_dec NOT IN ('VENTE', 'DON', 'DESTRUCTION') THEN RAISE EXCEPTION 'Décision invalide (vente, don ou destruction).'; END IF;
    IF p_motif IS NULL OR btrim(p_motif) = '' THEN RAISE EXCEPTION 'Le motif de la décision est obligatoire.'; END IF;
    IF v_dec = 'VENTE' AND (p_montant_vente IS NULL OR p_montant_vente < 0) THEN RAISE EXCEPTION 'Indiquez le montant de la vente.'; END IF;
    IF v_dec = 'DON' AND (p_beneficiaire IS NULL OR btrim(p_beneficiaire) = '') THEN RAISE EXCEPTION 'Indiquez le bénéficiaire du don.'; END IF;

    UPDATE commande_non_reclamee
       SET decision = v_dec, decision_le = now(), decision_par_id = app_utilisateur(), decision_motif = btrim(p_motif),
           montant_vente = CASE WHEN v_dec = 'VENTE' THEN arrondir_devise(p_montant_vente, c.devise_code) END,
           devise_code = c.devise_code,
           beneficiaire = CASE WHEN v_dec = 'DON' THEN btrim(p_beneficiaire) END
     WHERE commande_id = c.id;

    PERFORM set_config('app.commentaire_statut', 'Article non réclamé : ' || lower(v_dec) || ' — ' || btrim(p_motif), true);
    UPDATE commande SET statut = 'ABANDONNEE' WHERE id = c.id;
END $$;

-- Registre des décisions (contrôle, inventaire des ventes et des dons)
CREATE FUNCTION public.non_reclames_decisions(p_debut timestamptz, p_fin timestamptz)
    RETURNS TABLE(commande_id bigint, numero varchar, agence_code varchar, client text, decision varchar, decision_le timestamptz,
                  decide_par text, motif text, montant_vente numeric, devise_code varchar, beneficiaire text, solde_impaye numeric)
    LANGUAGE plpgsql STABLE
    AS $$
BEGIN
    PERFORM exiger_permission('COMMANDE_CONSULTER', app_agence());
    RETURN QUERY
        SELECT k.id, k.numero, a.code, trim(concat_ws(' ', cl.prenom, cl.nom)), n.decision, n.decision_le,
               trim(concat_ws(' ', u.prenom, u.nom)), n.decision_motif, n.montant_vente, n.devise_code, n.beneficiaire, s.solde_restant
          FROM commande_non_reclamee n
          JOIN commande k ON k.id = n.commande_id
          JOIN agence a ON a.id = k.agence_id
          JOIN client cl ON cl.id = k.client_id
          JOIN v_commande_solde s ON s.commande_id = k.id
          LEFT JOIN utilisateur u ON u.id = n.decision_par_id
         WHERE n.decision IS NOT NULL AND n.decision_le >= p_debut AND n.decision_le < p_fin
           AND (app_agence() IS NULL OR k.agence_id = app_agence())
         ORDER BY n.decision_le DESC;
END $$;

-- ---------------------------------------------------------------------
-- Alerte quotidienne dans l'application : à avertir (réceptionnistes), à décider (gérant)
-- ---------------------------------------------------------------------
ALTER TABLE notification DROP CONSTRAINT notification_type_notification_check;
ALTER TABLE notification ADD CONSTRAINT notification_type_notification_check CHECK (type_notification IN (
    'COMMANDE_PRETE', 'COMMANDE_EN_RETARD', 'PAIEMENT_INCOMPLET',
    'LIVRAISON_AFFECTEE', 'LIVRAISON_EN_COURS', 'LIVRAISON_CONFIRMEE', 'LIVRAISON_ECHEC',
    'CAISSE_NON_FERMEE', 'EMAIL_ECHEC', 'LICENCE_EXPIRATION', 'SAUVEGARDE_ECHEC', 'NON_RECLAME', 'SYSTEME'));

ALTER FUNCTION public.generer_notifications(bigint) RENAME TO generer_notifications_base;

CREATE FUNCTION public.generer_notifications(p_entreprise_id bigint DEFAULT NULL::bigint) RETURNS integer
    LANGUAGE plpgsql
    AS $$
DECLARE v_ent bigint := COALESCE(p_entreprise_id, app_entreprise()); v_nb integer; r record;
BEGIN
    v_nb := generer_notifications_base(p_entreprise_id);
    FOR r IN
        SELECT k.entreprise_id, k.agence_id,
               count(*) FILTER (WHERE n.commande_id IS NULL) AS a_avertir,
               count(*) FILTER (WHERE n.commande_id IS NOT NULL AND n.avertie_le + make_interval(days =>
                   parametre_entier(k.entreprise_id, k.agence_id, 'non_reclame.delai_decision_jours', 30)) <= now()) AS a_decider
          FROM commande k
          LEFT JOIN commande_non_reclamee n ON n.commande_id = k.id
         WHERE k.statut = 'TERMINEE' AND (v_ent IS NULL OR k.entreprise_id = v_ent)
           AND COALESCE(k.date_retrait_prevue, k.date_depot) + make_interval(days => parametre_entier(k.entreprise_id, k.agence_id,
                   'delai_dernier_avertissement_jours', 15)) <= now()
         GROUP BY k.entreprise_id, k.agence_id
    LOOP
        IF r.a_avertir > 0 AND notifier(r.entreprise_id, r.agence_id, 'NON_RECLAME', 'ATTENTION', 'Articles non réclamés',
               r.a_avertir || ' commande(s) prête(s) depuis longtemps : prévenez les clients (écran « Articles non réclamés »).',
               NULL, 'RECEPTIONNISTE', NULL, NULL, 'NONRECL_AV:' || r.agence_id || ':' || current_date) IS NOT NULL THEN
            v_nb := v_nb + 1;
        END IF;
        IF r.a_decider > 0 AND notifier(r.entreprise_id, r.agence_id, 'NON_RECLAME', 'IMPORTANT', 'Décision à prendre',
               r.a_decider || ' commande(s) non réclamée(s) après le dernier avertissement : vente, don ou destruction à décider.',
               NULL, 'GERANT', NULL, NULL, 'NONRECL_DEC:' || r.agence_id || ':' || current_date) IS NOT NULL THEN
            v_nb := v_nb + 1;
        END IF;
    END LOOP;
    RETURN v_nb;
END $$;

INSERT INTO schema_version (version, nom) VALUES (9, 'Articles non réclamés');
