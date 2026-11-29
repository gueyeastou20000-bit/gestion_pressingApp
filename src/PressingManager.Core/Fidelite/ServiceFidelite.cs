using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace PressingManager.Core.Fidelite;

public sealed record FideliteProgression(
    long ClientId,
    int PointsActuels,
    int PointsObjectif,
    int CommandesValidees,
    string ProgressionTexte,
    IReadOnlyList<RecompenseDisponible> RecompensesDisponibles);

public sealed record RecompenseDisponible(
    long Id,
    long RegleId,
    string TypeRecompense,
    decimal Valeur,
    DateTimeOffset ExpireLe,
    string Libelle);

public sealed record MouvementFideliteLigne(
    long Id,
    DateTimeOffset DateHeure,
    string TypeMouvement,
    int Points,
    string? Motif,
    long? CommandeId);

public sealed record RegleFideliteInfo(
    long Id,
    string Nom,
    int SeuilPoints,
    string TypeRecompense,
    decimal Valeur,
    int DureeValiditeJours,
    bool CumulableRemiseExceptionnelle,
    decimal MontantMinimumCommande,
    bool Actif);

public interface IFideliteRepository
{
    Task<FideliteProgression> ObtenirProgressionClientAsync(long clientId, CancellationToken ct = default);
    Task<IReadOnlyList<MouvementFideliteLigne>> ObtenirHistoriqueClientAsync(long clientId, CancellationToken ct = default);
    Task<decimal> UtiliserRecompenseAsync(long recompenseId, long commandeId, CancellationToken ct = default);
    Task AjusterFideliteAsync(long clientId, int points, string motif, CancellationToken ct = default);
    Task<IReadOnlyList<RegleFideliteInfo>> ObtenirReglesAsync(long entrepriseId, CancellationToken ct = default);
    Task EnregistrerRegleAsync(long entrepriseId, RegleFideliteInfo regle, CancellationToken ct = default);
}

public sealed class ServiceFidelite
{
    private readonly IFideliteRepository _repo;

    public ServiceFidelite(IFideliteRepository repo)
    {
        _repo = repo ?? throw new ArgumentNullException(nameof(repo));
    }

    public Task<FideliteProgression> ObtenirProgressionClientAsync(long clientId, CancellationToken ct = default) =>
        _repo.ObtenirProgressionClientAsync(clientId, ct);

    public Task<IReadOnlyList<MouvementFideliteLigne>> ObtenirHistoriqueClientAsync(long clientId, CancellationToken ct = default) =>
        _repo.ObtenirHistoriqueClientAsync(clientId, ct);

    public async Task<decimal> UtiliserRecompenseAsync(long recompenseId, long commandeId, CancellationToken ct = default)
    {
        if (recompenseId <= 0) throw new ArgumentException("Récompense invalide.", nameof(recompenseId));
        if (commandeId <= 0) throw new ArgumentException("Commande invalide.", nameof(commandeId));
        return await _repo.UtiliserRecompenseAsync(recompenseId, commandeId, ct);
    }

    public async Task AjusterFideliteAsync(long clientId, int points, string motif, CancellationToken ct = default)
    {
        if (clientId <= 0) throw new ArgumentException("Client invalide.", nameof(clientId));
        if (points == 0) throw new ArgumentException("Le nombre de points à ajuster ne peut pas être nul.", nameof(points));
        if (string.IsNullOrWhiteSpace(motif)) throw new ArgumentException("Le motif d'ajustement est obligatoire (EF-116).", nameof(motif));
        await _repo.AjusterFideliteAsync(clientId, points, motif.Trim(), ct);
    }

    public Task<IReadOnlyList<RegleFideliteInfo>> ObtenirReglesAsync(long entrepriseId, CancellationToken ct = default) =>
        _repo.ObtenirReglesAsync(entrepriseId, ct);

    public async Task EnregistrerRegleAsync(long entrepriseId, RegleFideliteInfo regle, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(regle);
        if (regle.SeuilPoints <= 0) throw new ArgumentException("Le seuil de points doit être supérieur à zéro.", nameof(regle));
        if (regle.Valeur <= 0) throw new ArgumentException("La valeur de la récompense doit être supérieure à zéro.", nameof(regle));
        if (regle.DureeValiditeJours <= 0) throw new ArgumentException("La durée de validité doit être supérieure à zéro.", nameof(regle));

        await _repo.EnregistrerRegleAsync(entrepriseId, regle, ct);
    }
}
