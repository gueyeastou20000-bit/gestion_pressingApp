# Sauvegarde et restauration — Pressing Manager

Conforme au CDC §5.3 et §7.10. Tout se fait **sur le serveur** (le PC où tourne PostgreSQL), jamais depuis un poste client.

| Exigence du CDC | Mise en œuvre |
|---|---|
| `pg_dump` au format personnalisé chaque nuit | Tâche planifiée « Pressing Manager - Sauvegarde nocturne », heure au choix (02:00 par défaut) |
| Sauvegarde manuelle avec `SAUVEGARDE_GERER` | Bouton de l'application (`SauvegardeDepot.DemanderAsync`), exécuté dans les 15 minutes par la seconde tâche |
| Rétention 7 / 4 / 12 | Dossiers `quotidien` (7), `hebdomadaire` (4, le dimanche), `mensuel` (12, le 1er du mois) |
| Second support | Copie dans `-DossierCopie` (disque externe, NAS, dossier réseau) |
| Chiffrement AES-256 hors du serveur | Copie externe chiffrée (AES-256 + signature HMAC-SHA256), fichiers `.dump.chiffre` |
| Vérification d'intégrité, alerte en cas d'échec | `pg_restore --list` après chaque sauvegarde ; en cas d'échec, notification « Échec de la sauvegarde » au propriétaire |
| Compte de sauvegarde en lecture seule | `pressing_sauvegarde`, dont le mot de passe est généré et stocké dans un fichier réservé à SYSTEM et aux administrateurs |
| Restauration dans une base vierge, contrôle de version | `restaurer.ps1` |

## Installation (une fois, sur le serveur)

Prérequis : toutes les migrations appliquées (`installer_base.ps1`), PowerShell ouvert **en tant qu'administrateur**.

```powershell
powershell -ExecutionPolicy Bypass -File database\sauvegarde\installer_sauvegarde.ps1 -Heure "02:00" -DossierCopie "E:\SauvegardesPressing"
```

**Important :** le script crée la clé de chiffrement `C:\ProgramData\PressingManager\cle_sauvegarde.key`. **Recopiez-la sur une clé USB rangée hors du serveur.** Si le serveur est perdu, les copies externes sont illisibles sans cette clé.

Test immédiat :

```powershell
Start-ScheduledTask -TaskName "Pressing Manager - Sauvegarde nocturne"
Get-Content C:\PressingManager\Sauvegardes\journal_sauvegardes.log -Tail 10
```

## Restauration après une panne

1. Fermer Pressing Manager sur **tous** les postes. Sur un serveur réinstallé, installer d'abord PostgreSQL 17 et exécuter `00_roles.sql` (comptes), puis passer à l'étape 2.
2. Sur le serveur, en administrateur :
   ```powershell
   # Depuis une sauvegarde du serveur
   powershell -ExecutionPolicy Bypass -File database\sauvegarde\restaurer.ps1 -Fichier "C:\PressingManager\Sauvegardes\quotidien\pressing_20261129_020000.dump" -Remplacer

   # Depuis la copie externe chiffrée (serveur réinstallé)
   powershell -ExecutionPolicy Bypass -File database\sauvegarde\restaurer.ps1 -Fichier "E:\SauvegardesPressing\pressing_20261129_020000.dump.chiffre" -FichierCle "F:\cle_sauvegarde.key" -Remplacer
   ```
3. Le script restaure dans une base **neuve**, puis affiche la version du schéma, le nombre d'entreprises et la date de la dernière commande. Après votre confirmation, il remplace la base `pressing`. L'ancienne base est renommée, jamais supprimée.
4. Sur un serveur réinstallé, refaire ensuite `installer_sauvegarde.ps1`.
5. Rouvrir l'application et vérifier les dernières opérations.

Le CDC recommande un test de restauration chaque trimestre : lancer `restaurer.ps1` **sans** `-Remplacer`, vérifier la base créée, puis la supprimer.
