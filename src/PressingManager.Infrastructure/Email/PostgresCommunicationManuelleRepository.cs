using Npgsql;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Data;

namespace PressingManager.Infrastructure.Email;

public sealed class PostgresCommunicationManuelleRepository(NpgsqlDataSource source,
    Func<ContexteSession?> contexte)
{
    public async Task<long> EnvoyerAsync(long clientId, long? commandeId, string typeEmail,
        string? objet = null, string? message = null, CancellationToken ct = default)
    {
        await using var connection = await BaseDeDonnees.OuvrirAsync(source, contexte(), ct);
        await using var command = new NpgsqlCommand(
            "SELECT email_envoyer_manuel(@client::bigint, @commande::bigint, @type::text, @objet::text, @message::text)",
            connection);
        command.Parameters.AddWithValue("client", clientId);
        command.Parameters.AddWithValue("commande", (object?)commandeId ?? DBNull.Value);
        command.Parameters.AddWithValue("type", typeEmail);
        command.Parameters.AddWithValue("objet", (object?)objet ?? DBNull.Value);
        command.Parameters.AddWithValue("message", (object?)message ?? DBNull.Value);
        return Convert.ToInt64(await command.ExecuteScalarAsync(ct));
    }
}
