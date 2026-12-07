# KING PRESSING — Installation et démarrage de l’équipe

Ce document explique comment installer la base PostgreSQL, charger les données de démonstration identiques pour toute l’équipe et lancer l’application.

## 1. Prérequis

Installer PostgreSQL 17 avec `psql.exe`. Le serveur doit écouter sur `localhost:5432`.

Vérifier le serveur :

```powershell
& "C:\Program Files\PostgreSQL\17\bin\pg_isready.exe" -h localhost -p 5432
```

Le résultat attendu est :

```text
localhost:5432 - accepting connections
```

Le mot de passe PostgreSQL est propre à chaque ordinateur. Il ne doit pas être écrit dans le dépôt, dans le code ou dans une chaîne de connexion partagée.

## 2. Première installation complète — base de développement

Depuis la racine du projet :

```powershell
powershell -ExecutionPolicy Bypass `
  -File database\installer_base.ps1 `
  -AvecDemo
```

Le script demande le mot de passe du rôle PostgreSQL `postgres`.

Attention : sans `-MigrationsSeulement`, l’installeur supprime et recrée la base locale `pressing`. Cette commande est destinée à une première installation ou à une base de développement que l’on peut réinitialiser.

L’option `-AvecDemo` installe automatiquement :

- le schéma et les migrations ;
- une entreprise de démonstration et deux agences ;
- les comptes de test ;
- le catalogue et les prix ;
- les clients et les commandes ;
- les zones et tarifs de livraison ;
- le compte livreur et son rattachement à l’agence `AG01` ;
- les données nécessaires aux tests d’e-mails et de fidélité.

## 3. Mise à jour d’une base existante

Pour conserver les données locales et appliquer uniquement les nouvelles migrations :

```powershell
powershell -ExecutionPolicy Bypass `
  -File database\installer_base.ps1 `
  -MigrationsSeulement
```

Si la base possède déjà une ancienne partie des données de démonstration, charger les éléments manquants avec :

```powershell
powershell -ExecutionPolicy Bypass `
  -File database\demo\charger_donnees_demo_manuellement.ps1
```

Le script demande de taper `DEMO`, puis le mot de passe PostgreSQL. Il détecte une installation démo partielle et ajoute automatiquement les zones, tarifs et le livreur sans supprimer la base.

Le script SQL d’extension peut aussi être exécuté directement si nécessaire :

```powershell
& "C:\Program Files\PostgreSQL\17\bin\psql.exe" `
  -h localhost `
  -p 5432 `
  -U postgres `
  -d pressing `
  -v ON_ERROR_STOP=1 `
  -f database\demo\ajouter_livraisons_demo.sql
```

## 4. Comptes de démonstration

Le mot de passe commun des comptes démo est :

```text
Demo2026!
```

Comptes disponibles :

| Compte | Rôle principal |
|---|---|
| `demo.admin` | Administrateur plateforme |
| `demo.proprio` | Propriétaire |
| `demo.gerant` | Gérant |
| `demo.recep` | Réceptionniste |
| `demo.atelier` | Agent de production |
| `demo.caisse` | Caissier |
| `demo.livreur` | Livreur |

Le compte `demo.livreur` ne doit voir que sa tournée, son historique et les actions de confirmation de livraison prévues pour son rôle.

Vérifier les comptes :

```powershell
& "C:\Program Files\PostgreSQL\17\bin\psql.exe" `
  -h localhost -p 5432 -U postgres -d pressing `
  -c "SELECT nom_utilisateur, entreprise_id, actif FROM utilisateur WHERE nom_utilisateur LIKE 'demo.%' ORDER BY nom_utilisateur;"
```

Sept comptes actifs doivent être présents.

## 5. Connexion de l’application

La configuration de connexion est propre à chaque poste. Utiliser les informations PostgreSQL locales configurées pendant l’installation, puis lancer l’application depuis la racine :

```powershell
dotnet restore
dotnet build
dotnet run --project src\PressingManager.App
```

Depuis le dossier `src`, cette commande équivalente fonctionne aussi :

```powershell
dotnet run --project PressingManager.App
```

Si NuGet est déjà restauré et que l’on ne veut pas restaurer à nouveau les paquets :

```powershell
dotnet build --no-restore
dotnet run --project src\PressingManager.App --no-build
```

## 6. Test rapide du parcours livraison

1. Se connecter avec `demo.gerant` ou `demo.proprio`.
2. Ouvrir **Livraisons**.
3. Sélectionner une commande au statut **Terminée**.
4. Cliquer sur **Nouvelle livraison**.
5. Choisir une zone avec son tarif XAF.
6. Affecter la livraison à `Moussa David`.
7. Se connecter avec `demo.livreur`.
8. Vérifier la tournée du jour et l’historique.
9. Confirmer avec le code reçu dans les données de livraison ou tester le contenu QR au format :

```text
PMLIV|id_livraison|code
```

Le client de démonstration `jean.kamga@example.cm` est prévu pour les scénarios e-mail. Les adresses en `example.cm` ne sont pas de vraies boîtes de réception.

## 7. E-mails

Le service d’e-mails utilise une clé secrète locale et la configuration SMTP de chaque installation. Ne jamais ajouter de mot de passe Gmail ou de clé dans Git.

Générer une clé locale :

```powershell
cd src\PressingManager.EmailService
dotnet run -- generer-cle
```

Définir ensuite la variable d’environnement dans le terminal de l’application et du service :

```powershell
$env:PRESSING_CLE_SECRETS = "CLE_GENEREE_LOCALement"
```

Configurer Gmail avec un mot de passe d’application, jamais avec le mot de passe principal du compte Google :

```powershell
dotnet run -- configurer
```

Tester l’envoi :

```powershell
dotnet run -- test votre@adresse.example
```

Lancer ensuite le service :

```powershell
dotnet run
```

Le service traite la file `email_sortant` périodiquement. Les erreurs, renvois et reports sont visibles dans l’écran **E-mails** selon les permissions du compte.

## 8. Tests SQL disponibles

Le test des cinq commandes et des e-mails est disponible ici :

```text
database/tests/test_membre5_cinq_commandes.sql
```

Il suppose que les données de démonstration sont chargées et termine par un `ROLLBACK`.

## 9. Dépannage rapide

- **`schema_version` introuvable** : lancer l’installeur sans `-MigrationsSeulement` sur une base de développement neuve.
- **`demo.proprio introuvable`** : charger la démo complète avec `installer_base.ps1 -AvecDemo`.
- **Aucune zone ou tarif disponible** : exécuter `charger_donnees_demo_manuellement.ps1` ou `ajouter_livraisons_demo.sql`.
- **Erreur `commande_creer` avec PostgreSQL 17** : appliquer les migrations avec `installer_base.ps1 -MigrationsSeulement`; la migration `020_correctif_commande_creer_postgresql17.sql` corrige ce cas.
- **Erreur NuGet** : vérifier la connexion réseau et relancer `dotnet restore`. Ne pas supprimer les fichiers source pour contourner l’erreur.
- **Connexion applicative impossible** : vérifier le serveur PostgreSQL, la base `pressing`, le rôle utilisé et la configuration locale de connexion.

Les changements de code et de base doivent être accompagnés d’une note dans `doc/antigravity/JOURNAL.md`. Aucun mot de passe, clé Gmail ou mot de passe PostgreSQL ne doit être commité.
