-- Test d'intégration Membre 5 : cinq commandes, e-mails automatiques et maintenance.
-- Pré-requis : base installée avec AvecDemo, migrations appliquées, rôle pressing_app disponible.
-- Le test est transactionnel et ne conserve aucune donnée.
SET client_encoding = 'UTF8';
SET client_min_messages = notice;
BEGIN;

-- Le compte demo.gérant doit avoir COMMANDE_CREER et PRODUCTION_METTRE_A_JOUR.
SELECT set_config('t.user', id::text, false)
  FROM utilisateur WHERE nom_utilisateur = 'demo.gerant' AND actif;
SELECT set_config('app.utilisateur_id', current_setting('t.user'), false);
SELECT set_config('app.entreprise_id', entreprise_id::text, false)
  FROM utilisateur WHERE id = current_setting('t.user')::bigint;
SELECT set_config('app.agence_id', agence_id::text, false)
  FROM utilisateur_agence WHERE utilisateur_id = current_setting('t.user')::bigint
  ORDER BY agence_id LIMIT 1;

DO $$ BEGIN
    IF current_setting('t.user', true) IS NULL OR current_setting('t.agence_id', true) IS NULL THEN
        RAISE EXCEPTION 'Compte demo.gerant ou affectation agence introuvable.';
    END IF;
END $$;

SET ROLE pressing_app;

-- Client de test avec consentement e-mail explicite.
SELECT set_config('t.client', client_enregistrer(
    NULL, 'Test Membre5', 'Client',
    '699' || lpad((floor(random() * 1000000))::text, 6, '0'),
    'Adresse de test',
    'christwysden@gmail.com', true)::text, false);

SELECT set_config('t.article', id::text, false)
  FROM article WHERE entreprise_id = current_setting('app.entreprise_id')::bigint AND actif
  ORDER BY id LIMIT 1;
SELECT set_config('t.prestation', id::text, false)
  FROM prestation WHERE entreprise_id = current_setting('app.entreprise_id')::bigint AND actif
  ORDER BY id LIMIT 1;

DO $$ BEGIN
    IF current_setting('t.article', true) IS NULL OR current_setting('t.prestation', true) IS NULL THEN
        RAISE EXCEPTION 'Aucun article ou prestation actif pour le test.';
    END IF;
END $$;

CREATE TEMP TABLE test_m5_commandes(id bigint) ON COMMIT DROP;

-- Création par la fonction métier : aucun INSERT direct dans commande.
DO $$
DECLARE
    i integer;
    v_commande bigint;
BEGIN
    FOR i IN 1..5 LOOP
        v_commande := commande_creer(
            current_setting('t.client')::bigint,
            jsonb_build_array(jsonb_build_object(
                'article_id', current_setting('t.article')::bigint,
                'prestation_id', current_setting('t.prestation')::bigint,
                'quantite', 1,
                'instructions', 'Test Membre 5 #' || i
            )),
            now() + interval '3 days',
            'AGENCE',
            'Commande de validation automatique Membre 5'
        );
        INSERT INTO test_m5_commandes VALUES (v_commande);
    END LOOP;
END $$;

DO $$ BEGIN
    IF (SELECT count(*) FROM test_m5_commandes) <> 5 THEN
        RAISE EXCEPTION 'ECHEC : les cinq commandes ne sont pas créées.';
    END IF;
    RAISE NOTICE 'OK : cinq commandes créées via commande_creer.';
END $$;

-- Passage atelier. Le trigger commande_mail_prete doit mettre les messages en file.
DO $$
DECLARE r record;
BEGIN
    FOR r IN SELECT id FROM test_m5_commandes ORDER BY id LOOP
        PERFORM commande_avancer(r.id, 'EN_TRAITEMENT', 'Test atelier Membre 5');
        PERFORM commande_avancer(r.id, 'TERMINEE', 'Commande prête - test e-mail');
    END LOOP;
END $$;

DO $$
DECLARE v_nb integer;
BEGIN
    SELECT count(*) INTO v_nb
      FROM email_sortant e JOIN test_m5_commandes t ON t.id = e.commande_id
     WHERE e.type_email = 'COMMANDE_PRETE' AND e.statut = 'EN_ATTENTE';
    IF v_nb <> 5 THEN
        RAISE EXCEPTION 'ECHEC : % e-mails COMMANDE_PRETE en attente, 5 attendus.', v_nb;
    END IF;
    RAISE NOTICE 'OK : cinq e-mails COMMANDE_PRETE sont dans email_sortant.';
END $$;

-- La maintenance est idempotente. Elle crée les derniers avertissements uniquement
-- pour les commandes TERMINEE dont le délai configuré est dépassé.
SELECT generer_derniers_avertissements() AS avertissements_generes;
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_proc WHERE proname = 'generer_derniers_avertissements') THEN
        RAISE EXCEPTION 'ECHEC : fonction generer_derniers_avertissements absente.';
    END IF;
    RAISE NOTICE 'OK : la fonction des derniers avertissements est disponible et a été exécutée.';
END $$;

-- Vérification synthétique utile au diagnostic après un vrai lancement du service.
SELECT type_email, statut, count(*)
  FROM email_sortant e JOIN test_m5_commandes t ON t.id = e.commande_id
 GROUP BY type_email, statut ORDER BY type_email, statut;

ROLLBACK;
SELECT 'Test Membre 5 terminé : aucune donnée persistée.' AS resultat;