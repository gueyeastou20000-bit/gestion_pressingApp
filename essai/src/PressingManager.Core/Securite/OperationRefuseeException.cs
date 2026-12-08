namespace PressingManager.Core.Securite;

/// <summary>
/// Refus d'une règle de gestion ou d'un droit, avec un message en français à afficher tel quel
/// à l'utilisateur (« Vous n'avez pas l'autorisation… », « Le code d'agence est déjà utilisé »…).
/// </summary>
public sealed class OperationRefuseeException : Exception
{
    /// <summary>Vrai si le refus vient d'un droit manquant (et non d'une donnée invalide).</summary>
    public bool EstDroitManquant { get; }

    /// <summary>
    /// Code technique facultatif fourni par la base, par exemple « CLIENT_DOUBLON:42 » (fiche existante n° 42)
    /// ou « SOLDE_NON_REGLE ». Permet à l'écran de proposer la bonne action (ouvrir la fiche, encaisser…).
    /// </summary>
    public string? Detail { get; }

    public OperationRefuseeException(string message, bool estDroitManquant, Exception? cause = null, string? detail = null)
        : base(message, cause)
    {
        EstDroitManquant = estDroitManquant;
        Detail = detail;
    }

    /// <summary>Identifiant du client déjà existant quand le refus est un doublon de téléphone (EF-32).</summary>
    public long? ClientDoublonId =>
        Detail is { } d && d.StartsWith("CLIENT_DOUBLON:", StringComparison.Ordinal) && long.TryParse(d.AsSpan(15), out var id)
            ? id
            : null;

    /// <summary>Vrai quand une remise est refusée parce que la commande n'est pas soldée (EF-57).</summary>
    public bool EstSoldeNonRegle => Detail == "SOLDE_NON_REGLE";
}
