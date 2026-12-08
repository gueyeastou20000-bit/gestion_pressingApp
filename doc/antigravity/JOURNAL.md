
## 2026-11-30 — Scénario de validation Membre 5

**Livraisons et permissions** : les boutons Nouvelle livraison, Affecter, Confirmer et Annuler sont maintenant masqués et protégés par `SessionApp.A(Permissions.*)`. Le renvoi manuel des e-mails est également protégé par `EMAIL_JOURNAL_CONSULTER`.

**Test cinq commandes** : ajout de `database/tests/test_membre5_cinq_commandes.sql`. Le scénario crée cinq commandes avec `commande_creer`, les fait passer par `commande_avancer` jusqu'à `TERMINEE`, vérifie les cinq lignes `COMMANDE_PRETE` dans `email_sortant`, puis exécute `generer_derniers_avertissements`. Le test est transactionnel et se termine par `ROLLBACK`.

**À exécuter après restauration et migrations** : `psql -U postgres -d pressing -v ON_ERROR_STOP=1 -f database/tests/test_membre5_cinq_commandes.sql`. Le script suppose la présence de `demo.gerant`, d'un article, d'une prestation et des tarifs de démonstration.

## 2026-12-03 — Dashboard et identité KING PRESSING

**Dashboard** : l’entrée « Catalogue et prix » du menu est raccourcie en « Catalogue ». Le menu latéral utilise désormais un contenu étiré horizontalement, un alignement stable des éléments et un texte tronqué uniquement à droite afin d’éviter que le début des options soit masqué.

**Identité visuelle** : le logo `src/asset/KING_LOGO.ico` est utilisé comme icône de l’application, dans la fenêtre principale et sur l’écran de connexion. Les titres visibles et les messages principaux adoptent le nom **KING PRESSING**.

**Fichiers modifiés** : `src/PressingManager.App/MainWindow.xaml`, `src/PressingManager.App/MainWindow.xaml.cs`, `src/PressingManager.App/PressingManager.App.csproj`, `src/PressingManager.App/ViewModels/MainViewModel.cs`, `src/PressingManager.App/ViewModels/NouvelleCommandeViewModel.cs`, `src/PressingManager.App/App.xaml.cs`, `src/PressingManager.App/Views/LoginWindow.xaml`, `src/PressingManager.App/Views/LoginWindow.xaml.cs`, `src/PressingManager.App/Views/ConfigurationConnexionWindow.xaml`, `src/PressingManager.App/Views/ConfigurationEmailWindow.xaml`, `src/PressingManager.App/Views/CatalogueView.xaml`, et ajout de `src/asset/KING_LOGO.ico`.

**Vérification** : les cinq fichiers XAML modifiés sont bien formés. Aucun commit ni push n’a été effectué.

## 2026-12-03 — Affichage du logo original

**Correction** : suppression du cadre bleu et orange ajouté autour du logo dans le menu latéral du dashboard. Le dashboard affiche désormais uniquement le fichier `KING_LOGO.ico`, qui contient déjà son propre visuel et son contour.

**Connexion** : suppression du cadre supplémentaire autour du logo sur l’écran de connexion ; l’image originale est affichée directement.

**Fichiers modifiés** : `src/PressingManager.App/MainWindow.xaml` et `src/PressingManager.App/Views/LoginWindow.xaml`.

**Vérification** : les deux références utilisent directement `Assets/Brand/KING_LOGO.ico`. Aucun commit ni push n’a été effectué.

## 2026-12-03 — Intégration de KING_LOGO_2

**Cause** : `src/asset/KING_LOGO_2.ico` existait, mais n’était pas déclaré dans `PressingManager.App.csproj`. Les références `pack://application` des vues ne pouvaient donc pas trouver cette ressource WPF.

**Correction** : ajout de `KING_LOGO_2.ico` comme ressource liée sous `Assets/Brand/KING_LOGO_2.ico`, changement de l’icône d’application et de l’icône de la fenêtre principale vers cette version.

**Fichiers modifiés** : `src/PressingManager.App/PressingManager.App.csproj` et `src/PressingManager.App/MainWindow.xaml`.

**Vérification** : aucun commit ni push n’a été effectué.

## 2026-12-03 — Historique des paiements et règle caisse

**Affichage** : l’écran Paiements affiche maintenant un titre avec le nombre de résultats, toutes les dates par défaut, tous les modes par défaut, une hauteur minimale visible pour le tableau, le mode de paiement et des libellés lisibles « Encaissement » / « Remboursement ». L’historique récupère jusqu’à 500 transactions au lieu de 100.

**Règle caisse** : la base utilise déjà `moyen_paiement.est_especes` pour identifier un paiement en espèces. Un paiement espèces exige une session ouverte et son montant est inclus dans `calculer_solde_theorique`; il ne faut pas ajouter un second mouvement automatique, sinon le montant serait compté deux fois. Les paiements Mobile Money, carte et virement ne sont pas ajoutés au solde espèces.

**Fichiers modifiés** : `src/PressingManager.App/ViewModels/AtelierFinanceViewModel.cs`, `src/PressingManager.App/Views/AtelierFinanceView.xaml` et `src/PressingManager.Infrastructure/Finance/FinanceDepot.cs`.

**Vérification** : les modifications restent non commit et non poussées. Les calculs détaillés de chaque indicateur seront revus dans une étape séparée.

## 2026-12-04 — Chargement manuel des données démo

**Contexte** : l’installation réalisée avec `installer-pk1` n’a pas chargé les données de démonstration, car le chargement n’est effectué que lorsque l’installeur reçoit l’option `-AvecDemo`.

**Correction** : ajout de `database/demo/charger_donnees_demo_manuellement.ps1`. Le script demande le mot de passe PostgreSQL sans le stocker dans le fichier, exécute `donnees_demo.sql` dans une transaction, puis vérifie la présence des six comptes actifs `demo.*`.

**Utilisation** : depuis la racine du projet, exécuter `powershell -ExecutionPolicy Bypass -File database/demo/charger_donnees_demo_manuellement.ps1`, puis saisir `DEMO` et le mot de passe PostgreSQL. Aucun commit ni push n’a été effectué.

## 2026-12-04 — Préparation de l’audit métier du pressing

**Contexte étudié** : dépôt et diagnostic, identification de chaque article, tri, détachage, traitement, finition, contrôle qualité, conditionnement, retrait ou livraison et gestion des réclamations.

**Document créé** : `doc/audit/CONTEXTE_METIER_PRESSING.md`, avec les sources consultées, l’inventaire des modules actuels et la grille de décision. Aucun code fonctionnel n’a été modifié pendant cette étape.

## 2026-12-04 — Audit du cycle des livraisons

**Constat principal** : la base possède les fonctions de livraison, le code à 6 chiffres et le format QR `PMLIV|id|code`, mais l’écran WPF ne branche ni affichage ni lecture du QR. Le dialogue `DialoguesLivraison.cs` est vide, la confirmation ne collecte pas de signature et le message de saisie est contradictoire avec la règle `PREUVE_REQUISE`.

**Autres écarts** : les commandes `EN_ATTENTE` et `EN_TRAITEMENT` sont proposées alors que la confirmation exige `TERMINEE` ; `livraisons_du_jour_livreur` n’est utilisé par aucun dépôt ou écran ; plusieurs informations de tournée ne sont pas saisissables.

**Document créé** : `doc/audit/AUDIT_LIVRAISONS.md`, avec la matrice des rôles, le scénario nominal, les cas négatifs et les décisions à valider. Aucun code fonctionnel n’a été modifié. Le test dynamique est bloqué par une dépendance NuGet manquante (`Microsoft.Extensions.Logging.Generators.dll`) dans le cache local.

## 2026-12-04 — Correction du service livraison et du mode livreur

**Corrections** : ajout d’un mode livreur limité à sa tournée du jour et à son historique ; appel sécurisé de `livraisons_du_jour_livreur` ; ajout de la confirmation par code et par contenu QR `PMLIV|id|code` ; contrôle que le QR appartient à la tournée ; message de confirmation corrigé ; commandes non prêtes retirées de la liste des demandes ; identifiant de livraison ajouté dans l’e-mail client avec le QR.

**Fichiers modifiés** : `src/PressingManager.Core/Livraisons/ModelesLivraison.cs`, `src/PressingManager.Core/Livraisons/ServiceLivraisons.cs`, `src/PressingManager.Infrastructure/Livraisons/PostgresLivraisonRepository.cs`, `src/PressingManager.App/ViewModels/LivraisonsViewModel.cs`, `src/PressingManager.App/Views/LivraisonsView.xaml`, `src/PressingManager.App/Views/LivraisonsView.xaml.cs`, `src/PressingManager.Core/Email/ConstructeurMessages.cs`.

**Validation** : la restauration locale ne contient pas tous les paquets requis ; la restauration NuGet publique échoue par erreur TLS/certificat. Le build complet reste donc à effectuer dès que les dépendances seront disponibles. Aucun commit ni push n’a été effectué.

## 2026-12-04 — Données de démonstration du parcours livraison

**Diagnostic** : le message « Aucune commande ou zone disponible » provenait de l’absence de `zone_livraison` et de `tarif_livraison` dans `database/demo/donnees_demo.sql`. Les commandes `TERMINEE` existaient, mais aucune zone active avec un tarif courant en XAF ne pouvait être proposée.

**Correction** : ajout de deux zones et de leurs tarifs XAF, ainsi que d’un compte `demo.livreur` rattaché à AG01. Le script idempotent `database/demo/ajouter_livraisons_demo.sql` permet d’appliquer ces données à une base démo déjà installée sans la recréer. L’écran distingue désormais l’absence de commande prête de l’absence de zone tarifée.

**Fichiers modifiés** : `database/demo/donnees_demo.sql`, `database/demo/ajouter_livraisons_demo.sql`, `database/installer_base.ps1`, `src/PressingManager.App/Views/LivraisonsView.xaml.cs`.

**Validation** : la base locale existante doit exécuter le script d’ajout, puis l’application doit être relancée. Aucun commit ni push n’a été effectué.

## 2026-12-05 — Installation démo identique pour l’équipe

**Constat** : aucun fichier `install.pk1` n’existe dans le dépôt ni dans le dossier GitHub du projet. L’entrée d’installation réelle est `database/installer_base.ps1`, complétée par `database/demo/charger_donnees_demo_manuellement.ps1`.

**Correction** : les deux scripts vérifient maintenant les sept comptes actifs (`demo.admin`, `demo.proprio`, `demo.gerant`, `demo.recep`, `demo.atelier`, `demo.caisse`, `demo.livreur`). Avec `-AvecDemo`, la première installation charge aussi les zones, tarifs, livreur, clients, commandes et données nécessaires au parcours de livraison.

**Fichiers modifiés** : `database/installer_base.ps1` et `database/demo/charger_donnees_demo_manuellement.ps1`.

**Utilisation équipe** : `powershell -ExecutionPolicy Bypass -File database/installer_base.ps1 -AvecDemo`. Aucun commit ni push n’a été effectué.

## 2026-12-05 — Correction du script d’ajout livraison sous RLS

**Erreur rencontrée** : `ajouter_livraisons_demo.sql` exécutait `SET ROLE pressing_app` avant de rechercher `demo.proprio` et l’agence `AG01`. La RLS masquait alors ces lignes ; la conversion d’une valeur vide en `bigint` échouait à la ligne 11.

**Correction** : le script lit et valide les identifiants sous le rôle PostgreSQL appelant, définit `app.entreprise_id`, `app.utilisateur_id` et `app.agence_id`, puis seulement passe sous `pressing_app`. Les erreurs de données absentes sont maintenant explicites.

**Fichiers modifiés** : `database/demo/ajouter_livraisons_demo.sql` et `doc/antigravity/JOURNAL.md`. Aucun commit ni push n’a été effectué.

## 2026-12-05 — Complément automatique d’une démo partielle

**Constat** : la base de l’équipe contenait déjà les six comptes historiques, dont `demo.admin`, mais pas encore `demo.livreur`, les zones ni les tarifs. Le chargeur complet refusait donc de rejouer `donnees_demo.sql`.

**Correction** : `charger_donnees_demo_manuellement.ps1` détecte désormais une démo existante à partir de n’importe lequel des comptes démo et exécute directement `ajouter_livraisons_demo.sql`. La recherche de l’agence accepte `AG01` ou le nom `Akwa`, puis valide séparément l’entreprise et l’agence avant l’activation de la RLS.

**Fichiers modifiés** : `database/demo/charger_donnees_demo_manuellement.ps1`, `database/demo/ajouter_livraisons_demo.sql` et `doc/antigravity/JOURNAL.md`. Aucun commit ni push n’a été effectué.

## 2026-12-05 — Correctif PostgreSQL 17 de commande_creer

**Erreur rencontrée** : le chargement complet des données démo échouait dans `commande_creer` avec `column reference "a.entreprise_id" is ambiguous`. PostgreSQL annulait ensuite toute la transaction, ce qui expliquait l’impression d’une installation plus incomplète.

**Correction** : ajout de la migration `017_correctif_commande_creer_postgresql17.sql`. Elle remplace la fonction avec des alias explicites (`ag`, `ent`, `pre`) et doit être appliquée avant de rejouer le chargement démo.

**Fichiers ajoutés** : `database/migrations/017_correctif_commande_creer_postgresql17.sql`. Aucun commit ni push n’a été effectué.


## 2026-12-05 — Diagnostic et correction du worker e-mail

**Constat** : aucun processus `PressingManager.EmailService` n’était démarré après trois minutes. Le bouton de l’application lançait le worker sans lui transmettre `PRESSING_CONNECTION` ni `PRESSING_CLE_SECRETS`. Le worker quittait donc immédiatement avant de lire `email_sortant`, même si la configuration SMTP était enregistrée en base.

**Correction** : le bouton de lancement transmet maintenant au processus la chaîne de connexion déjà configurée localement, la clé de chiffrement des secrets e-mail et l’entreprise de la session courante. Le journal e-mail affiche aussi automatiquement une alerte lorsqu’une ligne `ECHEC` existe, avec le destinataire et la dernière erreur SMTP.

**Fichiers modifiés** : `src/PressingManager.App/ViewModels/JournalEmailViewModel.cs` et `src/PressingManager.App/Views/JournalEmailView.cs`.

**Sécurité** : aucune chaîne de connexion, clé e-mail ou mot de passe réel n’est écrit dans le dépôt ; les valeurs sont transmises uniquement au processus enfant en mémoire.

**Validation à effectuer** : reconstruire l’application, ouvrir « Journal des e-mails », cliquer sur « Lancer EmailService », puis actualiser. Une ligne doit passer de `EN_ATTENTE` à `ENVOYE` ou `ECHEC`. En cas d’échec, le détail apparaît dans la colonne « Erreur » et dans le bandeau d’alerte. Aucun commit ni push n’a été effectué.

## 2026-12-07 — Résolution du doublon de migration 017

**Cause** : deux fichiers portaient le numéro `017` (`017_correctif_commande_creer_postgresql17.sql` et `017_gestion_gerants_proprietaire.sql`), provoquant une erreur sur `schema_version_pkey` lors de `database/installer_base.ps1`.

**Correction** : renommage du correctif PostgreSQL 17 en `database/migrations/020_correctif_commande_creer_postgresql17.sql` avec enregistrement de la version `20` dans `schema_version`, et mise à jour de `database/LISEZ_MOI.md` et `LISEZ_MOI.md`.
