-- =====================================================================
-- DONNÉES DE DÉMONSTRATION — base de DÉVELOPPEMENT uniquement.
-- Crée une entreprise fictive avec 2 agences, 7 comptes, des zones/tarifs de livraison,
-- des prix, des clients et des commandes
-- dans tous les états, pour pouvoir tester l'interface tout de suite.
--
--   psql -U postgres -d pressing -1 -f database/demo/donnees_demo.sql
--   (ou : .\database\installer_base.ps1 -AvecDemo)
--
-- Mot de passe de TOUS les comptes de démo : Demo2026!
-- Ne JAMAIS exécuter ce script sur une base de production.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
SET client_min_messages = warning;

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM utilisateur WHERE nom_utilisateur = 'demo.admin') THEN
        RAISE EXCEPTION 'Les données de démonstration sont déjà installées (compte demo.admin présent).';
    END IF;
END $$;

-- Administrateur de la plateforme (créé directement : c'est le tout premier compte)
INSERT INTO utilisateur (entreprise_id, nom_utilisateur, mot_de_passe_hash, nom, prenom, est_admin_plateforme, doit_changer_mot_de_passe)
VALUES (NULL, 'demo.admin', 'PBKDF2-SHA256$210000$I5blCyyLtLcV9ErJTIumPg==$sODZUewQLeWicugXOck1bhFt43gyZyy8yUgt0I/xUig=', 'Plateforme', 'Admin', true, false);

SELECT set_config('app.utilisateur_id', (SELECT id::text FROM utilisateur WHERE nom_utilisateur = 'demo.admin'), true);
SET ROLE pressing_app;
SELECT set_config('demo.ent', plateforme_creer_entreprise('Pressing Démo Douala', 'XAF', '+237 233 00 00 00', 'contact@demo.cm',
       'demo.proprio', 'PBKDF2-SHA256$210000$Q0Bd/C29r49ROs+64Vk1bg==$IEfUTNyPzcK2ChdLNJSch7n4q5LvyIyePlGfgKXYYLg=', 'Ngo Mbappe', 'Claire')::text, true);
SELECT set_config('app.entreprise_id', current_setting('demo.ent'), true);
SELECT set_config('app.utilisateur_id', (SELECT id::text FROM utilisateur WHERE nom_utilisateur = 'demo.proprio'), true);

-- Agences
SELECT set_config('demo.ag1', agence_enregistrer(NULL, 'AG01', 'Akwa', 'Boulevard de la Liberté, Akwa', '+237 699 00 00 01')::text, true);
SELECT set_config('demo.ag2', agence_enregistrer(NULL, 'AG02', 'Bonamoussadi', 'Carrefour Bonamoussadi', '+237 699 00 00 02')::text, true);

-- Zones et tarifs de livraison de démonstration (XAF), nécessaires au parcours livraison.
INSERT INTO zone_livraison (entreprise_id, agence_id, nom, description, actif)
VALUES
    (current_setting('demo.ent')::bigint, current_setting('demo.ag1')::bigint, 'Akwa et centre-ville', 'Zone de test autour de l’agence Akwa', true),
    (current_setting('demo.ent')::bigint, current_setting('demo.ag1')::bigint, 'Bonapriso et Deido', 'Zone de test sud et littoral', true)
ON CONFLICT (entreprise_id, nom) DO UPDATE
    SET agence_id = EXCLUDED.agence_id, description = EXCLUDED.description, actif = true;

INSERT INTO tarif_livraison (entreprise_id, zone_id, prix, devise_code, date_debut, seuil_gratuite)
SELECT current_setting('demo.ent')::bigint, z.id,
       CASE z.nom WHEN 'Akwa et centre-ville' THEN 1000 ELSE 1500 END,
       'XAF', CURRENT_DATE, NULL
  FROM zone_livraison z
 WHERE z.entreprise_id = current_setting('demo.ent')::bigint
   AND z.nom IN ('Akwa et centre-ville', 'Bonapriso et Deido')
   AND NOT EXISTS (
       SELECT 1 FROM tarif_livraison t
        WHERE t.zone_id = z.id AND t.devise_code = 'XAF'
          AND t.date_debut <= CURRENT_DATE AND (t.date_fin IS NULL OR t.date_fin >= CURRENT_DATE)
   );

-- Employés (mot de passe définitif : pas de changement obligatoire à la première connexion)
SELECT employe_creer('demo.gerant',  'PBKDF2-SHA256$210000$QV3aizlYMeCtQMws/HHapg==$f6LJRnwcOgPTyz1kK/atRKpjNlNjkb9cinW9PVu44Dk=',  'Essomba', 'Paul',   NULL, NULL, current_setting('demo.ag1')::bigint, role_systeme('GERANT'));
SELECT employe_creer('demo.recep',   'PBKDF2-SHA256$210000$kjLgtTTvatKEtOWk+0Rmrw==$x0CNzV+GQchVDxWwk4RAGafhCvz/0kGwCyk5LjJj7h8=',   'Fotso',   'Aline',  NULL, NULL, current_setting('demo.ag1')::bigint, role_systeme('RECEPTIONNISTE'));
SELECT employe_creer('demo.atelier', 'PBKDF2-SHA256$210000$6mpDaOdj4x5mSPf64xGnCQ==$McNh2JUY9LfoCO2Sh7Od7EMIXWt//YkFmzB5FI/UDRk=', 'Manga',   'Eric',   NULL, NULL, current_setting('demo.ag1')::bigint, role_systeme('AGENT_PRODUCTION'));
SELECT employe_creer('demo.caisse',  'PBKDF2-SHA256$210000$ovkYq4zzsmhJYsPj3UMHTw==$40QJ+sj9lmrFhDyhXJFV7gG+FHV5qbHm9p9z5Q2RKJg=',  'Tchoua',  'Brice',  NULL, NULL, current_setting('demo.ag1')::bigint, role_systeme('CAISSIER'));
SELECT set_config('demo.livreur_user', employe_creer('demo.livreur', 'PBKDF2-SHA256$210000$QV3aizlYMeCtQMws/HHapg==$f6LJRnwcOgPTyz1kK/atRKpjNlNjkb9cinW9PVu44Dk=', 'Moussa', 'David', 'livreur.demo@example.cm', '+237 690 00 00 05', current_setting('demo.ag1')::bigint, role_systeme('LIVREUR'))::text, true);
INSERT INTO livreur (entreprise_id, nom, email, telephone, moyen_transport, utilisateur_id)
VALUES (current_setting('demo.ent')::bigint, 'Moussa David', 'livreur.demo@example.cm', '+237 690 00 00 05', 'MOTO', current_setting('demo.livreur_user')::bigint);
INSERT INTO livreur_agence (livreur_id, agence_id)
SELECT id, current_setting('demo.ag1')::bigint FROM livreur
 WHERE utilisateur_id = current_setting('demo.livreur_user')::bigint;
RESET ROLE;
UPDATE utilisateur SET doit_changer_mot_de_passe = false WHERE nom_utilisateur LIKE 'demo.%';
SET ROLE pressing_app;

-- Prix de l'entreprise (XAF) : article × prestation
DO $$
DECLARE
    v record;
BEGIN
    FOR v IN
        SELECT a.id AS article, p.id AS prestation, x.prix
          FROM (VALUES
                ('Chemise', 'Lavage classique', 500),  ('Chemise', 'Repassage', 300),  ('Chemise', 'Lavage et repassage', 700),
                ('Chemise', 'Nettoyage à sec', 1000),
                ('Pantalon', 'Lavage classique', 600), ('Pantalon', 'Repassage', 300), ('Pantalon', 'Lavage et repassage', 800),
                ('Pantalon', 'Nettoyage à sec', 1200),
                ('Veste', 'Nettoyage à sec', 2000),    ('Veste', 'Repassage', 700),
                ('Costume', 'Nettoyage à sec', 3500),  ('Costume', 'Repassage', 1500),
                ('Robe', 'Lavage et repassage', 1200), ('Robe', 'Nettoyage à sec', 2500),
                ('Jupe', 'Lavage et repassage', 800),  ('Jupe', 'Nettoyage à sec', 1500),
                ('Drap', 'Lavage et repassage', 1000), ('Couette', 'Lavage classique', 4000),
                ('Rideau', 'Lavage classique', 1500),  ('Tapis', 'Nettoyage à sec', 2500)
               ) AS x(article, prestation, prix)
          JOIN article a ON a.nom = x.article
          JOIN prestation p ON p.nom = x.prestation
    LOOP
        PERFORM tarif_definir(v.article, v.prestation, NULL, v.prix);
    END LOOP;
    -- Prix propre à l'agence de Bonamoussadi (EF-42)
    PERFORM tarif_definir((SELECT id FROM article WHERE nom = 'Chemise'), (SELECT id FROM prestation WHERE nom = 'Lavage et repassage'),
                          current_setting('demo.ag2')::bigint, 650);
END $$;
UPDATE prestation SET delai_jours = d.j FROM (VALUES ('Lavage classique', 2), ('Repassage', 1), ('Lavage et repassage', 3), ('Nettoyage à sec', 4)) AS d(nom, j)
 WHERE prestation.nom = d.nom;

-- Clients et commandes, saisis par la réceptionniste d'Akwa
SELECT set_config('app.utilisateur_id', (SELECT id::text FROM utilisateur WHERE nom_utilisateur = 'demo.recep'), true);
SELECT set_config('app.agence_id', current_setting('demo.ag1'), true);

SELECT set_config('demo.c1', client_enregistrer(NULL, 'Kamga', 'Jean',     '699 11 22 33', 'Akwa, rue Joss', 'jean.kamga@example.cm', true, 'Pas d''amidon')::text, true);
SELECT set_config('demo.c2', client_enregistrer(NULL, 'Ngo Bassa', 'Marie', '677 45 67 89', 'Bonapriso')::text, true);
SELECT set_config('demo.c3', client_enregistrer(NULL, 'Mballa', 'Serge',    '655 12 34 56', NULL, NULL, false, NULL, true)::text, true);
SELECT set_config('demo.c4', client_enregistrer(NULL, 'Tchinda', 'Rose',    '691 98 76 54', 'Deido', 'rose.t@example.cm', true)::text, true);
SELECT client_enregistrer(NULL, 'Abena', 'Lucie', '670 00 11 22');

CREATE TEMP TABLE demo_cmd (n int, id bigint) ON COMMIT DROP;
DO $$
DECLARE
    f_ligne CONSTANT text := '{"article_id": %s, "prestation_id": %s, "quantite": %s}';
    c1 bigint := current_setting('demo.c1')::bigint;  c2 bigint := current_setting('demo.c2')::bigint;
    c3 bigint := current_setting('demo.c3')::bigint;  c4 bigint := current_setting('demo.c4')::bigint;
    chemise bigint := (SELECT id FROM article WHERE nom = 'Chemise');   pantalon bigint := (SELECT id FROM article WHERE nom = 'Pantalon');
    costume bigint := (SELECT id FROM article WHERE nom = 'Costume');   robe bigint := (SELECT id FROM article WHERE nom = 'Robe');
    tapis bigint := (SELECT id FROM article WHERE nom = 'Tapis');       couette bigint := (SELECT id FROM article WHERE nom = 'Couette');
    lr bigint := (SELECT id FROM prestation WHERE nom = 'Lavage et repassage');
    sec bigint := (SELECT id FROM prestation WHERE nom = 'Nettoyage à sec');
    lav bigint := (SELECT id FROM prestation WHERE nom = 'Lavage classique');
BEGIN
    INSERT INTO demo_cmd VALUES
      (1, commande_creer(c1, format('[' || f_ligne || ',' || f_ligne || ']', chemise, lr, 5, pantalon, lr, 2)::jsonb)),
      (2, commande_creer(c2, format('[' || f_ligne || ']', robe, sec, 1)::jsonb, NULL, 'AGENCE', 'Robe de soirée, tache au col')),
      (3, commande_creer(c3, format('[' || f_ligne || ',' || f_ligne || ']', costume, sec, 1, chemise, lr, 3)::jsonb)),
      (4, commande_creer(c4, format('[' || f_ligne || ']', tapis, sec, 4.5)::jsonb)),
      (5, commande_creer(c1, format('[' || f_ligne || ']', couette, lav, 1)::jsonb)),
      (6, commande_creer(c2, format('[' || f_ligne || ']', chemise, lr, 2)::jsonb)),
      (7, commande_creer(c3, format('[' || f_ligne || ']', pantalon, sec, 2)::jsonb));
END $$;

-- États : 1 en attente, 2 en traitement, 3 prête, 4 prête, 5 annulée, 6 et 7 prêtes depuis longtemps (non réclamées)
SELECT set_config('app.utilisateur_id', (SELECT id::text FROM utilisateur WHERE nom_utilisateur = 'demo.gerant'), true);
SELECT commande_avancer(id, 'EN_TRAITEMENT') FROM demo_cmd WHERE n IN (2, 3, 4, 6, 7);
SELECT commande_avancer(id, 'TERMINEE') FROM demo_cmd WHERE n IN (3, 4, 6, 7);
SELECT commande_annuler(id, 'Le client a changé d''avis') FROM demo_cmd WHERE n = 5;
SELECT commande_appliquer_remise(id, 'POURCENT', 10, 'Client régulier : geste commercial') FROM demo_cmd WHERE n = 3;
RESET ROLE;

-- Vieillir les commandes 6 et 7 pour l'écran « Articles non réclamés »
UPDATE commande SET date_depot = now() - interval '70 days', date_retrait_prevue = now() - interval '67 days'
 WHERE id = (SELECT id FROM demo_cmd WHERE n = 6);
UPDATE commande SET date_depot = now() - interval '30 days', date_retrait_prevue = now() - interval '25 days'
 WHERE id = (SELECT id FROM demo_cmd WHERE n = 7);

-- La commande 6 a reçu son dernier avertissement il y a 40 jours : le délai est écoulé, décision à prendre.
SET ROLE pressing_app;
SELECT non_reclame_avertir(id, 'TELEPHONE', 'Joint au 677 45 67 89, devait passer la semaine suivante') FROM demo_cmd WHERE n = 6;
RESET ROLE;
UPDATE commande_non_reclamee SET avertie_le = now() - interval '40 days' WHERE commande_id = (SELECT id FROM demo_cmd WHERE n = 6);

SELECT 'Données de démonstration installées. Connexion : demo.proprio, demo.gerant, demo.recep, demo.atelier, demo.caisse, demo.livreur ou demo.admin — mot de passe Demo2026!' AS resultat;
