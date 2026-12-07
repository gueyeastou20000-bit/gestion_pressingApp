namespace PressingManager.Core.Licences;

/// <summary>Plans d'abonnement gérés par l'application.</summary>
public enum PlanAbonnement
{
    Free,
    Max,
    Premium,
    Essai,
    Standard
}

/// <summary>Statut complet de la licence courante de l'entreprise.</summary>
public sealed record StatutLicence(
    long? LicenceId,
    long EntrepriseId,
    string TypeLicence,
    string Etat,
    DateOnly? DateDebut,
    DateOnly? DateFin,
    int? NbAgencesMax,
    long NbAgencesActives,
    int? NbUtilisateursMax,
    long NbUtilisateursActifs,
    int? NbMessagesIaMax,
    long MessagesUtilisesMois,
    int SoldeMessagesSup,
    int ContexteIaMax,
    bool IaLocaleAutorisee,
    bool IaEnLigneAutorisee,
    bool IaFichesAutorisees,
    bool IaEmailsProgrammesAutorises,
    bool MessagesPayantsAutorises,
    decimal PrixMessageSup)
{
    public PlanAbonnement Plan => TypeLicence.Trim().ToUpperInvariant() switch
    {
        "FREE" => PlanAbonnement.Free,
        "MAX" => PlanAbonnement.Max,
        "PREMIUM" => PlanAbonnement.Premium,
        "STANDARD" => PlanAbonnement.Standard,
        _ => PlanAbonnement.Essai
    };

    public bool EstValide => string.Equals(Etat, "VALIDE", StringComparison.OrdinalIgnoreCase);

    public int? MessagesInclusRestants => NbMessagesIaMax is null
        ? null
        : Math.Max(0, NbMessagesIaMax.Value - (int)MessagesUtilisesMois);

    public string LibellePlan => Plan switch
    {
        PlanAbonnement.Free => "FREE (Gratuit limité)",
        PlanAbonnement.Max => "MAX (Quotas + messages au compte)",
        PlanAbonnement.Premium => "PREMIUM (Tout illimité)",
        PlanAbonnement.Standard => "STANDARD",
        _ => "ESSAI"
    };

    public string ResumeEmployes => NbUtilisateursMax is null
        ? $"{NbUtilisateursActifs} employés actifs (illimité)"
        : $"{NbUtilisateursActifs} / {NbUtilisateursMax} employés actifs";

    public string ResumeMessagesIa
    {
        get
        {
            if (NbMessagesIaMax is null)
                return $"{MessagesUtilisesMois} messages ce mois (illimité)";
            if (MessagesPayantsAutorises)
                return $"{MessagesUtilisesMois} / {NbMessagesIaMax} inclus · {SoldeMessagesSup} crédits sup.";
            return $"{MessagesUtilisesMois} / {NbMessagesIaMax} messages ce mois";
        }
    }

    public static StatutLicence DefautEssai(long entrepriseId) => new(
        null, entrepriseId, "ESSAI", "VALIDE", DateOnly.FromDateTime(DateTime.Today), null,
        null, 1, null, 1, null, 0, 0, 40000,
        true, true, true, true, false, 0m);
}

public sealed record VerificationLicence(bool Autorise, string? Raison = null, bool UtiliseCreditPayant = false);

/// <summary>
/// Règles métier pures des abonnements FREE, MAX et PREMIUM :
/// - FREE : limites strictes sur les employés ajoutables (3 max), IA locale uniquement, 15 msgs/mois, 25k contexte, sans fiches ni e-mails programmés IA.
/// - MAX : restriction sur le nombre d'employés (15 max), messages inclus (200/mois) et contexte IA (32k), messages supplémentaires payés au compte.
/// - PREMIUM : tout est possible (employés illimités, messages illimités, contexte jusqu'à 40k, IA locale + Gemini, fiches PDF et e-mails programmés).
/// </summary>
public static class ReglesLicence
{
    public const int ContexteMin = 25000;
    public const int ContexteMax = 40000;

    public static VerificationLicence VerifierCreationEmploye(StatutLicence licence)
    {
        if (!licence.EstValide)
            return new VerificationLicence(false, $"Licence {licence.TypeLicence} inactive ({licence.Etat}).");

        if (licence.NbUtilisateursMax is int max && licence.NbUtilisateursActifs >= max)
        {
            return new VerificationLicence(false,
                $"Limite d'employés du plan {licence.TypeLicence} atteinte ({licence.NbUtilisateursActifs}/{max}). " +
                (licence.Plan == PlanAbonnement.Free
                    ? "Passez au plan MAX (15 employés) ou PREMIUM (illimité)."
                    : "Passez au plan PREMIUM pour un nombre illimité d'employés."));
        }

        return new VerificationLicence(true);
    }

    public static VerificationLicence VerifierFournisseurIa(StatutLicence licence, bool enLigneGemini)
    {
        if (!licence.EstValide)
            return new VerificationLicence(false, $"Votre licence {licence.TypeLicence} n'est pas valide ({licence.Etat}).");

        if (enLigneGemini && !licence.IaEnLigneAutorisee)
            return new VerificationLicence(false,
                $"L'IA en ligne (Gemini) n'est pas incluse dans le plan {licence.TypeLicence}. Utilisez l'IA locale (Qwen 3.5 2B) ou passez à MAX / PREMIUM.");

        if (!enLigneGemini && !licence.IaLocaleAutorisee)
            return new VerificationLicence(false, $"L'IA locale n'est pas activée pour le plan {licence.TypeLicence}.");

        return new VerificationLicence(true);
    }

    public static VerificationLicence VerifierMessageIa(StatutLicence licence, bool enLigneGemini)
    {
        var acces = VerifierFournisseurIa(licence, enLigneGemini);
        if (!acces.Autorise) return acces;

        if (licence.NbMessagesIaMax is null)
            return new VerificationLicence(true);

        if (licence.MessagesUtilisesMois < licence.NbMessagesIaMax.Value)
            return new VerificationLicence(true);

        if (licence.MessagesPayantsAutorises)
        {
            if (licence.SoldeMessagesSup > 0)
                return new VerificationLicence(true, UtiliseCreditPayant: true);

            return new VerificationLicence(false,
                $"Quota mensuel MAX atteint ({licence.MessagesUtilisesMois}/{licence.NbMessagesIaMax}). " +
                $"Rechargez des messages supplémentaires ({licence.PrixMessageSup:N0} / msg) sur votre compte ou passez à PREMIUM.");
        }

        return new VerificationLicence(false,
            $"Quota mensuel {licence.TypeLicence} atteint ({licence.MessagesUtilisesMois}/{licence.NbMessagesIaMax} messages). " +
            "Passez au plan MAX ou PREMIUM pour continuer.");
    }

    public static VerificationLicence VerifierFiches(StatutLicence licence)
    {
        if (!licence.EstValide)
            return new VerificationLicence(false, "Licence expirée ou inactive.");
        if (!licence.IaFichesAutorisees)
            return new VerificationLicence(false,
                $"La génération de fiches PDF par l'assistant est réservée aux plans MAX et PREMIUM (plan actuel : {licence.TypeLicence}).");
        return new VerificationLicence(true);
    }

    public static VerificationLicence VerifierEmailsProgrammes(StatutLicence licence)
    {
        if (!licence.EstValide)
            return new VerificationLicence(false, "Licence expirée ou inactive.");
        if (!licence.IaEmailsProgrammesAutorises)
            return new VerificationLicence(false,
                $"Les e-mails programmés par l'assistant sont réservés aux plans MAX et PREMIUM (plan actuel : {licence.TypeLicence}).");
        return new VerificationLicence(true);
    }

    public static int ClamperContexte(int contexteSouhaite, StatutLicence licence)
    {
        var borne = Math.Clamp(contexteSouhaite, ContexteMin, ContexteMax);
        return Math.Min(borne, Math.Max(ContexteMin, licence.ContexteIaMax));
    }
}
