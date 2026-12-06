-- Les événements de création de commande et de livraison confirmée ont un message dédié.
ALTER TABLE public.email_sortant DROP CONSTRAINT IF EXISTS email_sortant_type_email_check;
ALTER TABLE public.email_sortant ADD CONSTRAINT email_sortant_type_email_check CHECK (
    type_email = ANY (ARRAY[
        'COMMANDE_PRETE', 'DERNIER_AVERTISSEMENT', 'LIVRAISON_QR_CLIENT',
        'LIVRAISON_AFFECTATION_LIVREUR', 'LIVRAISON_CONFIRME', 'RECOMPENSE_FIDELITE',
        'COMMANDE_ENREGISTREE', 'DEMANDE_PAIEMENT', 'PAIEMENT_RECU', 'REMBOURSEMENT'
    ])
);

CREATE OR REPLACE FUNCTION public.commande_creer(
    p_client bigint, p_lignes jsonb, p_date_retrait timestamptz DEFAULT NULL,
    p_mode_remise text DEFAULT 'AGENCE', p_observations text DEFAULT NULL
) RETURNS bigint
LANGUAGE plpgsql
AS $$
DECLARE
    v_agence bigint := app_agence(); v_id bigint; v_devise varchar;
    v_delai integer; v_retrait timestamptz; v_ent bigint;
    r_cmd commande%ROWTYPE; r_cl client%ROWTYPE; r_ag agence%ROWTYPE;
    v_reste numeric;
BEGIN
    IF v_agence IS NULL THEN RAISE EXCEPTION 'Choisissez d''abord votre agence de travail.'; END IF;
    PERFORM exiger_permission('COMMANDE_CREER', v_agence);
    IF NOT EXISTS (SELECT 1 FROM client WHERE id = p_client AND actif) THEN RAISE EXCEPTION 'Client introuvable ou désactivé.'; END IF;
    IF upper(COALESCE(p_mode_remise, 'AGENCE')) NOT IN ('AGENCE', 'LIVRAISON') THEN RAISE EXCEPTION 'Mode de remise invalide.'; END IF;
    SELECT a.entreprise_id, COALESCE(a.devise_code, e.devise_code) INTO v_ent, v_devise
      FROM agence a JOIN entreprise e ON e.id = a.entreprise_id WHERE a.id = v_agence AND a.actif;
    IF NOT FOUND THEN RAISE EXCEPTION 'Agence introuvable ou désactivée.'; END IF;
    SELECT max(p.delai_jours) INTO v_delai
      FROM jsonb_array_elements(COALESCE(p_lignes, '[]'::jsonb)) l
      JOIN prestation p ON p.id = (l->>'prestation_id')::bigint;
    v_retrait := COALESCE(p_date_retrait,
        date_trunc('day', now()) + make_interval(days => COALESCE(v_delai,
            parametre_entier(v_ent, v_agence, 'commande.delai_retrait_jours', 3))) + interval '17 hours');
    IF v_retrait < now() THEN RAISE EXCEPTION 'La date de retrait ne peut pas être dans le passé.'; END IF;

    INSERT INTO commande (entreprise_id, agence_id, numero, client_id, devise_code, date_retrait_prevue, mode_remise,
                          observations, cree_par_id)
    VALUES (v_ent, v_agence, generer_numero_commande(v_agence), p_client, v_devise, v_retrait,
            upper(COALESCE(p_mode_remise, 'AGENCE')), NULLIF(btrim(p_observations), ''), app_utilisateur())
    RETURNING id INTO v_id;
    PERFORM commande_ajouter_lignes(v_id, p_lignes);

    SELECT * INTO r_cmd FROM commande WHERE id = v_id;
    SELECT * INTO r_cl FROM client WHERE id = r_cmd.client_id;
    SELECT * INTO r_ag FROM agence WHERE id = r_cmd.agence_id;
    SELECT solde_restant INTO v_reste FROM v_commande_solde WHERE commande_id = r_cmd.id;
    PERFORM email_mettre_en_file(r_cmd.entreprise_id, r_cmd.agence_id, 'COMMANDE_ENREGISTREE', r_cl.email,
        trim(concat_ws(' ', r_cl.prenom, r_cl.nom)), r_cmd.id, r_cl.id, NULL,
        jsonb_build_object(
            'numero', r_cmd.numero, 'entreprise', (SELECT nom FROM entreprise WHERE id = r_cmd.entreprise_id),
            'agence', r_ag.nom, 'agence_adresse', r_ag.adresse, 'agence_telephone', r_ag.telephone, 'agence_email', r_ag.email,
            'client', trim(concat_ws(' ', r_cl.prenom, r_cl.nom)), 'client_telephone', r_cl.telephone, 'client_email', r_cl.email,
            'date_document', r_cmd.cree_le, 'date_depot', r_cmd.date_depot, 'date_retrait_prevue', r_cmd.date_retrait_prevue,
            'devise', r_cmd.devise_code, 'sous_total', r_cmd.sous_total, 'remise', r_cmd.montant_remise,
            'frais_livraison', 0, 'total', r_cmd.montant_total, 'deja_paye', 0, 'solde_restant', v_reste,
            'statut_document', 'À PAYER',
            'lignes', COALESCE((SELECT jsonb_agg(jsonb_build_object(
                'designation', concat_ws(' — ', lc.designation_article, lc.designation_prestation),
                'quantite', lc.quantite, 'prix_unitaire', lc.prix_unitaire,
                'remise', lc.remise_ligne, 'total', lc.total_ligne
            ) ORDER BY lc.id) FROM ligne_commande lc WHERE lc.commande_id = r_cmd.id), '[]'::jsonb),
            'paiements', COALESCE((SELECT jsonb_agg(jsonb_build_object(
                'date', p.date_paiement, 'moyen', mp.libelle, 'reference', p.reference_externe,
                'montant', CASE WHEN p.type_operation = 'REMBOURSEMENT' THEN -p.montant ELSE p.montant END
            ) ORDER BY p.date_paiement, p.id)
                FROM paiement p JOIN moyen_paiement mp ON mp.id = p.moyen_paiement_id WHERE p.commande_id = r_cmd.id), '[]'::jsonb)
        ));
    RETURN v_id;
END $$;

CREATE OR REPLACE FUNCTION public.assigner_livreur(p_livraison bigint, p_livreur bigint) RETURNS text
LANGUAGE plpgsql
AS $$
DECLARE l livraison%ROWTYPE; lv livreur%ROWTYPE; c commande%ROWTYPE; cl client%ROWTYPE;
        z zone_livraison%ROWTYPE; a agence%ROWTYPE; cr creneau_livraison%ROWTYPE;
        v_code text; v_mail bigint; v_paye numeric; v_reste numeric;
BEGIN
    SELECT * INTO l FROM livraison WHERE id = p_livraison FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Livraison introuvable.'; END IF;
    IF l.statut NOT IN ('DEMANDEE','ASSIGNEE') THEN RAISE EXCEPTION 'Cette livraison est déjà %.', lower(l.statut); END IF;
    SELECT * INTO lv FROM livreur WHERE id = p_livreur AND actif AND entreprise_id = l.entreprise_id;
    IF NOT FOUND THEN RAISE EXCEPTION 'Livreur introuvable ou inactif.'; END IF;
    IF NOT EXISTS (SELECT 1 FROM livreur_agence WHERE livreur_id = p_livreur AND agence_id = l.agence_id) THEN
        RAISE EXCEPTION 'Ce livreur n''est pas affecté à l''agence de cette livraison.';
    END IF;
    SELECT * INTO c FROM commande WHERE id = l.commande_id;
    SELECT * INTO cl FROM client WHERE id = c.client_id;
    SELECT * INTO z FROM zone_livraison WHERE id = l.zone_id;
    SELECT * INTO a FROM agence WHERE id = l.agence_id;
    IF l.creneau_id IS NOT NULL THEN SELECT * INTO cr FROM creneau_livraison WHERE id = l.creneau_id; END IF;
    SELECT total_paye, solde_restant INTO v_paye, v_reste FROM v_commande_solde WHERE commande_id = c.id;

    UPDATE email_sortant SET statut = 'ANNULE', derniere_erreur = 'Remplacé par une nouvelle affectation',
           donnees = donnees - 'code' - 'qr'
     WHERE livraison_id = l.id AND statut = 'EN_ATTENTE'
       AND type_email IN ('LIVRAISON_QR_CLIENT', 'LIVRAISON_AFFECTATION_LIVREUR');
    v_code := lpad((('x' || encode(gen_random_bytes(4), 'hex'))::bit(32)::bigint % 1000000)::text, 6, '0');
    UPDATE livraison SET livreur_id = p_livreur, statut = 'ASSIGNEE', code_hash = crypt(v_code, gen_salt('bf', 8)),
           tentatives = 0, assignee_le = now(), modifie_le = now() WHERE id = l.id;

    v_mail := email_mettre_en_file(l.entreprise_id, l.agence_id, 'LIVRAISON_QR_CLIENT', cl.email,
        trim(concat_ws(' ', cl.prenom, cl.nom)), c.id, cl.id, l.id,
        jsonb_build_object(
            'code', v_code, 'qr', 'PMLIV|' || l.id || '|' || v_code, 'numero', c.numero,
            'entreprise', (SELECT nom FROM entreprise WHERE id = c.entreprise_id), 'agence', a.nom,
            'agence_adresse', a.adresse, 'agence_telephone', a.telephone, 'agence_email', a.email,
            'client', trim(concat_ws(' ', cl.prenom, cl.nom)), 'client_telephone', cl.telephone, 'client_email', cl.email,
            'livreur', lv.nom, 'adresse', l.adresse, 'zone', z.nom, 'frais_livraison', l.prix,
            'devise', l.devise_code, 'date_livraison', l.date_souhaitee, 'creneau', cr.libelle,
            'date_document', now(), 'date_depot', c.date_depot, 'date_retrait_prevue', c.date_retrait_prevue,
            'sous_total', c.sous_total, 'remise', c.montant_remise, 'total', c.montant_total + l.prix,
            'deja_paye', v_paye, 'solde_restant', v_reste + l.prix,
            'statut_document', CASE WHEN v_reste + l.prix <= 0 THEN 'PAYÉ' ELSE 'PARTIELLEMENT PAYÉ' END,
            'lignes', COALESCE((SELECT jsonb_agg(jsonb_build_object(
                'designation', concat_ws(' — ', lc.designation_article, lc.designation_prestation),
                'quantite', lc.quantite, 'prix_unitaire', lc.prix_unitaire,
                'remise', lc.remise_ligne, 'total', lc.total_ligne
            ) ORDER BY lc.id) FROM ligne_commande lc WHERE lc.commande_id = c.id), '[]'::jsonb),
            'paiements', COALESCE((SELECT jsonb_agg(jsonb_build_object(
                'date', p.date_paiement, 'moyen', mp.libelle, 'reference', p.reference_externe,
                'montant', CASE WHEN p.type_operation = 'REMBOURSEMENT' THEN -p.montant ELSE p.montant END
            ) ORDER BY p.date_paiement, p.id)
                FROM paiement p JOIN moyen_paiement mp ON mp.id = p.moyen_paiement_id WHERE p.commande_id = c.id), '[]'::jsonb)
        ));
    PERFORM email_mettre_en_file(l.entreprise_id, l.agence_id, 'LIVRAISON_AFFECTATION_LIVREUR', lv.email, lv.nom,
        c.id, NULL, l.id, jsonb_build_object('numero', c.numero, 'adresse', l.adresse,
        'zone', z.nom, 'frais_livraison', l.prix, 'devise', l.devise_code,
        'date_souhaitee', l.date_souhaitee, 'client', trim(concat_ws(' ', cl.prenom, cl.nom))));
    RETURN CASE WHEN v_mail IS NULL THEN v_code ELSE NULL END;
END $$;

CREATE OR REPLACE FUNCTION public.livraison_email_confirmee() RETURNS trigger
LANGUAGE plpgsql
AS $$
DECLARE c commande%ROWTYPE; cl client%ROWTYPE; a agence%ROWTYPE; lv livreur%ROWTYPE;
        v_paye numeric; v_reste numeric;
BEGIN
    IF OLD.statut = 'LIVREE' OR NEW.statut <> 'LIVREE' THEN RETURN NEW; END IF;
    SELECT * INTO c FROM commande WHERE id = NEW.commande_id;
    SELECT * INTO cl FROM client WHERE id = c.client_id;
    SELECT * INTO a FROM agence WHERE id = c.agence_id;
    SELECT * INTO lv FROM livreur WHERE id = NEW.livreur_id;
    SELECT total_paye, solde_restant INTO v_paye, v_reste FROM v_commande_solde WHERE commande_id = c.id;
    PERFORM email_mettre_en_file(c.entreprise_id, c.agence_id, 'LIVRAISON_CONFIRME', cl.email,
        trim(concat_ws(' ', cl.prenom, cl.nom)), c.id, cl.id, NEW.id,
        jsonb_build_object(
            'numero', c.numero, 'entreprise', (SELECT nom FROM entreprise WHERE id = c.entreprise_id),
            'agence', a.nom, 'agence_adresse', a.adresse, 'agence_telephone', a.telephone, 'agence_email', a.email,
            'client', trim(concat_ws(' ', cl.prenom, cl.nom)), 'client_telephone', cl.telephone, 'client_email', cl.email,
            'date_document', NEW.livree_le, 'date_livraison', NEW.livree_le, 'livreur', lv.nom,
            'receptionnaire', NEW.nom_receptionnaire, 'devise', c.devise_code,
            'date_depot', c.date_depot, 'date_retrait_prevue', c.date_retrait_prevue,
            'sous_total', c.sous_total, 'remise', c.montant_remise, 'deja_paye', v_paye,
            'frais_livraison', NEW.prix, 'total', c.montant_total + NEW.prix,
            'solde_restant', v_reste + NEW.prix,
            'statut_document', CASE WHEN v_reste + NEW.prix <= 0 THEN 'PAYÉ' ELSE 'PARTIELLEMENT PAYÉ' END,
            'lignes', COALESCE((SELECT jsonb_agg(jsonb_build_object(
                'designation', concat_ws(' — ', lc.designation_article, lc.designation_prestation),
                'quantite', lc.quantite, 'prix_unitaire', lc.prix_unitaire,
                'remise', lc.remise_ligne, 'total', lc.total_ligne
            ) ORDER BY lc.id) FROM ligne_commande lc WHERE lc.commande_id = c.id), '[]'::jsonb),
            'paiements', COALESCE((SELECT jsonb_agg(jsonb_build_object(
                'date', p.date_paiement, 'moyen', mp.libelle, 'reference', p.reference_externe,
                'montant', CASE WHEN p.type_operation = 'REMBOURSEMENT' THEN -p.montant ELSE p.montant END
            ) ORDER BY p.date_paiement, p.id)
                FROM paiement p JOIN moyen_paiement mp ON mp.id = p.moyen_paiement_id WHERE p.commande_id = c.id), '[]'::jsonb)
        ));
    RETURN NEW;
END $$;

DROP TRIGGER IF EXISTS trg_livraison_email_confirmee ON public.livraison;
CREATE TRIGGER trg_livraison_email_confirmee
    AFTER UPDATE OF statut ON public.livraison
    FOR EACH ROW WHEN (NEW.statut = 'LIVREE' AND OLD.statut IS DISTINCT FROM NEW.statut)
    EXECUTE FUNCTION public.livraison_email_confirmee();

INSERT INTO public.schema_version (version, nom)
VALUES (15, 'emails commande enregistrée et livraison confirmée');