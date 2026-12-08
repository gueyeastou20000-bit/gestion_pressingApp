using Npgsql;
using PressingManager.Core.Email;

namespace PressingManager.Infrastructure.Email;

/// <summary>Appelle les trois fonctions planifiées du module. Une erreur sur l'une n'empêche pas les autres.</summary>
public sealed class PostgresMaintenanceMetier : IMaintenanceMetier
{
    private readonly NpgsqlDataSource _source;

    public PostgresMaintenanceMetier(NpgsqlDataSource source) => _source = source;

    public async Task<ResumeMaintenance> ExecuterAsync(CancellationToken ct = default)
    {
        var erreurs = new List<Exception>();

        async Task<int> Appeler(string fonction)
        {
            try
            {
                await using var conn = await _source.OpenConnectionAsync(ct);
                await using (var poste = new NpgsqlCommand("SELECT set_config('app.nom_poste', 'service-email', false)", conn))
                    await poste.ExecuteNonQueryAsync(ct);
                await using var cmd = new NpgsqlCommand($"SELECT {fonction}()", conn);
                return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                erreurs.Add(new InvalidOperationException($"{fonction}() : {ex.Message}", ex));
                return 0;
            }
        }

        var livraisons = await Appeler("expirer_livraisons");
        var recompenses = await Appeler("expirer_recompenses");
        var avertissements = await Appeler("generer_derniers_avertissements");

        if (erreurs.Count > 0) throw new AggregateException("Maintenance incomplète.", erreurs);
        return new ResumeMaintenance(livraisons, recompenses, avertissements);
    }
}
