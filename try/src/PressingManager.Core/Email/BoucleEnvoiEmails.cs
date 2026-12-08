namespace PressingManager.Core.Email;

public sealed record ResumeMaintenance(int LivraisonsExpirees, int RecompensesExpirees, int Avertissements);

/// <summary>
/// Tâches planifiées côté base : expirer_livraisons(), expirer_recompenses(), generer_derniers_avertissements().
/// Toutes sont idempotentes : les relancer ne crée aucun doublon.
/// </summary>
public interface IMaintenanceMetier
{
    Task<ResumeMaintenance> ExecuterAsync(CancellationToken ct = default);
}

/// <summary>Fait tourner le service d'envoi toutes les 30 s (CDC §7.11) et la maintenance toutes les heures.</summary>
public sealed class BoucleEnvoiEmails
{
    private readonly ServiceEnvoiEmails _service;
    private readonly IMaintenanceMetier? _maintenance;
    private readonly Action<string> _journal;
    private readonly TimeSpan _periode;
    private readonly TimeSpan _periodeMaintenance;

    public BoucleEnvoiEmails(
        ServiceEnvoiEmails service,
        IMaintenanceMetier? maintenance = null,
        Action<string>? journal = null,
        TimeSpan? periode = null,
        TimeSpan? periodeMaintenance = null)
    {
        _service = service;
        _maintenance = maintenance;
        _journal = journal ?? (_ => { });
        _periode = periode ?? TimeSpan.FromSeconds(30);
        _periodeMaintenance = periodeMaintenance ?? TimeSpan.FromHours(1);
    }

    public async Task ExecuterAsync(CancellationToken ct)
    {
        using var minuteur = new PeriodicTimer(_periode);
        var prochaineMaintenance = DateTimeOffset.MinValue;

        try
        {
            do
            {
                if (_maintenance is not null && DateTimeOffset.UtcNow >= prochaineMaintenance)
                {
                    try
                    {
                        var m = await _maintenance.ExecuterAsync(ct);
                        _journal($"Maintenance : {m.LivraisonsExpirees} livraison(s) expirée(s), " +
                                 $"{m.RecompensesExpirees} récompense(s) expirée(s), {m.Avertissements} avertissement(s) mis en file.");
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _journal("Erreur de maintenance : " + ex.Message);
                    }
                    prochaineMaintenance = DateTimeOffset.UtcNow + _periodeMaintenance;
                }

                try
                {
                    var r = await _service.ExecuterCycleAsync(ct);
                    if (r.Envoyes + r.Echecs + r.Reportes > 0)
                        _journal($"Cycle : {r.Envoyes} envoyé(s), {r.Echecs} échec(s), {r.Reportes} reporté(s).");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _journal("Erreur du cycle d’envoi : " + ex.Message);
                }
            }
            while (await minuteur.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // arrêt demandé : sortie normale
        }
    }
}
