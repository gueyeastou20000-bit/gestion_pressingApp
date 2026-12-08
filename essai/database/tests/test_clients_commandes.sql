-- =====================================================================
-- Tests automatisés du Membre 3 : clients (EF-30 à EF-34), catalogue (EF-40 à EF-45),
-- commandes (EF-50 à EF-57, §4.6.2, §4.6.3) et articles non réclamés.
--   psql -U postgres -d pressing -v ON_ERROR_STOP=1 -f database/tests/test_clients_commandes.sql
-- Transaction annulée à la fin : la base n'est pas modifiée.
-- =====================================================================
\set ON_ERROR_STOP 1
-- Les fichiers sont en UTF-8 (accents) : indispensable sous Windows, où psql suppose sinon WIN1252
SET client_encoding = 'UTF8';
SET client_min_messages = notice;
\pset tuples_only on
\pset format unaligned
BEGIN;

-- ---------- Préparation : entreprise, agences, propriétaire, gérant, réceptionniste ----------
INSERT INTO utilisateur (entreprise_id, nom_utilisateur, mot_de_passe_hash, nom, est_admin_plateforme, doit_changer_mot_de_passe)
VALUES (NULL, 'test.plateforme', repeat('x', 60), 'Plateforme', true, false);
SELECT set_config('t.plateforme', id::text, false) FROM utilisateur WHERE nom_utilisateur = 'test.plateforme';
SET ROLE pressing_app;
SELECT set_config('app.utilisateur_id', current_setting('t.plateforme'), false);
SELECT set_config('t.ent', plateforme_creer_entreprise('Pressing Test M3', 'XAF', NULL, NULL, 'test.proprio', repeat('a', 60), 'Proprio')::text, false);
SELECT set_config('app.entreprise_id', current_setting('t.ent'), false);
SELECT set_config('t.proprio', id::text, false) FROM utilisateur WHERE nom_utilisateur = 'test.proprio';
SELECT set_config('app.utilisateur_id', current_setting('t.proprio'), false);
SELECT set_config('t.ag1', agence_enregistrer(NULL, 'AG01', 'Centre')::text, false);
SELECT set_config('t.ag2', agence_enregistrer(NULL, 'AG02', 'Marché')::text, false);
SELECT set_config('t.gerant', employe_creer('test.gerant', repeat('g', 60), 'Gérant', NULL, NULL, NULL,
       current_setting('t.ag1')::bigint, role_systeme('GERANT'))::text, false);
SELECT set_config('t.recep', employe_creer('test.recep', repeat('r', 60), 'Récep', NULL, NULL, NULL,
       current_setting('t.ag1')::bigint, role_systeme('RECEPTIONNISTE'))::text, false);
SELECT set_config('t.chemise', id::text, false) FROM article WHERE nom = 'Chemise';
SELECT set_config('t.tapis', id::text, false) FROM article WHERE nom = 'Tapis';
SELECT set_config('t.lavage', id::text, false) FROM prestation WHERE nom = 'Lavage classique';
SELECT set_config('t.sec', id::text, false) FROM prestation WHERE nom = 'Nettoyage à sec';
SELECT set_config('t.urgence', id::text, false) FROM supplement WHERE nom = 'Urgence (24 h)';

-- ---------- Catalogue et tarifs ----------
SELECT set_config('t.tarif_ent', tarif_definir(current_setting('t.chemise')::bigint, current_setting('t.lavage')::bigint, NULL, 1000)::text, false);
SELECT tarif_definir(current_setting('t.chemise')::bigint, current_setting('t.lavage')::bigint, current_setting('t.ag1')::bigint, 900);
SELECT tarif_definir(current_setting('t.tapis')::bigint, current_setting('t.sec')::bigint, NULL, 2000);
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM categorie_article) = 5, 'ECHEC : catégories de départ';
    ASSERT (SELECT unite FROM article WHERE nom = 'Tapis') = 'M2', 'ECHEC : le tapis se compte au m²';
    ASSERT (SELECT prix FROM tarif_en_vigueur(current_setting('t.chemise')::bigint, current_setting('t.lavage')::bigint,
            current_setting('t.ag1')::bigint)) = 900, 'ECHEC : tarif d''agence prioritaire (EF-42)';
    ASSERT (SELECT prix FROM tarif_en_vigueur(current_setting('t.chemise')::bigint, current_setting('t.lavage')::bigint,
            current_setting('t.ag2')::bigint)) = 1000, 'ECHEC : tarif d''entreprise dans les autres agences';
    -- Même jour, prix non encore utilisé : corrigé sur place
    PERFORM tarif_definir(current_setting('t.chemise')::bigint, current_setting('t.lavage')::bigint, NULL, 1100);
    ASSERT (SELECT count(*) FROM tarif WHERE article_id = current_setting('t.chemise')::bigint AND agence_id IS NULL) = 1,
        'ECHEC : correction du jour sans nouveau tarif';
    -- Prix futur : l'ancien est clôturé (EF-43) et l'historique montre l'ancien prix (EF-44)
    PERFORM tarif_definir(current_setting('t.chemise')::bigint, current_setting('t.lavage')::bigint, NULL, 1200, CURRENT_DATE + 10);
    ASSERT (SELECT date_fin FROM tarif WHERE id = current_setting('t.tarif_ent')::bigint) = CURRENT_DATE + 10, 'ECHEC : ancien tarif clôturé';
    ASSERT (SELECT ancien_prix FROM tarif_historique(current_setting('t.chemise')::bigint, current_setting('t.lavage')::bigint)
             WHERE prix = 1200) = 1100, 'ECHEC : historique des prix';
    RAISE NOTICE 'OK : tarifs datés, priorité de l''agence, correction du jour, clôture et historique (EF-42 à EF-44)';
END $$;

-- Le réceptionniste ne gère pas le catalogue (EF-40)
SELECT set_config('app.utilisateur_id', current_setting('t.recep'), false), set_config('app.agence_id', current_setting('t.ag1'), false);
DO $$ BEGIN
    PERFORM tarif_definir(current_setting('t.chemise')::bigint, current_setting('t.lavage')::bigint, NULL, 1);
    RAISE EXCEPTION 'ECHEC : le réceptionniste change un prix';
EXCEPTION WHEN insufficient_privilege THEN RAISE NOTICE 'OK : le réceptionniste ne peut ni changer un prix ni gérer le catalogue (EF-40)';
END $$;

-- ---------- Clients ----------
SELECT set_config('t.client', client_enregistrer(NULL, 'Dupont', 'Jean', '6 99 11 22 33', NULL, 'jean@example.cm', true)::text, false);
DO $$
DECLARE v_detail text;
BEGIN
    ASSERT (SELECT numero FROM client WHERE id = current_setting('t.client')::bigint) = 'CL-000001', 'ECHEC : numéro client';
    ASSERT (SELECT telephone_normalise FROM client WHERE id = current_setting('t.client')::bigint) = '237699112233', 'ECHEC : téléphone normalisé';
    ASSERT (SELECT agence_creation_id FROM client WHERE id = current_setting('t.client')::bigint) = current_setting('t.ag1')::bigint,
        'ECHEC : agence de création';
    BEGIN
        PERFORM client_enregistrer(NULL, 'Autre', NULL, '+237 699-11-22-33');
        RAISE EXCEPTION 'ECHEC : doublon de téléphone accepté';
    EXCEPTION WHEN raise_exception THEN
        GET STACKED DIAGNOSTICS v_detail = PG_EXCEPTION_DETAIL;
        IF SQLERRM LIKE 'ECHEC%' THEN RAISE; END IF;
        ASSERT v_detail = 'CLIENT_DOUBLON:' || current_setting('t.client'), 'ECHEC : détail du doublon';
    END;
    ASSERT (SELECT count(*) FROM client_verifier_doublons('677000000', 'Dupond', 'Jean') WHERE type_doublon = 'NOM_PROCHE') = 1,
        'ECHEC : nom proche signalé';
    RAISE NOTICE 'OK : numéro CL-000001, téléphone normalisé, doublon bloquant, nom proche signalé (EF-32)';
    ASSERT (SELECT count(*) FROM client_rechercher('dup')) = 1, 'ECHEC : recherche par nom';
    ASSERT (SELECT count(*) FROM client_rechercher('699112')) = 1, 'ECHEC : recherche par téléphone';
    ASSERT (SELECT count(*) FROM client_rechercher('jean dup')) = 1, 'ECHEC : recherche prénom + nom';
    ASSERT (SELECT count(*) FROM client_rechercher('cl-000001')) = 1, 'ECHEC : recherche par numéro client';
    ASSERT (SELECT count(*) FROM client_rechercher('du')) = 0, 'ECHEC : moins de 3 caractères';
    RAISE NOTICE 'OK : recherche par nom, prénom, téléphone ou numéro dès 3 caractères (EF-31)';
END $$;

-- ---------- Commande : prix calculés par la base ----------
SELECT set_config('t.cmd', commande_creer(current_setting('t.client')::bigint, jsonb_build_array(
    jsonb_build_object('article_id', current_setting('t.chemise')::bigint, 'prestation_id', current_setting('t.lavage')::bigint,
                       'quantite', 3, 'instructions', 'Sans amidon', 'supplements', jsonb_build_array(current_setting('t.urgence')::bigint)),
    jsonb_build_object('article_id', current_setting('t.tapis')::bigint, 'prestation_id', current_setting('t.sec')::bigint, 'quantite', 2.5)
))::text, false);
DO $$
DECLARE c commande%ROWTYPE;
BEGIN
    SELECT * INTO c FROM commande WHERE id = current_setting('t.cmd')::bigint;
    -- 3 × 900 + urgence 50 % (1 350) + 2,5 m² × 2 000 = 9 050
    ASSERT c.sous_total = 9050 AND c.montant_total = 9050, format('ECHEC : total calculé (%s)', c.montant_total);
    ASSERT c.numero = 'AG01-' || extract(year FROM now()) || '-000001', 'ECHEC : numéro de commande (EF-52)';
    ASSERT c.date_retrait_prevue::date = CURRENT_DATE + 3, 'ECHEC : date de retrait = plus long délai, 3 jours (EF-51)';
    ASSERT (SELECT string_agg(etiquette, ',' ORDER BY id) FROM ligne_commande WHERE commande_id = c.id) = c.numero || '-01,' || c.numero || '-02',
        'ECHEC : étiquettes des articles';
    ASSERT (SELECT count(*) FROM historique_statut_commande WHERE commande_id = c.id) = 1, 'ECHEC : historique de création';
    RAISE NOTICE 'OK : commande calculée par la base : 9 050 XAF (tarif d''agence, supplément, m²), numéro, date de retrait, étiquettes';
    BEGIN
        PERFORM commande_creer(current_setting('t.client')::bigint, jsonb_build_array(jsonb_build_object(
            'article_id', current_setting('t.chemise')::bigint, 'prestation_id', current_setting('t.lavage')::bigint, 'quantite', 1.5)));
        RAISE EXCEPTION 'ECHEC : demi-chemise acceptée';
    EXCEPTION WHEN raise_exception THEN IF SQLERRM LIKE 'ECHEC%' THEN RAISE; END IF;
    END;
    BEGIN
        PERFORM commande_creer(current_setting('t.client')::bigint, jsonb_build_array(jsonb_build_object(
            'article_id', current_setting('t.chemise')::bigint, 'prestation_id', current_setting('t.sec')::bigint, 'quantite', 1)));
        RAISE EXCEPTION 'ECHEC : commande sans prix acceptée';
    EXCEPTION WHEN raise_exception THEN IF SQLERRM LIKE 'ECHEC%' THEN RAISE; END IF;
    END;
    RAISE NOTICE 'OK : quantités et prix manquants refusés';
END $$;

-- Remise exceptionnelle : refusée au réceptionniste, accordée par le gérant avec motif (EF-54)
DO $$ BEGIN
    PERFORM commande_appliquer_remise(current_setting('t.cmd')::bigint, 'POURCENT', 10, 'Client fidèle');
    RAISE EXCEPTION 'ECHEC : le réceptionniste accorde une remise';
EXCEPTION WHEN insufficient_privilege THEN RAISE NOTICE 'OK : le réceptionniste ne peut pas accorder de remise (EF-45)';
END $$;
SELECT set_config('app.utilisateur_id', current_setting('t.gerant'), false);
SELECT commande_appliquer_remise(current_setting('t.cmd')::bigint, 'POURCENT', 10, 'Client fidèle');
DO $$ BEGIN
    ASSERT (SELECT montant_remise FROM commande WHERE id = current_setting('t.cmd')::bigint) = 905, 'ECHEC : remise de 10 %';
    ASSERT (SELECT montant_total FROM commande WHERE id = current_setting('t.cmd')::bigint) = 8145, 'ECHEC : total après remise';
    ASSERT (SELECT remise_par_id FROM commande WHERE id = current_setting('t.cmd')::bigint) = current_setting('t.gerant')::bigint,
        'ECHEC : auteur de la remise';
    RAISE NOTICE 'OK : remise de 10 %% par le gérant, total 8 145 XAF, auteur et motif tracés (EF-54)';
END $$;

-- Paiement partiel, puis lignes non modifiables (EF-53)
INSERT INTO paiement (entreprise_id, agence_id, commande_id, type_operation, montant, devise_code, moyen_paiement_id, numero_recu, utilisateur_id)
SELECT current_setting('t.ent')::bigint, current_setting('t.ag1')::bigint, current_setting('t.cmd')::bigint, 'PAIEMENT', 5000, 'XAF',
       id, NULL, current_setting('t.gerant')::bigint FROM moyen_paiement WHERE code = 'MOBILE_MONEY';
DO $$ BEGIN
    PERFORM commande_remplacer_lignes(current_setting('t.cmd')::bigint, jsonb_build_array(jsonb_build_object(
        'article_id', current_setting('t.chemise')::bigint, 'prestation_id', current_setting('t.lavage')::bigint, 'quantite', 1)));
    RAISE EXCEPTION 'ECHEC : lignes modifiées après paiement';
EXCEPTION WHEN raise_exception THEN
    IF SQLERRM LIKE 'ECHEC%' THEN RAISE; END IF;
    RAISE NOTICE 'OK : lignes non modifiables après un paiement (EF-53)';
END $$;

-- Statuts (§4.6.3) et remise au client (EF-57)
DO $$ BEGIN
    PERFORM commande_remettre(current_setting('t.cmd')::bigint);
    RAISE EXCEPTION 'ECHEC : remise d''une commande non prête';
EXCEPTION WHEN raise_exception THEN IF SQLERRM LIKE 'ECHEC%' THEN RAISE; END IF;
END $$;
DO $$ BEGIN
    UPDATE commande SET statut = 'LIVREE' WHERE id = current_setting('t.cmd')::bigint;
    RAISE EXCEPTION 'ECHEC : saut de statut accepté';
EXCEPTION WHEN raise_exception THEN
    IF SQLERRM LIKE 'ECHEC%' THEN RAISE; END IF;
    RAISE NOTICE 'OK : transitions interdites refusées par la base (en attente -> livrée)';
END $$;
SELECT commande_avancer(current_setting('t.cmd')::bigint, 'EN_TRAITEMENT');
SELECT commande_avancer(current_setting('t.cmd')::bigint, 'TERMINEE', 'Emballée');
SELECT set_config('app.utilisateur_id', current_setting('t.recep'), false);
DO $$
DECLARE v_detail text;
BEGIN
    BEGIN
        PERFORM commande_remettre(current_setting('t.cmd')::bigint);
        RAISE EXCEPTION 'ECHEC : remise avec solde sans autorisation';
    EXCEPTION WHEN raise_exception THEN
        GET STACKED DIAGNOSTICS v_detail = PG_EXCEPTION_DETAIL;
        IF SQLERRM LIKE 'ECHEC%' THEN RAISE; END IF;
        ASSERT v_detail = 'SOLDE_NON_REGLE', 'ECHEC : code SOLDE_NON_REGLE';
    END;
    BEGIN
        PERFORM commande_remettre(current_setting('t.cmd')::bigint, true, 'Paiera demain');
        RAISE EXCEPTION 'ECHEC : le réceptionniste remet avec solde';
    EXCEPTION WHEN insufficient_privilege THEN NULL;
    END;
    PERFORM set_config('app.utilisateur_id', current_setting('t.gerant'), false);
    PERFORM commande_remettre(current_setting('t.cmd')::bigint, true, 'Client connu, paiera demain');
    ASSERT (SELECT statut FROM commande WHERE id = current_setting('t.cmd')::bigint) = 'LIVREE', 'ECHEC : commande remise';
    ASSERT (SELECT count(*) FROM historique_statut_commande WHERE commande_id = current_setting('t.cmd')::bigint) = 4,
        'ECHEC : historique des statuts';
    ASSERT (SELECT commentaire FROM commande_historique_statuts(current_setting('t.cmd')::bigint) WHERE nouveau_statut = 'LIVREE')
        LIKE 'Remise avec solde de 3145%', 'ECHEC : motif de remise avec solde';
    RAISE NOTICE 'OK : remise avec solde refusée sans droit, acceptée pour le gérant avec motif ; 4 statuts historisés (EF-57)';
END $$;

-- Annulation (EF-55)
SELECT set_config('app.utilisateur_id', current_setting('t.recep'), false);
SELECT set_config('t.cmd2', commande_creer(current_setting('t.client')::bigint, jsonb_build_array(jsonb_build_object(
    'article_id', current_setting('t.chemise')::bigint, 'prestation_id', current_setting('t.lavage')::bigint, 'quantite', 1)))::text, false);
DO $$ BEGIN
    BEGIN
        PERFORM commande_annuler(current_setting('t.cmd2')::bigint, 'Erreur de saisie');
        RAISE EXCEPTION 'ECHEC : le réceptionniste annule';
    EXCEPTION WHEN insufficient_privilege THEN NULL;
    END;
    PERFORM set_config('app.utilisateur_id', current_setting('t.gerant'), false);
    PERFORM commande_annuler(current_setting('t.cmd2')::bigint, 'Erreur de saisie');
    ASSERT (SELECT statut FROM commande WHERE id = current_setting('t.cmd2')::bigint) = 'ANNULEE', 'ECHEC : annulation';
    RAISE NOTICE 'OK : annulation réservée au gérant, avec motif (EF-55)';
END $$;

-- ---------- Fusion de fiches (EF-33) ----------
SELECT set_config('app.utilisateur_id', current_setting('t.recep'), false);
SELECT set_config('t.client2', client_enregistrer(NULL, 'Dupond', 'Jean', '677 00 00 00')::text, false);
SELECT commande_creer(current_setting('t.client2')::bigint, jsonb_build_array(jsonb_build_object(
    'article_id', current_setting('t.chemise')::bigint, 'prestation_id', current_setting('t.lavage')::bigint, 'quantite', 2)));
DO $$ BEGIN
    BEGIN
        PERFORM client_fusionner(current_setting('t.client')::bigint, current_setting('t.client2')::bigint, 'Même personne');
        RAISE EXCEPTION 'ECHEC : le réceptionniste fusionne';
    EXCEPTION WHEN insufficient_privilege THEN NULL;
    END;
    PERFORM set_config('app.utilisateur_id', current_setting('t.proprio'), false);
    PERFORM client_fusionner(current_setting('t.client')::bigint, current_setting('t.client2')::bigint, 'Même personne, deux numéros');
    ASSERT (SELECT count(*) FROM commande WHERE client_id = current_setting('t.client')::bigint) = 3, 'ECHEC : commandes transférées';
    ASSERT NOT (SELECT actif FROM client WHERE id = current_setting('t.client2')::bigint), 'ECHEC : fiche absorbée désactivée';
    ASSERT (SELECT count(*) FROM journal_audit WHERE table_nom = 'client_fusion') = 1, 'ECHEC : fusion tracée';
    ASSERT (SELECT count(*) FROM client_historique(current_setting('t.client')::bigint)) = 3, 'ECHEC : historique du client (EF-34)';
    RAISE NOTICE 'OK : fusion par le propriétaire, commandes transférées, fiche désactivée, audit (EF-33, EF-34)';
END $$;

-- ---------- Articles non réclamés ----------
SELECT set_config('app.utilisateur_id', current_setting('t.gerant'), false);
SELECT set_config('t.cmd3', (SELECT id FROM commande WHERE statut = 'EN_ATTENTE' ORDER BY id DESC LIMIT 1)::text, false);
SELECT commande_avancer(current_setting('t.cmd3')::bigint, 'EN_TRAITEMENT');
SELECT commande_avancer(current_setting('t.cmd3')::bigint, 'TERMINEE');
UPDATE commande SET date_depot = now() - interval '40 days', date_retrait_prevue = now() - interval '20 days'
 WHERE id = current_setting('t.cmd3')::bigint;
SELECT set_config('app.utilisateur_id', current_setting('t.recep'), false);
DO $$ BEGIN
    ASSERT (SELECT etape FROM non_reclames_lister() WHERE commande_id = current_setting('t.cmd3')::bigint) = 'A_AVERTIR',
        'ECHEC : commande repérée « à avertir »';
    BEGIN
        PERFORM non_reclame_avertir(current_setting('t.cmd3')::bigint, 'TELEPHONE');
        RAISE EXCEPTION 'ECHEC : avertissement sans compte rendu';
    EXCEPTION WHEN raise_exception THEN IF SQLERRM LIKE 'ECHEC%' THEN RAISE; END IF;
    END;
    PERFORM non_reclame_avertir(current_setting('t.cmd3')::bigint, 'TELEPHONE', 'Joint au 677…, passera samedi');
    ASSERT (SELECT etape FROM non_reclames_lister() WHERE commande_id = current_setting('t.cmd3')::bigint) = 'EN_DELAI',
        'ECHEC : délai après avertissement';
    PERFORM set_config('app.utilisateur_id', current_setting('t.gerant'), false);
    BEGIN
        PERFORM non_reclame_decider(current_setting('t.cmd3')::bigint, 'DON', 'Pas venu', NULL, 'Orphelinat');
        RAISE EXCEPTION 'ECHEC : décision avant la fin du délai';
    EXCEPTION WHEN raise_exception THEN IF SQLERRM LIKE 'ECHEC%' THEN RAISE; END IF;
    END;
    RAISE NOTICE 'OK : commande repérée, avertissement par téléphone tracé, délai de 30 jours respecté';
END $$;
UPDATE commande_non_reclamee SET avertie_le = now() - interval '31 days' WHERE commande_id = current_setting('t.cmd3')::bigint;
DO $$
DECLARE n integer;
BEGIN
    ASSERT (SELECT etape FROM non_reclames_lister('A_DECIDER') WHERE commande_id = current_setting('t.cmd3')::bigint) = 'A_DECIDER',
        'ECHEC : commande « à décider »';
    n := generer_notifications();
    ASSERT (SELECT count(*) FROM notification WHERE type_notification = 'NON_RECLAME') >= 1, 'ECHEC : alerte au gérant';
    PERFORM set_config('app.utilisateur_id', current_setting('t.recep'), false);
    BEGIN
        PERFORM non_reclame_decider(current_setting('t.cmd3')::bigint, 'VENTE', 'Abandon', 1500);
        RAISE EXCEPTION 'ECHEC : le réceptionniste décide';
    EXCEPTION WHEN insufficient_privilege THEN NULL;
    END;
    PERFORM set_config('app.utilisateur_id', current_setting('t.gerant'), false);
    BEGIN
        PERFORM non_reclame_decider(current_setting('t.cmd3')::bigint, 'VENTE', 'Abandon');
        RAISE EXCEPTION 'ECHEC : vente sans montant';
    EXCEPTION WHEN raise_exception THEN IF SQLERRM LIKE 'ECHEC%' THEN RAISE; END IF;
    END;
    PERFORM non_reclame_decider(current_setting('t.cmd3')::bigint, 'VENTE', 'Non réclamé après avertissement', 1500);
    ASSERT (SELECT statut FROM commande WHERE id = current_setting('t.cmd3')::bigint) = 'ABANDONNEE', 'ECHEC : statut abandonnée';
    ASSERT (SELECT count(*) FROM non_reclames_decisions(now() - interval '1 day', now() + interval '1 day')) = 1, 'ECHEC : registre';
    ASSERT (SELECT count(*) FROM v_commande_en_retard WHERE id = current_setting('t.cmd3')::bigint) = 0,
        'ECHEC : une commande abandonnée n''est plus en retard';
    RAISE NOTICE 'OK : alerte « décision à prendre », décision réservée au gérant, vente tracée, commande abandonnée';
END $$;

-- ---------- Cloisonnement des nouvelles tables (CV-12) ----------
SELECT set_config('app.entreprise_id', '', false), set_config('app.agence_id', '', false),
       set_config('app.utilisateur_id', current_setting('t.plateforme'), false);
SELECT set_config('t.ent_b', plateforme_creer_entreprise('Autre Pressing M3', 'XAF', NULL, NULL, 'test.proprio.b', repeat('b', 60), 'Proprio B')::text, false);
SELECT set_config('app.entreprise_id', current_setting('t.ent_b'), false);
SELECT set_config('app.utilisateur_id', id::text, false) FROM utilisateur WHERE nom_utilisateur = 'test.proprio.b';
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM categorie_article) = 5, 'ECHEC : B voit les catégories de A';
    ASSERT (SELECT count(*) FROM supplement) = 3, 'ECHEC : B voit les suppléments de A';
    ASSERT (SELECT count(*) FROM ligne_supplement) + (SELECT count(*) FROM commande_non_reclamee)
         + (SELECT count(*) FROM compteur_client) + (SELECT count(*) FROM client) = 0, 'ECHEC : B voit des données de A';
    ASSERT (SELECT count(*) FROM client_verifier_doublons('6 99 11 22 33', 'Dupont', 'Jean')) = 0,
        'ECHEC : un doublon d''une autre entreprise est signalé';
    PERFORM client_enregistrer(NULL, 'Dupont', 'Jean', '6 99 11 22 33');   -- même téléphone, autre entreprise : accepté
    ASSERT (SELECT numero FROM client) = 'CL-000001', 'ECHEC : numérotation propre à chaque entreprise';
    RAISE NOTICE 'OK : catalogue, suppléments, non réclamés et numéros de clients cloisonnés par entreprise';
END $$;

RESET ROLE;
ROLLBACK;
\echo 'Tous les tests du Membre 3 sont passés.'
