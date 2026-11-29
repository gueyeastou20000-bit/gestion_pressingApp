# Écran de livraison (Membre 5)

Archive de fichiers NOUVEAUX uniquement. Elle ne remplace ni `MainWindow`, ni la solution, ni les `.csproj`.

| Fichier | Rôle |
|---|---|
| `Core/Livraisons/ModelesLivraison.cs` | Modèles, droits (`DroitsLivraison`), contrat `ILivraisonRepository` |
| `Core/Livraisons/ServiceLivraisons.cs` | Droits, validations, lecture du QR scanné, messages en français |
| `Infrastructure/Livraisons/PostgresLivraisonRepository.cs` | Appelle `demander_livraison`, `assigner_livreur`, `confirmer_livraison` ; lit les listes |
| `App/Views/LivraisonsView.cs` | Écran : liste, filtres, boutons selon les droits, zone de scan |
| `App/Views/DialoguesLivraison.cs` | Fenêtres : nouvelle livraison, affectation, confirmation |
| `App/Views/Ui.cs`, `LivraisonsWindow.cs` | Utilitaires et fenêtre d'accueil provisoire |
| `Tests/LivraisonsTests.cs` | 11 tests xUnit de la logique |

## Mise en route

1. Copier les fichiers dans les dossiers correspondants, puis `dotnet build` et `dotnet test`.
2. Ouvrir la fenêtre, sans toucher au fichier d'un autre membre : coller ces lignes là où vous avez déjà un `NpgsqlDataSource`
   (par exemple dans le constructeur de `MainWindow`, temporairement) :

```csharp
var contexte = new ContexteAudit(null, Environment.MachineName);
var service = new ServiceLivraisons(
    new PostgresLivraisonRepository(source, contexte), DroitsLivraison.Tous);   // Tous = provisoire, avant la connexion
new LivraisonsWindow(service, entrepriseId: 1).Show();
```
   (`using PressingManager.Core.Livraisons; using PressingManager.Infrastructure.Livraisons; using PressingManager.App.Views;`)

3. Données de test (une seule fois) : un livreur, une zone et son tarif.

```sql
INSERT INTO livreur(entreprise_id, nom, email) VALUES (1, 'Moussa', 'moussa@test.cm');
INSERT INTO zone_livraison(entreprise_id, nom) VALUES (1, 'Akwa');
INSERT INTO tarif_livraison(entreprise_id, zone_id, prix, devise_code)
  VALUES (1, (SELECT id FROM zone_livraison WHERE nom = 'Akwa'), 1000, 'XAF');
```

## Démonstration

1. **Nouvelle livraison** : choisir une commande, une zone, une adresse. Le tarif de la zone est figé.
2. **Affecter un livreur** : si le client a un e-mail et son consentement, le code et le QR partent par e-mail.
   Sinon, la fenêtre affiche le code à lui donner par téléphone.
3. **Confirmer** : deux façons.
   - Placer le curseur dans « Scan du QR » et scanner (un lecteur de QR « tape » le contenu puis Entrée).
     Sans lecteur : coller `PMLIV|<n° livraison>|<code>` puis Entrée.
   - Sélectionner la ligne « En cours », cliquer « Confirmer la remise » et saisir le code.
   Dans les deux cas, le nom de la personne qui réceptionne est obligatoire.
4. Solde impayé : la base refuse. Seul un utilisateur ayant le droit « remise avec solde » voit la case d'autorisation, avec motif obligatoire.

## Ce qui n'est pas fait

- Lecture du QR par la webcam (nécessite ZXing et un paquet caméra). Le scan se fait par lecteur ou collage.
- Signature à la place du code (EF-104) : le paramètre existe côté base, pas l'écran.
- Les droits viennent de l'extérieur (`DroitsLivraison`). Ils ne sont pas encore lus dans les rôles de la base.
- Annulation d'une livraison depuis l'écran.

## Si une requête échoue

Le dépôt lit ces colonnes de `livraison` : `prix`, `devise_code`, `tentatives`, `assignee_le`, `livree_le`, `cree_le`,
`nom_receptionnaire`, `mode_confirmation`, `motif_remise_solde`, et la fonction `prix_livraison_zone(zone)`.
Un message « column ... does not exist » indique le nom à adapter dans `PostgresLivraisonRepository.cs`.
