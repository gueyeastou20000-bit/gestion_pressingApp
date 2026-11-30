
## 2026-11-30 — Scénario de validation Membre 5

**Livraisons et permissions** : les boutons Nouvelle livraison, Affecter, Confirmer et Annuler sont maintenant masqués et protégés par `SessionApp.A(Permissions.*)`. Le renvoi manuel des e-mails est également protégé par `EMAIL_JOURNAL_CONSULTER`.

**Test cinq commandes** : ajout de `database/tests/test_membre5_cinq_commandes.sql`. Le scénario crée cinq commandes avec `commande_creer`, les fait passer par `commande_avancer` jusqu'à `TERMINEE`, vérifie les cinq lignes `COMMANDE_PRETE` dans `email_sortant`, puis exécute `generer_derniers_avertissements`. Le test est transactionnel et se termine par `ROLLBACK`.

**À exécuter après restauration et migrations** : `psql -U postgres -d pressing -v ON_ERROR_STOP=1 -f database/tests/test_membre5_cinq_commandes.sql`. Le script suppose la présence de `demo.gerant`, d'un article, d'une prestation et des tarifs de démonstration.
