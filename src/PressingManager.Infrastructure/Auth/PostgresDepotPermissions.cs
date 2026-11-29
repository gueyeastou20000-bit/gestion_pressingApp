using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using PressingManager.Core.Auth;

namespace PressingManager.Infrastructure.Auth;

public sealed class PostgresDepotPermissions : IDepotPermissions
{
    private readonly NpgsqlDataSource _source;
    private readonly ContexteAudit _audit;

    public PostgresDepotPermissions(NpgsqlDataSource source, ContexteAudit audit)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _audit = audit;
    }

    public async Task<IReadOnlyList<AgenceUtilisateur>> AgencesAsync(
        long utilisateurId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT agence_id, code, nom FROM auth_agences_utilisateur(@p)";
        cmd.Parameters.AddWithValue("p", utilisateurId);

        var liste = new List<AgenceUtilisateur>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            liste.Add(new AgenceUtilisateur(
                reader.GetInt64(reader.GetOrdinal("agence_id")),
                reader.GetString(reader.GetOrdinal("code")),
                reader.GetString(reader.GetOrdinal("nom"))));
        }
        return liste;
    }

    public async Task<IReadOnlyList<string>> PermissionsAsync(
        long utilisateurId, long agenceId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT code FROM auth_permissions_agence(@u, @a)";
        cmd.Parameters.AddWithValue("u", utilisateurId);
        cmd.Parameters.AddWithValue("a", agenceId);
        return await LireCodesAsync(cmd, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<string>> PermissionsSansAgenceAsync(
        long utilisateurId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT code FROM auth_permissions_agence(@u, NULL)";
        cmd.Parameters.AddWithValue("u", utilisateurId);
        return await LireCodesAsync(cmd, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<string>> LireCodesAsync(
        NpgsqlCommand cmd, CancellationToken cancellationToken)
    {
        var liste = new List<string>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            liste.Add(reader.GetString(reader.GetOrdinal("code")));
        return liste;
    }
}