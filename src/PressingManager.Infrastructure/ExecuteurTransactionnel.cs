using System;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;

namespace PressingManager.Infrastructure;

/// <summary>
/// Exécuteur de transactions sécurisées généralisant la pose du contexte d'audit
/// (app.utilisateur_id et app.nom_poste) via set_config(..., true) (CDC §7.4, EF-24, EF-25).
/// </summary>
public sealed class ExecuteurTransactionnel
{
    private readonly NpgsqlDataSource _source;

    public ExecuteurTransactionnel(NpgsqlDataSource source)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
    }

    public async Task ExecuterAsync(
        long? utilisateurId,
        string nomPoste,
        Func<NpgsqlConnection, NpgsqlTransaction, Task> action,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(action);

        await using var conn = await _source.OpenConnectionAsync(ct);
        await using var trans = await conn.BeginTransactionAsync(ct);

        await PoserContexteAuditAsync(conn, trans, utilisateurId, nomPoste, ct);

        try
        {
            await action(conn, trans);
            await trans.CommitAsync(ct);
        }
        catch
        {
            await trans.RollbackAsync(ct);
            throw;
        }
    }

    public async Task<T> ExecuterAsync<T>(
        long? utilisateurId,
        string nomPoste,
        Func<NpgsqlConnection, NpgsqlTransaction, Task<T>> action,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(action);

        await using var conn = await _source.OpenConnectionAsync(ct);
        await using var trans = await conn.BeginTransactionAsync(ct);

        await PoserContexteAuditAsync(conn, trans, utilisateurId, nomPoste, ct);

        try
        {
            var res = await action(conn, trans);
            await trans.CommitAsync(ct);
            return res;
        }
        catch
        {
            await trans.RollbackAsync(ct);
            throw;
        }
    }

    private static async Task PoserContexteAuditAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction trans,
        long? utilisateurId,
        string nomPoste,
        CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = trans;
        cmd.CommandText = "SELECT set_config('app.utilisateur_id', @u, true), set_config('app.nom_poste', @p, true)";
        cmd.Parameters.AddWithValue("u", utilisateurId?.ToString() ?? "");
        cmd.Parameters.AddWithValue("p", string.IsNullOrWhiteSpace(nomPoste) ? Environment.MachineName : nomPoste);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
