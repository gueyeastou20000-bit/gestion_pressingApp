# Résumé du travail — Membre 5 (livraisons, fidélité, e-mails)

**Projet :** Pressing Manager — C#, WPF, .NET 10, PostgreSQL
**Référence :** Cahier des charges v1.0 du 27 novembre 2026
**Date du point :** 28 novembre 2026

---

## 1. Ma mission

Le tableau de bord et les rapports étaient une fausse piste : les rapports relèvent d'un autre membre. Ma mission réelle, d'après le cahier des charges, couvre trois modules :

- **Livraisons** : demande, affectation d'un livreur, confirmation de réception.
- **Fidélité** : récompenses communes aux agences d'une entreprise.
- **E-mails** : notifications aux clients, avec file d'attente et envoi par SMTP.

---

## 2. Travail effectué

### 2.1 Livraisons

- Demande de livraison liée à une commande, avec **frais figés** au moment de la demande (RG-52).
- Affectation d'un livreur, avec génération d'un **code à 6 chiffres**, dont seule l'empreinte est stockée (EF-103).
- Le client reçoit le code par e-mail, en chiffres et sous forme de **QR code**. Le QR contient `PMLIV|<n° livraison>|<code>`.
- Le livreur confirme dans la fenêtre de l'application, par **scan du QR ou saisie du code**, sans serveur web, ce qui respecte le périmètre du CDC.
- La confirmation enregistre la date, le **nom du réceptionnaire**, et le code ou la signature (EF-104).
- **Blocage après 5 mauvais codes**, et **expiration** de la livraison non confirmée dans les 24 h.
- Si le client n'a pas d'e-mail ou de consentement, l'agence reçoit le code pour le communiquer par téléphone (EF-103).

### 2.2 Paiements impayés et commandes non soldées

Nous avons confirmé que la livraison **rejette la remise d'une commande non soldée** :

| Situation | Résultat |
|---|---|
| Solde restant et pas d'autorisation | **Refus** : `SOLDE_NON_REGLE` (RG-27, EF-106) |
| Client insolvable, remise autorisée par un utilisateur ayant la permission `COMMANDE_REMETTRE_AVEC_SOLDE` | Remise acceptée **avec un motif obligatoire**, conservé dans la livraison |
| Paiement à la livraison | Il s'enregistre d'abord ; le solde est relu au moment de la confirmation |
| Commande non prête | Refus : `COMMANDE_NON_PRETE` (RG-54) |

Une commande remise avec un solde impayé **n'est pas comptée en fidélité** (RG-62).

### 2.3 Fidélité

- Une commande compte **une seule fois**, quand elle est livrée **et** soldée.
- **Annulation ou remboursement total** : la commande est décomptée et la récompense déclenchée est annulée si elle n'a pas été utilisée (RG-63).
- Récompenses avec **date d'expiration** (90 jours par défaut) et statuts disponible, utilisée, expirée, annulée.
- **Une seule récompense par commande**, non cumulable avec une remise exceptionnelle par défaut (RG-66).
- Une récompense obtenue dans une agence s'utilise dans toutes les agences de l'entreprise (RG-65).
- **Ajustement manuel** avec motif obligatoire et historique non modifiable (EF-116).
- **Progression** « 7 / 10 » disponible pour la fiche client (EF-111).

### 2.4 E-mails (côté base)

- **File d'attente** alimentée dans la transaction métier : si l'opération échoue, aucun e-mail n'est créé (RG-73).
- **Consentement obligatoire** : pas d'e-mail sans adresse valide et sans consentement (RG-72).
- **Un seul e-mail par événement** pour « commande prête » et « dernier avertissement » (RG-74).
- **Code et QR effacés** de la file dès l'envoi réussi (EF-146).
- Nouvelles tentatives en cas d'erreur, 5 au maximum, aux délais du CDC : 1, 5, 15, 60 minutes, puis 6 heures (script 12).
- **Réseau injoignable = report sans compter d'essai** (`email_reporter`), pour qu'une coupure Internet ne fasse jamais passer un e-mail en échec (RG-75).
- **Renvoi manuel** d'un e-mail en échec (`email_renvoyer`, EF-145) et **journal** consultable sans contenu des messages (`v_email_journal`).
- **Configuration SMTP par entreprise** (script 11) : mot de passe chiffré AES-256-GCM, clé hors base.

### 2.5 Livrables

| Fichier | Contenu |
|---|---|
| `07_livraisons_fidelite_emails.sql` | Création initiale des tables et fonctions |
| `08_livraison_qr.sql` | Étape intermédiaire (secret QR de 128 bits), remplacée par le script 09 |
| `09_livraison_conforme_cdc.sql` | Confirmation conforme au CDC, contrôle du solde, consentement |
| `10_fidelite_conforme_cdc.sql` | Fidélité conforme au CDC |
| `11_configuration_smtp.sql` | Table `configuration_smtp` (une par entreprise, mot de passe chiffré) |
| `12_email_reprise_cdc.sql` | Délais de reprise du CDC, report, renvoi manuel, journal |
| `src/PressingManager.EmailService` | Service C# d'envoi (MailKit, QRCoder) : commandes `generer-cle`, `configurer`, `test`, et boucle d'envoi toutes les 30 s avec maintenance horaire |
| `01_Modifications_DB_pour_Membre2.md` | Détail de toutes les modifications de la base et des besoins |

### 2.6 Vérification

- **Vérification de conformité** de tout le travail face au cahier des charges, avec liste des écarts restants.
- **Scénario de bout en bout exécuté sur la vraie base** : demande, affectation, e-mail en file, refus d'un mauvais code, refus sans nom de réceptionnaire, refus avec solde impayé, confirmation avec autorisation et motif, rejeu refusé, fidélité (commande livrée mais non soldée non comptée, récompense déclenchée par ajustement).
- **Envoi réel validé avec Gmail** : les 3 types d'e-mails sont reçus ; une erreur TLS transitoire a été reprise avec succès ; le code et le QR sont effacés de la file après envoi.
- Les cas limites (remboursement total, expiration, récompense unique par commande, blocage après 5 essais) ont été testés sur une copie simplifiée, pas sur la vraie base.

---

## 3. Décisions prises et adaptation au cahier des charges

| Décision | Adaptation |
|---|---|
| Confirmation par QR code scanné par le livreur | Conservée. Le QR transporte le code à 6 chiffres du CDC ; scan dans une fenêtre de l'application (pas de serveur web, pas d'application mobile, hors périmètre §2.4) |
| Gmail pour l'envoi | Autorisé par le CDC avec un mot de passe d'application, à condition que la configuration soit **propre à chaque entreprise** (RG-76) |
| Fidélité sur les commandes livrées | Complétée : il faut aussi qu'elles soient soldées (RG-62) |
| Dernier avertissement après 15 jours | **Hors CDC**, à faire valider par le chef de projet |
| Le livreur n'a qu'un nom et un e-mail | Écart avec EF-98 (téléphone, moyen de transport, agence) : à valider ou à compléter |
| Application des interfaces selon les droits | Une seule application WPF dont les menus dépendent des permissions (CDC §7.4, EF-152) ; le client du pressing n'a pas d'interface en V1 |

---

## 4. Travail attendu

### 4.1 À faire par moi

| Priorité | Tâche | Détail |
|---|---|---|
| 1 | **Service d'envoi des e-mails (Gmail)** — fait, à finir | Déjà fait : report sans compter d'essai quand le réseau est coupé, limite horaire, configuration SMTP absente. Reste : notification de l'administrateur après échec, modèles modifiables (§4.14.3) |
| 2 | **Écrans WPF de livraison** | Demande, affectation (affichage du code quand il n'y a pas d'e-mail), fenêtre de confirmation avec scan du QR. Boutons visibles selon les permissions |
| 3 | Mise en conformité restante | Statuts de livraison « Planifiée » et « En cours » avec historique, champs du livreur, adresse et créneau, gratuité et tarif exceptionnel, e-mails manquants, modèles d'e-mail modifiables, idempotence (EF-144) |
| 4 | Fidélité : compléments | Récompense « prestation offerte », statistiques (EF-117), numéro de carte |
| 5 | Tests d'intégration et documentation | Quand les modules des autres membres seront livrés |

### 4.2 Attendu des autres membres

| Besoin | Pour qui |
|---|---|
| Case « Consentement e-mail » dans la fiche client | Membre 2 |
| Corriger l'alerte « commande prête » créée 3 fois | Membre 2 |
| Statut « Prête à être récupérée », ou confirmation que `TERMINEE` en tient lieu | Membre 3 |
| Frais de livraison dans une rubrique distincte (RG-53) | Membre 3 |
| Application de la remise de fidélité sur la commande | Membre 3 |
| Paiement à la livraison avant la confirmation ; connaître le trigger sur `paiement` | Membre 4 |
| Décision sur l'API intermédiaire, droits applicatifs, RLS, `app.utilisateur_id` | Membre 1 |

### 4.3 Points d'attention

- Le service C# a été compilé et exécuté sur le poste de l'équipe, avec un vrai compte Gmail. Ne jamais commiter `obj/` ni `bin/`.
- Le mot de passe d'application Gmail, le mot de passe `postgres` et la clé `PRESSING_CLE_SECRETS` ont été affichés pendant les essais : **les régénérer** avant tout partage.
- Le mot de passe du compte `adminclean` de test est provisoire et doit être changé avant tout partage de la base.
- La base est partagée par un backup binaire : il faudra décider comment l'équipe la distribue (scripts SQL communs ou restauration du backup).