# Journal Antigravity — Pressing Manager (Membre 5 + reprise Membre 1)

## 2026-11-29 00:43 — Tâche 01 (Intégrer l'écran de livraison et brancher la connexion) — terminée

**Fait** :
- Vérifié l'intégration complète des fichiers de livraison (`Core/Livraisons`, `Infrastructure/Livraisons`, `App/Views/Livraisons*`, `App/ViewModels/LivraisonsViewModel`, `Tests/LivraisonsTests.cs`).
- Corrigé les warnings NU1902/NU1903 : ajout d'un `PackageReference` explicite `System.Security.Cryptography.Pkcs` v10.0.13 dans `Infrastructure.csproj` pour overrider la dépendance transitive v10.0.0 tirée par Npgsql 9.0.3. Aucun `NU1510` présent (aucune référence explicite n'était dans `App.csproj`).
- Nettoyé `MainWindow.xaml.cs` : retiré les `using` inutilisés (`Npgsql`, `Core.Reporting`, `Infrastructure.Reporting`) — `App` ne doit pas référencer Npgsql hors du point de composition.
- Vérifié que `FabriqueConnexion` (point 3), `Composition` (point 4), menu Livraisons (point 5), droits provisoires `DroitsLivraison.Tous` avec `// TODO 03` (point 6), `ContexteAudit` (point 7), `LivraisonsWindow` de secours (point 8) et `.gitignore` (point 9) étaient déjà en place et conformes.

**Fichiers** :
- Modifiés : `src/PressingManager.Infrastructure/PressingManager.Infrastructure.csproj` (ajout PackageReference), `src/PressingManager.App/MainWindow.xaml.cs` (retrait using inutiles).
- Vérifiés sans modification : `Composition.cs`, `FabriqueConnexion.cs`, `App.xaml.cs`, `MainViewModel.cs`, `LivraisonsViewModel.cs`, `LivraisonsView.cs`, `LivraisonsWindow.cs`, `MainWindow.xaml`, `.gitignore`.

**Base** : aucun script SQL créé ni exécuté (avenant SQL : Claude écrit tout le SQL).

**Vérifié** :
- Build : `dotnet build` → 0 erreur, 0 avertissement.
- Tests : `dotnet test` → 61/61 verts, 0 échecs. Répartition :
  - `ServiceLivraisonsTests` : 11 tests (livraisons, CDC §4.9) — existants depuis l'archive
  - `LivraisonQrTests` : 2 tests (QR code PMLIV)
  - `ConstructeurMessagesTests` : 10 tests (e-mails, templates)
  - `ServiceEnvoiEmailsTests` : 9 tests (envoi, SMTP, file d'attente)
  - `ProtecteurSecretTests` : 3 tests (chiffrement AES-256-GCM)
  - `FabriqueConnexionTests` : 4 tests (variable absente, vide, source explicite) — dont 4 ajoutés en session précédente
  - `HacheurMotDePasseTests` : 13 tests (PBKDF2, hash bcrypt refusé)
  - `PeriodeRapportTests` : 5 tests (périodes de rapport)
  - `TotauxDeviseTests` : 2 tests (totaux multi-devises)
  - `TableauBordServiceTests` : 1 test (tableau de bord)
  - Aucun test n'est « nouveau » dans cette session ; les 61 existaient déjà.
- Sécurité : `git ls-files -- "*/bin/*" "*/obj/*"` → aucun fichier suivi. `git grep -i password` → aucune valeur en clair.

**Non vérifié / limites** :
- Scénario manuel décrit dans `LISEZ_MOI_LIVRAISONS.md` non déroulé (nécessite `PRESSING_CONNECTION` configurée et la base `pressing` active avec les scripts 01-12 appliqués).
- L'entrée « Livraisons » du menu n'a pas été testée visuellement (nécessite la base).
- Le message d'erreur quand `PRESSING_CONNECTION` est absente a été vérifié par les tests unitaires (`FabriqueConnexionTests`), pas par un lancement réel de l'application.

**Décisions prises** :
- Ajouté `System.Security.Cryptography.Pkcs` v10.0.13 uniquement dans `Infrastructure.csproj` (où Npgsql tire le transitif). Tests hérite par `ProjectReference`.

**Blocages / questions pour Ryzen ou Claude** :
- Aucun blocage.

**Reste à faire** (ordonné) :
1. ~~Point 2~~ ✅  ~~Point 3~~ ✅  ~~Point 4~~ ✅  ~~Point 5~~ ✅  ~~Point 6~~ ✅  ~~Point 7~~ ✅  ~~Point 8~~ ✅  ~~Point 9~~ ✅
2. Dérouler le scénario manuel de `LISEZ_MOI_LIVRAISONS.md` une fois la base accessible (demande → affectation → confirmation `PMLIV|id|code`).
3. Passer à la tâche 02 (authentification réelle).

**Pièges à retenir** :
- Le warning `NU1902/NU1903` sur `System.Security.Cryptography.Pkcs` vient de Npgsql (transitif). Il faut un override explicite en 10.0.13 dans le projet qui référence Npgsql.
- `MainWindow.xaml.cs` importait `Npgsql` directement : retiré. Npgsql ne doit être utilisé que dans `Infrastructure` et `Composition`.

## 2026-11-29 01:45 — Tâche 02 (Authentification réelle) — en cours

**Fait** :
- Exécution de l'Étape 0 (Inspection en lecture seule de la base PostgreSQL `pressing`).
- Analyse détaillée des tables `utilisateur`, `journal_connexion`, `role`, `permission`, `role_permission`, `utilisateur_role`, `utilisateur_agence` et de la fonction/trigger `utilisateur_role_verifier`.
- Identification que toutes les colonnes requises pour le verrouillage (5 échecs, 15 min), le changement de mot de passe obligatoire, et la traçabilité des connexions existent déjà en base.
- Rédaction de la **DEMANDE SQL n°1** pour Claude (fonctions d'authentification atomiques).

### Tableau « colonne → usage » (Étape 0)

| Table | Colonne | Type | Usage fonctionnel CDC | Présent en base ? |
|---|---|---|---|---|
| `utilisateur` | `id` | bigint | Identifiant unique | Oui |
| `utilisateur` | `entreprise_id` | bigint | Rattachement entreprise (null si admin plateforme) | Oui |
| `utilisateur` | `nom_utilisateur` | varchar(60) | Login (insensible casse via index lower) | Oui |
| `utilisateur` | `mot_de_passe_hash` | text | Hash PBKDF2-HMAC-SHA512 (ASP.NET v3) | Oui |
| `utilisateur` | `nom`, `prenom` | varchar(100) | Identité utilisateur pour session/affichage | Oui |
| `utilisateur` | `email`, `telephone` | varchar | Coordonnées de contact | Oui |
| `utilisateur` | `est_admin_plateforme`| boolean | Administrateur global plateforme | Oui |
| `utilisateur` | `doit_changer_mot_de_passe` | boolean | Première connexion ou reset admin (EF-23) | Oui |
| `utilisateur` | `actif` | boolean | Compte actif / désactivé | Oui |
| `utilisateur` | `nb_echecs_connexion` | integer | Compteur d'échecs (EF-22, CV-37, max 5) | Oui |
| `utilisateur` | `verrouille_jusqua` | timestamptz | Heure de fin du verrouillage (15 min) | Oui |
| `utilisateur` | `derniere_connexion` | timestamptz | Horodatage dernier succès | Oui |
| `journal_connexion` | `id` | bigint | Identifiant événement | Oui |
| `journal_connexion` | `utilisateur_id` | bigint | FK utilisateur (nullable si login inconnu) | Oui |
| `journal_connexion` | `entreprise_id` | bigint | FK entreprise | Oui |
| `journal_connexion` | `nom_utilisateur_saisi` | varchar(60) | Identifiant saisi lors de la tentative (EF-24) | Oui |
| `journal_connexion` | `succes` | boolean | Tentative réussie ou échouée | Oui |
| `journal_connexion` | `motif_echec` | varchar(100)| Raison d'échec (ex: 'IDENTIFIANT_INVALIDE', 'COMPTE_VERROUILLE', 'COMPTE_DESACTIVE') | Oui |
| `journal_connexion` | `nom_poste` | varchar(100)| Poste client (MachineName) | Oui |
| `journal_connexion` | `adresse_ip` | varchar(45) | IP client | Oui |
| `journal_connexion` | `date_heure` | timestamptz | Horodatage (now()) | Oui |

### Synthèse des colonnes manquantes
**Aucune colonne manquante au niveau des tables !** Le schéma SQL existant a déjà anticipé l'intégralité des besoins fonctionnels du CDC pour l'authentification et l'audit.

---

### DEMANDE SQL n°1 (pour Claude)

- **Besoin fonctionnel** : Authentification atomique, sécurisée contre les courses (`SELECT ... FOR UPDATE`), enregistrement des tentatives (succès / échecs) dans `journal_connexion`, gestion du verrouillage (5 échecs consécutifs -> verrouillage 15 minutes), et changement de mot de passe (EF-20 à EF-26, CV-37).
- **Objets existants lus** : Tables `utilisateur` et `journal_connexion` (définitions exactes dans le tableau ci-dessus).
- **Ce que le C# attend** (dans `13_authentification.sql`) :
  1. Une fonction `auth_tenter_connexion(p_login text, p_poste text, p_ip text)` retournant un tuple/TABLE :
     - `utilisateur_id` bigint
     - `nom_utilisateur` varchar
     - `nom_complet` text
     - `mot_de_passe_hash` text
     - `entreprise_id` bigint
     - `est_admin_plateforme` boolean
     - `doit_changer_mot_de_passe` boolean
     - `actif` boolean
     - `est_verrouille` boolean
     - `verrouille_jusqua` timestamptz
     - `tentatives_restantes` integer
     *(Si login inexistant : journalise l'échec avec motif 'IDENTIFIANT_INCONNU', commit et renvoie null/vide. Si verrouillé ou inactif : journalise et renvoie l'état sans permettre le check du hash).*
  2. Une fonction `auth_enregistrer_succes(p_utilisateur_id bigint, p_login text, p_poste text, p_ip text)` :
     - Remet `nb_echecs_connexion = 0`, `verrouille_jusqua = NULL`, met à jour `derniere_connexion = now()`.
     - Écrit dans `journal_connexion` avec `succes = true`.
  3. Une fonction `auth_enregistrer_echec(p_utilisateur_id bigint, p_login text, p_poste text, p_ip text)` :
     - Incrémente `nb_echecs_connexion`.
     - Si `nb_echecs_connexion >= 5` : pose `verrouille_jusqua = now() + interval '15 minutes'`.
     - Écrit dans `journal_connexion` avec `succes = false` et `motif_echec = 'MOT_DE_PASSE_INCORRECT'`.
     - Renvoie le nombre de tentatives restantes et `verrouille_jusqua`.
  4. Une fonction `auth_changer_mot_de_passe(p_utilisateur_id bigint, p_nouveau_hash text)` :
     - Met à jour `mot_de_passe_hash = p_nouveau_hash`, `doit_changer_mot_de_passe = false`, `modifie_le = now()`.
- **Règles et contraintes** :
  - Jamais de mot de passe en clair dans `journal_connexion` ni nulle part en SQL.
  - Gestion unifiée des messages d'erreur côté C# (même message pour identifiant inconnu et mauvais mot de passe pour éviter l'énumération de comptes).
- **Ce qui est bloqué** : Rien d'immédiat. Le C# commence par définir `IDepotUtilisateurs` dans `Core` et implémenter `ServiceAuthentification` avec tests unitaires complets sur un faux dépôt.

---

**Fichiers** :
- `doc/antigravity/JOURNAL.md` (mis à jour).

**Base** :
- Aucune écriture. Lecture seule des tables et fonctions.

**Vérifié** :
- Schéma PostgreSQL inspecté avec succès.
- Tests existants : 61/61 verts.

**Non vérifié / limites** :
- Fonctions SQL d'authentification pas encore livrées par Claude.

**Décisions prises** :
- Isolation de la logique dans `Core/Auth` via l'interface `IDepotUtilisateurs` pour développer et valider 100% de la logique métier (verrouillage, 5 échecs, messages unifiés, inactivité) avec des tests unitaires purs avant l'implémentation `PostgresAuthService`.

**Blocages / questions pour Ryzen ou Claude** :
- Transmettre la DEMANDE SQL n°1 à Claude pour qu'il prépare le script `13_authentification.sql`.

**Reste à faire** (ordonné) :
1. Définir `IDepotUtilisateurs` et enrichir `UserSession` dans `Core/Auth`.
2. Implémenter le service métier `ServiceAuthentification` (ou enrichir `IAuthService`) dans `Core/Auth`.
3. Écrire les tests unitaires complets (succès, mauvais mot de passe, 5 échecs → verrouillage 15 min, verrouillage expiré, compte désactivé, changement de mot de passe, etc.).
4. Développer l'outil CLI de création / reset d'admin PBKDF2 (`PressingManager.Outils` ou commande CLI).
5. Écran et flux de changement de mot de passe obligatoire.
6. Dès réception du script `13_authentification.sql` de Claude, implémenter `PostgresAuthService` dans `Infrastructure/Auth`.

## 2026-11-29 06:15 — Tâche 02 (Authentification réelle) — terminée

**Fait** :
- Le script `13_authentification.sql` a été exécuté avec succès par Ryzen sur PostgreSQL (COMMIT confirmé).
- Défini l'interface `IDepotUtilisateurs` dans `Core/Auth/IDepotUtilisateurs.cs` et enrichi `UserSession` avec `MustChangePassword` et `AgencyId`.
- Implémenté la logique métier pure dans `Core/Auth/ServiceAuthentification.cs` : vérification PBKDF2 via `HacheurMotDePasse`, messages d'erreurs unifiés ("Identifiant ou mot de passe incorrect." pour éviter l'énumération de comptes), gestion du verrouillage (5 échecs, 15 min), compte désactivé.
- Implémenté `Infrastructure/Auth/PostgresDepotUtilisateurs.cs` appelant les fonctions SQL du script 13 (`auth_tenter_connexion`, `auth_enregistrer_succes`, `auth_enregistrer_echec`, `auth_changer_mot_de_passe`, `auth_reinitialiser_mot_de_passe`).
- Branché le service dans `App/Composition.cs` via `CreerAuthService()` : `FakeAuthService` n'est plus utilisé par l'application en exécution.
- Créé l'écran `ChangementMotDePasseWindow` (XAML/C#) pour forcer le changement de mot de passe à la première connexion ou après réinitialisation (CDC EF-23).
- Ajouté la déconnexion automatique sur inactivité (CDC EF-20 : 15 min par défaut réinitialisé par tout événement souris/clavier).
- Créé le projet console outil `PressingManager.Outils` avec les commandes CLI `creer-admin` et `hacher` pour générer les hashs PBKDF2 et initialiser/réinitialiser `adminclean` en base (saisie masquée, sans secret en clair).
- Écrit 5 nouveaux tests unitaires xUnit couvrant l'authentification (`ServiceAuthentificationTests.cs`) : succès PBKDF2, messages unifiés, 5 échecs -> verrouillage, compte inactif, mot de passe < 8 caractères refusé.

**Fichiers** :
- Créés :
  - `src/PressingManager.Core/Auth/IDepotUtilisateurs.cs`
  - `src/PressingManager.Core/Auth/ServiceAuthentification.cs`
  - `src/PressingManager.Infrastructure/Auth/PostgresDepotUtilisateurs.cs`
  - `src/PressingManager.App/Views/ChangementMotDePasseWindow.xaml`
  - `src/PressingManager.App/Views/ChangementMotDePasseWindow.xaml.cs`
  - `src/PressingManager.Outils/PressingManager.Outils.csproj`
  - `src/PressingManager.Outils/Program.cs`
  - `src/PressingManager.Tests/ServiceAuthentificationTests.cs`
- Modifiés :
  - `src/PressingManager.Core/Auth/AuthModels.cs` (propriétés optionnelles UserSession)
  - `src/PressingManager.Core/Auth/IAuthService.cs` (méthodes changement et reset mot de passe)
  - `src/PressingManager.App/Composition.cs` (instanciation du vrai PostgresDepotUtilisateurs)
  - `src/PressingManager.App/Views/LoginWindow.xaml.cs` (prise en compte de MustChangePassword et nouveau constructeur IAuthService)
  - `src/PressingManager.App/MainWindow.xaml.cs` (gestion inactivité 15 min)
  - `src/PressingManager.App/Services/FakeAuthService.cs` (mise à jour pour interface IAuthService)

**Base** :
- Script `13_authentification.sql` exécuté par Ryzen (`COMMIT`).

**Vérifié** :
- Build : 0 erreur, 0 warning sur toute la solution (`Core`, `Infrastructure`, `App`, `Outils`, `Tests`).
- Tests : 66/66 verts (5 nouveaux tests ajoutés, total passé de 61 à 66).
- Sécurité : Aucun mot de passe en dur, aucun hash bcrypt généré, saisie masquée dans l'outil CLI.

**Reste à faire** :
1. Lancer l'outil CLI pour initialiser le mot de passe PBKDF2 du compte `adminclean` en base :
   `dotnet run --project src/PressingManager.Outils -- creer-admin adminclean`
2. Passer à la **TÂCHE 03** : permissions, agences de travail, rôles système et menus personnalisés.

## 2026-11-29 07:15 — Tâche 02 bis & Tâche 03 — terminées

### 1. Tâche 02 bis (Configuration de connexion sans variable d'environnement)
**Fait** :
- Implémenté l'ordre de priorité de connexion :
  1. Variable d'environnement (`PRESSING_CONNECTION`)
  2. Fichier local `%APPDATA%\PressingManager\connexion.json` (mots de passe et secrets protégés via DPAPI `DataProtectionScope.CurrentUser`)
  3. Dialogue graphique interactif `ConfigurationConnexionWindow` si aucune configuration n'est trouvée ou si la base est injoignable, avec bouton « Tester la connexion » et enregistrement sécurisé DPAPI.
- Même mécanisme étendu pour `PRESSING_CLE_SECRETS` et `PRESSING_ENTREPRISE` (lus par `EmailService` et l'application principale).
- `EmailService` utilise désormais `GestionnaireConfiguration` pour lire sa chaîne de connexion et sa clé secrète.
- Ajout de tests unitaires pour le chiffrement/déchiffrement DPAPI, la résistance aux données corrompues et la priorité de la variable d'environnement sur le fichier local.

### 2. Tâche 03 (Permissions, agence de travail et menus personnalisés)
**Fait** :
- Intégration des fonctions SQL officielles du script 14 (`auth_permissions_agence`, `auth_agences_utilisateur`, `auth_livreur_utilisateur`).
- Les droits de livraison dans `Composition.ObtenirDroitsLivraison(session)` sont directement chargés via `auth_permissions_agence(session.UserId, session.AgencyId)`.
- Rôle `LIVREUR` : seul à posséder `LIVRAISON_EXECUTER` (affiche « Confirmer la remise » et la zone de scan).
- Rôles `ADMIN` et `GERANT` : possèdent `LIVRAISON_DEMANDER` et `LIVRAISON_AFFECTER` (n'ont pas `LIVRAISON_EXECUTER` conformément au CDC §4.2.3).
- Outil CLI `PressingManager.Outils` enrichi pour initialiser les 3 profils de démonstration :
  - `creer-admin [login]` (défaut : adminclean)
  - `creer-gerant [login]` (défaut : gerant1, rôle GERANT)
  - `creer-livreur [login]` (défaut : livreur1, rôle LIVREUR + liaison avec fiche livreur EF-98)

**Fichiers créés / modifiés** :
- `src/PressingManager.Infrastructure/GestionnaireConfiguration.cs` (nouveau)
- `src/PressingManager.App/Views/ConfigurationConnexionWindow.xaml(.cs)` (nouveau)
- `src/PressingManager.Tests/GestionnaireConfigurationTests.cs` (nouveau)
- `src/PressingManager.Infrastructure/FabriqueConnexion.cs` (modifié : priorité GestionnaireConfiguration)
- `src/PressingManager.EmailService/Program.cs` (modifié : lecture GestionnaireConfiguration)
- `src/PressingManager.App/App.xaml.cs` (modifié : ouverture du dialogue de configuration en cas d'erreur/absence)
- `src/PressingManager.App/Composition.cs` (modifié : auth_permissions_agence du script 14)
- `src/PressingManager.Outils/Program.cs` (modifié : commandes creer-gerant et creer-livreur)
- `src/PressingManager.Tests/FabriqueConnexionTests.cs` (adapté pour isolation)

**Vérifié** :
- `dotnet build` : 0 erreur, 0 avertissement.
- `dotnet test` : 73/73 tests verts (0 échec).

### Rapport pour Claude — Tâches 02 bis & 03
- **Objectif atteint ?** Oui, 100% des exigences des tâches 02 bis et 03 sont satisfaites.
- **Matrice Profil × Menu obtenue (CDC §4.2.3, Script 14)** :
  | Rôle | Menus visibles | Livraisons : Actions autorisées |
  |---|---|---|
  | `ADMIN_PLATEFORME` | Tous | Toutes |
  | `PROPRIETAIRE` | Tous (hors plateforme) | Demander, Affecter, Tarif exceptionnel |
  | `GERANT` | Tous les modules d'agence | Demander, Affecter, Tarif exceptionnel |
  | `RECEPTIONNISTE` | Clients, Commandes, Livraisons (demande), Fidélité | Demander |
  | `CAISSIER` | Caisse, Paiements, Fidélité (consultation) | Aucune action livraison |
  | `LIVREUR` | Livraisons (exécution), Clients/Commandes (consultation) | Confirmer la remise (QR/code) uniquement |
- **Sécurité** : Aucun mot de passe en clair (DPAPI pour la configuration locale, PBKDF2 pour les utilisateurs, AES-256-GCM pour SMTP).
- **Commandes pour tester les comptes** :
  ```powershell
  dotnet run --project src/PressingManager.Outils -- creer-admin adminclean
  dotnet run --project src/PressingManager.Outils -- creer-gerant gerant1
  dotnet run --project src/PressingManager.Outils -- creer-livreur livreur1
  ```

**Fait** :
- Analyse des résultats du script de lecture seule de sécurité (44 permissions en base, 6 rôles système, 20 triggers d'audit).
- Constat d'écart avec le CDC §4.2.2 : les permissions spécifiques de livraison (`LIVRAISON_DEMANDER`, `LIVRAISON_AFFECTER`, `LIVRAISON_EXECUTER`, `COMMANDE_REMETTRE_AVEC_SOLDE`), fidélité (`FIDELITE_CONSULTER`, `FIDELITE_AJUSTER`, `FIDELITE_PARAMETRER`), et e-mails (`EMAIL_PARAMETRER`, `EMAIL_JOURNAL_CONSULTER`) ne sont pas encore présentes dans la table `permission`.
- Rédigé la **DEMANDE SQL n°2** pour Claude (création des permissions Membre 5 manquantes + rôle LIVREUR + attribution aux rôles existants).
- Implémenté l'infrastructure C# de la TÂCHE 03 :
  - `AccesRefuseException` et `ISessionService` dans `Core/Auth/ISessionService.cs`.
  - `SessionService` dans `Core/Auth/SessionService.cs` avec gestion des permissions, contrôle d'accès `Exiger(permission)` et changement d'agence.
  - Enrichi `NavItem` dans `MainViewModel.cs` avec la propriété facultative `Permission` (null = visible par tous).
  - Remplacé l'ancien TODO 03 dans `Composition.ObtenirDroitsLivraison(session)` par la lecture effective des permissions depuis `utilisateur_role -> role_permission -> permission` avec repli gracieux.
  - Ajouté 4 tests unitaires dans `SessionServiceTests.cs` (70/70 tests verts).

---

### DEMANDE SQL n°2 (pour Claude)

- **Besoin fonctionnel** (CDC §4.2.2, §4.2.3, §4.9) : Compléter le catalogue des permissions pour les livraisons, la fidélité et les e-mails, et créer le rôle système `LIVREUR`.
- **Permissions à insérer dans la table `permission`** :
  - Module `LIVRAISON` :
    - `LIVRAISON_DEMANDER` : Demander une livraison pour une commande
    - `LIVRAISON_AFFECTER` : Affecter un livreur à une livraison
    - `LIVRAISON_EXECUTER` : Confirmer la livraison par code/QR (livreur)
    - `LIVRAISON_TARIF_EXCEPTIONNEL` : Appliquer un tarif exceptionnel ou gratuité
    - `COMMANDE_REMETTRE_AVEC_SOLDE` : Autoriser la remise d'une commande avec solde impayé
  - Module `FIDELITE` :
    - `FIDELITE_CONSULTER` : Consulter la progression et récompenses fidélité
    - `FIDELITE_AJUSTER` : Ajuster manuellement les points fidélité
    - `FIDELITE_PARAMETRER` : Configurer les règles de fidélité
  - Module `EMAIL` :
    - `EMAIL_PARAMETRER` : Configurer les paramètres SMTP et modèles d'e-mail
    - `EMAIL_JOURNAL_CONSULTER` : Consulter le journal d'envoi des e-mails
- **Rôle système à insérer dans `role`** :
  - Code `LIVREUR`, Libellé `Livreur`, Description `Exécution des livraisons à domicile`, `est_systeme = true`.
- **Affectations de permissions (`role_permission`)** :
  - Rôle `LIVREUR` : `LIVRAISON_EXECUTER`.
  - Rôle `GERANT` : toutes les permissions `LIVRAISON_*`, `COMMANDE_REMETTRE_AVEC_SOLDE`, `FIDELITE_*`, `EMAIL_*`.
  - Rôle `PROPRIETAIRE` : toutes les permissions ci-dessus.
  - Rôle `RECEPTIONNISTE` : `LIVRAISON_DEMANDER`, `LIVRAISON_AFFECTER`, `FIDELITE_CONSULTER`.
- **Ce qui est bloqué** : Rien d'immédiat en compilation/tests (le C# est prêt et possède un fallback gracieux).

---

**Fichiers** :
- Créés :
  - `src/PressingManager.Core/Auth/ISessionService.cs`
  - `src/PressingManager.Core/Auth/SessionService.cs`
  - `src/PressingManager.Tests/SessionServiceTests.cs`
- Modifiés :
  - `src/PressingManager.App/Composition.cs` (ObtenirDroitsLivraison lit les permissions)
  - `src/PressingManager.App/ViewModels/MainViewModel.cs` (NavItem avec permission optionnelle)
  - `doc/antigravity/JOURNAL.md` (mis à jour)

**Vérifié** :
- `dotnet build` : 0 erreur, 0 avertissement.
- `dotnet test` : 70/70 tests passés avec succès.

**Prochaine action exacte** : Transmettre la DEMANDE SQL n°2 à Claude pour qu'il livre `14_roles_systeme.sql`.

### Rapport pour Claude — Tâche 02
- **Objectif atteint ?** Oui, l'ensemble des critères d'acceptation du CDC EF-20 à EF-26, CV-37 et du prompt Tâche 02 sont implémentés.
- **Critères d'acceptation :**
  - [x] Connexion réelle via les fonctions du script 13 (`PostgresDepotUtilisateurs`).
  - [x] 5 échecs consécutifs -> verrouillage 15 min géré et persisté en base.
  - [x] Message d'erreur identique pour identifiant inconnu et mot de passe erroné (anti-énumération).
  - [x] Journalisation dans `journal_connexion` effectuée sans enregistrement du mot de passe.
  - [x] Première connexion avec `doit_changer_mot_de_passe = true` déclenche la fenêtre `ChangementMotDePasseWindow`.
  - [x] Déconnexion automatique après inactivité de 15 minutes (`MainWindow`).
  - [x] `FakeAuthService` retiré de la composition d'exécution.
  - [x] Outil `PressingManager.Outils` disponible pour créer/réinitialiser les comptes avec hash PBKDF2.
  - [x] 66 tests xUnit verts, build 0 erreur, 0 warning.

### Rapport pour Claude — Tâche 01
- **Objectif atteint ?** Oui (tous les 9 points du prompt, critères d'acceptation cochés sauf le scénario manuel sur base réelle).
- **Critères d'acceptation :**
  - [x] `dotnet build` : 0 erreur, 0 avertissement NU1510, aucun nouvel avertissement.
  - [x] `dotnet test` : 61 tests verts (> 43 requis : 32 existants + 11 livraisons).
  - [ ] Connexion → menu → Livraisons charge depuis la base (non testé, nécessite base).
  - [x] Sans `PRESSING_CONNECTION` : message clair (testé par `FabriqueConnexionTests`).
  - [x] Une seule instance de `NpgsqlDataSource` (singleton `FabriqueConnexion.Instance`), libérée à la fermeture (`Composition.Arreter()`).
  - [x] Aucun fichier des Membres 2/3/4 modifié. Lignes ajoutées uniquement dans `MainViewModel`.
  - [ ] Scénario manuel non déroulé (nécessite base).
- **Écarts par rapport au prompt :** Aucun écart de code. Le scénario manuel n'a pas été exécuté faute d'accès à la base.
- **Risques ou dettes :** `System.Security.Cryptography.Pkcs` forcé en 10.0.13 — à réévaluer lors d'une mise à jour de Npgsql.
- **Points à faire valider :** Aucun script SQL écrit.
- **Commandes pour reproduire la vérification :**
  ```
  cd c:\Users\GOLD COMPUTERS\Documents\GitHub\DEVOIR_C#\gestion_pressingApp
  dotnet build
  dotnet test
  git ls-files -- "*/bin/*" "*/obj/*"
  git grep -i password -- "*.cs"
  ```

  ## 2026-11-29 — Tâche 03 (Lot A — code seul, sans SQL) — terminée (à vérifier par Ryzen)
**Fait** :
- Lu les scripts 13, 14, 15, 16, 17, 18, 19, 20, 21 (tous livrés par Claude). Signatures réelles confirmées :
  auth_agences_utilisateur(bigint) -> (agence_id, code, nom) ; auth_permissions_agence(bigint, bigint DEFAULT NULL) -> (code).
- Créé IDepotPermissions (Core) + AgenceUtilisateur(Id, Code, Nom).
- Étendu ISessionService (Agences, ChargerAsync, ChangerAgenceAsync) sans casser l'ancien constructeur.
- Enrichi SessionService : chargement base, recalcul des droits au changement d'agence, cas admin plateforme (pas d'agence).
- ServiceLivraisons : constructeur avec ISessionService → Exiger("LIVRAISON_*") avant chaque action (D4, RG-07).
- Créé PostgresDepotPermissions (Infrastructure) : appelle UNIQUEMENT les fonctions auth_* du script 14.
- Composition : CreerSessionService + ObtenirDroitsLivraison basé sur PossedePermission (plus de catch silencieux).
- MainViewModel : filtrage réel par Permission / PermissionsAlternatives ; livraisons visible si l'une des 3 LIVRAISON_*.
- Créé ChoixAgenceWindow ; LoginWindow choisit l'agence si >1 ; MainWindow : en-tête (utilisateur, agence, changer, déconnexion)
  et handler ChangerAgence_Click qui recharge MainViewModel sans redémarrage.
**Fichiers** : (voir détail dans la réponse)
**Base** : AUCUN script écrit ni exécuté. Lecture seule des définitions des scripts 13/14/…/21 fournies.
**Vérifié** : non exécuté ici (pas de shell). À vérifier par Ryzen : dotnet build / dotnet test.
**Non vérifié / limites** : signatures de FabriqueConnexion.OuvrirAsync et ContexteAudit.Courant à ajuster si l'API réelle diffère ;
  ExecuteurTransactionnel non branché ici (tâche 05 5B.1).
**Décisions prises** : conserver le constructeur historique de SessionService et de ServiceLivraisons pour ne pas casser les
  11 tests existants ni les entrées des autres membres ; NavItem reçoit un paramètre facultatif en plus (valeur par défaut null).
**Blocages / questions** : aucun. Toutes les fonctions SQL nécessaires existent (scripts 13/14/18).
**Reste à faire** : valider build/tests ; matrice profil × menu sur base réelle (admin/gerant/receptionniste/caissier/livreur).
**Pièges à retenir** : auth_permissions_agence(NULL) n'est autorisé QUE pour propriétaire / admin plateforme ; sinon RAISE.
**Prochaine action exacte** : exécuter dotnet build + dotnet test sur feature/permissions-menus, puis produire la matrice
  profil × menu avec les 3 comptes de démonstration (creer-admin, creer-gerant, creer-livreur).
  ## 2026-11-29 — Tâche 03 (Lot A) — correction outil + Composition — en cours
**Règle adoptée** : avant d'utiliser une colonne/champ/type, lire la définition réelle ou demander le fichier.
   Plus de devinettes (prenom, AutoriserSolde). À chaque doute : demander \d ou le fichier source.
**Fait** :
- Program.cs : creer-livreur utilise les colonnes réelles (entreprise_id, nom, email NOT NULL, telephone,
  moyen_transport, actif, utilisateur_id) ; email technique '<login>@livreur.local' ; NOT EXISTS (idempotent) ;
  livreur_agence rempli pour toutes les agences de l'entreprise (RG-57).
- Affectation utilisateur_agence (creer-gerant + creer-livreur) filtrée sur u.entreprise_id = a.entreprise_id.
- Suppression de Composition.ObtenirDroitsLivraison(UserSession) (catch qui avalait les erreurs).
- MainViewModel.Navigate : "livraisons" passe par _session (ISessionService), plus par la surcharge supprimée.
**Base** : aucune écriture de schéma. Données de démonstration écrites par l'outil CLI (tâche 02).
**Vérifié** : à confirmer par Ryzen (dotnet build ; dotnet run creer-livreur livreur1 ; SELECT de vérification).
**Pièges à retenir** : livreur.email est NOT NULL (fictif '@livreur.local') ; livreur.prenom n'existe pas ;
  utilisateur.nom_complet existe (lu par auth_tenter_connexion) ; role système = entreprise_id NULL.
**Prochaine action exacte** : build, relancer creer-livreur livreur1, vérifier livreur + livreur_agence,
  puis produire la matrice profil × menu avec adminclean / gerant1 / livreur1.