-- Ajoute les informations de retrait et de règlement aux courriels de commande prête.

CREATE OR REPLACE FUNCTION public.commande_mail_prete() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
DECLARE
    cl client%ROWTYPE;
    a agence%ROWTYPE;
    v_paye numeric;
    v_reste numeric;
BEGIN
    SELECT * INTO cl FROM client WHERE id = NEW.client_id;
    SELECT * INTO a FROM agence WHERE id = NEW.agence_id;
    SELECT total_paye, solde_restant INTO v_paye, v_reste
      FROM v_commande_solde WHERE commande_id = NEW.id;

    PERFORM email_mettre_en_file(NEW.entreprise_id, NEW.agence_id, 'COMMANDE_PRETE', cl.email,
        trim(concat_ws(' ', cl.prenom, cl.nom)), NEW.id, cl.id, NULL,
        jsonb_build_object('numero', NEW.numero, 'agence', a.nom, 'agence_telephone', a.telephone,
                           'whatsapp', regexp_replace(COALESCE(a.telephone, ''), '[^0-9]', '', 'g'),
                           'total', NEW.montant_total, 'total_paye', COALESCE(v_paye, 0),
                           'solde_restant', COALESCE(v_reste, NEW.montant_total),
                           'date_prete', now(), 'date_retrait_prevue', NEW.date_retrait_prevue,
                           'devise', NEW.devise_code));
    RETURN NULL;
END;
$$;

INSERT INTO schema_version (version, nom) VALUES (12, 'contenu email retrait commande');
