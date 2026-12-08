# Contexte métier et grille d’audit — KING PRESSING

## 1. Parcours réel d’un pressing

Un pressing ne gère pas seulement une commande et un paiement. Il suit des articles physiques qui doivent rester identifiables du dépôt jusqu’à la restitution. Le parcours métier de référence est le suivant :

1. **Dépôt et diagnostic** : identification du client, examen de chaque article, étiquette d’entretien, matière, taches, boutons, déchirures et précautions.
2. **Étiquetage et rattachement** : chaque pièce doit être liée à la commande, au client, à l’agence et à la date de retrait. Un numéro, une étiquette ou un code-barres limite les erreurs de remise.
3. **Tri et préparation** : orientation vers le traitement adapté, avec les consignes et anomalies visibles par l’atelier.
4. **Détachage et traitement** : détachage local, lavage, nettoyage à sec ou autre procédé selon le textile et les consignes.
5. **Finition** : séchage si nécessaire, repassage, mise en forme, pliage et conditionnement.
6. **Contrôle qualité** : vérification des taches restantes, coutures, boutons, odeurs, présentation et correspondance avec la commande.
7. **Mise à disposition** : rangement ou localisation des articles propres, notification du client, retrait en agence ou livraison.
8. **Remise et clôture** : vérification de l’identité ou du code, paiement du solde éventuel, remise de tous les articles et clôture de la commande.
9. **Après-vente** : réclamation, article manquant ou endommagé, remboursement ou indemnisation, traçabilité de la décision.

Les sources professionnelles consultées décrivent toutes ce noyau : diagnostic à la réception, traitement adapté, contrôle qualité et finition [1], dépôt, analyse, détachage, nettoyage, repassage et retrait [2], puis tri, lavage, repassage, pliage, conditionnement et récupération ou livraison [3].

## 2. Ce qu’un logiciel doit absolument sécuriser

Le logiciel doit répondre à cinq questions pour chaque commande :

- **À qui appartient-elle ?** Client, coordonnées, consentements et historique.
- **Que contient-elle ?** Articles, quantités, prestations, suppléments, remarques et anomalies à la réception.
- **Où se trouve chaque article ?** Réception, atelier, contrôle, emballage, rayon de retrait, livraison ou remis.
- **Que doit faire l’équipe ?** Prochaine étape, priorité, délai, consigne et responsable.
- **La commande peut-elle être remise ?** Statut prêt, solde, autorisation exceptionnelle, identité ou code de retrait.

L’identification physique est importante : les étiquettes peuvent contenir numéro de commande, client, emplacement, date de retrait, code-barres et instructions de traitement [4].

## 3. Fonctionnalités déjà présentes dans KING PRESSING

Le code actuel couvre déjà :

- connexion, entreprises, agences et permissions ;
- clients, recherche, doublons, fusion et historique ;
- catalogue, prestations, tarifs et suppléments ;
- création de commandes avec lignes, quantités, instructions, remise et délai ;
- production avec passage en traitement et commande prête ;
- remise au client, commandes non réclamées et avertissements ;
- paiements, remboursements, caisse et historique financier ;
- livraisons avec livreur, code de confirmation et QR ;
- fidélité multi-agences ;
- e-mails automatiques, file d’envoi, journal et reprises ;
- rapports, alertes et tableau de bord.

Références locales utilisées pour cet inventaire : `docs/ECRANS_CONNECTES_BD.md`, `src/PressingManager.Infrastructure/Commandes/CommandeDepot.cs`, les ViewModels de `src/PressingManager.App/ViewModels` et les vues de `src/PressingManager.App/Views`.

## 4. Grille de décision pour chaque fonctionnalité

Chaque élément sera classé selon quatre questions :

1. **Utilité opérationnelle** : est-ce nécessaire au travail quotidien du pressing ?
2. **Risque évité** : erreurs de prix, perte d’article, mauvaise remise, fraude, oubli ou litige.
3. **Fréquence** : tous les jours, occasionnellement ou uniquement dans un cas exceptionnel.
4. **Complexité et clarté** : la fonction aide-t-elle réellement l’utilisateur ou ajoute-t-elle des champs et écrans inutiles ?

Pour chaque fonction, je proposerai ensuite une décision parmi : **garder telle quelle**, **garder en simplifiant**, **corriger**, **déplacer dans un autre écran**, **rendre optionnelle** ou **supprimer**. La décision finale restera celle du responsable du projet.

## 5. Ordre d’audit proposé

1. Parcours réception : client, nouvelle commande, articles, étiquettes et délai.
2. Production : statuts, étapes, consignes, contrôle qualité et localisation physique.
3. Retrait et livraison : solde, code, identité, remise partielle et livraison.
4. Paiements, caisse, remboursements et indemnisation.
5. Clients, fidélité et communication e-mail.
6. Catalogue, tarifs, rapports, tableau de bord et administration.
7. Permissions, ergonomie et cohérence entre les rôles.

**Principe de travail :** une fonctionnalité ne sera pas supprimée uniquement parce qu’elle est rarement utilisée. Nous vérifierons d’abord si elle protège contre un risque métier ou un litige. L’utilisateur validera ou refusera chaque proposition.

## Sources

[1]: https://www.5asec.fr/fr/processus-5asec/ "Notre processus de nettoyage pressing expert — 5àsec"
[2]: https://www.alizes-pressing.fr/comment-ca-marche-le-pressing/ "Comment ça marche le pressing — Alizés Pressing"
[3]: https://blanchisserie-nelly.fr/comment-fonctionne-un-pressing/ "Comment fonctionne un pressing — Blanchisserie Nelly"
[4]: https://starmicronics.com/blog/optimize-dry-cleaning-processes-with-print-on-demand-garment-tracking "Improve Dry Cleaning Processes with Print-On-Demand Garment Tracking — Star Micronics"
