# Journal de travail

## 2026-11-29 — Stabilisation du merge et adaptation Livraisons

**Merge** : la branche active est `feature/livraison-editor`, avec `origin/jude` déjà intégré en fast-forward. Aucun conflit Git ni merge interrompu n’est présent. Les seuls changements locaux de configuration PostgreSQL sont conservés séparément dans l’arbre de travail.

**Base SQL vérifiée dans `database/01_schema.sql`** :
- `demander_livraison(bigint, bigint, text, text, text, text, text, date, bigint, numeric, text) → bigint` ;
- `assigner_livreur(bigint, bigint) → text` ;
- `confirmer_livraison(bigint, text, text, bytea, boolean, text) → text` ;
- `annuler_livraison(bigint, text) → void` ;
- `livraisons_du_jour_livreur(bigint, date) → table`.

Le contrat de lecture utilise `v_commande_solde.numero`, `v_commande_solde.solde_restant`, `v_livraison_etat.statut_cdc`, et les tables `livraison`, `zone_livraison`, `tarif_livraison`, `livreur` et `livreur_agence`. Le dépôt historique joignait à tort le solde par `commande_id` ; l’adaptation utilise le numéro de commande conformément au contrat SQL documenté.

**Adaptation commencée** : modèles, service métier, dépôt PostgreSQL `DepotBase`, ViewModel `PageViewModel`, vue et fichier de dialogues Livraisons recréés. Les anciens `DroitsLivraison`, `ContexteAudit` et `ISessionService` ne sont pas portés.

**Blocage de validation** : le build reste arrêté avant compilation d’Infrastructure par le cache NuGet local, notamment `Microsoft.Extensions.Logging.Generators.dll` manquant. Ce problème est indépendant des changements Livraisons.

**Reste à faire** : vérifier les fonctions sur la base active avec `pg_get_functiondef`/`\df+` si nécessaire, corriger le cache NuGet, ajouter le DataTemplate et le menu filtré par `SessionApp.A(Permissions.*)`, puis tester le module avant de passer aux E-mails.
