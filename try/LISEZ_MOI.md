# Écrans Fidélité / E-mails / Rapports — mise en forme + test des e-mails

## 1. Installer (dans PressingManager.App)
1. SUPPRIMER les anciens fichiers : Views/JournalEmailView.cs, Views/FideliteClientView.cs, Views/RapportsView.cs
2. Copier : Views/*.xaml, Views/*.xaml.cs et ViewModels/JournalEmailViewModel.cs, FideliteViewModel.cs, RapportsViewModel.cs
3. Nettoyer puis compiler : supprimer bin/ et obj/, `dotnet build` (non compilé de mon côté : SDK 8 seulement ici).
   MainWindow.xaml ne change pas (les DataTemplates pointent déjà sur ces noms de vues).

## 2. Voir des e-mails
Dans pgAdmin (outil Query, Ctrl+A puis F5), sur la base `pressing` : database/demo/demo_emails_membre5.sql
→ 1 envoyé, 2 en échec, 2 en attente. Rejouable. Puis dans l'écran E-mails : Actualiser.
- Sélectionner un « ECHEC » → « Renvoyer (échec) » : il repasse en attente.
- Sélectionner un « EN_ATTENTE » → « Reporter de 10 min ».

## 3. Envoyer pour de vrai
a. `cd PressingManager.EmailService` ; `dotnet run -- generer-cle` → mettre la valeur dans PRESSING_CLE_SECRETS (même clé pour l'App et le service).
b. `dotnet run -- configurer` (Gmail : smtp.gmail.com, 587, StartTls, mot de passe d'application).
c. Test : `dotnet run -- test votre@adresse` ou, dans l'App (lancée depuis le terminal où PRESSING_CLE_SECRETS est défini),
   carte « Tester l'envoi » en bas de l'écran E-mails (droit EMAIL_PARAMETRER, ex. propriétaire).
d. `dotnet run` (PRESSING_CONNECTION = rôle pressing_service) traite la file toutes les 30 s : le message COMMANDE_PRETE de rose.t@example.cm part ou passe en ECHEC avec la raison visible.
Les adresses « .demo@example.cm » sont fictives : elles échoueront, c'est voulu pour tester le renvoi.
