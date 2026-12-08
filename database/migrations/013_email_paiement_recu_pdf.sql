-- Ajoute le reçu transactionnel à la file d'e-mails, avec les données nécessaires au PDF.
ALTER TABLE public.paiement ADD COLUMN IF NOT EXISTS email_facture character varying(255);

ALTER TABLE public.email_sortant DROP CONSTRAINT IF EXISTS email_sortant_type_email_check;
ALTER TABLE public.email_sortant ADD CONSTRAINT email_sortant_type_email_check CHECK (
    type_email = ANY (ARRAY[
        'COMMANDE_PRETE', 'DERNIER_AVERTISSEMENT', 'LIVRAISON_QR_CLIENT',
        'LIVRAISON_AFFECTATION_LIVREUR', 'RECOMPENSE_FIDELITE',
        'COMMANDE_ENREGISTREE', 'DEMANDE_PAIEMENT', 'PAIEMENT_RECU', 'REMBOURSEMENT'
    ])
);

CREATE OR REPLACE FUNCTION public.email_mettre_en_file(p_entreprise bigint, p_agence bigint, p_type text, p_email text, p_nom text, p_commande bigint, p_client bigint, p_livraison bigint, p_donnees jsonb) RETURNS bigint
    LANGUAGE plpgsql
    AS $$
DECLARE v_id bigint; v_ok boolean;
BEGIN
    IF p_email IS NULL OR btrim(p_email) = '' THEN RETURN NULL; END IF;
    IF p_client IS NOT NULL THEN
        SELECT consentement_email INTO v_ok FROM client WHERE id = p_client;
        IF v_ok IS NOT TRUE AND p_type NOT IN ('PAIEMENT_RECU', 'REMBOURSEMENT', 'DEMANDE_PAIEMENT') THEN
            RETURN NULL;
        END IF;
    END IF;
    INSERT INTO email_sortant (entreprise_id, agence_id, type_email, destinataire_email, destinataire_nom,
                               commande_id, client_id, livraison_id, donnees)
    VALUES (p_entreprise, p_agence, p_type, btrim(p_email), p_nom, p_commande, p_client, p_livraison,
            COALESCE(p_donnees, '{}'::jsonb))
    ON CONFLICT DO NOTHING
    RETURNING id INTO v_id;
    RETURN v_id;
END;
$$;

CREATE OR REPLACE FUNCTION public.paiement_email_recu() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
DECLARE
    c commande%ROWTYPE;
    cl client%ROWTYPE;
    a agence%ROWTYPE;
    m moyen_paiement%ROWTYPE;
    v_paye numeric;
    v_rembourse numeric;
    v_reste numeric;
    v_json jsonb;
    v_type text;
    v_email text;
BEGIN
    SELECT * INTO c FROM commande WHERE id = NEW.commande_id;
    SELECT * INTO cl FROM client WHERE id = c.client_id;
    v_email := COALESCE(NULLIF(btrim(NEW.email_facture), ''), cl.email);
    SELECT * INTO a FROM agence WHERE id = c.agence_id;
    SELECT * INTO m FROM moyen_paiement WHERE id = NEW.moyen_paiement_id;
    SELECT total_paye, total_rembourse, solde_restant INTO v_paye, v_rembourse, v_reste
      FROM v_commande_solde WHERE commande_id = c.id;

    v_type := CASE WHEN NEW.type_operation = 'REMBOURSEMENT' THEN 'REMBOURSEMENT' ELSE 'PAIEMENT_RECU' END;
    SELECT jsonb_build_object(
        'numero', c.numero,
        'numero_recu', NEW.numero_recu,
        'entreprise', (SELECT nom FROM entreprise WHERE id = c.entreprise_id),
        'agence', a.nom,
        'agence_adresse', a.adresse,
        'agence_telephone', a.telephone,
        'agence_email', a.email,
        'client', trim(concat_ws(' ', cl.prenom, cl.nom)),
        'client_telephone', cl.telephone,
        'client_email', v_email,
        'date_document', NEW.date_paiement,
        'date_depot', c.date_depot,
        'date_retrait_prevue', c.date_retrait_prevue,
        'devise', NEW.devise_code,
        'sous_total', c.sous_total,
        'remise', c.montant_remise,
        'frais_livraison', COALESCE((SELECT sum(lv.prix) FROM livraison lv WHERE lv.commande_id = c.id), 0),
        'total', c.montant_total,
        'deja_paye', v_paye,
        'total_rembourse', v_rembourse,
        'solde_restant', v_reste,
        'montant_paiement', NEW.montant,
        'moyen', m.libelle,
        'reference', NEW.reference_externe,
        'motif', NEW.motif,
        'statut_document', CASE WHEN v_reste <= 0 THEN 'PAYÉ' ELSE 'PARTIELLEMENT PAYÉ' END,
        'lignes', COALESCE((
            SELECT jsonb_agg(jsonb_build_object(
                'designation', concat_ws(' — ', lc.designation_article, lc.designation_prestation),
                'quantite', lc.quantite,
                'prix_unitaire', lc.prix_unitaire,
                'remise', lc.remise_ligne,
                'total', lc.total_ligne
            ) ORDER BY lc.id)
            FROM ligne_commande lc WHERE lc.commande_id = c.id
        ), '[]'::jsonb),
        'paiements', COALESCE((
            SELECT jsonb_agg(jsonb_build_object(
                'date', p.date_paiement,
                'moyen', mp.libelle,
                'reference', p.reference_externe,
                'montant', CASE WHEN p.type_operation = 'REMBOURSEMENT' THEN -p.montant ELSE p.montant END
            ) ORDER BY p.date_paiement, p.id)
            FROM paiement p JOIN moyen_paiement mp ON mp.id = p.moyen_paiement_id
            WHERE p.commande_id = c.id
        ), '[]'::jsonb)
    ) INTO v_json;

    IF NULLIF(btrim(NEW.email_facture), '') IS NOT NULL OR cl.consentement_email THEN
        PERFORM email_mettre_en_file(c.entreprise_id, c.agence_id, v_type, v_email,
            trim(concat_ws(' ', cl.prenom, cl.nom)), c.id, cl.id, NULL, v_json);
    END IF;
    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_paiement_email_recu
    AFTER INSERT ON public.paiement
    FOR EACH ROW EXECUTE FUNCTION public.paiement_email_recu();

INSERT INTO schema_version (version, nom) VALUES (13, 'emails paiement et pièces justificatives');
