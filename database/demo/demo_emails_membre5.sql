-- Jeu d'essai e-mails (Membre 5) : remplit l'écran « E-mails » avec des messages dans chaque statut.
-- Exécuter avec le rôle propriétaire (postgres), après donnees_demo.sql. Rejouable sans doublon.
-- Les lignes de démonstration portent donnees->>'demo' = 'true'.
DO $$
DECLARE v_ent bigint; v_ag bigint; v_cmd bigint; v_cli bigint;
BEGIN
    SELECT id INTO v_ent FROM entreprise ORDER BY id LIMIT 1;
    SELECT id INTO v_ag  FROM agence WHERE entreprise_id = v_ent ORDER BY id LIMIT 1;
    SELECT id, client_id INTO v_cmd, v_cli FROM commande WHERE entreprise_id = v_ent ORDER BY id LIMIT 1;
    IF v_ent IS NULL THEN RAISE EXCEPTION 'Aucune entreprise : chargez d''abord donnees_demo.sql'; END IF;

    DELETE FROM email_sortant WHERE donnees->>'demo' = 'true';

    INSERT INTO email_sortant (entreprise_id, agence_id, type_email, destinataire_email, destinataire_nom,
                               commande_id, client_id, donnees, statut, tentatives, prochaine_tentative,
                               derniere_erreur, cree_le, envoye_le)
    VALUES
    (v_ent, v_ag, 'RECOMPENSE_FIDELITE', 'envoye.demo@example.cm', 'Client Démo (envoyé)',
        NULL, v_cli, '{"demo":true}', 'ENVOYE', 1, now() - interval '2 hours', NULL, now() - interval '2 hours', now() - interval '119 minutes'),
    (v_ent, v_ag, 'RECOMPENSE_FIDELITE', 'echec1.demo@example.cm', 'Client Démo (échec 1)',
        NULL, v_cli, '{"demo":true}', 'ECHEC', 3, now() - interval '1 hour', 'Boîte destinataire introuvable (550 5.1.1 User unknown)', now() - interval '3 hours', NULL),
    (v_ent, v_ag, 'RECOMPENSE_FIDELITE', 'echec2.demo@example.cm', 'Client Démo (échec 2)',
        NULL, v_cli, '{"demo":true}', 'ECHEC', 3, now() - interval '30 minutes', 'Authentification SMTP refusée (535 5.7.8)', now() - interval '90 minutes', NULL),
    (v_ent, v_ag, 'RECOMPENSE_FIDELITE', 'attente.demo@example.cm', 'Client Démo (en attente)',
        NULL, v_cli, '{"demo":true}', 'EN_ATTENTE', 0, now() + interval '1 hour', NULL, now() - interval '5 minutes', NULL);
END $$;

SELECT id, type_email, destinataire_email, statut, tentatives, left(derniere_erreur, 40) AS erreur FROM email_sortant ORDER BY id;
