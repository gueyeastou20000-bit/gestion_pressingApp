namespace PressingManager.Core.Securite;

/// <summary>
/// Refus d'une règle de gestion ou d'un droit, avec un message en français à afficher tel quel
/// à l'utilisateur (« Vous n'avez pas l'autorisation… », « Le code d'agence est déjà utilisé »…).
/// </summary>
public sealed class OperationRefuseeException : Exception
{
    /// <summary>Vrai si le refus vient d'un droit manquant (et non d'une donnée invalide).</summary>
    public bool EstDroitManquant { get; }

    public OperationRefuseeException(string message, bool estDroitManquant, Exception? cause = null)
        : base(message, cause)
    {
        EstDroitManquant = estDroitManquant;
    }
}
