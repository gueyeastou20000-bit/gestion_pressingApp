using Npgsql;
using PressingManager.Core.Email;
using PressingManager.Infrastructure.Data;

namespace PressingManager.Infrastructure.Email;

public sealed class PostgresJournalEmailRepository : DepotBase, IJournalEmailRepository
{
    public PostgresJournalEmailRepository(NpgsqlDataSource source, Func<PressingManager.Core.Securite.ContexteSession?> contexte)
        : base(source, contexte) { }

    public async Task<IReadOnlyList<JournalEmailLigne>> ListerAsync(string? statut = null, CancellationToken ct = default) =>
        await ListeAsync(
            """
            SELECT id, entreprise_id, agence_id, type_email, destinataire_email, statut, tentatives,
                   prochaine_tentative, derniere_erreur, cree_le, envoye_le, commande_id, client_id, livraison_id
              FROM v_email_journal
             WHERE (@statut::text IS NULL OR statut = @statut)
             ORDER BY cree_le DESC, id DESC
            """,
            r => new JournalEmailLigne(
                r.GetInt64(r.GetOrdinal("id")),
                r.GetInt64(r.GetOrdinal("entreprise_id")),
                Entier(r, "agence_id"),
                r.GetString(r.GetOrdinal("type_email")),
                r.GetString(r.GetOrdinal("destinataire_email")),
                r.GetString(r.GetOrdinal("statut")),
                Convert.ToInt32(r.GetValue(r.GetOrdinal("tentatives"))),
                r.GetFieldValue<DateTimeOffset>(r.GetOrdinal("prochaine_tentative")),
                Texte(r, "derniere_erreur"),
                r.GetFieldValue<DateTimeOffset>(r.GetOrdinal("cree_le")),
                Date(r, "envoye_le"),
                Entier(r, "commande_id"), Entier(r, "client_id"), Entier(r, "livraison_id")),
            ct, ("statut", statut));

    public Task RenvoyerAsync(long id, CancellationToken ct = default) =>
        ExecuterAsync("SELECT email_renvoyer(@id)", ct, ("id", id));

    public Task ReporterAsync(long id, int minutes, string raison, CancellationToken ct = default) =>
        ExecuterAsync("SELECT email_reporter(@id, @minutes, @raison)", ct,
            ("id", id), ("minutes", minutes), ("raison", raison));

    public Task<long> ProgrammerAsync(long clientId, DateTimeOffset dateEnvoi, string objet, string message,
        string typeEmail = TypesEmail.MessageAssistant, long? commandeId = null, CancellationToken ct = default) =>
        ValeurAsync<long>(
            "SELECT email_programmer(@c::bigint, @d::timestamptz, @o::text, @m::text, @t::text, @cmd::bigint)",
            ct, ("c", clientId), ("d", dateEnvoi), ("o", objet), ("m", message), ("t", typeEmail), ("cmd", commandeId));

    public Task AnnulerProgrammeAsync(long id, CancellationToken ct = default) =>
        ExecuterAsync("SELECT email_annuler_programme(@id::bigint)", ct, ("id", id));
}
