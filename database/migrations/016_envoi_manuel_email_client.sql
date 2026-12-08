-- Messages ponctuels créés par le propriétaire depuis le journal e-mail.
ALTER TABLE public.email_sortant DROP CONSTRAINT IF EXISTS email_sortant_type_email_check;
ALTER TABLE public.email_sortant ADD CONSTRAINT email_sortant_type_email_check CHECK (
    type_email = ANY (ARRAY[
        'COMMANDE_PRETE', 'DERNIER_AVERTISSEMENT', 'LIVRAISON_QR_CLIENT',
        'LIVRAISON_AFFECTATION_LIVREUR', 'LIVRAISON_CONFIRME', 'RECOMPENSE_FIDELITE',
        'COMMANDE_ENREGISTREE', 'DEMANDE_PAIEMENT', 'PAIEMENT_RECU', 'REMBOURSEMENT',
        'RAPPORT_COMMANDE', 'MESSAGE_PROMOTION'
    ])
);

CREATE FUNCTION public.email_envoyer_manuel(
    p_client bigint, p_commande bigint, p_type text,
    p_objet text DEFAULT NULL, p_message text DEFAULT NULL
) RETURNS bigint
LANGUAGE plpgsql
AS $$
DECLARE
    cl client%ROWTYPE; c commande%ROWTYPE; a agence%ROWTYPE;
    rc recompense_client%ROWTYPE; v_data jsonb; v_mail bigint; v_reste numeric; v_paye numeric;
BEGIN
    PERFORM exiger_permission('EMAIL_PARAMETRER', app_agence());
    SELECT * INTO cl FROM client WHERE id = p_client AND actif;
    IF NOT FOUND THEN RAISE EXCEPTION 'Client introuvable ou inactif.'; END IF;
    IF cl.email IS NULL OR btrim(cl.email) = '' THEN RAISE EXCEPTION 'Ce client n''a pas d''adresse e-mail.'; END IF;

    IF p_type IN ('COMMANDE_ENREGISTREE', 'DEMANDE_PAIEMENT', 'RAPPORT_COMMANDE') THEN
        SELECT * INTO c FROM commande WHERE id = p_commande AND client_id = cl.id;
        IF NOT FOUND THEN RAISE EXCEPTION 'Sélectionnez une commande de ce client.'; END IF;
        IF app_agence() IS NOT NULL AND c.agence_id <> app_agence() THEN RAISE EXCEPTION 'La commande est dans une autre agence.'; END IF;
        SELECT * INTO a FROM agence WHERE id = c.agence_id;
        SELECT total_paye, solde_restant INTO v_paye, v_reste FROM v_commande_solde WHERE commande_id = c.id;
        v_data := jsonb_build_object(
            'numero', c.numero, 'entreprise', (SELECT nom FROM entreprise WHERE id = c.entreprise_id),
            'agence', a.nom, 'agence_adresse', a.adresse, 'agence_telephone', a.telephone, 'agence_email', a.email,
            'client', trim(concat_ws(' ', cl.prenom, cl.nom)), 'client_telephone', cl.telephone, 'client_email', cl.email,
            'date_document', now(), 'date_depot', c.date_depot, 'date_retrait_prevue', c.date_retrait_prevue,
            'devise', c.devise_code, 'sous_total', c.sous_total, 'remise', c.montant_remise,
            'frais_livraison', 0, 'total', c.montant_total, 'deja_paye', v_paye, 'solde_restant', v_reste,
            'statut_document', CASE WHEN v_reste <= 0 THEN 'PAYÉ' ELSE 'À PAYER' END,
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
        );
    ELSIF p_type = 'RECOMPENSE_FIDELITE' THEN
        SELECT * INTO rc FROM recompense_client
         WHERE client_id = cl.id AND statut = 'DISPONIBLE' AND expire_le > now()
         ORDER BY obtenue_le DESC LIMIT 1;
        IF NOT FOUND THEN RAISE EXCEPTION 'Ce client n''a pas de récompense disponible à envoyer.'; END IF;
        SELECT * INTO a FROM agence WHERE id = cl.agence_creation_id;
        v_data := jsonb_build_object('agence', a.nom, 'agence_adresse', a.adresse,
            'agence_telephone', a.telephone, 'agence_email', a.email,
            'type', rc.type_recompense, 'valeur', rc.valeur, 'devise', rc.devise_code,
            'expire', rc.expire_le, 'seuil', rc.rang);
    ELSIF p_type = 'MESSAGE_PROMOTION' THEN
        IF cl.consentement_email IS NOT TRUE THEN RAISE EXCEPTION 'Le client n''a pas consenti aux e-mails promotionnels.'; END IF;
        IF NULLIF(btrim(p_objet), '') IS NULL OR NULLIF(btrim(p_message), '') IS NULL THEN
            RAISE EXCEPTION 'Objet et message sont obligatoires.';
        END IF;
        SELECT * INTO a FROM agence WHERE id = COALESCE(app_agence(), cl.agence_creation_id);
        v_data := jsonb_build_object('agence', a.nom, 'agence_adresse', a.adresse,
            'agence_telephone', a.telephone, 'agence_email', a.email,
            'objet', btrim(p_objet), 'message', btrim(p_message));
    ELSE
        RAISE EXCEPTION 'Type de message manuel non autorisé.';
    END IF;

    v_mail := email_mettre_en_file(cl.entreprise_id,
        CASE WHEN p_type = 'RECOMPENSE_FIDELITE' THEN cl.agence_creation_id ELSE COALESCE(app_agence(), cl.agence_creation_id) END,
        p_type, cl.email, trim(concat_ws(' ', cl.prenom, cl.nom)),
        CASE WHEN p_type IN ('COMMANDE_ENREGISTREE', 'DEMANDE_PAIEMENT', 'RAPPORT_COMMANDE') THEN c.id END,
        cl.id, NULL, v_data);
    IF v_mail IS NULL THEN RAISE EXCEPTION 'Le message n''a pas été mis en file. Vérifiez le consentement e-mail.'; END IF;
    RETURN v_mail;
END $$;

INSERT INTO public.schema_version (version, nom)
VALUES (16, 'envoi manuel de modèles e-mail au client');
