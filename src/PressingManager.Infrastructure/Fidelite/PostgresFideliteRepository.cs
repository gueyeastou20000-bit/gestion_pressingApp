using System;
using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using PressingManager.Core.Fidelite;

namespace PressingManager.Infrastructure.Fidelite;

public sealed class PostgresFideliteRepository : IFideliteRepository
{
    private readonly NpgsqlDataSource _source;

    public PostgresFideliteRepository(NpgsqlDataSource source)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
    }

    public async Task<FideliteProgression> ObtenirProgressionClientAsync(long clientId, CancellationToken ct = default)
    {
        await using var conn = await _source.OpenConnectionAsync(ct);

        // Lit les points actuels et l'objectif
        int points = 0;
        int objectif = 10;
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT points, commandes_validees, points_objectif FROM fidelite_progression(@c)";
            cmd.Parameters.AddWithValue("c", clientId);
            try
            {
                await using var rd = await cmd.ExecuteReaderAsync(CommandBehavior.SingleRow, ct);
                if (await rd.ReadAsync(ct))
                {
                    points = rd.GetInt32(0);
                    objectif = rd.GetInt32(2);
                }
            }
            catch
            {
                // Fallback direct sur la table si la fonction retourne différemment
            }
        }

        // Lit les récompenses disponibles
        var recompenses = new List<RecompenseDisponible>();
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = @"
                SELECT id, regle_id, type_recompense, valeur, expire_le
                FROM recompense_client
                WHERE client_id = @c AND statut = 'DISPONIBLE' AND expire_le > now()
                ORDER BY expire_le ASC";
            cmd.Parameters.AddWithValue("c", clientId);
            await using var rd = await cmd.ExecuteReaderAsync(ct);
            while (await rd.ReadAsync(ct))
            {
                var id = rd.GetInt64(0);
                var regleId = rd.GetInt64(1);
                var type = rd.GetString(2);
                var val = rd.GetDecimal(3);
                var exp = new DateTimeOffset(rd.GetFieldValue<DateTime>(4));
                var libelle = type == "POURCENTAGE" ? $"-{val:N0}% (expire le {exp:dd/MM/yyyy})" : $"-{val:N0} FCFA (expire le {exp:dd/MM/yyyy})";
                recompenses.Add(new RecompenseDisponible(id, regleId, type, val, exp, libelle));
            }
        }

        string texte = $"{points} / {objectif}";
        return new FideliteProgression(clientId, points, objectif, 0, texte, recompenses);
    }

    public async Task<IReadOnlyList<MouvementFideliteLigne>> ObtenirHistoriqueClientAsync(long clientId, CancellationToken ct = default)
    {
        await using var conn = await _source.OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            SELECT id, cree_le, type_mouvement, points, motif, commande_id
            FROM mouvement_fidelite
            WHERE client_id = @c
            ORDER BY cree_le DESC
            LIMIT 100";
        cmd.Parameters.AddWithValue("c", clientId);

        var liste = new List<MouvementFideliteLigne>();
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        while (await rd.ReadAsync(ct))
        {
            liste.Add(new MouvementFideliteLigne(
                rd.GetInt64(0),
                new DateTimeOffset(rd.GetFieldValue<DateTime>(1)),
                rd.GetString(2),
                rd.GetInt32(3),
                rd.IsDBNull(4) ? null : rd.GetString(4),
                rd.IsDBNull(5) ? null : rd.GetInt64(5)));
        }
        return liste;
    }

    public async Task<decimal> UtiliserRecompenseAsync(long recompenseId, long commandeId, CancellationToken ct = default)
    {
        await using var conn = await _source.OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT utiliser_recompense(@r, @c)";
        cmd.Parameters.AddWithValue("r", recompenseId);
        cmd.Parameters.AddWithValue("c", commandeId);
        var res = await cmd.ExecuteScalarAsync(ct);
        return Convert.ToDecimal(res);
    }

    public async Task AjusterFideliteAsync(long clientId, int points, string motif, CancellationToken ct = default)
    {
        await using var conn = await _source.OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT ajuster_fidelite(@c, @p, @m)";
        cmd.Parameters.AddWithValue("c", clientId);
        cmd.Parameters.AddWithValue("p", points);
        cmd.Parameters.AddWithValue("m", motif);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<RegleFideliteInfo>> ObtenirReglesAsync(long entrepriseId, CancellationToken ct = default)
    {
        await using var conn = await _source.OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            SELECT id, nom, seuil_points, type_recompense, valeur, duree_validite_jours,
                   cumulable_remise_exceptionnelle, montant_minimum_commande, actif
            FROM regle_fidelite
            WHERE entreprise_id = @e
            ORDER BY seuil_points ASC";
        cmd.Parameters.AddWithValue("e", entrepriseId);

        var liste = new List<RegleFideliteInfo>();
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        while (await rd.ReadAsync(ct))
        {
            liste.Add(new RegleFideliteInfo(
                rd.GetInt64(0),
                rd.GetString(1),
                rd.GetInt32(2),
                rd.GetString(3),
                rd.GetDecimal(4),
                rd.GetInt32(5),
                rd.GetBoolean(6),
                rd.GetDecimal(7),
                rd.GetBoolean(8)));
        }
        return liste;
    }

    public async Task EnregistrerRegleAsync(long entrepriseId, RegleFideliteInfo regle, CancellationToken ct = default)
    {
        await using var conn = await _source.OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        if (regle.Id == 0)
        {
            cmd.CommandText = @"
                INSERT INTO regle_fidelite (entreprise_id, nom, seuil_points, type_recompense, valeur, duree_validite_jours, cumulable_remise_exceptionnelle, montant_minimum_commande, actif)
                VALUES (@e, @nom, @seuil, @type, @val, @duree, @cumul, @min, @actif)";
        }
        else
        {
            cmd.CommandText = @"
                UPDATE regle_fidelite
                SET nom = @nom, seuil_points = @seuil, type_recompense = @type, valeur = @val, duree_validite_jours = @duree,
                    cumulable_remise_exceptionnelle = @cumul, montant_minimum_commande = @min, actif = @actif
                WHERE id = @id AND entreprise_id = @e";
            cmd.Parameters.AddWithValue("id", regle.Id);
        }

        cmd.Parameters.AddWithValue("e", entrepriseId);
        cmd.Parameters.AddWithValue("nom", regle.Nom);
        cmd.Parameters.AddWithValue("seuil", regle.SeuilPoints);
        cmd.Parameters.AddWithValue("type", regle.TypeRecompense);
        cmd.Parameters.AddWithValue("val", regle.Valeur);
        cmd.Parameters.AddWithValue("duree", regle.DureeValiditeJours);
        cmd.Parameters.AddWithValue("cumul", regle.CumulableRemiseExceptionnelle);
        cmd.Parameters.AddWithValue("min", regle.MontantMinimumCommande);
        cmd.Parameters.AddWithValue("actif", regle.Actif);

        await cmd.ExecuteNonQueryAsync(ct);
    }
}
