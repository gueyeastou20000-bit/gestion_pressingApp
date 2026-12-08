# Service d'envoi des e-mails (Membre 5)

Cette archive ne contient que des fichiers NOUVEAUX. Les trois fichiers existants de `Core/Email`
(modèles, contrats, `LivraisonQr`) ne sont pas touchés.

## 1. Installation (une fois)

```powershell
# Paquets de la couche Infrastructure
dotnet add src/PressingManager.Infrastructure package MailKit --version 4.9.0
dotnet add src/PressingManager.Infrastructure package QRCoder --version 1.6.0
# Le service d'envoi rejoint la solution
dotnet sln add src/PressingManager.EmailService/PressingManager.EmailService.csproj
# Le projet de tests doit référencer Core (et avoir xunit)
dotnet add src/PressingManager.Tests reference src/PressingManager.Core/PressingManager.Core.csproj
dotnet build
dotnet test
```

Dans pgAdmin : exécuter `sql/11_configuration_smtp.sql` (une seule fois, d'un seul bloc).

## 2. Compte Gmail

1. Activer la validation en deux étapes sur le compte Gmail.
2. Créer un « mot de passe d'application » (16 caractères) : https://myaccount.google.com/apppasswords
3. Utiliser CE mot de passe, jamais celui du compte. Ne le mettre dans aucun fichier du dépôt.

## 3. Mise en route (PowerShell, depuis la racine du dépôt)

```powershell
$env:PRESSING_CONNECTION = "Host=localhost;Port=5432;Database=pressing;Username=postgres;Password=VOTRE_MOT_DE_PASSE"

dotnet run --project src/PressingManager.EmailService -- generer-cle
# copier la valeur affichée, puis :
$env:PRESSING_CLE_SECRETS = "LA_CLE_AFFICHEE"

dotnet run --project src/PressingManager.EmailService -- configurer      # saisir l'adresse Gmail et le mot de passe d'application
dotnet run --project src/PressingManager.EmailService -- test votre@adresse.com
dotnet run --project src/PressingManager.EmailService                    # lance le service (Ctrl+C pour arrêter)
```

Gardez la clé : sans elle, le mot de passe enregistré en base est inutilisable (il faut refaire `configurer`).

## 4. Essai de bout en bout

1. `UPDATE client SET email = 'votre@adresse.com', consentement_email = true WHERE prenom = 'Aïcha';`
2. Passer une commande de ce client à `TERMINEE` : un e-mail « commande prête » apparaît dans `email_sortant`.
3. Le service l'envoie au cycle suivant (30 s). Vérifier : `SELECT id, type_email, statut, derniere_erreur FROM email_sortant ORDER BY id DESC;`
4. Pour le QR : demander puis assigner une livraison (blocs 3 et 4 du scénario) ; l'e-mail du client contient l'image du QR.

## 5. Comportement

- Coupure Internet ou serveur injoignable : l'e-mail est reporté de 2 minutes, sans compter une tentative (RG-75).
- Configuration SMTP absente ou limite horaire atteinte : reporté, sans compter une tentative.
- Refus du serveur (mauvais mot de passe, adresse invalide) : `email_marquer_echec`, 5 tentatives au maximum.
- Le service lance aussi toutes les heures `expirer_livraisons()`, `expirer_recompenses()` et `generer_derniers_avertissements()`.
- Un seul service doit tourner par base. Plusieurs ne dupliqueraient rien (verrou `SKIP LOCKED`), mais ce n'est pas testé.





le proprio et gerant devrait avoir une interface de gestion personnel les permettants d ajouter des personnes ou de gerer le personnel(changer leur droit leur role) le proprio pourrait lui en plus gerer des gerants ajouter comme supprimer mais le gerant c est le proprio qui le gere uniquement &#x20;

tu remarqueras depuis la derniere fois l papli a evoluer donc prend sen contexte avant toute modificaiton