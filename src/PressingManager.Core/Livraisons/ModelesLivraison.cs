namespace PressingManager.Core.Livraisons;

/// <summary>Droits de l'utilisateur sur l'écran de livraison. Fournis de l'extérieur (module de connexion à venir).</summary>
public sealed record DroitsLivraison(bool Demander, bool Affecter, bool Confirmer, bool RemettreAvecSolde)
{
    /// <summary>Provisoire, tant que la connexion n'existe pas : tout est permis.</summary>
    public static DroitsLivraison Tous { get; } = new(true, true, true, true);
    public static DroitsLivraison Aucun { get; } = new(false, false, false, false);
}

/// <summary>Identité transmise à la base pour le journal d'audit (app.utilisateur_id, app.nom_poste).</summary>
public sealed record ContexteAudit(long? UtilisateurId, string NomPoste);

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
        _ => statut,
    };
}

public sealed record LivraisonLigne(
    long Id, string NumeroCommande, string Client, string Zone, string Adresse, string? Livreur,
    string Statut, decimal Prix, string Devise, int Tentatives, DateTimeOffset DateReference,
    string? NomReceptionnaire, string? ModeConfirmation, string? MotifRemiseSolde, decimal SoldeRestant);

public sealed record CommandeLivrable(long Id, string Numero, string Client, string Statut, string Devise, decimal SoldeRestant, string? AdresseClient)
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

/// <summary>Résultat d'une confirmation, avec un message prêt à afficher.</summary>
public sealed record ResultatConfirmation(string Code, bool Succes, string Message, bool SoldeAutorisable);

public sealed record ResultatAssignation(string? CodeAAgence, string Message);

public interface ILivraisonRepository
{
    Task<IReadOnlyList<LivraisonLigne>> ListerAsync(long entrepriseId, string? statut, CancellationToken ct = default);
    Task<IReadOnlyList<CommandeLivrable>> CommandesLivrablesAsync(long entrepriseId, CancellationToken ct = default);
    Task<IReadOnlyList<ZoneChoix>> ZonesAsync(long entrepriseId, CancellationToken ct = default);
    Task<IReadOnlyList<LivreurChoix>> LivreursAsync(long entrepriseId, CancellationToken ct = default);

    /// <summary>demander_livraison : renvoie l'identifiant de la livraison.</summary>
    Task<long> DemanderAsync(long commandeId, long zoneId, string adresse, CancellationToken ct = default);

    /// <summary>assigner_livreur : renvoie le code en clair seulement si le client ne peut pas le recevoir par e-mail.</summary>
    Task<string?> AssignerAsync(long livraisonId, long livreurId, CancellationToken ct = default);

    /// <summary>confirmer_livraison : renvoie le texte de résultat de la base (OK, CODE_INCORRECT, SOLDE_NON_REGLE...).</summary>
    Task<string> ConfirmerAsync(long livraisonId, string? code, byte[]? signature, string receptionnaire, bool autoriserSolde, string? motif, CancellationToken ct = default);

    /// <summary>annuler_livraison (script 15) : annule une livraison DEMANDEE ou ASSIGNEE avec motif obligatoire.</summary>
    Task AnnulerAsync(long livraisonId, string motif, CancellationToken ct = default);
}
