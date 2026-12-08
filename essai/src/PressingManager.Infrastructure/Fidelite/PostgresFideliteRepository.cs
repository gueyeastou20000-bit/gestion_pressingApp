using Npgsql;
using PressingManager.Core.Fidelite;
using PressingManager.Infrastructure.Data;

namespace PressingManager.Infrastructure.Fidelite;

public sealed class PostgresFideliteRepository : DepotBase, IFideliteRepository
{
    public PostgresFideliteRepository(NpgsqlDataSource source, Func<PressingManager.Core.Securite.ContexteSession?> contexte) : base(source, contexte) { }

    public async Task<ProgressionFidelite?> ProgressionAsync(long clientId, CancellationToken ct = default)
    {
        var lignes = await ListeAsync("SELECT progression, seuil, recompenses_disponibles FROM fidelite_progression(@client::bigint)",
            r => new ProgressionFidelite(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2)), ct, ("client", clientId));
        return lignes.FirstOrDefault();
    }

    public async Task<IReadOnlyList<RecompenseFidelite>> RecompensesAsync(long clientId, CancellationToken ct = default) =>
        await ListeAsync("""
            SELECT id, client_id, rang, type_recompense, valeur, devise_code, statut, obtenue_le, expire_le,
                   commande_declencheur_id, agence_obtention_id
              FROM recompense_client WHERE client_id = @client::bigint ORDER BY rang DESC
            """, r => new RecompenseFidelite(r.GetInt64(0), r.GetInt64(1), r.GetInt32(2), r.GetString(3),
                r.GetDecimal(4), Texte(r, "devise_code"), r.GetString(6), r.GetFieldValue<DateTimeOffset>(7),
                r.GetFieldValue<DateTimeOffset>(8), Entier(r, "commande_declencheur_id"), Entier(r, "agence_obtention_id")), ct,
            ("client", clientId));

    public Task AjusterAsync(long clientId, int points, string motif, CancellationToken ct = default) =>
        ExecuterAsync("SELECT ajuster_fidelite(@client::bigint, @points::integer, @motif::text)", ct,
            ("client", clientId), ("points", points), ("motif", motif));

    public async Task<decimal> UtiliserAsync(long recompenseId, long commandeId, CancellationToken ct = default) =>
        await ValeurAsync<decimal>("SELECT utiliser_recompense(@recompense::bigint, @commande::bigint)", ct,
            ("recompense", recompenseId), ("commande", commandeId));

    public async Task<int> ExpirerAsync(CancellationToken ct = default) =>
        await ValeurAsync<int>("SELECT expirer_recompenses()", ct);
}
