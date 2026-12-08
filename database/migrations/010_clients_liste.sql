-- =====================================================================
-- Migration 010 : liste complète des clients (écran Clients ouvert sans recherche)
-- Auteur : Joycy         Branche : jude
-- Références CDC : EF-31 (retrouver un client rapidement)
--
-- client_rechercher exige au moins 3 caractères. client_lister renvoie les clients actifs
-- de l'entreprise par ordre alphabétique, page par page (limite / décalage), avec les mêmes colonnes.
-- Pas de BEGIN / COMMIT : le script d'installation exécute le fichier dans une seule transaction.
-- =====================================================================

CREATE FUNCTION public.client_lister(p_limite integer DEFAULT 200, p_decalage integer DEFAULT 0)
    RETURNS TABLE(client_id bigint, numero varchar, nom varchar, prenom varchar, telephone varchar, email varchar,
                  consentement_email boolean, nb_commandes bigint, derniere_commande timestamptz,
                  solde_du numeric, est_regulier boolean)
    LANGUAGE plpgsql STABLE
    AS $$
BEGIN
    PERFORM exiger_permission('CLIENT_CONSULTER', app_agence());
    RETURN QUERY
        SELECT c.id, c.numero, c.nom, c.prenom, c.telephone, c.email, c.consentement_email,
               (SELECT count(*) FROM commande k WHERE k.client_id = c.id),
               (SELECT max(k.date_depot) FROM commande k WHERE k.client_id = c.id),
               COALESCE((SELECT sum(s.solde_restant) FROM v_commande_solde s JOIN commande k ON k.id = s.commande_id
                          WHERE k.client_id = c.id AND s.statut_commande NOT IN ('ANNULEE') AND s.solde_restant > 0), 0),
               client_est_regulier(c.id)
          FROM client c
         WHERE c.actif
         ORDER BY c.nom, c.prenom, c.numero
         LIMIT GREATEST(LEAST(COALESCE(p_limite, 200), 1000), 1)
        OFFSET GREATEST(COALESCE(p_decalage, 0), 0);
END $$;

INSERT INTO schema_version (version, nom) VALUES (10, 'Liste complète des clients');
