namespace PressingManager.Core.Livraisons;

public static class StatutsLivraison
{
    public const string Demandee = "DEMANDEE";
    public const string Assignee = "ASSIGNEE";
    public const string Livree = "LIVREE";
    public const string NonLivree = "NON_LIVREE";
    public const string Annulee = "ANNULEE";

    public static string Libelle(string statut) => statut switch
    {
        Demandee => "À assigner",
        Assignee => "En cours",
        Livree => "Livrée",
        NonLivree => "Non livrée",
        Annulee => "Annulée",
        _ => statut
    };
}

public sealed record LivraisonLigne(
    long Id, string NumeroCommande, string Client, string Zone, string Adresse, string? Livreur,
    string Statut, decimal Prix, string Devise, int Tentatives, DateTimeOffset DateReference,
    string? NomReceptionnaire, string? ModeConfirmation, string? MotifRemiseSolde, decimal SoldeRestant);

public sealed record CommandeLivrable(long Id, string Numero, string Client, string Statut, string Devise,
    decimal SoldeRestant, string? AdresseClient)
{
    public string Libelle => $"{Numero} - {Client} ({Statut})";
}

public sealed record ZoneChoix(long Id, string Nom, decimal? Prix, string? Devise)
{
    public string Libelle => Prix is { } p ? $"{Nom} - {p:N0} {Devise}" : $"{Nom} (aucun tarif)";
}

public sealed record LivreurChoix(long Id, string Nom, string Email)
{
    public string Libelle => $"{Nom} ({Email})";
}

public sealed record ResultatConfirmation(string Code, bool Succes, string Message, bool SoldeAutorisable);
public sealed record ResultatAssignation(string? CodeAAgence, string Message);

public sealed record LivraisonTournee(
    long LivraisonId, string NumeroCommande, string Client, string Adresse,
    string? Quartier, string? PointRepere, string? TelephoneContact, string? Indications,
    string? Creneau, string Statut, decimal SoldeRestant)
{
    public string LibelleStatut => StatutsLivraison.Libelle(Statut);
}

public sealed record LivraisonHistorique(
    long LivraisonId, string NumeroCommande, string Client, string Evenement,
    string? AncienStatut, string NouveauStatut, string? Commentaire, DateTimeOffset DateHeure);

public interface ILivraisonRepository
{
    Task<IReadOnlyList<LivraisonLigne>> ListerAsync(string? statut, CancellationToken ct = default);
    Task<IReadOnlyList<CommandeLivrable>> CommandesLivrablesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<ZoneChoix>> ZonesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<LivreurChoix>> LivreursAsync(CancellationToken ct = default);
    Task<IReadOnlyList<LivraisonTournee>> TourneeDuJourAsync(CancellationToken ct = default);
    Task<IReadOnlyList<LivraisonHistorique>> HistoriqueLivreurAsync(CancellationToken ct = default);
    Task<long> DemanderAsync(long commandeId, long zoneId, string adresse, CancellationToken ct = default);
    Task<string?> AssignerAsync(long livraisonId, long livreurId, CancellationToken ct = default);
    Task<string> ConfirmerAsync(long livraisonId, string? code, byte[]? signature, string receptionnaire,
        bool autoriserSolde, string? motif, CancellationToken ct = default);
    Task AnnulerAsync(long livraisonId, string motif, CancellationToken ct = default);
}
