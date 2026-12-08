-- =====================================================================
-- Migration 004 : rapports de ventes et d'activité
-- Auteur : Membre 2         Branche : feature/base-commune
-- Références CDC : §4.15, EF-150 (filtres période et agence, gérant limité à ses agences)
--
-- Chaque rapport prend une période [p_debut ; p_fin[ (fin exclue) et une agence facultative.
-- Agence nulle = toutes les agences auxquelles l'utilisateur a accès ; il faut alors la
-- permission RAPPORT_CONSOLIDE. Avec une agence, il faut RAPPORT_AGENCE dans cette agence.
-- Les montants sont toujours regroupés par devise (une entreprise peut en avoir plusieurs).
-- =====================================================================

-- Agences sur lesquelles porte le rapport, après contrôle des droits
CREATE FUNCTION public.rapport_agences(p_agence bigint) RETURNS SETOF bigint
    LANGUAGE plpgsql STABLE
    AS $$
BEGIN
    IF app_utilisateur() IS NULL THEN
        RAISE EXCEPTION 'Utilisateur non identifié.' USING ERRCODE = '42501';
    END IF;
    IF p_agence IS NULL THEN
        PERFORM exiger_permission('RAPPORT_CONSOLIDE', NULL);
        RETURN QUERY SELECT g.agence_id FROM auth_agences_utilisateur(app_utilisateur()) g;
    ELSE
        IF NOT (a_permission('RAPPORT_AGENCE', p_agence) OR a_permission('RAPPORT_CONSOLIDE', NULL)) THEN
            PERFORM exiger_permission('RAPPORT_AGENCE', p_agence);
        END IF;
        RETURN QUERY SELECT g.agence_id FROM auth_agences_utilisateur(app_utilisateur()) g WHERE g.agence_id = p_agence;
    END IF;
END $$;

-- 1. Chiffre d'affaires : commandes non annulées, par date de dépôt, par jour
CREATE FUNCTION public.rapport_chiffre_affaires(p_debut timestamptz, p_fin timestamptz, p_agence bigint DEFAULT NULL)
    RETURNS TABLE(jour date, agence_id bigint, agence_code varchar, devise_code varchar,
                  nb_commandes bigint, chiffre_affaires numeric, remises numeric)
    LANGUAGE sql STABLE
    AS $$
    SELECT (c.date_depot AT TIME ZONE current_setting('TimeZone'))::date, c.agence_id, a.code, c.devise_code,
           count(*), sum(c.montant_total), sum(c.montant_remise)
      FROM commande c JOIN agence a ON a.id = c.agence_id
     WHERE c.agence_id IN (SELECT rapport_agences(p_agence))
       AND c.statut <> 'ANNULEE' AND c.date_depot >= p_debut AND c.date_depot < p_fin
     GROUP BY 1, 2, 3, 4
     ORDER BY 1, 3, 4
$$;

-- 2. Encaissements : paiements − remboursements, par moyen de paiement (filtre caissier facultatif)
CREATE FUNCTION public.rapport_encaissements(p_debut timestamptz, p_fin timestamptz, p_agence bigint DEFAULT NULL,
        p_caissier bigint DEFAULT NULL)
    RETURNS TABLE(agence_id bigint, agence_code varchar, moyen_paiement varchar, devise_code varchar,
                  nb_operations bigint, total_paye numeric, total_rembourse numeric, net numeric)
    LANGUAGE sql STABLE
    AS $$
    SELECT p.agence_id, a.code, m.libelle, p.devise_code, count(*),
           COALESCE(sum(p.montant) FILTER (WHERE p.type_operation = 'PAIEMENT'), 0),
           COALESCE(sum(p.montant) FILTER (WHERE p.type_operation = 'REMBOURSEMENT'), 0),
           COALESCE(sum(CASE WHEN p.type_operation = 'PAIEMENT' THEN p.montant ELSE -p.montant END), 0)
      FROM paiement p
      JOIN agence a ON a.id = p.agence_id
      JOIN moyen_paiement m ON m.id = p.moyen_paiement_id
     WHERE p.agence_id IN (SELECT rapport_agences(p_agence))
       AND p.date_paiement >= p_debut AND p.date_paiement < p_fin
       AND (p_caissier IS NULL OR p.utilisateur_id = p_caissier)
     GROUP BY 1, 2, 3, 4, m.ordre
     ORDER BY 2, m.ordre, 4
$$;

-- 3. Activité des commandes
CREATE FUNCTION public.rapport_activite_commandes(p_debut timestamptz, p_fin timestamptz, p_agence bigint DEFAULT NULL)
    RETURNS TABLE(agence_id bigint, agence_code varchar, deposees bigint, en_attente bigint, en_traitement bigint,
                  terminees bigint, livrees bigint, annulees bigint, en_retard bigint)
    LANGUAGE sql STABLE
    AS $$
    SELECT a.id, a.code,
           count(c.id) FILTER (WHERE c.date_depot >= p_debut AND c.date_depot < p_fin),
           count(c.id) FILTER (WHERE c.statut = 'EN_ATTENTE'),
           count(c.id) FILTER (WHERE c.statut = 'EN_TRAITEMENT'),
           count(c.id) FILTER (WHERE c.statut = 'TERMINEE'),
           count(c.id) FILTER (WHERE c.statut = 'LIVREE' AND c.date_livraison >= p_debut AND c.date_livraison < p_fin),
           count(c.id) FILTER (WHERE c.statut = 'ANNULEE' AND c.annulee_le >= p_debut AND c.annulee_le < p_fin),
           count(c.id) FILTER (WHERE c.statut NOT IN ('LIVREE', 'ANNULEE') AND c.date_retrait_prevue < now())
      FROM agence a
      LEFT JOIN commande c ON c.agence_id = a.id
     WHERE a.id IN (SELECT rapport_agences(p_agence))
     GROUP BY a.id, a.code
     ORDER BY a.code
$$;

-- 4. Dépenses par catégorie
CREATE FUNCTION public.rapport_depenses(p_debut timestamptz, p_fin timestamptz, p_agence bigint DEFAULT NULL)
    RETURNS TABLE(agence_id bigint, agence_code varchar, categorie varchar, devise_code varchar,
                  nb_depenses bigint, total numeric)
    LANGUAGE sql STABLE
    AS $$
    SELECT d.agence_id, a.code, COALESCE(d.categorie, 'Sans catégorie')::varchar, d.devise_code, count(*), sum(d.montant)
      FROM depense d JOIN agence a ON a.id = d.agence_id
     WHERE d.agence_id IN (SELECT rapport_agences(p_agence))
       AND NOT d.annulee
       AND d.date_depense >= (p_debut AT TIME ZONE current_setting('TimeZone'))::date
       AND d.date_depense <  (p_fin   AT TIME ZONE current_setting('TimeZone'))::date
     GROUP BY 1, 2, 3, 4
     ORDER BY 2, 6 DESC
$$;

-- 5. Bénéfice estimé : encaissements nets − dépenses (indicatif)
CREATE FUNCTION public.rapport_benefice(p_debut timestamptz, p_fin timestamptz, p_agence bigint DEFAULT NULL)
    RETURNS TABLE(agence_id bigint, agence_code varchar, devise_code varchar,
                  encaissements numeric, depenses numeric, benefice_estime numeric)
    LANGUAGE sql STABLE
    AS $$
    WITH enc AS (
        SELECT e.agence_id, e.agence_code, e.devise_code, sum(e.net) AS total
          FROM rapport_encaissements(p_debut, p_fin, p_agence) e GROUP BY 1, 2, 3
    ), dep AS (
        SELECT d.agence_id, d.agence_code, d.devise_code, sum(d.total) AS total
          FROM rapport_depenses(p_debut, p_fin, p_agence) d GROUP BY 1, 2, 3
    )
    SELECT COALESCE(enc.agence_id, dep.agence_id), COALESCE(enc.agence_code, dep.agence_code),
           COALESCE(enc.devise_code, dep.devise_code),
           COALESCE(enc.total, 0), COALESCE(dep.total, 0), COALESCE(enc.total, 0) - COALESCE(dep.total, 0)
      FROM enc FULL JOIN dep ON dep.agence_id = enc.agence_id AND dep.devise_code = enc.devise_code
     ORDER BY 2, 3
$$;

-- 6. Soldes clients : commandes non soldées et ancienneté
CREATE FUNCTION public.rapport_soldes_clients(p_agence bigint DEFAULT NULL, p_client bigint DEFAULT NULL)
    RETURNS TABLE(commande_id bigint, numero varchar, agence_code varchar, client_id bigint, client text, telephone varchar,
                  statut_commande varchar, date_depot timestamptz, montant_total numeric, net_paye numeric,
                  solde_restant numeric, devise_code varchar, anciennete_jours integer)
    LANGUAGE sql STABLE
    AS $$
    SELECT s.commande_id, s.numero, a.code, cl.id, trim(concat_ws(' ', cl.prenom, cl.nom)), cl.telephone,
           s.statut_commande, c.date_depot, s.montant_total, s.net_paye, s.solde_restant, s.devise_code,
           (current_date - (c.date_depot AT TIME ZONE current_setting('TimeZone'))::date)
      FROM v_commande_solde s
      JOIN commande c ON c.id = s.commande_id
      JOIN agence a ON a.id = s.agence_id
      JOIN client cl ON cl.id = c.client_id
     WHERE s.agence_id IN (SELECT rapport_agences(p_agence))
       AND s.statut_commande <> 'ANNULEE' AND s.solde_restant > 0
       AND (p_client IS NULL OR cl.id = p_client)
     ORDER BY c.date_depot
$$;

-- 7. Performance des agences
CREATE FUNCTION public.rapport_performance_agences(p_debut timestamptz, p_fin timestamptz)
    RETURNS TABLE(agence_id bigint, agence_code varchar, agence_nom varchar, devise_code varchar,
                  nb_commandes bigint, chiffre_affaires numeric, panier_moyen numeric, nb_retards bigint)
    LANGUAGE sql STABLE
    AS $$
    SELECT a.id, a.code, a.nom, c.devise_code, count(*), sum(c.montant_total), round(avg(c.montant_total), 2),
           count(*) FILTER (WHERE c.date_retrait_prevue < COALESCE(c.date_livraison, now()))
      FROM commande c JOIN agence a ON a.id = c.agence_id
     WHERE c.agence_id IN (SELECT rapport_agences(NULL))
       AND c.statut <> 'ANNULEE' AND c.date_depot >= p_debut AND c.date_depot < p_fin
     GROUP BY a.id, a.code, a.nom, c.devise_code
     ORDER BY 6 DESC
$$;

-- 8. Performance des livreurs
CREATE FUNCTION public.rapport_performance_livreurs(p_debut timestamptz, p_fin timestamptz, p_agence bigint DEFAULT NULL)
    RETURNS TABLE(livreur_id bigint, livreur varchar, effectuees bigint, echecs bigint, taux_reussite numeric,
                  delai_moyen_minutes numeric)
    LANGUAGE sql STABLE
    AS $$
    SELECT lv.id, lv.nom,
           count(*) FILTER (WHERE l.statut = 'LIVREE'),
           count(*) FILTER (WHERE l.statut = 'NON_LIVREE'),
           round(100.0 * count(*) FILTER (WHERE l.statut = 'LIVREE')
                 / NULLIF(count(*) FILTER (WHERE l.statut IN ('LIVREE', 'NON_LIVREE')), 0), 1),
           round(avg(extract(epoch FROM l.livree_le - l.assignee_le) / 60) FILTER (WHERE l.statut = 'LIVREE'), 0)
      FROM livraison l JOIN livreur lv ON lv.id = l.livreur_id
     WHERE l.agence_id IN (SELECT rapport_agences(p_agence))
       AND COALESCE(l.livree_le, l.modifie_le) >= p_debut AND COALESCE(l.livree_le, l.modifie_le) < p_fin
       AND l.statut IN ('LIVREE', 'NON_LIVREE')
     GROUP BY lv.id, lv.nom
     ORDER BY 3 DESC
$$;

INSERT INTO schema_version (version, nom) VALUES (4, 'Rapports de ventes et d''activité');
