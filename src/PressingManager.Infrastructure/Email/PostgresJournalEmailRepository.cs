using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using PressingManager.Core.Email;

namespace PressingManager.Infrastructure.Email;

public sealed class PostgresJournalEmailRepository : IJournalEmailRepository
{
    private readonly NpgsqlDataSource _source;

    public PostgresJournalEmailRepository(NpgsqlDataSource source)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
    }

    public async Task<IReadOnlyList<JournalEmailLigne>> ListerAsync(long entrepriseId, string? statut = null, CancellationToken ct = default)
    {
        await using var conn = await _source.OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            SELECT id, entreprise_id, type_email, destinataire, statut, tentatives, cree_le, envoye_le, derniere_erreur
            FROM v_email_journal
            WHERE entreprise_id = @e AND (@s::text IS NULL OR statut = @s)
            ORDER BY id DESC
            LIMIT 200";
        cmd.Parameters.AddWithValue("e", entrepriseId);
        cmd.Parameters.AddWithValue("s", (object?)statut ?? DBNull.Value);

        var liste = new List<JournalEmailLigne>();
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        while (await rd.ReadAsync(ct))
        {
            liste.Add(new JournalEmailLigne(
                rd.GetInt64(0),
                rd.GetInt64(1),
                rd.GetString(2),
                rd.GetString(3),
                rd.GetString(4),
                rd.GetInt32(5),
                new DateTimeOffset(rd.GetFieldValue<DateTime>(6)),
                rd.IsDBNull(7) ? null : new DateTimeOffset(rd.GetFieldValue<DateTime>(7)),
                rd.IsDBNull(8) ? null : rd.GetString(8)));
        }
        return liste;
    }

    public async Task RenvoyerAsync(long emailId, CancellationToken ct = default)
    {
        await using var conn = await _source.OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT email_renvoyer(@id)";
        cmd.Parameters.AddWithValue("id", emailId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<int> CompterEchecsDefinitifsAsync(long entrepriseId, CancellationToken ct = default)
    {
        await using var conn = await _source.OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM email_sortant WHERE entreprise_id = @e AND statut = 'ECHEC'";
        cmd.Parameters.AddWithValue("e", entrepriseId);
        var res = await cmd.ExecuteScalarAsync(ct);
        return Convert.ToInt32(res);
    }
}
