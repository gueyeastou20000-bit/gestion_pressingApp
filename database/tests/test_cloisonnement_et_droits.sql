-- =====================================================================
-- Tests automatisés : cloisonnement des entreprises (CV-12), droits (EF-10, EF-11),
-- notifications (EF-130 à EF-132) et rapports (EF-150).
--
-- À lancer en tant que postgres sur une base à jour (toutes les migrations) :
--   psql -U postgres -d pressing -v ON_ERROR_STOP=1 -f database/tests/test_cloisonnement_et_droits.sql
-- Tout se passe dans une transaction annulée à la fin : la base n'est pas modifiée.
-- Chaque contrôle affiche « OK : ... » ; le premier échec arrête le script avec « ECHEC : ... ».
-- =====================================================================
\set ON_ERROR_STOP 1
-- Les fichiers sont en UTF-8 (accents) : indispensable sous Windows, où psql suppose sinon WIN1252
SET client_encoding = 'UTF8';
SET client_min_messages = notice;
BEGIN;

-- Préparation : un administrateur plateforme (seul postgres peut le créer)
INSERT INTO utilisateur (entreprise_id, nom_utilisateur, mot_de_passe_hash, nom, est_admin_plateforme, doit_changer_mot_de_passe)
VALUES (NULL, 'test.plateforme', repeat('x', 60), 'Plateforme', true, false);
INSERT INTO utilisateur_role (utilisateur_id, role_id)
SELECT u.id, role_systeme('ADMIN_PLATEFORME') FROM utilisateur u WHERE u.nom_utilisateur = 'test.plateforme';
SELECT set_config('test.plateforme', id::text, false) FROM utilisateur WHERE nom_utilisateur = 'test.plateforme';

-- À partir d'ici, on agit avec le compte de l'application : la sécurité au niveau des lignes s'applique.
SET ROLE pressing_app;

-- ---------- Plateforme : création de deux entreprises ----------
SELECT set_config('app.entreprise_id', '', false), set_config('app.utilisateur_id', current_setting('test.plateforme'), false);
SELECT set_config('test.ent_a', plateforme_creer_entreprise('Pressing A Test', 'XAF', NULL, NULL, 'test.proprio.a', repeat('a', 60), 'Proprio A')::text, false);
SELECT set_config('test.ent_b', plateforme_creer_entreprise('Pressing B Test', 'XAF', NULL, NULL, 'test.proprio.b', repeat('b', 60), 'Proprio B')::text, false);
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM plateforme_lister_entreprises() WHERE nom LIKE 'Pressing _ Test') = 2, 'ECHEC : la plateforme liste ses entreprises';
    ASSERT (SELECT count(*) FROM client) = 0, 'ECHEC : la plateforme ne voit aucune donnée métier';
    RAISE NOTICE 'OK : la plateforme crée et liste les entreprises sans voir leurs données (RG-02)';
END $$;

-- Identifiants des propriétaires (lecture permise dans le contexte de chaque entreprise)
SELECT set_config('app.entreprise_id', current_setting('test.ent_a'), false);
SELECT set_config('test.proprio_a', id::text, false) FROM utilisateur WHERE nom_utilisateur = 'test.proprio.a';
SELECT set_config('app.entreprise_id', current_setting('test.ent_b'), false);
SELECT set_config('test.proprio_b', id::text, false) FROM utilisateur WHERE nom_utilisateur = 'test.proprio.b';

-- ---------- Entreprise A : agences, employé, client, commande ----------
SELECT set_config('app.entreprise_id', current_setting('test.ent_a'), false),
       set_config('app.utilisateur_id', current_setting('test.proprio_a'), false);
SELECT set_config('test.ag1', agence_enregistrer(NULL, 'AG01', 'A - Centre')::text, false);
SELECT set_config('test.ag2', agence_enregistrer(NULL, 'AG02', 'A - Marché')::text, false);
SELECT set_config('test.gerant', employe_creer('test.gerant.a', repeat('g', 60), 'Gérant', 'Paul', NULL, NULL,
       current_setting('test.ag1')::bigint, role_systeme('GERANT'))::text, false);
INSERT INTO client (entreprise_id, nom, telephone, agence_creation_id)
VALUES (current_setting('test.ent_a')::bigint, 'Client A', '690000001', current_setting('test.ag1')::bigint);
SELECT set_config('test.client_a', id::text, false) FROM client WHERE nom = 'Client A';
INSERT INTO commande (entreprise_id, agence_id, numero, client_id, devise_code, date_retrait_prevue)
VALUES (current_setting('test.ent_a')::bigint, current_setting('test.ag1')::bigint,
        generer_numero_commande(current_setting('test.ag1')::bigint), current_setting('test.client_a')::bigint, 'XAF', now() + interval '1 day');
SELECT set_config('test.cmd_a', id::text, false) FROM commande WHERE client_id = current_setting('test.client_a')::bigint;
INSERT INTO ligne_commande (entreprise_id, commande_id, article_id, prestation_id, designation_article, designation_prestation, quantite, prix_unitaire)
SELECT current_setting('test.ent_a')::bigint, current_setting('test.cmd_a')::bigint,
       (SELECT id FROM article ORDER BY ordre_affichage LIMIT 1), (SELECT id FROM prestation ORDER BY ordre_affichage LIMIT 1),
       'Chemise', 'Lavage', 2, 1500;
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM agence) = 2, 'ECHEC : A voit ses 2 agences';
    ASSERT (SELECT montant_total FROM commande WHERE id = current_setting('test.cmd_a')::bigint) = 3000, 'ECHEC : total de la commande';
    RAISE NOTICE 'OK : le propriétaire crée agences, employé, client et commande';
END $$;

-- ---------- CV-12 : l'entreprise B ne voit ni ne modifie rien de A ----------
SELECT set_config('app.entreprise_id', current_setting('test.ent_b'), false),
       set_config('app.utilisateur_id', current_setting('test.proprio_b'), false);
DO $$
DECLARE n integer;
BEGIN
    ASSERT (SELECT count(*) FROM client) = 0, 'ECHEC : B voit des clients de A';
    ASSERT (SELECT count(*) FROM commande) = 0, 'ECHEC : B voit des commandes de A';
    ASSERT (SELECT count(*) FROM ligne_commande) = 0, 'ECHEC : B voit des lignes de A';
    ASSERT (SELECT count(*) FROM agence) = 0, 'ECHEC : B voit des agences de A';
    ASSERT (SELECT count(*) FROM utilisateur) = 1, 'ECHEC : B voit des utilisateurs de A';
    ASSERT (SELECT count(*) FROM entreprise) = 1, 'ECHEC : B voit d''autres entreprises';
    ASSERT (SELECT count(*) FROM v_commande_solde) = 0, 'ECHEC : la vue v_commande_solde laisse passer A';
    ASSERT (SELECT count(*) FROM journal_audit WHERE entreprise_id = current_setting('test.ent_a')::bigint) = 0, 'ECHEC : B lit l''audit de A';
    ASSERT (SELECT count(*) FROM compteur_commande) = 0, 'ECHEC : B voit les compteurs de A';
    UPDATE client SET nom = 'Piraté' WHERE id = current_setting('test.client_a')::bigint;
    GET DIAGNOSTICS n = ROW_COUNT;
    ASSERT n = 0, 'ECHEC : B modifie un client de A';
    RAISE NOTICE 'OK : B ne voit et ne modifie aucune donnée de A (lecture, vues, audit, mise à jour)';
END $$;
DO $$ BEGIN
    INSERT INTO client (entreprise_id, nom, telephone) VALUES (current_setting('test.ent_a')::bigint, 'Intrus', '600');
    RAISE EXCEPTION 'ECHEC : B a inséré un client dans A';
EXCEPTION WHEN insufficient_privilege THEN RAISE NOTICE 'OK : B ne peut pas écrire dans A (refus de la base)';
END $$;
DO $$ BEGIN
    PERFORM role_attribuer(current_setting('test.gerant')::bigint, role_systeme('CAISSIER'), current_setting('test.ag1')::bigint);
    RAISE EXCEPTION 'ECHEC : B attribue un rôle à un employé de A';
EXCEPTION WHEN OTHERS THEN
    IF SQLERRM LIKE 'ECHEC%' THEN RAISE; END IF;
    RAISE NOTICE 'OK : B ne peut pas attribuer de rôle à un employé de A';
END $$;

-- Sans contexte : rien n'est visible
SELECT set_config('app.entreprise_id', '', false);
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM client) + (SELECT count(*) FROM commande) + (SELECT count(*) FROM agence) = 0,
        'ECHEC : des données sont visibles sans entreprise';
    RAISE NOTICE 'OK : sans entreprise dans la session, aucune donnée n''est visible';
END $$;

-- ---------- Droits du gérant de AG01 (EF-11, RG-04) ----------
SELECT set_config('app.entreprise_id', current_setting('test.ent_a'), false),
       set_config('app.utilisateur_id', current_setting('test.gerant'), false);
SELECT set_config('test.recep', employe_creer('test.recep.a', repeat('r', 60), 'Récep', 'Awa', NULL, NULL,
       current_setting('test.ag1')::bigint, role_systeme('RECEPTIONNISTE'))::text, false);
DO $$ BEGIN
    ASSERT current_setting('test.recep') <> '', 'ECHEC : le gérant crée un réceptionniste dans son agence';
    RAISE NOTICE 'OK : le gérant crée un réceptionniste dans son agence';
END $$;
DO $$ BEGIN
    PERFORM employe_creer('test.livreur.a', repeat('l', 60), 'Livreur', NULL, NULL, NULL,
        current_setting('test.ag1')::bigint, role_systeme('LIVREUR'));
    RAISE EXCEPTION 'ECHEC : le gérant accorde des droits qu''il n''a pas';
EXCEPTION WHEN OTHERS THEN
    IF SQLERRM LIKE 'ECHEC%' THEN RAISE; END IF;
    RAISE NOTICE 'OK : le gérant ne peut pas accorder un droit qu''il n''a pas (EF-11) : %', SQLERRM;
END $$;
DO $$ BEGIN
    PERFORM employe_creer('test.recep.b', repeat('r', 60), 'Récep', NULL, NULL, NULL,
        current_setting('test.ag2')::bigint, role_systeme('RECEPTIONNISTE'));
    RAISE EXCEPTION 'ECHEC : le gérant crée un employé dans une agence qui n''est pas la sienne';
EXCEPTION WHEN OTHERS THEN
    IF SQLERRM LIKE 'ECHEC%' THEN RAISE; END IF;
    RAISE NOTICE 'OK : le gérant ne gère pas les employés d''une autre agence';
END $$;
DO $$ BEGIN
    PERFORM agence_enregistrer(NULL, 'AG09', 'Agence pirate');
    RAISE EXCEPTION 'ECHEC : le gérant crée une agence';
EXCEPTION WHEN insufficient_privilege THEN RAISE NOTICE 'OK : le gérant ne peut pas créer d''agence';
END $$;
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM employes_lister(current_setting('test.ag1')::bigint)) = 2, 'ECHEC : liste des employés de AG01';
    RAISE NOTICE 'OK : le gérant liste les employés de son agence';
END $$;

-- ---------- Mots de passe ----------
DO $$ BEGIN
    PERFORM auth_changer_mot_de_passe(current_setting('test.recep')::bigint, repeat('z', 60));
    RAISE EXCEPTION 'ECHEC : le gérant change le mot de passe d''un autre compte';
EXCEPTION WHEN insufficient_privilege THEN RAISE NOTICE 'OK : on ne change que son propre mot de passe';
END $$;
DO $$ BEGIN
    PERFORM auth_reinitialiser_mot_de_passe(current_setting('test.recep')::bigint, repeat('z', 60));
    RAISE EXCEPTION 'ECHEC : réinitialisation directe sans contrôle des droits';
EXCEPTION WHEN insufficient_privilege THEN RAISE NOTICE 'OK : la réinitialisation directe est fermée à l''application';
END $$;
DO $$ BEGIN
    PERFORM employe_reinitialiser_mot_de_passe(current_setting('test.recep')::bigint, repeat('n', 60));
    PERFORM set_config('app.entreprise_id', current_setting('test.ent_b'), false);
    PERFORM set_config('app.utilisateur_id', current_setting('test.proprio_b'), false);
    BEGIN
        PERFORM employe_reinitialiser_mot_de_passe(current_setting('test.recep')::bigint, repeat('p', 60));
        RAISE EXCEPTION 'ECHEC : B réinitialise le mot de passe d''un employé de A';
    EXCEPTION WHEN raise_exception THEN
        IF SQLERRM LIKE 'ECHEC%' THEN RAISE; END IF;
    END;
    PERFORM set_config('app.entreprise_id', current_setting('test.ent_a'), false);
    PERFORM set_config('app.utilisateur_id', current_setting('test.gerant'), false);
    RAISE NOTICE 'OK : le gérant réinitialise le mot de passe de son employé ; une autre entreprise ne le peut pas';
END $$;

-- ---------- Notifications ----------
UPDATE commande SET statut = 'EN_TRAITEMENT' WHERE id = current_setting('test.cmd_a')::bigint;
UPDATE commande SET statut = 'TERMINEE' WHERE id = current_setting('test.cmd_a')::bigint;
SELECT set_config('app.utilisateur_id', current_setting('test.recep'), false);
DO $$ BEGIN
    ASSERT notifications_non_lues(current_setting('test.ag1')::bigint) >= 1, 'ECHEC : le réceptionniste reçoit « commande prête »';
    ASSERT notifications_non_lues(current_setting('test.ag2')::bigint) = 0, 'ECHEC : notification hors de l''agence';
    PERFORM notifications_tout_marquer_lues(current_setting('test.ag1')::bigint);
    ASSERT notifications_non_lues(current_setting('test.ag1')::bigint) = 0, 'ECHEC : marquage comme lu';
    RAISE NOTICE 'OK : notification « commande prête » visible dans l''agence, compteur et marquage comme lu';
END $$;
DO $$
DECLARE n integer;
BEGIN
    n := generer_notifications();
    ASSERT (SELECT count(*) FROM notification WHERE type_notification = 'PAIEMENT_INCOMPLET') = 1, 'ECHEC : paiement incomplet détecté';
    ASSERT generer_notifications() = 0, 'ECHEC : generer_notifications crée des doublons';
    RAISE NOTICE 'OK : contrôles périodiques sans doublon (% notification(s) créée(s))', n;
END $$;

-- Livraison affectée (au livreur) puis confirmée (au gérant), et échec d'e-mail (au propriétaire)
SELECT set_config('app.utilisateur_id', current_setting('test.proprio_a'), false);
SELECT set_config('test.livreur_user', employe_creer('test.livreur.a', repeat('l', 60), 'Livreur', 'Jean', NULL, NULL,
       current_setting('test.ag1')::bigint, role_systeme('LIVREUR'))::text, false);
INSERT INTO zone_livraison (entreprise_id, nom) VALUES (current_setting('test.ent_a')::bigint, 'Centre-ville');
INSERT INTO tarif_livraison (entreprise_id, zone_id, prix, devise_code)
SELECT current_setting('test.ent_a')::bigint, id, 1000, 'XAF' FROM zone_livraison WHERE nom = 'Centre-ville';
INSERT INTO livreur (entreprise_id, nom, email, utilisateur_id)
VALUES (current_setting('test.ent_a')::bigint, 'Jean Livreur', 'jean@example.cm', current_setting('test.livreur_user')::bigint);
INSERT INTO livreur_agence (livreur_id, agence_id)
SELECT id, current_setting('test.ag1')::bigint FROM livreur WHERE nom = 'Jean Livreur';
SELECT set_config('test.livraison', demander_livraison(current_setting('test.cmd_a')::bigint,
       (SELECT id FROM zone_livraison WHERE nom = 'Centre-ville'), 'Rue 1')::text, false);
SELECT assigner_livreur(current_setting('test.livraison')::bigint, (SELECT id FROM livreur WHERE nom = 'Jean Livreur'));
SELECT signaler_echec_livraison(current_setting('test.livraison')::bigint, 'CLIENT_ABSENT');
INSERT INTO email_sortant (entreprise_id, type_email, destinataire_email, donnees)
VALUES (current_setting('test.ent_a')::bigint, 'COMMANDE_PRETE', 'x@example.cm', '{}');
UPDATE email_sortant SET statut = 'ECHEC', tentatives = 5, derniere_erreur = 'SMTP injoignable'
 WHERE destinataire_email = 'x@example.cm';
DO $$ BEGIN
    PERFORM set_config('app.utilisateur_id', current_setting('test.livreur_user'), false);
    ASSERT (SELECT count(*) FROM notifications_lister(current_setting('test.ag1')::bigint)
             WHERE type_notification = 'LIVRAISON_AFFECTEE') = 1, 'ECHEC : le livreur est prévenu de son affectation';
    PERFORM set_config('app.utilisateur_id', current_setting('test.gerant'), false);
    ASSERT (SELECT count(*) FROM notifications_lister(current_setting('test.ag1')::bigint)
             WHERE type_notification = 'LIVRAISON_ECHEC') = 1, 'ECHEC : le gérant est prévenu de l''échec de livraison';
    ASSERT (SELECT count(*) FROM notifications_lister(current_setting('test.ag1')::bigint)
             WHERE type_notification = 'LIVRAISON_AFFECTEE') = 0, 'ECHEC : le gérant voit une notification du livreur';
    ASSERT (SELECT count(*) FROM notifications_lister(current_setting('test.ag1')::bigint)
             WHERE type_notification = 'EMAIL_ECHEC') = 0, 'ECHEC : le gérant voit une alerte réservée au propriétaire';
    PERFORM set_config('app.utilisateur_id', current_setting('test.proprio_a'), false);
    ASSERT (SELECT count(*) FROM notifications_lister(NULL) WHERE type_notification = 'EMAIL_ECHEC') = 1,
        'ECHEC : le propriétaire est prévenu de l''échec d''e-mail (EF-142)';
    RAISE NOTICE 'OK : notifications ciblées (livreur, rôle Gérant de l''agence, propriétaire)';
END $$;

-- ---------- Rapports ----------
SELECT set_config('app.utilisateur_id', current_setting('test.recep'), false);
DO $$ BEGIN
    PERFORM * FROM rapport_chiffre_affaires(now() - interval '1 day', now() + interval '1 day', current_setting('test.ag1')::bigint);
    RAISE EXCEPTION 'ECHEC : le réceptionniste lit un rapport';
EXCEPTION WHEN insufficient_privilege THEN RAISE NOTICE 'OK : le réceptionniste n''a pas accès aux rapports';
END $$;
SELECT set_config('app.utilisateur_id', current_setting('test.gerant'), false);
DO $$ BEGIN
    ASSERT (SELECT sum(chiffre_affaires) FROM rapport_chiffre_affaires(now() - interval '1 day', now() + interval '1 day',
            current_setting('test.ag1')::bigint)) = 3000, 'ECHEC : chiffre d''affaires de AG01';
    ASSERT (SELECT count(*) FROM rapport_soldes_clients(current_setting('test.ag1')::bigint)) = 1, 'ECHEC : soldes clients';
    RAISE NOTICE 'OK : le gérant lit les rapports de son agence';
END $$;
DO $$ BEGIN
    PERFORM * FROM rapport_chiffre_affaires(now() - interval '1 day', now() + interval '1 day', NULL);
    RAISE EXCEPTION 'ECHEC : le gérant lit le rapport consolidé';
EXCEPTION WHEN insufficient_privilege THEN RAISE NOTICE 'OK : le rapport consolidé est réservé au propriétaire (EF-150)';
END $$;
SELECT set_config('app.utilisateur_id', current_setting('test.proprio_a'), false);
DO $$ BEGIN
    ASSERT (SELECT count(*) FROM rapport_activite_commandes(now() - interval '1 day', now() + interval '1 day')) = 2,
        'ECHEC : activité consolidée (2 agences)';
    ASSERT (SELECT count(*) FROM rapport_performance_agences(now() - interval '1 day', now() + interval '1 day')) = 1,
        'ECHEC : performance des agences';
    PERFORM * FROM rapport_encaissements(now() - interval '1 day', now() + interval '1 day');
    PERFORM * FROM rapport_benefice(now() - interval '1 day', now() + interval '1 day');
    PERFORM * FROM rapport_depenses(now() - interval '1 day', now() + interval '1 day');
    PERFORM * FROM rapport_performance_livreurs(now() - interval '1 day', now() + interval '1 day');
    RAISE NOTICE 'OK : le propriétaire lit les rapports consolidés';
END $$;

RESET ROLE;
ROLLBACK;
\echo 'Tous les tests sont passés.'
