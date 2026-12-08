-- =====================================================================
-- Migration 007 : catalogue des articles, prestations, tarifs et suppléments
-- Auteur : Membre 3         Branche : feature/clients-commandes
-- Références CDC : §4.5.1, EF-40 à EF-45
--
--   - catégories d'articles et unité (pièce, m², kg) ; délai standard des prestations (EF-51) ;
--   - suppléments en montant fixe ou en pourcentage (urgence, détachage, tissu délicat) ;
--   - tarif d'agence prioritaire sur le tarif d'entreprise (EF-42) ;
--   - un changement de prix crée un nouveau tarif et clôture l'ancien (EF-43), historique (EF-44).
--   Les valeurs de départ (catégories, délais, suppléments) sont des propositions modifiables.
-- =====================================================================

-- ---------------------------------------------------------------------
-- 1. Structure
-- ---------------------------------------------------------------------
CREATE TABLE public.categorie_article (
    id            bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    entreprise_id bigint NOT NULL REFERENCES entreprise(id),
    nom           varchar(100) NOT NULL,
    ordre         integer NOT NULL DEFAULT 0,
    actif         boolean NOT NULL DEFAULT true
);
CREATE UNIQUE INDEX ux_categorie_nom ON public.categorie_article (entreprise_id, lower(nom));

ALTER TABLE article ADD COLUMN categorie_id bigint REFERENCES categorie_article(id);
ALTER TABLE article ADD COLUMN unite varchar(5) NOT NULL DEFAULT 'PIECE' CHECK (unite IN ('PIECE', 'M2', 'KG'));
ALTER TABLE prestation ADD COLUMN delai_jours integer CHECK (delai_jours IS NULL OR delai_jours >= 0);

CREATE TABLE public.supplement (
    id            bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    entreprise_id bigint NOT NULL REFERENCES entreprise(id),
    nom           varchar(100) NOT NULL,
    type_valeur   varchar(8) NOT NULL CHECK (type_valeur IN ('FIXE', 'POURCENT')),
    valeur        numeric(14,2) NOT NULL CHECK (valeur > 0),
    ordre         integer NOT NULL DEFAULT 0,
    actif         boolean NOT NULL DEFAULT true,
    cree_le       timestamptz NOT NULL DEFAULT now(),
    CHECK (type_valeur <> 'POURCENT' OR valeur <= 200)
);
CREATE UNIQUE INDEX ux_supplement_nom ON public.supplement (entreprise_id, lower(nom));

-- Quantité décimale pour les articles au m² ou au kg ; total de ligne avec les suppléments (§4.6.2)
ALTER TABLE ligne_commande DROP COLUMN total_ligne;
ALTER TABLE ligne_commande ALTER COLUMN quantite TYPE numeric(10,2);
ALTER TABLE ligne_commande ADD COLUMN montant_supplements numeric(14,2) NOT NULL DEFAULT 0 CHECK (montant_supplements >= 0);
ALTER TABLE ligne_commande ADD COLUMN total_ligne numeric(14,2)
    GENERATED ALWAYS AS (quantite * prix_unitaire + montant_supplements - remise_ligne) STORED;

-- Suppléments appliqués à une ligne : libellé, type et valeur figés au moment de la commande
CREATE TABLE public.ligne_supplement (
    id                bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    entreprise_id     bigint NOT NULL REFERENCES entreprise(id),
    ligne_commande_id bigint NOT NULL REFERENCES ligne_commande(id) ON DELETE CASCADE,
    supplement_id     bigint NOT NULL REFERENCES supplement(id),
    libelle           varchar(100) NOT NULL,
    type_valeur       varchar(8) NOT NULL,
    valeur            numeric(14,2) NOT NULL,
    montant           numeric(14,2) NOT NULL CHECK (montant >= 0),
    UNIQUE (ligne_commande_id, supplement_id)
);

CREATE FUNCTION public.ligne_supplement_recalculer() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
DECLARE v_ligne bigint := CASE WHEN TG_OP = 'DELETE' THEN OLD.ligne_commande_id ELSE NEW.ligne_commande_id END;
BEGIN
    UPDATE ligne_commande
       SET montant_supplements = COALESCE((SELECT sum(montant) FROM ligne_supplement WHERE ligne_commande_id = v_ligne), 0)
     WHERE id = v_ligne;
    RETURN NULL;
END $$;
CREATE TRIGGER trg_ligne_supplement_recalcul AFTER INSERT OR UPDATE OR DELETE ON ligne_supplement
    FOR EACH ROW EXECUTE FUNCTION ligne_supplement_recalculer();

-- Cloisonnement des nouvelles tables (migration 001)
DO $$
DECLARE t text;
BEGIN
    FOREACH t IN ARRAY ARRAY['categorie_article', 'supplement', 'ligne_supplement'] LOOP
        EXECUTE format('ALTER TABLE public.%I ENABLE ROW LEVEL SECURITY', t);
        EXECUTE format('CREATE POLICY cloisonnement ON public.%I USING (entreprise_id = public.app_entreprise()) '
                       'WITH CHECK (entreprise_id = public.app_entreprise())', t);
        EXECUTE format('CREATE TRIGGER trg_audit_%s AFTER INSERT OR DELETE OR UPDATE ON public.%I '
                       'FOR EACH ROW EXECUTE FUNCTION public.audit_trace()', t, t);
    END LOOP;
END $$;
GRANT SELECT, INSERT, UPDATE, DELETE ON public.categorie_article, public.supplement, public.ligne_supplement TO pressing_app;
GRANT SELECT ON public.categorie_article, public.supplement, public.ligne_supplement TO pressing_service;

-- Un tarif ne se supprime jamais (EF-43) : on le clôture.
REVOKE DELETE ON public.tarif FROM pressing_app;

-- ---------------------------------------------------------------------
-- 2. Valeurs de départ (entreprises existantes et futures)
-- ---------------------------------------------------------------------
CREATE FUNCTION public.catalogue_initialiser(p_entreprise bigint) RETURNS void
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public', 'pg_temp'
    AS $$
BEGIN
    INSERT INTO categorie_article (entreprise_id, nom, ordre) VALUES
        (p_entreprise, 'Hauts', 1), (p_entreprise, 'Bas', 2), (p_entreprise, 'Tenues', 3),
        (p_entreprise, 'Linge de maison', 4), (p_entreprise, 'Tapis', 5)
    ON CONFLICT DO NOTHING;

    UPDATE article a SET categorie_id = c.id
      FROM categorie_article c
     WHERE a.entreprise_id = p_entreprise AND c.entreprise_id = p_entreprise AND a.categorie_id IS NULL
       AND c.nom = CASE lower(a.nom)
            WHEN 'chemise' THEN 'Hauts' WHEN 'veste' THEN 'Hauts'
            WHEN 'pantalon' THEN 'Bas' WHEN 'jupe' THEN 'Bas'
            WHEN 'costume' THEN 'Tenues' WHEN 'robe' THEN 'Tenues'
            WHEN 'drap' THEN 'Linge de maison' WHEN 'couette' THEN 'Linge de maison' WHEN 'rideau' THEN 'Linge de maison'
            WHEN 'tapis' THEN 'Tapis' END;
    UPDATE article SET unite = 'M2' WHERE entreprise_id = p_entreprise AND lower(nom) = 'tapis';

    UPDATE prestation SET delai_jours = CASE lower(nom)
            WHEN 'repassage' THEN 1 WHEN 'lavage classique' THEN 2
            WHEN 'nettoyage à sec' THEN 3 WHEN 'lavage et repassage' THEN 3 END
     WHERE entreprise_id = p_entreprise AND delai_jours IS NULL;

    INSERT INTO supplement (entreprise_id, nom, type_valeur, valeur, ordre) VALUES
        (p_entreprise, 'Urgence (24 h)', 'POURCENT', 50, 1),
        (p_entreprise, 'Tissu délicat',  'POURCENT', 20, 2),
        (p_entreprise, 'Détachage',      'FIXE',    500, 3)
    ON CONFLICT DO NOTHING;
END $$;
REVOKE ALL ON FUNCTION public.catalogue_initialiser(bigint) FROM PUBLIC;

CREATE FUNCTION public.entreprise_apres_creation_catalogue() RETURNS trigger
    LANGUAGE plpgsql
    AS $$ BEGIN PERFORM catalogue_initialiser(NEW.id); RETURN NULL; END $$;
-- Le nom place ce trigger après trg_entreprise_initialiser (articles et prestations déjà créés)
CREATE TRIGGER trg_entreprise_initialiser_catalogue AFTER INSERT ON entreprise
    FOR EACH ROW EXECUTE FUNCTION entreprise_apres_creation_catalogue();

DO $$ DECLARE e record; BEGIN FOR e IN SELECT id FROM entreprise LOOP PERFORM catalogue_initialiser(e.id); END LOOP; END $$;

-- ---------------------------------------------------------------------
-- 3. Tarifs
-- ---------------------------------------------------------------------
-- Prix en vigueur d'un couple (article, prestation) : celui de l'agence s'il existe, sinon celui de l'entreprise (EF-42)
CREATE FUNCTION public.tarif_en_vigueur(p_article bigint, p_prestation bigint, p_agence bigint, p_date date DEFAULT CURRENT_DATE)
    RETURNS TABLE(tarif_id bigint, prix numeric, devise_code varchar, niveau text)
    LANGUAGE sql STABLE
    AS $$
    SELECT t.id, t.prix, t.devise_code, CASE WHEN t.agence_id IS NULL THEN 'ENTREPRISE' ELSE 'AGENCE' END
      FROM tarif t
     WHERE t.article_id = p_article AND t.prestation_id = p_prestation
       AND (t.agence_id = p_agence OR t.agence_id IS NULL)
       AND t.date_debut <= p_date AND (t.date_fin IS NULL OR t.date_fin > p_date)
     ORDER BY (t.agence_id IS NULL), t.date_debut DESC
     LIMIT 1
$$;

-- Nouveau prix à partir d'une date (aujourd'hui par défaut). p_agence nul = tarif d'entreprise.
CREATE FUNCTION public.tarif_definir(p_article bigint, p_prestation bigint, p_agence bigint, p_prix numeric,
        p_date_debut date DEFAULT CURRENT_DATE)
    RETURNS bigint
    LANGUAGE plpgsql
    AS $$
DECLARE t tarif%ROWTYPE; v_id bigint; v_devise varchar; v_dec smallint;
BEGIN
    PERFORM exiger_permission('TARIF_GERER', app_agence());
    IF p_prix IS NULL OR p_prix < 0 THEN RAISE EXCEPTION 'Le prix doit être positif ou nul.'; END IF;
    IF p_date_debut < CURRENT_DATE THEN RAISE EXCEPTION 'Un nouveau prix ne peut pas commencer dans le passé.'; END IF;
    IF NOT EXISTS (SELECT 1 FROM article WHERE id = p_article) OR NOT EXISTS (SELECT 1 FROM prestation WHERE id = p_prestation) THEN
        RAISE EXCEPTION 'Article ou prestation introuvable.';
    END IF;
    IF p_agence IS NOT NULL AND NOT EXISTS (SELECT 1 FROM agence WHERE id = p_agence) THEN
        RAISE EXCEPTION 'Agence introuvable.';
    END IF;
    SELECT COALESCE(a.devise_code, e.devise_code), d.decimales INTO v_devise, v_dec
      FROM entreprise e LEFT JOIN agence a ON a.id = p_agence JOIN devise d ON d.code = COALESCE(a.devise_code, e.devise_code)
     WHERE e.id = app_entreprise();
    IF round(p_prix, v_dec) <> p_prix THEN
        RAISE EXCEPTION 'La devise % accepte % décimale(s).', v_devise, v_dec;
    END IF;

    IF EXISTS (SELECT 1 FROM tarif WHERE article_id = p_article AND prestation_id = p_prestation
                  AND agence_id IS NOT DISTINCT FROM p_agence AND date_debut > p_date_debut) THEN
        RAISE EXCEPTION 'Un prix futur est déjà programmé pour cet article et cette prestation.';
    END IF;

    SELECT * INTO t FROM tarif
     WHERE article_id = p_article AND prestation_id = p_prestation AND agence_id IS NOT DISTINCT FROM p_agence
       AND date_debut <= p_date_debut AND (date_fin IS NULL OR date_fin > p_date_debut)
     FOR UPDATE;
    IF FOUND THEN
        IF t.prix = p_prix THEN RETURN t.id; END IF;
        IF t.date_debut = p_date_debut THEN
            -- Même jour : corrigeable seulement si aucune commande ne l'a encore utilisé (EF-43)
            IF EXISTS (SELECT 1 FROM ligne_commande WHERE tarif_id = t.id) THEN
                RAISE EXCEPTION 'Ce prix a déjà été utilisé aujourd''hui : le nouveau prix pourra commencer demain.';
            END IF;
            UPDATE tarif SET prix = p_prix, cree_par_id = app_utilisateur(), cree_le = now() WHERE id = t.id;
            RETURN t.id;
        END IF;
        UPDATE tarif SET date_fin = p_date_debut WHERE id = t.id;
    END IF;

    INSERT INTO tarif (entreprise_id, article_id, prestation_id, agence_id, prix, devise_code, date_debut, cree_par_id)
    VALUES (app_entreprise(), p_article, p_prestation, p_agence, p_prix, v_devise, p_date_debut, app_utilisateur())
    RETURNING id INTO v_id;
    RETURN v_id;
END $$;

-- Retire un tarif d'agence : le tarif d'entreprise s'applique de nouveau à partir de la date donnée.
CREATE FUNCTION public.tarif_cloturer(p_tarif bigint, p_date_fin date DEFAULT CURRENT_DATE) RETURNS void
    LANGUAGE plpgsql
    AS $$
BEGIN
    PERFORM exiger_permission('TARIF_GERER', app_agence());
    UPDATE tarif SET date_fin = GREATEST(p_date_fin, date_debut + 1)
     WHERE id = p_tarif AND (date_fin IS NULL OR date_fin > p_date_fin);
    IF NOT FOUND THEN RAISE EXCEPTION 'Tarif introuvable ou déjà clôturé.'; END IF;
END $$;

-- Historique des prix (EF-44)
CREATE FUNCTION public.tarif_historique(p_article bigint, p_prestation bigint)
    RETURNS TABLE(tarif_id bigint, agence_code varchar, date_debut date, date_fin date, ancien_prix numeric,
                  prix numeric, devise_code varchar, auteur text, cree_le timestamptz)
    LANGUAGE plpgsql STABLE
    AS $$
BEGIN
    PERFORM exiger_permission('CATALOGUE_CONSULTER', app_agence());
    RETURN QUERY
        SELECT t.id, a.code, t.date_debut, t.date_fin,
               lag(t.prix) OVER (PARTITION BY t.agence_id ORDER BY t.date_debut), t.prix, t.devise_code,
               trim(concat_ws(' ', u.prenom, u.nom)), t.cree_le
          FROM tarif t
          LEFT JOIN agence a ON a.id = t.agence_id
          LEFT JOIN utilisateur u ON u.id = t.cree_par_id
         WHERE t.article_id = p_article AND t.prestation_id = p_prestation
         ORDER BY a.code NULLS FIRST, t.date_debut DESC;
END $$;

-- Grille de saisie des commandes : couples actifs ayant un prix aujourd'hui dans l'agence
CREATE FUNCTION public.catalogue_grille(p_agence bigint DEFAULT NULL)
    RETURNS TABLE(article_id bigint, article varchar, categorie varchar, unite varchar, prestation_id bigint,
                  prestation varchar, delai_jours integer, tarif_id bigint, prix numeric, devise_code varchar, niveau text)
    LANGUAGE plpgsql STABLE
    AS $$
BEGIN
    PERFORM exiger_permission('CATALOGUE_CONSULTER', COALESCE(p_agence, app_agence()));
    RETURN QUERY
        SELECT a.id, a.nom, c.nom, a.unite, p.id, p.nom, p.delai_jours, t.tarif_id, t.prix, t.devise_code, t.niveau
          FROM article a
          CROSS JOIN prestation p
          LEFT JOIN categorie_article c ON c.id = a.categorie_id
          CROSS JOIN LATERAL tarif_en_vigueur(a.id, p.id, COALESCE(p_agence, app_agence())) t
         WHERE a.actif AND p.actif AND (c.id IS NULL OR c.actif)
         ORDER BY c.ordre NULLS LAST, a.ordre_affichage, a.nom, p.ordre_affichage, p.nom;
END $$;

-- ---------------------------------------------------------------------
-- 4. Gestion du catalogue (EF-40, EF-41) : désactiver, jamais supprimer
-- ---------------------------------------------------------------------
CREATE FUNCTION public.categorie_enregistrer(p_id bigint, p_nom text, p_ordre integer DEFAULT 0) RETURNS bigint
    LANGUAGE plpgsql
    AS $$
DECLARE v_id bigint;
BEGIN
    PERFORM exiger_permission('CATALOGUE_GERER', app_agence());
    IF p_nom IS NULL OR btrim(p_nom) = '' THEN RAISE EXCEPTION 'Le nom de la catégorie est obligatoire.'; END IF;
    IF p_id IS NULL THEN
        INSERT INTO categorie_article (entreprise_id, nom, ordre) VALUES (app_entreprise(), btrim(p_nom), COALESCE(p_ordre, 0))
        RETURNING id INTO v_id;
    ELSE
        UPDATE categorie_article SET nom = btrim(p_nom), ordre = COALESCE(p_ordre, 0) WHERE id = p_id RETURNING id INTO v_id;
        IF v_id IS NULL THEN RAISE EXCEPTION 'Catégorie introuvable.'; END IF;
    END IF;
    RETURN v_id;
EXCEPTION WHEN unique_violation THEN RAISE EXCEPTION 'La catégorie « % » existe déjà.', btrim(p_nom);
END $$;

CREATE FUNCTION public.article_enregistrer(p_id bigint, p_nom text, p_categorie bigint, p_unite text DEFAULT 'PIECE',
        p_description text DEFAULT NULL, p_ordre integer DEFAULT 0) RETURNS bigint
    LANGUAGE plpgsql
    AS $$
DECLARE v_id bigint;
BEGIN
    PERFORM exiger_permission('CATALOGUE_GERER', app_agence());
    IF p_nom IS NULL OR btrim(p_nom) = '' THEN RAISE EXCEPTION 'Le nom de l''article est obligatoire.'; END IF;
    IF upper(COALESCE(p_unite, '')) NOT IN ('PIECE', 'M2', 'KG') THEN RAISE EXCEPTION 'Unité invalide (pièce, m² ou kg).'; END IF;
    IF p_categorie IS NOT NULL AND NOT EXISTS (SELECT 1 FROM categorie_article WHERE id = p_categorie) THEN
        RAISE EXCEPTION 'Catégorie introuvable.';
    END IF;
    IF p_id IS NULL THEN
        INSERT INTO article (entreprise_id, nom, categorie_id, unite, description, ordre_affichage)
        VALUES (app_entreprise(), btrim(p_nom), p_categorie, upper(p_unite), NULLIF(btrim(p_description), ''), COALESCE(p_ordre, 0))
        RETURNING id INTO v_id;
    ELSE
        UPDATE article SET nom = btrim(p_nom), categorie_id = p_categorie, unite = upper(p_unite),
               description = NULLIF(btrim(p_description), ''), ordre_affichage = COALESCE(p_ordre, 0)
         WHERE id = p_id RETURNING id INTO v_id;
        IF v_id IS NULL THEN RAISE EXCEPTION 'Article introuvable.'; END IF;
    END IF;
    RETURN v_id;
EXCEPTION WHEN unique_violation THEN RAISE EXCEPTION 'L''article « % » existe déjà.', btrim(p_nom);
END $$;

CREATE FUNCTION public.prestation_enregistrer(p_id bigint, p_nom text, p_delai_jours integer, p_description text DEFAULT NULL,
        p_ordre integer DEFAULT 0) RETURNS bigint
    LANGUAGE plpgsql
    AS $$
DECLARE v_id bigint;
BEGIN
    PERFORM exiger_permission('CATALOGUE_GERER', app_agence());
    IF p_nom IS NULL OR btrim(p_nom) = '' THEN RAISE EXCEPTION 'Le nom de la prestation est obligatoire.'; END IF;
    IF p_delai_jours IS NOT NULL AND p_delai_jours < 0 THEN RAISE EXCEPTION 'Le délai ne peut pas être négatif.'; END IF;
    IF p_id IS NULL THEN
        INSERT INTO prestation (entreprise_id, nom, delai_jours, description, ordre_affichage)
        VALUES (app_entreprise(), btrim(p_nom), p_delai_jours, NULLIF(btrim(p_description), ''), COALESCE(p_ordre, 0))
        RETURNING id INTO v_id;
    ELSE
        UPDATE prestation SET nom = btrim(p_nom), delai_jours = p_delai_jours, description = NULLIF(btrim(p_description), ''),
               ordre_affichage = COALESCE(p_ordre, 0)
         WHERE id = p_id RETURNING id INTO v_id;
        IF v_id IS NULL THEN RAISE EXCEPTION 'Prestation introuvable.'; END IF;
    END IF;
    RETURN v_id;
EXCEPTION WHEN unique_violation THEN RAISE EXCEPTION 'La prestation « % » existe déjà.', btrim(p_nom);
END $$;

CREATE FUNCTION public.supplement_enregistrer(p_id bigint, p_nom text, p_type text, p_valeur numeric, p_ordre integer DEFAULT 0)
    RETURNS bigint
    LANGUAGE plpgsql
    AS $$
DECLARE v_id bigint;
BEGIN
    PERFORM exiger_permission('CATALOGUE_GERER', app_agence());
    IF p_nom IS NULL OR btrim(p_nom) = '' THEN RAISE EXCEPTION 'Le nom du supplément est obligatoire.'; END IF;
    IF upper(COALESCE(p_type, '')) NOT IN ('FIXE', 'POURCENT') THEN RAISE EXCEPTION 'Type invalide (montant fixe ou pourcentage).'; END IF;
    IF p_valeur IS NULL OR p_valeur <= 0 THEN RAISE EXCEPTION 'La valeur du supplément doit être positive.'; END IF;
    IF p_id IS NULL THEN
        INSERT INTO supplement (entreprise_id, nom, type_valeur, valeur, ordre)
        VALUES (app_entreprise(), btrim(p_nom), upper(p_type), p_valeur, COALESCE(p_ordre, 0))
        RETURNING id INTO v_id;
    ELSE
        -- Les commandes passées gardent la valeur figée dans ligne_supplement.
        UPDATE supplement SET nom = btrim(p_nom), type_valeur = upper(p_type), valeur = p_valeur, ordre = COALESCE(p_ordre, 0)
         WHERE id = p_id RETURNING id INTO v_id;
        IF v_id IS NULL THEN RAISE EXCEPTION 'Supplément introuvable.'; END IF;
    END IF;
    RETURN v_id;
EXCEPTION WHEN unique_violation THEN RAISE EXCEPTION 'Le supplément « % » existe déjà.', btrim(p_nom);
END $$;

-- Activer / désactiver : un élément désactivé n'est plus proposé mais reste dans les anciennes commandes (EF-41)
CREATE FUNCTION public.catalogue_activer(p_type text, p_id bigint, p_actif boolean) RETURNS void
    LANGUAGE plpgsql
    AS $$
DECLARE n integer;
BEGIN
    PERFORM exiger_permission('CATALOGUE_GERER', app_agence());
    CASE upper(p_type)
        WHEN 'ARTICLE'    THEN UPDATE article SET actif = p_actif WHERE id = p_id;
        WHEN 'PRESTATION' THEN UPDATE prestation SET actif = p_actif WHERE id = p_id;
        WHEN 'CATEGORIE'  THEN UPDATE categorie_article SET actif = p_actif WHERE id = p_id;
        WHEN 'SUPPLEMENT' THEN UPDATE supplement SET actif = p_actif WHERE id = p_id;
        ELSE RAISE EXCEPTION 'Type d''élément inconnu : %.', p_type;
    END CASE;
    GET DIAGNOSTICS n = ROW_COUNT;
    IF n = 0 THEN RAISE EXCEPTION 'Élément introuvable.'; END IF;
END $$;

INSERT INTO schema_version (version, nom) VALUES (7, 'Catalogue : catégories, suppléments, tarifs datés');
