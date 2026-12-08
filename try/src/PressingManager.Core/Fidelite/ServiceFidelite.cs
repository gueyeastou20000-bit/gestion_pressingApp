namespace PressingManager.Core.Fidelite;

public sealed record ProgressionFidelite(int Progression, int Seuil, int RecompensesDisponibles);
public sealed record RecompenseFidelite(long Id, long ClientId, int Rang, string Type, decimal Valeur, string? Devise, string Statut, DateTimeOffset ObtenueLe, DateTimeOffset ExpireLe, long? CommandeDeclencheurId, long? AgenceObtentionId);

public interface IFideliteRepository
{
    Task<ProgressionFidelite?> ProgressionAsync(long clientId, CancellationToken ct = default);
    Task<IReadOnlyList<RecompenseFidelite>> RecompensesAsync(long clientId, CancellationToken ct = default);
    Task AjusterAsync(long clientId, int points, string motif, CancellationToken ct = default);
    Task<decimal> UtiliserAsync(long recompenseId, long commandeId, CancellationToken ct = default);
    Task<int> ExpirerAsync(CancellationToken ct = default);
}

public sealed class ServiceFidelite
{
    private readonly IFideliteRepository _repository;
    public ServiceFidelite(IFideliteRepository repository) => _repository = repository;

    public Task<ProgressionFidelite?> ProgressionAsync(long clientId, CancellationToken ct = default) =>
        clientId > 0 ? _repository.ProgressionAsync(clientId, ct) : throw new ArgumentOutOfRangeException(nameof(clientId));

    public Task<IReadOnlyList<RecompenseFidelite>> RecompensesAsync(long clientId, CancellationToken ct = default) =>
        clientId > 0 ? _repository.RecompensesAsync(clientId, ct) : throw new ArgumentOutOfRangeException(nameof(clientId));

    public Task AjusterAsync(long clientId, int points, string motif, CancellationToken ct = default)
    {
        if (clientId <= 0) throw new ArgumentOutOfRangeException(nameof(clientId));
        if (points == 0) throw new ArgumentException("L’ajustement doit être différent de zéro.", nameof(points));
        if (string.IsNullOrWhiteSpace(motif)) throw new ArgumentException("Le motif est obligatoire.", nameof(motif));
        return _repository.AjusterAsync(clientId, points, motif.Trim(), ct);
    }

    public Task<decimal> UtiliserAsync(long recompenseId, long commandeId, CancellationToken ct = default)
    {
        if (recompenseId <= 0 || commandeId <= 0) throw new ArgumentException("La récompense et la commande sont obligatoires.");
        return _repository.UtiliserAsync(recompenseId, commandeId, ct);
    }

    public Task<int> ExpirerAsync(CancellationToken ct = default) => _repository.ExpirerAsync(ct);
}
