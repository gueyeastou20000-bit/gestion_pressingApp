# Écrans WPF branchés sur la base PostgreSQL

Cette branche part de `feature/tableau-de-bord`. Elle remplace les données factices par la vraie base `pressing` (schéma version 9).

## 1. Lancer l'application

1. Si la base n'est pas encore installée, depuis la racine du dépôt :
   `powershell -ExecutionPolicy Bypass -File database\installer_base.ps1 -AvecDemo`
   Si elle est déjà installée, pour ajouter seulement les données de démo :
   `powershell -ExecutionPolicy Bypass -File database\installer_base.ps1 -MigrationsSeulement -AvecDemo`
2. Puis lancer :
   `dotnet build` puis `dotnet run --project src\PressingManager.App`
3. L'application se connecte par défaut avec la chaîne
   `Host=localhost;Port=5432;Database=pressing;Username=pressing_app;Password=pressing_app_dev`.
   Pour une autre base, définissez la variable d'environnement `PRESSING_CONNECTION`.

## 2. Comptes de démonstration (mot de passe `Demo2026!`)

Ces comptes servent au développement seulement.

| Compte | Rôle | Ce qu'il voit |
|---|---|---|
| `demo.proprio` | Propriétaire | Tout, choix de l'agence ou « toutes les agences » |
| `demo.gerant` | Gérant AG01 | Tout dans son agence, décisions sur les articles non réclamés, prix |
| `demo.recep` | Réceptionniste AG01 | Clients, nouvelles commandes, remise au client |
| `demo.atelier` | Agent de production | Mise en traitement, commande prête |
| `demo.caisse` | Caissier | Selon les droits du rôle (écran Caisse à venir) |
| `demo.admin` | Admin plateforme | Pas de données d'entreprise (RLS) |

Le jeu de démo contient deux agences (Akwa et Bonamoussadi), une vingtaine de prix et 5 clients. Il contient aussi 7 commandes dans tous les états : en attente, en traitement, prête, annulée. Deux commandes prêtes ne sont pas réclamées : l'une est « à avertir », l'autre est « décision à prendre ».

## 3. Écrans

| Menu | Fichiers | Fonctions de la base utilisées |
|---|---|---|
| Connexion | `Views/LoginWindow`, `Services/PostgresAuthService` | `auth_tenter_connexion`, `auth_enregistrer_succes/echec`, `auth_changer_mot_de_passe` |
| Tableau de bord | `DashboardView`, `Services/TableauBordService` | `tableau_bord` |
| Clients | `ClientsView` / `ClientsViewModel`, fenêtre `ClientFicheWindow` | `client_lister` (migration 010), `client_rechercher`, `client_verifier_doublons`, `client_enregistrer`, `client_fusionner`, `client_historique` |
| Nouvelle commande | `NouvelleCommandeView` / `…ViewModel` | `catalogue_grille`, `commande_creer` |
| Commandes | `CommandesView` / `…ViewModel` | `commandes_rechercher`, `commande_lignes`, `commande_historique_statuts`, `commande_avancer`, `commande_remettre`, `commande_annuler`, `commande_appliquer_remise` |
| Articles non réclamés | `NonReclamesView` / `…ViewModel` | `non_reclames_lister`, `non_reclame_avertir`, `non_reclame_decider`, `non_reclames_decisions` |
| Catalogue et prix | `CatalogueView` / `…ViewModel` | `tarif_definir`, `tarif_historique`, `article/prestation/supplement_enregistrer`, `catalogue_activer` |
| Alertes | `AlertesView` / `…ViewModel` | `notifications_lister`, `notification_marquer_lue`, `generer_notifications` |

Principe des écrans : chaque menu s'ouvre sur la **liste complète** (clients, commandes, non réclamés) avec une recherche. Un clic sur une ligne affiche le **détail à la place de la liste**, sur toute la page, avec « ← Retour ». Les ajouts (« + Ajouter un client ») s'ouvrent dans une **fenêtre**. Les numéros (client CL-000001, commande AG01-2026-000001, étiquettes AG01-2026-000001-01) sont attribués par la base.

Règles à respecter pour ajouter un écran :

- **Accès aux données.** L'écran ne fait jamais de SQL. Il passe par `SessionApp.<Depot>` (dossier `src/PressingManager.Infrastructure`).
- **Droits et règles métier.** C'est la base qui les vérifie. Si elle refuse, elle lève une `OperationRefuseeException`, que `PageViewModel.ExecuterAsync` affiche dans le bandeau rouge. Les boutons masqués ou grisés selon `SessionApp.A(Permissions.X)` servent seulement au confort de l'utilisateur.
- **Nouvel écran.**
  1. Créer `XxxViewModel : PageViewModel`, avec un `override ChargerAsync()`.
  2. Créer `XxxView.xaml` en reprenant les styles de `Themes/Ecrans.xaml`.
  3. Ajouter un `DataTemplate` dans `MainWindow.xaml`.
  4. Ajouter un cas dans `MainViewModel.Navigate`.

## 4. Reste à faire (autres membres)

- **Production, Paiements, Caisse, Rapports, Paramètres** : ce sont des écrans « à venir » (PlaceholderViewModel). `RapportDepot` existe déjà pour l'écran Rapports.
- **Reçus imprimables** (EF-123) et **avoir à l'annulation** (EF-55).
- **Alertes** : elles sont relues toutes les 30 secondes. SignalR viendra avec une API.
