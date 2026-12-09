# Audit du cycle des livraisons — KING PRESSING

Date : 2026-12-04
Périmètre : demande, zone/tarif, affectation du livreur, code, QR, confirmation, permissions et tests par rôle.

## 1. Verdict rapide

La livraison n’est pas fonctionnelle de bout en bout dans l’application WPF actuelle.

La base PostgreSQL possède bien les fonctions métier et le format QR. Le dépôt C# appelle une partie de ces fonctions. En revanche, l’interface ne réalise pas le cycle complet :

- le QR n’est jamais affiché dans l’application ;
- aucun lecteur ou import de QR n’est branché à la fenêtre de confirmation ;
- la confirmation demande uniquement une saisie de code ;
- le dialogue déclaré dans `DialoguesLivraison.cs` est vide ;
- un message de l’écran indique que l’on peut laisser le code vide « si signature non disponible », mais aucune signature n’est collectée : la base refuse alors logiquement la confirmation avec `PREUVE_REQUISE` ;
- la liste des commandes proposées inclut `EN_ATTENTE` et `EN_TRAITEMENT`, alors que la confirmation exige `TERMINEE` et que la livraison réelle ne devrait être proposée qu’une fois la commande prête ;
- le bouton d’affectation et le bouton de confirmation sont présents uniquement si la permission locale est chargée, mais le rôle `LIVREUR` n’a pas d’écran de tournée utilisant `livraisons_du_jour_livreur`.

Conclusion actuelle : **la fonction métier existe dans la base, mais le parcours utilisateur QR/livreur est incomplet et ne peut pas passer depuis l’écran actuel**.

## 2. Parcours vérifié

| Étape | État constaté | Fichiers concernés |
|---|---|---|
| Demander une livraison | Partiellement branché. L’écran choisit une commande, une zone et une adresse. | `src/PressingManager.App/Views/LivraisonsView.xaml.cs`, `src/PressingManager.Core/Livraisons/ServiceLivraisons.cs` |
| Calcul du tarif | Réalisé par PostgreSQL et figé dans `livraison`. Le C# ne permet pas le tarif exceptionnel, le quartier, le téléphone, le créneau ou les indications. | `database/01_schema.sql:579-635`, `PostgresLivraisonRepository.cs:63-65` |
| Affecter un livreur | Partiellement branché. Le C# appelle `assigner_livreur`; la base génère un code et met deux e-mails en file. | `LivraisonsView.xaml.cs:86-107`, `PostgresLivraisonRepository.cs:67-69`, `database/01_schema.sql:68-111` |
| Recevoir le code | Prévu par e-mail ou message affiché si aucun e-mail client ne peut être créé. | `ServiceLivraisons.cs:23-29`, fonction `assigner_livreur` |
| Générer le QR | Le contenu `PMLIV|<id>|<code>` est correctement défini côté Core. | `src/PressingManager.Core/Email/LivraisonQr.cs` |
| Afficher ou scanner le QR | **Non implémenté dans WPF.** Aucun appel à `LivraisonQr.TryAnalyser`, `GenerateurQrCode` ou caméra/lecteur n’est utilisé par `LivraisonsView`. | `LivraisonsView.xaml.cs`, `DialoguesLivraison.cs` |
| Confirmer une livraison par code | Partiellement branché. La saisie du code peut fonctionner si la livraison est assignée, non expirée, commande prête et solde réglé. | `LivraisonsView.xaml.cs:110-132`, `ServiceLivraisons.cs:31-44` |
| Confirmer par QR | **Impossible depuis l’écran actuel**, car le QR n’est pas lu. | `LivraisonQr.cs`, `LivraisonsView.xaml.cs` |
| Confirmer par signature | Le contrat Core/base existe, mais l’écran ne collecte aucune signature. | `ILivraisonRepository`, `confirmer_livraison`, `LivraisonsView.xaml.cs` |
| Tournée du livreur | La fonction SQL existe, mais aucun dépôt C# ni écran n’utilise `livraisons_du_jour_livreur`. | `database/01_schema.sql:1119-1133`, absence d’appel dans `src` |

## 3. Blocages certains à corriger

### 3.1 QR absent de l’interface

`LivraisonQr.cs` sait construire et analyser le format QR, mais la recherche du projet ne trouve aucun appel depuis l’application WPF. Le QR peut donc être produit dans un e-mail par le service d’e-mails, mais le livreur ne peut pas le scanner dans KING PRESSING.

**Effet utilisateur :** le bouton « Confirmer la remise » ouvre une simple saisie de texte. Il n’existe pas de bouton « Scanner le QR », de zone de résultat de scan ou de contrôle de cohérence entre l’identifiant du QR et la ligne sélectionnée.

**Proposition :** corriger, et non supprimer. Le code manuel doit rester disponible comme solution de secours ; le QR doit devenir une seconde méthode de preuve.

### 3.2 Message contradictoire sur la preuve

Dans `LivraisonsView.xaml.cs:115-117`, l’écran indique : « laisser vide si signature non disponible ». C’est contradictoire : si le code est vide et qu’aucune signature n’est fournie, `ServiceLivraisons.ConfirmerAsync` retourne `PREUVE_REQUISE`, conformément à la base.

**Proposition :** corriger le libellé immédiatement. Ensuite, ajouter soit un vrai contrôle de signature, soit supprimer cette mention et exiger clairement le code ou le QR.

### 3.3 Commandes non prêtes proposées

`PostgresLivraisonRepository.CommandesLivrablesAsync` sélectionne `EN_ATTENTE`, `EN_TRAITEMENT` et `TERMINEE`. Pourtant `confirmer_livraison` refuse tout état différent de `TERMINEE` avec `COMMANDE_NON_PRETE`.

**Effet utilisateur :** un réceptionniste peut créer une livraison pour une commande encore en atelier, puis l’échec n’apparaît qu’à la confirmation. Cela crée un faux sentiment que la livraison est prête.

**Proposition :** garder la possibilité de planifier en amont uniquement si le métier le souhaite, mais distinguer clairement « planifiée » de « prête à livrer ». Pour la V1 actuelle, ne proposer par défaut que `TERMINEE`, ou afficher explicitement l’état et interdire l’affectation tant que la commande n’est pas prête.

### 3.4 Le livreur n’a pas son parcours dédié

Le rôle `LIVREUR` possède `LIVRAISON_EXECUTER`, mais l’application ne prévoit pas une liste filtrée sur ses propres livraisons. La fonction SQL `livraisons_du_jour_livreur(utilisateur, date)` existe, mais aucun dépôt ou ViewModel ne l’appelle.

**Effet utilisateur :** le livreur peut éventuellement voir l’écran général si le menu est présent, mais il ne dispose pas de sa tournée du jour ni des informations métier prévues : quartier, point de repère, téléphone, indications, créneau et solde.

**Proposition :** corriger en ajoutant un mode « tournée du jour » pour le rôle livreur, sans lui donner accès aux livraisons des autres livreurs.

### 3.5 Options de livraison non accessibles

La fonction SQL accepte quartier, point de repère, téléphone, indications, date souhaitée, créneau, tarif exceptionnel et motif. L’écran ne demande que l’adresse. Le tarif exceptionnel n’est pas exposé malgré la permission `LIVRAISON_TARIF_EXCEPTIONNEL`.

**Proposition :** garder les champs opérationnels utiles au livreur ; rendre le tarif exceptionnel réservé au gérant/propriétaire et audité avec motif obligatoire.

## 4. Matrice attendue des permissions

La matrice provient de `database/migrations/002_roles_permissions_agences.sql`.

| Compte / rôle | Voir le menu livraison | Demander | Affecter | Confirmer | Gérer zones/tarifs | Observation |
|---|---:|---:|---:|---:|---:|---|
| Admin plateforme | Non | Non | Non | Non | Non | Pas de données métier par RLS. |
| Propriétaire | Oui | Oui | Oui | Non dans la matrice actuelle | Oui | Il possède toutes les permissions métier sauf `LIVRAISON_EXECUTER`. C’est un point à valider : doit-il pouvoir confirmer une remise exceptionnelle ? |
| Gérant | Oui | Oui | Oui | Non | Non, sauf tarif exceptionnel | Il supervise la livraison mais ne confirme pas selon la matrice actuelle. |
| Réceptionniste | Oui | Oui | Non | Non | Non | Peut demander une livraison, mais ne peut pas affecter ni confirmer. |
| Agent production | Non | Non | Non | Non | Non | La livraison ne doit pas apparaître. |
| Caissier | Non | Non | Non | Non | Non | Peut gérer paiement/caisse, mais pas le cycle livraison. |
| Livreur | Oui | Non | Non | Oui | Non | Il devrait recevoir sa tournée personnelle et confirmer par code ou QR. |

**Point à décider par le responsable :** le propriétaire et le gérant doivent-ils confirmer une livraison en agence, ou cette opération doit-elle rester exclusivement au rôle livreur ? Le code actuel applique strictement la seconde interprétation pour les comptes entreprise.

## 5. Plan de test reproductible par compte

Les tests doivent être réalisés sur une commande de démonstration prête (`TERMINEE`), avec une zone active tarifée, un livreur actif rattaché à la même agence et un client avec consentement e-mail.

### Scénario nominal

1. Se connecter avec le compte testé et sélectionner la bonne agence.
2. Créer une commande client, enregistrer au moins un paiement si nécessaire.
3. Faire passer la commande par l’atelier jusqu’à `TERMINEE`.
4. Demander la livraison : vérifier zone, adresse et prix figé.
5. Affecter le livreur : vérifier statut `ASSIGNEE`, code, e-mail client/livreur et entrée dans `email_sortant`.
6. Vérifier que l’e-mail client contient un QR au format `PMLIV|id|code`.
7. Confirmer avec le code manuel.
8. Vérifier statut `LIVREE`, nom du réceptionnaire, mode `CODE`, commande `LIVREE` et e-mails consommés.
9. Rejouer la confirmation : elle doit être refusée par `DEJA_LIVREE`.

### Cas négatifs obligatoires

- commande non prête : refus `COMMANDE_NON_PRETE` ;
- mauvais code : compteur de tentatives augmenté ;
- cinq mauvais codes : refus `BLOQUEE` ;
- code vide sans signature : refus `PREUVE_REQUISE` ;
- nom réceptionnaire vide : refus `RECEPTIONNAIRE_REQUIS` ;
- solde restant sans autorisation : refus `SOLDE_NON_REGLE` ;
- solde restant avec autorisation sans motif : refus `MOTIF_REQUIS` ;
- livraison expirée après le délai configuré : refus `EXPIREE` ;
- zone sans tarif ou devise incompatible : refus à la demande ;
- livreur inactif ou non rattaché à l’agence : refus à l’affectation ;
- compte d’une autre agence : aucune visibilité grâce à la RLS.

### Tests par rôle

- **Réceptionniste** : peut créer une demande ; ne voit pas les boutons affecter/confirmer ; ne peut pas appeler ces actions même via SQL applicatif.
- **Gérant** : peut demander et affecter ; ne doit pas confirmer si la matrice reste inchangée ; peut utiliser un tarif exceptionnel avec motif si l’écran le permet.
- **Propriétaire** : accès aux zones, tarifs et agences ; vérifier explicitement la décision sur la confirmation.
- **Livreur** : voit uniquement sa tournée ; peut confirmer avec code ou QR ; ne peut pas demander, affecter, annuler ou changer le tarif.
- **Agent production** : ne voit pas livraison ; sa transition vers `TERMINEE` rend ensuite la commande livrable.
- **Caissier** : règle le solde ; ne voit pas livraison ; vérifier que le paiement permet ensuite la confirmation par le livreur.
- **Admin plateforme** : ne voit aucune donnée de livraison d’entreprise.

## 6. État du build et limite de l’audit dynamique

Le build `dotnet build --no-restore` ne passe pas actuellement à cause d’un fichier d’analyseur NuGet manquant :

`Microsoft.Extensions.Logging.Generators.dll` dans le cache local NuGet.

Ce problème d’environnement empêche pour l’instant l’exécution fiable du test automatisé et du lancement WPF. Il est indépendant des constats fonctionnels ci-dessus. Il faudra restaurer les paquets depuis la source NuGet locale de l’équipe, puis relancer build et tests avant de conclure sur les comptes réels.

## 7. Décisions proposées à valider avant correction

1. **Garder et terminer le QR**, avec saisie manuelle comme secours.
2. Ajouter un vrai dialogue de demande/affectation/confirmation au lieu de laisser `DialoguesLivraison.cs` vide.
3. Ajouter un écran ou mode « tournée du jour » pour le livreur.
4. Corriger le filtrage des commandes prêtes et distinguer planification et exécution.
5. Ajouter les informations de livraison utiles : téléphone, quartier, point de repère, indications et créneau.
6. Valider si le propriétaire et le gérant peuvent confirmer une livraison, ou si seul le livreur le peut.

Aucun code fonctionnel n’a été modifié pendant cet audit.
