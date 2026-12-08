-- Garde les paiements, remboursements et opérations de caisse derrière les permissions du CDC.
-- Les fonctions et les écrans ne peuvent ainsi pas contourner les droits en écrivant directement.

CREATE FUNCTION public.finance_verifier_permission() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
BEGIN
    IF TG_TABLE_NAME = 'paiement' THEN
        IF NEW.type_operation = 'REMBOURSEMENT' THEN
            PERFORM exiger_permission('REMBOURSEMENT_EFFECTUER', NEW.agence_id);
        ELSE
            PERFORM exiger_permission('PAIEMENT_ENREGISTRER', NEW.agence_id);
        END IF;
    ELSIF TG_TABLE_NAME = 'session_caisse' THEN
        IF TG_OP = 'INSERT' THEN
            PERFORM exiger_permission('CAISSE_OUVRIR_FERMER', NEW.agence_id);
        ELSE
            IF OLD.statut <> 'OUVERTE' OR NEW.statut <> 'CLOTUREE' THEN
                RAISE EXCEPTION 'Une session de caisse clôturée ne peut pas être modifiée.';
            END IF;
            PERFORM exiger_permission('CAISSE_OUVRIR_FERMER', NEW.agence_id);
        END IF;
    ELSIF TG_TABLE_NAME = 'depense' THEN
        PERFORM exiger_permission('DEPENSE_ENREGISTRER', NEW.agence_id);
    ELSIF TG_TABLE_NAME = 'mouvement_caisse' THEN
        PERFORM exiger_permission('CAISSE_MOUVEMENT', NEW.agence_id);
    END IF;
    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_paiement_permission
    BEFORE INSERT ON public.paiement
    FOR EACH ROW EXECUTE FUNCTION public.finance_verifier_permission();

CREATE TRIGGER trg_session_caisse_permission
    BEFORE INSERT OR UPDATE ON public.session_caisse
    FOR EACH ROW EXECUTE FUNCTION public.finance_verifier_permission();

CREATE TRIGGER trg_mouvement_caisse_permission
    BEFORE INSERT ON public.mouvement_caisse
    FOR EACH ROW EXECUTE FUNCTION public.finance_verifier_permission();

CREATE TRIGGER trg_depense_permission
    BEFORE INSERT ON public.depense
    FOR EACH ROW EXECUTE FUNCTION public.finance_verifier_permission();

INSERT INTO schema_version (version, nom) VALUES (11, 'permissions paiements et caisse');
