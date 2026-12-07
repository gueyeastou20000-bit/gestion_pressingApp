namespace PressingManager.Core.Email;

/// <summary>Types d'e-mails de la file d'attente (colonne email_sortant.type_email).</summary>
public static class TypesEmail
{
    public const string CommandePrete = "COMMANDE_PRETE";
    public const string DernierAvertissement = "DERNIER_AVERTISSEMENT";
    public const string LivraisonQrClient = "LIVRAISON_QR_CLIENT";
    public const string LivraisonAffectationLivreur = "LIVRAISON_AFFECTATION_LIVREUR";
    public const string LivraisonConfirmee = "LIVRAISON_CONFIRME";
    public const string RecompenseFidelite = "RECOMPENSE_FIDELITE";
    public const string CommandeEnregistree = "COMMANDE_ENREGISTREE";
    public const string DemandePaiement = "DEMANDE_PAIEMENT";
    public const string PaiementRecu = "PAIEMENT_RECU";
    public const string Remboursement = "REMBOURSEMENT";
    public const string RapportCommande = "RAPPORT_COMMANDE";
    public const string MessagePromotion = "MESSAGE_PROMOTION";
    public const string MessageAssistant = "MESSAGE_ASSISTANT";
    public const string RelanceProgrammee = "RELANCE_PROGRAMMEE";
}

public enum SecuriteSmtp
{
    /// <summary>STARTTLS (port 587 chez Gmail). La connexion non chiffrée est refusée.</summary>
    StartTls,

    /// <summary>SSL/TLS dès la connexion (port 465 chez Gmail).</summary>
    SslTls
}

/// <summary>
/// Paramètres SMTP d'UNE entreprise (RG-76). Le mot de passe ne doit jamais apparaître dans un journal :
/// ToString() est volontairement redéfini.
/// </summary>
public sealed record ConfigurationSmtp(
    string Hote,
    int Port,
    SecuriteSmtp Securite,
    string Identifiant,
    string MotDePasse,
    string AdresseExpediteur,
    string NomExpediteur,
    string? AdresseReponse = null,
    int LimiteParHeure = 100,
    byte[]? Logo = null,
    string? LogoMime = null)
{
    public override string ToString() => $"SMTP {Hote}:{Port} ({Securite}) expéditeur {AdresseExpediteur}";
}

/// <summary>Une ligne de la file d'attente email_sortant.</summary>
public sealed record EmailSortant(
    long Id,
    long EntrepriseId,
    string TypeEmail,
    string DestinataireEmail,
    string? DestinataireNom,
    string DonneesJson,
    int Tentatives);

/// <summary>Image intégrée au corps HTML (référencée par cid:). Ce n'est pas une pièce jointe.</summary>
public sealed record ImageInline(string ContentId, string TypeMime, byte[] Contenu);

public sealed record PieceJointeEmail(string NomFichier, string TypeMime, byte[] Contenu);

public interface IGenerateurDocumentEmail
{
    PieceJointeEmail Generer(EmailSortant email);
    PieceJointeEmail Generer(EmailSortant email, byte[]? logo, string? logoMime) => Generer(email);
}

public sealed record MessageEmail(
    string DestinataireEmail,
    string? DestinataireNom,
    string Objet,
    string CorpsHtml,
    string CorpsTexte,
    IReadOnlyList<ImageInline> Images,
    IReadOnlyList<PieceJointeEmail>? PiecesJointes = null);

public sealed record ResumeCycle(int Envoyes, int Echecs, int Reportes);

/// <summary>Internet ou le serveur SMTP est injoignable : l'e-mail est reporté sans compter une tentative (RG-75).</summary>
public sealed class ReseauIndisponibleException : Exception
{
    public ReseauIndisponibleException(string message, Exception? inner = null) : base(message, inner) { }
}
