# Base de données commune — Pressing Manager

Responsable : **Membre 2** (base de données et droits).

Toutes les branches utilisent **la même base PostgreSQL**, décrite par les fichiers de ce dossier. Le dossier `database/` dans `main` est la seule référence : si votre base locale ne correspond pas à ces fichiers, c'est votre base qui est en retard.

| Fichier | Rôle |
|---|---|
| `00_roles.sql` | Comptes PostgreSQL : `pressing_app` (application), `pressing_service` (service d'e-mails), `pressing_sauvegarde` (sauvegardes) |
| `01_schema.sql` | Schéma initial : 48 tables, 6 vues, 67 fonctions, 57 triggers |
| `02_donnees_reference.sql` | Données communes (devises) |
| `migrations/001_cloisonnement_entreprises.sql` | Une entreprise ne voit jamais les données d'une autre (RG-01) |
| `migrations/002_roles_permissions_agences.sql` | 49 permissions, 7 rôles système, rôle par agence, gestion des agences et des employés, plateforme |
| `migrations/003_notifications_internes.sql` | Alertes dans l'application (EF-130 à EF-133) |
| `migrations/004_rapports_ventes.sql` | Rapports du §4.15 |
| `migrations/005_journal_sauvegardes.sql` | Historique des sauvegardes, sauvegarde manuelle, alerte en cas d'échec |
| `migrations/006_clients.sql` | Membre 3 : numéro CL-000001, téléphone normalisé sans doublon, recherche, fusion, historique (EF-30 à EF-34) |
| `migrations/007_catalogue.sql` | Membre 3 : catégories, unités (pièce, m², kg), délais, suppléments, tarifs datés (EF-40 à EF-45) |
| `migrations/008_commandes.sql` | Membre 3 : commandes calculées par la base, remises, statuts contrôlés, remise au client, annulation (EF-50 à EF-57) |
| `migrations/009_articles_non_reclames.sql` | Membre 3 : repérage, dernier avertissement, décision vente / don / destruction |
| `migrations/010_clients_liste.sql` | Recherche et liste des clients avec les filtres de l'écran |
| `migrations/011_finance_permissions.sql` | Contrôle des permissions à l'écriture des paiements, remboursements, dépenses et sessions de caisse |
| `migrations/012_contenu_email_retrait.sql` | Ajoute au courriel de commande prête le montant payé, le solde et les dates utiles |
| `migrations/013_email_paiement_recu_pdf.sql` | Met les reçus de paiement et de remboursement en file avec leurs données pour PDF |
| `migrations/014_logo_email_entreprise.sql` | Ajoute le logo de l'entreprise dans les e-mails |
| `migrations/015_emails_commande_et_livraison_confirmee.sql` | Complète les e-mails de création et de livraison confirmée |
| `migrations/016_envoi_manuel_email_client.sql` | Ajoute l'envoi manuel de modèles d'e-mails |
| `migrations/017_gestion_gerants_proprietaire.sql` | Réserve au propriétaire la gestion des comptes gérants et expose les rôles attribuables |
| `migrations/018_reparer_fonctions_gestion_personnel.sql` | Réinstalle et vérifie les fonctions manquantes de gestion du personnel |
| `migrations/019_parametres_entreprise.sql` | Enregistrement de l'entreprise (identité, devise, logo) et des paramètres métier |
| `migrations/020_correctif_commande_creer_postgresql17.sql` | Correctif PostgreSQL 17 sur `commande_creer` (alias explicites) |
| `tests/test_cloisonnement_et_droits.sql` | 21 contrôles automatiques (CV-12, EF-11, EF-150…) |
| `tests/test_clients_commandes.sql` | 16 contrôles automatiques du Membre 3 |
| `sauvegarde/` | Sauvegarde nocturne et restauration (voir `sauvegarde/LISEZ_MOI.md`) |
| `installer_base.ps1` | Installe ou met à jour la base en une commande |

Les numéros de migration jusqu'à **020 sont pris**. Le prochain est 021 : réservez-le dans le groupe avant d'écrire.

## Installer la base sur son PC

Prérequis : PostgreSQL 17 installé, le mot de passe du compte `postgres`.

```powershell
# Depuis la racine du dépôt : base neuve (supprime la base locale « pressing »)
powershell -ExecutionPolicy Bypass -File database\installer_base.ps1

# Ou seulement les nouvelles migrations, sans perdre vos données
powershell -ExecutionPolicy Bypass -File database\installer_base.ps1 -MigrationsSeulement

# Vérifier que tout fonctionne (ne modifie rien)
& "C:\Program Files\PostgreSQL\17\bin\psql.exe" -U postgres -d pressing -v ON_ERROR_STOP=1 -f database\tests\test_cloisonnement_et_droits.sql
```

Faites de même avec `database\tests\test_clients_commandes.sql`. Chaque script doit finir par « Tous les tests … sont passés. ».

## Ce que tout le monde doit savoir

### 1. Le cloisonnement est fait par la base

Depuis la migration 001, l'application se connecte avec le compte `pressing_app`. Elle **doit** donner à la base, à chaque connexion, l'entreprise, l'utilisateur et l'agence de travail. **Sans cela, toutes les tables paraissent vides.** Une seule façon de faire, valable pour tout le monde :

```csharp
// Après la connexion et le choix de l'agence
var session = new ContexteSession(utilisateurId, entrepriseId, agenceId, estAdminPlateforme: false, Environment.MachineName);

// Ouverture d'une connexion (dans un repository)
await using var connexion = await BaseDeDonnees.OuvrirAsync(source, session);
```

Ou plus simplement : faire hériter son repository de `DepotBase` (voir `OrganisationDepot`), qui ouvre la connexion avec la session, gère les paramètres nuls et traduit les refus de la base en `OperationRefuseeException` (message en français à afficher tel quel).

Quoi qu'écrive le code C#, une requête ne renvoie que les lignes de l'entreprise de la session. Un `INSERT` avec l'`entreprise_id` d'une autre entreprise est refusé. Les vues (`v_commande_solde`…) respectent aussi ce cloisonnement.

### 2. Les droits sont vérifiés par la base

Les fonctions `agence_enregistrer`, `employe_creer`, `role_attribuer`, les rapports, etc. contrôlent elles-mêmes les permissions de l'utilisateur de la session. Les écrans peuvent masquer des boutons avec `OrganisationDepot.MesPermissionsAsync()`, mais ce n'est qu'un confort : le vrai contrôle est dans la base. Pour vos propres fonctions SQL, utilisez :

```sql
PERFORM exiger_permission('PAIEMENT_ENREGISTRER', app_agence());   -- refuse avec un message clair
IF a_permission('REMISE_EXCEPTIONNELLE', app_agence()) THEN ...     -- simple test
```

### 3. Rôles et permissions (CDC §4.2)

| Rôle | Portée | Résumé |
|---|---|---|
| Administrateur plateforme | Plateforme | Entreprises et licences, aucune donnée métier (RG-02) |
| Propriétaire | Toute l'entreprise | Tout, sauf exécuter les livraisons |
| Gérant | Une agence | Opérations, caisse, livraisons, employés de son agence, rapports de son agence |
| Réceptionniste | Une agence | Clients, commandes, reçus |
| Agent de production | Une agence | Étapes de production |
| Caissier | Une agence | Paiements, remboursements, caisse, dépenses |
| Livreur | Une agence | Exécution des livraisons |

Un employé peut avoir plusieurs rôles, et des rôles différents selon l'agence (EF-10) : ses droits dans une agence sont l'union de ses rôles dans cette agence. Un gérant ne peut pas accorder un droit qu'il n'a pas lui-même (EF-11). Par exemple, seul le propriétaire peut créer un livreur.

### 4. Hachage des mots de passe

Tous les mots de passe passent par `PressingManager.Core.Securite.HacheurMotDePasse` (PBKDF2-SHA256, EF-21). **Le module de connexion doit l'utiliser** pour vérifier le mot de passe renvoyé par `auth_tenter_connexion`, à la place de BCrypt. Sinon, les employés créés par l'écran de gestion ne pourront pas se connecter.

Déroulé de la connexion avec la base :

1. `auth_tenter_connexion(login, poste, ip)` renvoie l'empreinte, l'état du compte et les tentatives restantes ;
2. `HacheurMotDePasse.Verifier(saisie, empreinte)` ;
3. `auth_enregistrer_succes(...)` ou `auth_enregistrer_echec(...)` (verrouillage après 5 échecs, EF-22) ;
4. création du `ContexteSession`, puis choix de l'agence avec `OrganisationDepot.AgencesDeTravailAsync()` (EF-13) ;
5. si `doit_changer_mot_de_passe` : `auth_changer_mot_de_passe(id, HacheurMotDePasse.Hacher(nouveau))`. Cette fonction n'accepte que le compte de la session.

### 5. Clients et commandes (Membre 3)

- **Le poste n'envoie jamais de prix.** On crée une commande avec `CommandeDepot.CreerAsync(clientId, lignes)` : chaque `LigneSaisie` donne l'article, la prestation, la quantité, les instructions et les suppléments. La base lit le tarif en vigueur (celui de l'agence d'abord), calcule suppléments, remises et taxe, numérote la commande (AG01-2026-000123) et étiquette chaque article.
- **Les statuts suivent le §4.6.3** et la base refuse tout saut : en attente → en traitement → terminée (prête) → livrée ; annulée seulement depuis « en attente » ou « en traitement » ; « non réclamée » (`ABANDONNEE`) seulement après la procédure des articles non réclamés. Chaque changement est inscrit dans `historique_statut_commande`.
- **Les remises passent par des fonctions.** `commande_appliquer_remise` et `commande_appliquer_recompense` alimentent `remise_exceptionnelle` et `remise_fidelite`, et la base recalcule `montant_remise`. Une valeur écrite directement dans `montant_remise` est écrasée.
- **La quantité d'une ligne est décimale** (`numeric`) pour les articles au m² ou au kg. Côté C#, on la lit avec `GetDecimal`, pas `GetInt32`.
- **Client en double :** la création est refusée et `OperationRefuseeException.ClientDoublonId` donne la fiche existante à ouvrir.
- **Articles non réclamés :** 15 jours après la date de retrait, la commande prête apparaît « à avertir ». L'e-mail part tout seul si le client a consenti ; sinon, on appelle le client et on enregistre l'appel. Après 30 jours de plus, le gérant décide : vente, don ou destruction. Les deux délais se règlent dans `parametre` (`delai_dernier_avertissement_jours`, `non_reclame.delai_decision_jours`). Cette règle n'est pas dans le cahier des charges : elle est à valider avec l'équipe.

## Conséquences pour les autres branches

- **`feature/integration-livraisons` (OVERHALL)** : `PostgresRapportRepository` renseigne `app.utilisateur_id` mais pas `app.entreprise_id`. Avec le compte `pressing_app`, il ne verra plus rien. Il faut ouvrir les connexions avec `BaseDeDonnees.OuvrirAsync(source, session)`. Le service d'e-mails, lui, travaille pour toutes les entreprises : il doit se connecter avec `pressing_service` (déjà prévu par la migration 001) et non avec `pressing_app`.
- **`feature/connexion` et `feature/tableau-de-bord`** : remplacer `FakeAuthService` par le déroulé ci-dessus, avec `HacheurMotDePasse`.
- **`feature/leandra-base-de-donnees`** : les entités `Company`, `Agency`, `Employee`, `Role` et `Permission` existent déjà dans la base commune (`entreprise`, `agence`, `utilisateur` + `profil_employe`, `role`, `permission`). Il faut retirer EF Core, SQLite et `AppDbContext`, et utiliser `OrganisationDepot` et `PlateformeDepot`.

## Règles d'équipe

1. **On ne modifie jamais la base à la main sans migration** (voir `migrations/LISEZ_MOI.md`).
2. **On n'envoie plus de sauvegarde par WhatsApp ou par mail.** On partage les scripts SQL par Git.
3. **Pas d'Entity Framework ni de SQLite** : les règles métier sont en PL/pgSQL (triggers, fonctions, cloisonnement).
4. **Une nouvelle table métier porte `entreprise_id`** et reçoit dans la même migration sa politique de cloisonnement :
   ```sql
   ALTER TABLE ma_table ENABLE ROW LEVEL SECURITY;
   CREATE POLICY cloisonnement ON ma_table
       USING (entreprise_id = app_entreprise()) WITH CHECK (entreprise_id = app_entreprise());
   ```
   puis on ajoute un contrôle dans `tests/test_cloisonnement_et_droits.sql`.

## Limites connues

- Le CDC prévoit une API entre les postes et la base. Sans API, chaque poste connaît le mot de passe de `pressing_app`. Le cloisonnement protège contre les erreurs de programmation, pas contre une personne qui modifierait le programme sur un poste. L'API reste la cible pour la mise en production.
- La sauvegarde du 29/11/2026 avait perdu ses données. Les variables des modèles d'e-mails (`modele_email_variable`) restent à reprendre de la base d'origine :
  ```powershell
  & "C:\Program Files\PostgreSQL\17\bin\pg_dump.exe" -U postgres -d pressing --data-only --column-inserts -t modele_email_variable -f variables_emails.sql
  ```
