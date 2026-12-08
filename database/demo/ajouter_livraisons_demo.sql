-- Ajout du jeu de données livraison à une base de démonstration déjà installée.
-- Base de développement uniquement. Exécuter avec :
-- psql -U postgres -d pressing -v ON_ERROR_STOP=1 -f database/demo/ajouter_livraisons_demo.sql
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';

-- Les identifiants sont lus avant SET ROLE : sinon la RLS masque les comptes
-- et l’entreprise n’est pas encore connue pour établir le contexte.
SELECT set_config('demo.ent', COALESCE((SELECT entreprise_id::text FROM utilisateur WHERE nom_utilisateur = 'demo.proprio' AND entreprise_id IS NOT NULL), ''), true);
SELECT set_config('demo.ag1', COALESCE((SELECT id::text FROM agence
    WHERE entreprise_id = NULLIF(current_setting('demo.ent'), '')::bigint
      AND (code = 'AG01' OR nom = 'Akwa')
    ORDER BY CASE WHEN code = 'AG01' THEN 0 ELSE 1 END, id
    LIMIT 1), ''), true);

DO $$
BEGIN
    IF NULLIF(current_setting('demo.ent', true), '') IS NULL THEN
        RAISE EXCEPTION 'demo.proprio est introuvable ou ne possède aucune entreprise : chargez d’abord donnees_demo.sql';
    END IF;
    IF NULLIF(current_setting('demo.ag1', true), '') IS NULL THEN
        RAISE EXCEPTION 'Agence AG01/Akwa introuvable pour demo.proprio : chargez d’abord donnees_demo.sql';
    END IF;
END $$;

SELECT set_config('app.entreprise_id', current_setting('demo.ent'), true);
SELECT set_config('app.utilisateur_id', (SELECT id::text FROM utilisateur WHERE nom_utilisateur = 'demo.proprio'), true);
SELECT set_config('app.agence_id', current_setting('demo.ag1'), true);
SET ROLE pressing_app;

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

DO $$
DECLARE
    v_user bigint;
    v_livreur bigint;
BEGIN
    SELECT id INTO v_user FROM utilisateur WHERE nom_utilisateur = 'demo.livreur';
    IF v_user IS NULL THEN
        v_user := employe_creer(
            'demo.livreur',
            'PBKDF2-SHA256$210000$QV3aizlYMeCtQMws/HHapg==$f6LJRnwcOgPTyz1kK/atRKpjNlNjkb9cinW9PVu44Dk=',
            'Moussa', 'David', 'livreur.demo@example.cm', '+237 690 00 00 05',
            current_setting('demo.ag1')::bigint, role_systeme('LIVREUR'));
    END IF;

    SELECT id INTO v_livreur FROM livreur WHERE utilisateur_id = v_user;
    IF v_livreur IS NULL THEN
        INSERT INTO livreur (entreprise_id, nom, email, telephone, moyen_transport, utilisateur_id)
        VALUES (current_setting('demo.ent')::bigint, 'Moussa David', 'livreur.demo@example.cm', '+237 690 00 00 05', 'MOTO', v_user)
        RETURNING id INTO v_livreur;
    END IF;
    INSERT INTO livreur_agence (livreur_id, agence_id)
    VALUES (v_livreur, current_setting('demo.ag1')::bigint)
    ON CONFLICT DO NOTHING;
END $$;

UPDATE utilisateur SET doit_changer_mot_de_passe = false WHERE nom_utilisateur = 'demo.livreur';
RESET ROLE;
SELECT 'Zones, tarifs et livreur de démonstration ajoutés.' AS resultat;
