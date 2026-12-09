using Npgsql;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Data;

namespace PressingManager.Infrastructure.Organisation;

public sealed record SessionConnectee(Guid SessionId, long UtilisateurId, string Identifiant, string NomComplet,
    long? AgenceId, string AgenceLibelle, string NomPoste, DateTimeOffset DemarreeLe, DateTimeOffset BattementLe)
{
    public string DepuisTexte => DemarreeLe.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss");
    public string ActiviteTexte => BattementLe.ToLocalTime().ToString("HH:mm:ss");
}

/// <summary>Suivi des sessions applicatives; les fonctions PostgreSQL appliquent le cloisonnement et les permissions.</summary>
public sealed class SessionPresenceDepot : DepotBase
{
    public SessionPresenceDepot(NpgsqlDataSource source, Func<ContexteSession?> contexte) : base(source, contexte) { }

    public Task DemarrerAsync(Guid sessionId, string nomPoste, CancellationToken ct = default) =>
        ExecuterAsync("SELECT session_app_demarrer(@id::uuid, @poste::text)", ct,
            ("id", sessionId), ("poste", nomPoste));

    public Task BattementAsync(Guid sessionId, CancellationToken ct = default) =>
        ExecuterAsync("SELECT session_app_battement(@id::uuid)", ct, ("id", sessionId));

    public Task TerminerAsync(Guid sessionId, CancellationToken ct = default) =>
        ExecuterAsync("SELECT session_app_terminer(@id::uuid)", ct, ("id", sessionId));

    public Task<List<SessionConnectee>> ListerActivesAsync(long? agenceId, CancellationToken ct = default) =>
        ListeAsync("SELECT * FROM sessions_lister_actives(@a::bigint)", r => new SessionConnectee(
                r.GetGuid(r.GetOrdinal("session_id")), r.GetInt64(r.GetOrdinal("utilisateur_id")),
                r.GetString(r.GetOrdinal("identifiant")), r.GetString(r.GetOrdinal("nom_complet")),
                r.IsDBNull(r.GetOrdinal("agence_id")) ? null : r.GetInt64(r.GetOrdinal("agence_id")),
                r.GetString(r.GetOrdinal("agence_libelle")), r.GetString(r.GetOrdinal("nom_poste")),
                r.GetFieldValue<DateTimeOffset>(r.GetOrdinal("demarree_le")),
                r.GetFieldValue<DateTimeOffset>(r.GetOrdinal("battement_le"))),
            ct, ("a", agenceId));
}
