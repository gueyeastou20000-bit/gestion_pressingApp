namespace PressingManager.Core.Reporting;

/// <summary>
/// Période de rapport au format attendu par la base : [Debut ; FinExclue[.
/// Les fabriques acceptent des dates "humaines" (fin incluse) et calculent
/// les bornes dans le fuseau horaire de l'utilisateur.
/// </summary>
public sealed record PeriodeRapport
{
    public DateTimeOffset Debut { get; }
    public DateTimeOffset FinExclue { get; }
    public string Libelle { get; }

    private PeriodeRapport(DateTimeOffset debut, DateTimeOffset finExclue, string libelle)
    {
        if (finExclue <= debut)
            throw new ArgumentException("La fin de la période doit être postérieure au début.");
        Debut = debut;
        FinExclue = finExclue;
        Libelle = libelle;
    }

    public static PeriodeRapport Jour(DateOnly jour, TimeZoneInfo fuseau) =>
        Creer(jour, jour, fuseau, $"Jour du {jour:dd/MM/yyyy}");

    /// <summary>Semaine du lundi au dimanche contenant le jour donné.</summary>
    public static PeriodeRapport Semaine(DateOnly jour, TimeZoneInfo fuseau)
    {
        int decalage = ((int)jour.DayOfWeek + 6) % 7; // lundi = 0
        var lundi = jour.AddDays(-decalage);
        var dimanche = lundi.AddDays(6);
        return Creer(lundi, dimanche, fuseau, $"Semaine du {lundi:dd/MM} au {dimanche:dd/MM/yyyy}");
    }

    public static PeriodeRapport Mois(int annee, int mois, TimeZoneInfo fuseau)
    {
        var premier = new DateOnly(annee, mois, 1);
        var dernier = premier.AddMonths(1).AddDays(-1);
        return Creer(premier, dernier, fuseau, $"Mois {mois:00}/{annee}");
    }

    /// <summary>Période libre : les deux dates sont incluses.</summary>
    public static PeriodeRapport Personnalisee(DateOnly premierJour, DateOnly dernierJour, TimeZoneInfo fuseau)
    {
        if (dernierJour < premierJour)
            throw new ArgumentException("La date de fin est antérieure à la date de début.");
        return Creer(premierJour, dernierJour, fuseau,
            $"Du {premierJour:dd/MM/yyyy} au {dernierJour:dd/MM/yyyy}");
    }

    private static PeriodeRapport Creer(DateOnly premier, DateOnly dernierInclus, TimeZoneInfo fuseau, string libelle) =>
        new(MinuitLocal(premier, fuseau), MinuitLocal(dernierInclus.AddDays(1), fuseau), libelle);

    private static DateTimeOffset MinuitLocal(DateOnly jour, TimeZoneInfo fuseau)
    {
        var local = jour.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, fuseau.GetUtcOffset(local));
    }
}
