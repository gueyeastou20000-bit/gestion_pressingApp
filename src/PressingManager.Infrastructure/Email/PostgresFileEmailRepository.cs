using Npgsql;
using NpgsqlTypes;
using PressingManager.Core.Email;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Data;

namespace PressingManager.Infrastructure.Email;

/// <summary>
/// File d'attente email_sortant. L'e-mail dû est réservé par FOR UPDATE SKIP LOCKED (CDC §7.11) : la ligne reste
/// verrouillée dans une transaction ouverte jusqu'à l'appel de MarquerEnvoye, MarquerEchec ou Reporter.
/// Sans appel (annulation, plantage), la transaction est annulée et l'e-mail reste en attente.
/// </summary>
public sealed class PostgresFileEmailRepository : IFileEmailCiblable
{
    private const string SqlReserver = @"
        SELECT id, entreprise_id, type_email, destinataire_email, destinataire_nom, donnees::text, tentatives
        FROM email_sortant
        WHERE statut = 'EN_ATTENTE' AND prochaine_tentative <= now()
        ORDER BY prochaine_tentative, id
        LIMIT 1
        FOR UPDATE SKIP LOCKED";

    private readonly NpgsqlDataSource _source;
    private readonly Func<ContexteSession?>? _contexte;

    public PostgresFileEmailRepository(NpgsqlDataSource source, Func<ContexteSession?>? contexte = null)
    {
        _source = source;
        _contexte = contexte;
    }

    public async Task<IReservationEmail?> ReserverProchainAsync(CancellationToken ct = default)
        => await ReserverInterneAsync(null, ct);

    public async Task<IReservationEmail?> ReserverAsync(long id, CancellationToken ct = default)
        => await ReserverInterneAsync(id, ct);

    private async Task<IReservationEmail?> ReserverInterneAsync(long? id, CancellationToken ct)
    {
        var conn = _contexte is null
            ? await _source.OpenConnectionAsync(ct)
            : await BaseDeDonnees.OuvrirAsync(_source, _contexte(), ct);
        NpgsqlTransaction? tx = null;
        try
        {
            tx = await conn.BeginTransactionAsync(ct);

            // Pour le journal d'audit : qui agit (aucun utilisateur, c'est le service).
            await using (var poste = new NpgsqlCommand("SELECT set_config('app.nom_poste', 'service-email', true)", conn, tx))
                await poste.ExecuteNonQueryAsync(ct);

            EmailSortant? email = null;
            var sql = id is null ? SqlReserver : SqlReserver.Replace(
                "WHERE statut = 'EN_ATTENTE' AND prochaine_tentative <= now()",
                "WHERE statut = 'EN_ATTENTE' AND prochaine_tentative <= now() AND id = @id", StringComparison.Ordinal);
            await using (var cmd = new NpgsqlCommand(sql, conn, tx))
            {
                if (id is not null) cmd.Parameters.AddWithValue("id", id.Value);
            await using (var rd = await cmd.ExecuteReaderAsync(ct))
            {
                if (await rd.ReadAsync(ct))
                {
                    email = new EmailSortant(
                        rd.GetInt64(0), rd.GetInt64(1), rd.GetString(2), rd.GetString(3),
                        rd.IsDBNull(4) ? null : rd.GetString(4), rd.GetString(5), Convert.ToInt32(rd.GetValue(6)));
                }
            }
            }

            if (email is null)
            {
                await tx.RollbackAsync(ct);
                await tx.DisposeAsync();
                await conn.DisposeAsync();
                return null;
            }
            return new Reservation(conn, tx, email);
        }
        catch
        {
            if (tx is not null) await tx.DisposeAsync();
            await conn.DisposeAsync();
            throw;
        }
    }

    private sealed class Reservation : IReservationEmail
    {
        private readonly NpgsqlConnection _conn;
        private NpgsqlTransaction? _tx;

        public Reservation(NpgsqlConnection conn, NpgsqlTransaction tx, EmailSortant email)
        {
            _conn = conn;
            _tx = tx;
            Email = email;
        }

        public EmailSortant Email { get; }

        public Task MarquerEnvoyeAsync(CancellationToken ct = default) =>
            TerminerAsync("SELECT email_marquer_envoye(@id)", _ => { }, ct);

        public Task MarquerEchecAsync(string erreur, CancellationToken ct = default) =>
            TerminerAsync("SELECT email_marquer_echec(@id, @erreur)", p => p.AddWithValue("erreur", erreur), ct);

        public Task ReporterAsync(TimeSpan delai, string raison, CancellationToken ct = default) =>
            TerminerAsync(
                "UPDATE email_sortant SET prochaine_tentative = now() + @delai, derniere_erreur = @raison WHERE id = @id",
                p =>
                {
                    p.AddWithValue("delai", NpgsqlDbType.Interval, delai);
                    p.AddWithValue("raison", raison);
                }, ct);

        private async Task TerminerAsync(string sql, Action<NpgsqlParameterCollection> parametres, CancellationToken ct)
        {
            if (_tx is null) throw new InvalidOperationException("Cet e-mail a déjà été traité.");
            await using (var cmd = new NpgsqlCommand(sql, _conn, _tx))
            {
                cmd.Parameters.AddWithValue("id", Email.Id);
                parametres(cmd.Parameters);
                await cmd.ExecuteNonQueryAsync(ct);
            }
            await _tx.CommitAsync(ct);
            await _tx.DisposeAsync();
            _tx = null;
        }

        public async ValueTask DisposeAsync()
        {
            if (_tx is not null)
            {
                try { await _tx.RollbackAsync(); } catch { /* connexion déjà perdue : le verrou tombe de lui-même */ }
                await _tx.DisposeAsync();
                _tx = null;
            }
            await _conn.DisposeAsync();
        }
    }
}
