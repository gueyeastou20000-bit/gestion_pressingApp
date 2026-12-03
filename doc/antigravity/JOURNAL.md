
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
