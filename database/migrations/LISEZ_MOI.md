# Migrations de la base

Toute modification de la base (nouvelle table, nouvelle colonne, nouvelle fonction, trigger, index, droit) passe par un fichier ici. Personne ne modifie la base à la main dans pgAdmin sans écrire la migration correspondante, sinon les autres membres n'auront pas la même base.

## Règles

1. **Un fichier par changement**, nommé `NNN_description_courte.sql` : `001_consentement_sms.sql`, `002_table_reclamation.sql`…
2. **Le numéro est réservé avant d'écrire.** Avant de commencer, annoncez dans le groupe « je prends la 003 ». Deux branches ne doivent jamais avoir le même numéro.
3. **Une migration fusionnée dans `main` ne se modifie plus.** Pour corriger, on écrit une nouvelle migration.
4. **Chaque migration se termine par son enregistrement** dans `schema_version` (voir `_modele.sql`). Le script d'installation vérifie cette ligne.
5. Les migrations s'exécutent dans une seule transaction (`psql -1`) : n'y mettez ni `BEGIN` ni `COMMIT`.
6. **Jamais de données personnelles ni de secrets** (mots de passe, clés, adresses réelles).
7. Pour une nouvelle table, accordez les droits à `pressing_app` dans la même migration.
8. Sur une table d'un autre membre (ex. ajouter une colonne à `client`), prévenez son responsable dans la description de la pull request.

## Appliquer les migrations des autres

La migration 014 ajoute le logo d'entreprise aux paramètres SMTP. La migration 015 complète les e-mails de création et de livraison confirmée. La migration 016 ajoute l'envoi manuel immédiat de modèles structurés (facture/récapitulatif, demande de paiement, rapport de commande, fidélité et promotion), avec journalisation et reprise en file si le SMTP est indisponible. La migration 017 rend les fonctions de gestion du personnel disponibles tout en réservant au propriétaire les actions sur les comptes gérants. La migration 018 réinstalle et vérifie les fonctions de consultation des rôles manquantes. La migration 024 ajoute l’émission plateforme et l’activation unique des clés d’abonnement; l’application ne modifie plus le plan directement et recharge les droits depuis PostgreSQL. La migration 025 ajoute l’affichage « Comptes connectés » au menu latéral; une session devient inactive si aucun signal n’est reçu pendant 75 secondes.

Pour créer une clé, connecter l’application comme administrateur plateforme et ouvrir « Clés d’abonnement ». La clé en clair n’est affichée qu’à l’émission; ne pas la stocker dans un dépôt ni la transmettre publiquement. Le client l’active dans « Licence & Abonnement ». PostgreSQL conserve uniquement l’empreinte, refuse une seconde activation et attribue les quotas du plan dans la même transaction.

Après avoir récupéré `main` (`git pull` puis `git merge main` dans votre branche) :

```powershell
powershell -ExecutionPolicy Bypass -File database\installer_base.ps1 -MigrationsSeulement
```

Vos données locales sont conservées. Pour repartir d'une base propre, lancez le script sans option.

Pour appliquer une migration faire
## powershell -ExecutionPolicy Bypass -File database\installer_base.ps1 -MigrationsSeulement
