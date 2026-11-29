namespace PressingManager.Core.Securite;

/// <summary>
/// Codes des permissions du catalogue (CDC §4.2.2), identiques à la table permission.
/// Servent à afficher ou masquer les écrans ; le vrai contrôle est fait par la base.
/// </summary>
public static class Permissions
{
    // Plateforme
    public const string PlateformeEntreprisesGerer = "PLATEFORME_ENTREPRISES_GERER";
    public const string PlateformeLicencesGerer = "PLATEFORME_LICENCES_GERER";
    public const string PlateformeSuperviser = "PLATEFORME_SUPERVISER";
    // Entreprise
    public const string EntrepriseParametrer = "ENTREPRISE_PARAMETRER";
    public const string AgenceGerer = "AGENCE_GERER";
    public const string UtilisateurGerer = "UTILISATEUR_GERER";
    public const string RoleGerer = "ROLE_GERER";
    public const string AuditConsulter = "AUDIT_CONSULTER";
    // Clients
    public const string ClientConsulter = "CLIENT_CONSULTER";
    public const string ClientCreer = "CLIENT_CREER";
    public const string ClientModifier = "CLIENT_MODIFIER";
    public const string ClientFusionner = "CLIENT_FUSIONNER";
    // Catalogue
    public const string CatalogueConsulter = "CATALOGUE_CONSULTER";
    public const string CatalogueGerer = "CATALOGUE_GERER";
    public const string TarifGerer = "TARIF_GERER";
    // Commandes
    public const string CommandeConsulter = "COMMANDE_CONSULTER";
    public const string CommandeCreer = "COMMANDE_CREER";
    public const string CommandeModifier = "COMMANDE_MODIFIER";
    public const string CommandeAnnuler = "COMMANDE_ANNULER";
    public const string CommandeAnnulerEnTraitement = "COMMANDE_ANNULER_EN_TRAITEMENT";
    public const string CommandeRemettre = "COMMANDE_REMETTRE";
    public const string CommandeRemettreAvecSolde = "COMMANDE_REMETTRE_AVEC_SOLDE";
    public const string RemiseExceptionnelle = "REMISE_EXCEPTIONNELLE";
    public const string ArticleNonReclameDecider = "ARTICLE_NON_RECLAME_DECIDER";
    // Production
    public const string ProductionConsulter = "PRODUCTION_CONSULTER";
    public const string ProductionMettreAJour = "PRODUCTION_METTRE_A_JOUR";
    // Paiements
    public const string PaiementEnregistrer = "PAIEMENT_ENREGISTRER";
    public const string PaiementAnnuler = "PAIEMENT_ANNULER";
    public const string RemboursementEffectuer = "REMBOURSEMENT_EFFECTUER";
    public const string RemboursementAutoriser = "REMBOURSEMENT_AUTORISER";
    // Caisse
    public const string CaisseOuvrirFermer = "CAISSE_OUVRIR_FERMER";
    public const string CaisseMouvement = "CAISSE_MOUVEMENT";
    public const string DepenseEnregistrer = "DEPENSE_ENREGISTRER";
    public const string CaisseRapport = "CAISSE_RAPPORT";
    // Livraisons
    public const string LivraisonDemander = "LIVRAISON_DEMANDER";
    public const string LivraisonAffecter = "LIVRAISON_AFFECTER";
    public const string LivraisonExecuter = "LIVRAISON_EXECUTER";
    public const string LivraisonTarifExceptionnel = "LIVRAISON_TARIF_EXCEPTIONNEL";
    public const string ZoneLivraisonGerer = "ZONE_LIVRAISON_GERER";
    // Fidélité
    public const string FideliteConsulter = "FIDELITE_CONSULTER";
    public const string FideliteParametrer = "FIDELITE_PARAMETRER";
    public const string FideliteAjuster = "FIDELITE_AJUSTER";
    // Reçus
    public const string RecuImprimer = "RECU_IMPRIMER";
    public const string RecuReimprimer = "RECU_REIMPRIMER";
    // Rapports
    public const string RapportAgence = "RAPPORT_AGENCE";
    public const string RapportConsolide = "RAPPORT_CONSOLIDE";
    public const string RapportExporter = "RAPPORT_EXPORTER";
    // E-mails
    public const string EmailParametrer = "EMAIL_PARAMETRER";
    public const string EmailJournalConsulter = "EMAIL_JOURNAL_CONSULTER";
    // Sauvegardes
    public const string SauvegardeGerer = "SAUVEGARDE_GERER";
}

/// <summary>Codes des rôles système (CDC §4.2.3), identiques à la table role.</summary>
public static class RolesSysteme
{
    public const string AdminPlateforme = "ADMIN_PLATEFORME";
    public const string Proprietaire = "PROPRIETAIRE";
    public const string Gerant = "GERANT";
    public const string Receptionniste = "RECEPTIONNISTE";
    public const string AgentProduction = "AGENT_PRODUCTION";
    public const string Caissier = "CAISSIER";
    public const string Livreur = "LIVREUR";
}
