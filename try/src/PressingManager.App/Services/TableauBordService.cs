using Npgsql;
using PressingManager.Infrastructure.Data;

namespace PressingManager.App.Services;

public sealed record LigneTableauDeBord(long AgenceId, string Agence, string Devise, long NbCommandes, long EnAttente,
    long EnTraitement, long Terminees, long EnRetard, decimal ChiffreAffaires, decimal Encaisse, decimal Reste);

/// <summary>Chiffres du tableau de bord (fonction tableau_bord de la base), filtrés sur l'agence de travail.</summary>
public static class TableauBordService
{
    public static async Task<List<LigneTableauDeBord>> ChargerAsync(long entrepriseId, DateTimeOffset debut, DateTimeOffset fin,
        long? agenceId)
    {
        await using var connexion = await BaseDeDonnees.OuvrirAsync(SessionApp.Source, SessionApp.Contexte);
        await using var commande = new NpgsqlCommand(
            "SELECT * FROM tableau_bord(@e, @d, @f) WHERE (@a::bigint IS NULL OR agence_id = @a::bigint)", connexion);
        commande.Parameters.AddWithValue("e", entrepriseId);
        commande.Parameters.AddWithValue("d", NpgsqlTypes.NpgsqlDbType.TimestampTz, debut.UtcDateTime);
        commande.Parameters.AddWithValue("f", NpgsqlTypes.NpgsqlDbType.TimestampTz, fin.UtcDateTime);
        commande.Parameters.AddWithValue("a", NpgsqlTypes.NpgsqlDbType.Bigint, (object?)agenceId ?? DBNull.Value);

        var lignes = new List<LigneTableauDeBord>();
        await using var r = await commande.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            lignes.Add(new LigneTableauDeBord(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetInt64(4),
                r.GetInt64(5), r.GetInt64(6), r.GetInt64(7), r.GetDecimal(8), r.GetDecimal(9), r.GetDecimal(10)));
        }
        return lignes;
    }
}
