# Modifications de la base de données et besoins — Membre 5 (livraisons, fidélité, e-mails)

**Destinataire : Membre 2** (à lire avant de relier ses modules à la base)
**Base :** PostgreSQL 17, base `pressing` (restaurée depuis `pressing.backup`, 34 tables au départ)
**Référence :** Cahier des charges v1.0 du 27 novembre 2026 (EF, RG, CV cités ci-dessous)
**Scripts à appliquer, dans l'ordre :** `07` → `08` → `09` → `10` → `11` → `12` → `13` → `15` → `16` → `17` → `18` → `19` → `20` (chacun une seule fois, d'un seul bloc, F5 sans sélection)

---

## 1. Ce qui change dans la base, en résumé

| Script | Rôle | État |
|---|---|---|
| 07 | Crée la file d'e-mails, les livraisons, les livreurs, les zones et tarifs, la fidélité de base, les triggers « commande prête » et « fidélité » | Exécuté chez moi |
| 08 | Remplace le code de livraison et le lien du livreur par un secret QR de 128 bits | Exécuté chez moi |
| 09 | Remplace le secret QR par le **code à 6 chiffres du CDC** (le QR le transporte). Ajoute les contrôles de solde, de commande prête et de consentement | Exécuté chez moi |
| 10 | Met la fidélité en conformité avec le CDC (éligibilité, annulation, expiration, historique) | Exécuté chez moi |
| 11 | Crée `configuration_smtp` : un SMTP par entreprise, mot de passe chiffré AES-256-GCM (clé hors base, variable `PRESSING_CLE_SECRETS`) — RG-76 | Exécuté chez moi |
| 12 | Reprise des e-mails conforme au CDC : délais 1, 5, 15, 60 min puis 6 h ; `email_reporter` (report sans compter d'essai) ; `email_renvoyer` (renvoi manuel, EF-145) ; vue `v_email_journal` sans contenu des messages | Testé sur copie simplifiée, **à exécuter sur la vraie base** |
| 13 | Fonctions d'authentification : tentative de connexion, succès, échec (verrouillage 5 échecs / 15 min paramétrable), changement et réinitialisation du mot de passe, journal de connexion (EF-20 à EF-24) | Testé sur copie simplifiée, **à exécuter sur la vraie base** |
| 15 | Annulation d'une livraison (`annuler_livraison`), statut d'e-mail `ANNULE` | Idem |
| 16 | Modèles d'e-mail modifiables par entreprise, avec catalogue de variables et contrôles (§4.14.3) | Idem |
| 17 | Statuts de livraison du CDC (vue `v_livraison_etat`), historique `livraison_historique`, démarrage, échec avec motif, replanification (tentative + 1) | Idem |
| 18 | Livreur : téléphone, moyen de transport, lien utilisateur, affectation aux agences (RG-57) ; une réaffectation annule l'ancien code | Idem |
| 19 | Adresse détaillée, créneaux, zones par agence, gratuité au seuil, tarif exceptionnel, tarifs sans chevauchement, liste du jour du livreur | Idem |
| 20 | Montants des tables du Membre 5 en `numeric(18,2)` | Idem |

La base passe de **34 à 43 tables**. Les scripts 07 à 20 créent des objets, mais ne touchent aux données existantes que de deux façons : les livraisons déjà assignées repartent à « à assigner » (scripts 08 et 09), et les récompenses existantes reçoivent une date d'expiration (script 10).

---

## 2. Ce que le Membre 2 doit savoir en priorité

### 2.1 Modification d'une table qui n'est pas la mienne : `client`

```sql
ALTER TABLE client ADD COLUMN consentement_email boolean NOT NULL DEFAULT false;
```

- Le CDC exige ce champ (§4.4, RG-72, EF-143) : **aucun e-mail n'est envoyé à un client sans adresse ni consentement**.
- La colonne n'existait pas dans le backup. Je l'ai ajoutée à la main avant d'exécuter le script 09.
- **À faire de votre côté :** ajouter la case « Consentement e-mail » (non cochée par défaut, retirable à tout moment) à la fiche client, et intégrer cette colonne au script commun de création de la base.
- Tous les clients existants sont à « non ». Pour tester : `UPDATE client SET consentement_email = true WHERE email IS NOT NULL;`

### 2.2 Triggers posés sur des tables partagées

| Trigger | Table | Quand | Effet |
|---|---|---|---|
| `trg_commande_mail_prete` | `commande` | Passage à `TERMINEE` | Met en file l'e-mail « commande prête » (un seul par commande) |
| `trg_commande_fidelite` | `commande` | Passage à `LIVREE` ou `ANNULEE` | Évalue la fidélité (gain, annulation, libération d'une récompense) |
| `trg_paiement_fidelite` | `paiement` | Après chaque insertion | Réévalue la fidélité de la commande (paiement qui solde, remboursement total) |

Ils ne modifient pas les commandes ni les paiements : ils ne font qu'écrire dans les tables du module (`email_sortant`, `mouvement_fidelite`, `recompense_client`).

### 2.3 Dépendances de mon code sur vos objets

Si l'un de ces éléments change de nom ou de sens, mes fonctions cassent :

- `v_commande_solde` : colonnes `numero`, `net_paye`, `solde_restant` (jointure par `numero`).
- `commande` : colonnes `statut`, `montant_total`, `sous_total`, `montant_remise`, `devise_code`, `date_livraison`, `date_retrait_prevue`, `date_depot`, `client_id`, `agence_id`, `entreprise_id`, `numero`.
- `paiement` : colonne `commande_id`.
- `client` : `email`, `consentement_email`, `agence_creation_id`.
- Statuts de commande utilisés : `EN_ATTENTE`, `EN_TRAITEMENT`, `TERMINEE`, `LIVREE`, `ANNULEE`. Je traite **`TERMINEE` comme « prête à être récupérée »**.
- Table `parametre` : clés lues `delai_dernier_avertissement_jours` (15), `livraison_max_tentatives` (5), `livraison_delai_heures` (24), `email_max_tentatives` (5).

---

## 3. Tables créées

| Table | Rôle |
|---|---|
| `email_sortant` | File d'attente des e-mails. Types : `COMMANDE_PRETE`, `DERNIER_AVERTISSEMENT`, `LIVRAISON_QR_CLIENT`, `LIVRAISON_AFFECTATION_LIVREUR`, `RECOMPENSE_FIDELITE`. Statuts : `EN_ATTENTE`, `ENVOYE`, `ECHEC` |
| `livreur` | Livreurs de l'entreprise (nom, e-mail, actif) |
| `zone_livraison` | Zones de livraison de l'entreprise |
| `tarif_livraison` | Tarif par zone, avec dates de validité |
| `livraison` | Livraison liée à une commande : adresse, prix figé, statut, code haché, tentatives, réceptionnaire, signature, motif de remise avec solde |
| `regle_fidelite` | Une seule règle active par entreprise : seuil, type et valeur de la récompense, montant minimum, validité en jours, cumul |
| `recompense_client` | Récompenses obtenues : statut, expiration, commande déclencheur, agences d'obtention et d'utilisation |
| `mouvement_fidelite` | Historique du compteur (`GAIN`, `ANNULATION`, `AJUSTEMENT`), **écriture seule** (modification et suppression refusées) |

### Statuts et règles à connaître

- **Livraison :** `DEMANDEE` → `ASSIGNEE` → `LIVREE`, avec `NON_LIVREE` (non confirmée dans le délai) et `ANNULEE`. Une seule livraison vivante par commande.
- **Récompense :** `DISPONIBLE`, `UTILISEE`, `EXPIREE`, `ANNULEE`. Une seule récompense par commande (index unique).

---

## 4. Fonctions à appeler depuis l'application

| Fonction | Rôle | Retour |
|---|---|---|
| `demander_livraison(commande, zone, adresse)` | Crée la demande, fige le tarif de la zone | id de la livraison |
| `assigner_livreur(livraison, livreur)` | Génère le code à 6 chiffres (haché en base), met les e-mails en file | `NULL` si le code part par e-mail, **le code en clair** si le client n'a pas d'e-mail ou de consentement (l'agence le donne par téléphone) |
| `confirmer_livraison(livraison, code, receptionnaire, signature, autoriser_solde, motif)` | Confirme la remise | Texte : `OK`, `INTROUVABLE`, `DEJA_LIVREE`, `NON_CONFIRMABLE`, `EXPIREE`, `BLOQUEE`, `CODE_INCORRECT`, `RECEPTIONNAIRE_REQUIS`, `PREUVE_REQUISE`, `COMMANDE_NON_PRETE`, `SOLDE_NON_REGLE` |
| `expirer_livraisons()` | Passe en `NON_LIVREE` les livraisons non confirmées après le délai | nombre |
| `utiliser_recompense(recompense, commande)` | Marque la récompense utilisée, renvoie la remise | montant de la remise |
| `ajuster_fidelite(client, points, motif)` | Ajustement manuel avec motif | — |
| `fidelite_progression(client)` | Progression « 7 / 10 » | progression, seuil, récompenses disponibles |
| `expirer_recompenses()` | Passe les récompenses échues en `EXPIREE` | nombre |
| `email_marquer_envoye(id)` / `email_marquer_echec(id, erreur)` | À appeler par le service d'envoi | — |
| `generer_derniers_avertissements()` | Met en file un dernier avertissement (commande non récupérée depuis 15 jours) | nombre |

**Les fonctions renvoient un texte plutôt que de lever une exception pour la confirmation** : une exception annulerait le compteur d'essais. Les autres erreurs arrivent sous forme d'exceptions PostgreSQL avec un message en français, à afficher tel quel.

### Contrôles de la confirmation de livraison

1. Livraison assignée et non expirée (24 h par défaut).
2. Nom du réceptionnaire obligatoire.
3. Preuve : code à 6 chiffres (5 essais maximum, puis `BLOQUEE`) **ou** signature.
4. Commande à `TERMINEE` (prête).
5. Solde nul, **sauf** `p_autoriser_solde = true` avec un motif. L'application ne doit passer `true` que si l'utilisateur a la permission `COMMANDE_REMETTRE_AVEC_SOLDE`.

### Règle de fidélité (RG-62)

Une commande fait progresser le compteur **une seule fois**, quand elle est `LIVREE` **et** soldée (avec le montant minimum éventuel). Une commande annulée ou intégralement remboursée est décomptée, et la récompense qu'elle avait déclenchée est annulée si elle n'a pas été utilisée.

---

## 5. Tâches planifiées à prévoir dans l'application

| Tâche | Fréquence conseillée |
|---|---|
| Envoyer les e-mails en attente (service C#, MailKit) | toutes les 30 secondes (CDC §7.11) |
| `expirer_livraisons()` | toutes les heures |
| `expirer_recompenses()` | une fois par jour |
| `generer_derniers_avertissements()` | une fois par jour (fonction hors CDC, à faire valider) |

---

## 6. Ce que je demande à l'équipe

| # | Besoin | Pour qui | Pourquoi |
|---|---|---|---|
| 1 | Ajouter la case « Consentement e-mail » à la fiche client | Membre 2 (clients) | Sans elle, aucun e-mail client ne part |
| 2 | Alerte interne « commande prête » créée **3 fois** dans mon test (une par passage à `TERMINEE`) | Membre 2 | Ce n'est pas mon trigger |
| 3 | **Statut « Prête à être récupérée »** : le CDC en prévoit 6, le backup en a 5. J'utilise `TERMINEE` à sa place | Membre 3 | RG-26 et RG-54 en dépendent |
| 4 | **Frais de livraison** : le CDC les veut distincts des prestations (`montant_frais_livraison`, RG-53). Pour l'instant ils ne sont **pas** ajoutés à la commande | Membre 3 | À décider : colonne dédiée, ou ligne de commande |
| 5 | **Application de la remise de fidélité** : `utiliser_recompense` renvoie le montant mais ne l'applique pas à `montant_remise` | Membre 3 | CV-12 exige « remise appliquée » |
| 6 | **Paiement à la livraison** : il doit s'enregistrer **avant** `confirmer_livraison` | Membre 4 | Le solde est relu au moment de la confirmation |
| 7 | Trigger `trg_paiement_fidelite` posé sur `paiement` | Membre 4 | À connaître, pour éviter les conflits |
| 8 | API intermédiaire (CDC §7.1) ou connexion directe de WPF à la base ? | Membre 1 | Détermine où vivent les appels ci-dessus |
| 9 | `GRANT` au rôle applicatif et politiques RLS à copier de la table `commande` pour les 8 nouvelles tables | Membre 1 | Non faits : ils dépendent du rôle utilisé en production |
| 10 | Renseigner `app.utilisateur_id` et `app.nom_poste` à chaque connexion | Membre 1 | `ajuster_fidelite` enregistre l'auteur avec ce réglage |
| 11 | Configuration SMTP **propre à chaque entreprise** (mot de passe chiffré) | Membre 1 / 5 | RG-76 : l'e-mail part avec le SMTP de l'entreprise |

---

## 7. Écarts restants par rapport au CDC (à trancher ensemble)

- **Statuts de livraison** : le CDC prévoit « À affecter, Planifiée, En cours, Livrée, Échec, Annulée » et un historique de chaque changement (EF-101, RG-56). La base n'a que 5 statuts et pas de table d'historique. Après un échec, le CDC replanifie la même livraison (tentative + 1) ; ici on en crée une nouvelle.
- **Livreur** : le CDC prévoit nom, téléphone, moyen de transport, actif, et une affectation à l'agence (EF-98, RG-57). La table n'a que le nom et l'e-mail, au niveau de l'entreprise.
- **Adresse et créneau** : quartier, point de repère, téléphone de contact et créneau souhaité manquent (EF-91, EF-92).
- **Tarifs** : pas de seuil de gratuité (EF-95), pas de tarif exceptionnel (EF-96), pas de contrainte de non-chevauchement (§9.9). Retrait des frais d'une livraison annulée (RG-58) non géré.
- **File d'e-mails** : délais de reprise, journal (`v_email_journal`) et renvoi manuel traités par le script 12. Restent : notification à l'administrateur après échec définitif, idempotence stricte (EF-144), **modèles d'e-mail modifiables** par l'administrateur (§4.14.3, les modèles sont aujourd'hui dans le code), QR affiché dans le corps du message alors que EF-147 parle de « pas de pièce jointe » (à valider).
- **E-mails prévus par le CDC et absents** : commande enregistrée, commande en retard, livraison effectuée, réinitialisation de mot de passe.
- **Hors CDC, à valider** : e-mail « dernier avertissement après 15 jours » ; e-mail d'affectation au livreur (le CDC prévoit une notification interne) ; numéro WhatsApp dans les données de l'e-mail (WhatsApp est hors périmètre V1).
- **Types monétaires** : `numeric(12,2)` dans mes tables, le CDC indique `numeric(18,2)`.
- **Fidélité** : pas de récompense de type « prestation offerte », pas de statistiques EF-117, pas de table de carte avec numéro.

---

## 8. Ce qui a été testé

| Test | Où |
|---|---|
| Scripts 09 et 10 exécutés sans erreur | Sur la vraie base (PostgreSQL 17) |
| Scénario de bout en bout : demande, affectation, e-mail en file avec QR, refus de mauvais code, refus sans nom, refus avec solde impayé, confirmation avec autorisation et motif, rejeu refusé | Sur la vraie base |
| Fidélité : progression, récompense, e-mail, commande livrée mais non soldée non comptée | Sur la vraie base |
| Fidélité : remboursement total et annulation, expiration, récompense unique par commande, non-cumul avec remise exceptionnelle, historique immuable | Sur une copie simplifiée (PostgreSQL 16), **pas sur la vraie base** |
| Blocage après 5 mauvais codes, livraison expirée, signature, commande non prête | Sur une copie simplifiée (PostgreSQL 16), **pas sur la vraie base** |

| Service d'e-mails C# (MailKit, Gmail STARTTLS 587, mot de passe d'application) : 3 types d'e-mails reçus (livraison au client, affectation au livreur, fidélité) | Sur la vraie base, avec un vrai compte Gmail |
| Reprise après erreur réseau (échec TLS transitoire, puis réussite au nouvel essai) | Sur la vraie base |
| Code et QR effacés de `email_sortant.donnees` après envoi ; aucun trigger d'audit sur `livraison` (le hachage du code n'entre pas dans le journal immuable) | Sur la vraie base |
| Script 12 (délais, report, renvoi, vue) | Copie simplifiée (PostgreSQL 16), **pas sur la vraie base** |