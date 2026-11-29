using Npgsql;
using NpgsqlTypes;
using PressingManager.Core.Livraisons;

namespace PressingManager.Infrastructure.Livraisons;

/// <summary>
/// Accès aux livraisons. Toutes les règles (solde, commande prête, essais, expiration) sont dans les fonctions SQL
/// des scripts 07 à 10 : ce dépôt ne fait que les appeler et lire. À chaque connexion, il déclare qui agit
/// (app.utilisateur_id, app.nom_poste) pour le journal d'audit.
/// </summary>
public sealed class PostgresLivraisonRepository : ILivraisonRepository
{
    private readonly NpgsqlDataSource _source;
    private readonly ContexteAudit _contexte;

    public PostgresLivraisonRepository(NpgsqlDataSource source, ContexteAudit contexte)
    {
        _source = source;
        _contexte = contexte;
    }

    public async Task<IReadOnlyList<LivraisonLigne>> ListerAsync(long entrepriseId, string? statut, CancellationToken ct = default)
    {
        const string sql = @"
            SELECT l.id, c.numero, trim(concat_ws(' ', cl.prenom, cl.nom)), z.nom, l.adresse, lv.nom,
                   l.statut, l.prix, l.devise_code, l.tentatives,
                   COALESCE(l.livree_le, l.assignee_le, l.cree_le),
                   l.nom_receptionnaire, l.mode_confirmation, l.motif_remise_solde,
                   COALESCE(v.solde_restant, 0)
            FROM livraison l
            JOIN commande c ON c.id = l.commande_id
            LEFT JOIN client cl ON cl.id = c.client_id
            JOIN zone_livraison z ON z.id = l.zone_id
            LEFT JOIN livreur lv ON lv.id = l.livreur_id
            LEFT JOIN v_commande_solde v ON v.commande_id = c.id
            WHERE l.entreprise_id = @e AND (@statut::text IS NULL OR l.statut = @statut)
            ORDER BY l.id DESC
            LIMIT 500";

        await using var conn = await OuvrirAsync(ct);
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("e", entrepriseId);
        cmd.Parameters.Add(new NpgsqlParameter("statut", NpgsqlDbType.Text) { Value = (object?)statut ?? DBNull.Value });

        var liste = new List<LivraisonLigne>();
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        while (await rd.ReadAsync(ct))
        {
            liste.Add(new LivraisonLigne(
                Id: rd.GetInt64(0),
                NumeroCommande: rd.GetString(1),
                Client: rd.IsDBNull(2) ? "" : rd.GetString(2),
                Zone: rd.GetString(3),
                Adresse: rd.GetString(4),
                Livreur: Texte(rd, 5),
                Statut: rd.GetString(6),
                Prix: rd.GetDecimal(7),
                Devise: rd.GetString(8),
                Tentatives: Convert.ToInt32(rd.GetValue(9)),
                DateReference: new DateTimeOffset(rd.GetFieldValue<DateTime>(10)),
                NomReceptionnaire: Texte(rd, 11),
                ModeConfirmation: Texte(rd, 12),
                MotifRemiseSolde: Texte(rd, 13),
                SoldeRestant: rd.GetDecimal(14)));
        }
        return liste;
    }

    public async Task<IReadOnlyList<CommandeLivrable>> CommandesLivrablesAsync(long entrepriseId, CancellationToken ct = default)
    {
        // Pas de livraison « vivante » sur la commande ; la règle de statut fine reste dans demander_livraison.
        const string sql = @"
            SELECT c.id, c.numero, trim(concat_ws(' ', cl.prenom, cl.nom)), c.statut, c.devise_code,
                   COALESCE(v.solde_restant, 0), cl.adresse
            FROM commande c
            LEFT JOIN client cl ON cl.id = c.client_id
            LEFT JOIN v_commande_solde v ON v.commande_id = c.id
            WHERE c.entreprise_id = @e
              AND c.statut IN ('EN_ATTENTE', 'EN_TRAITEMENT', 'TERMINEE')
              AND NOT EXISTS (SELECT 1 FROM livraison l
                              WHERE l.commande_id = c.id AND l.statut IN ('DEMANDEE', 'ASSIGNEE', 'LIVREE'))
            ORDER BY c.id DESC
            LIMIT 200";

        await using var conn = await OuvrirAsync(ct);
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("e", entrepriseId);

        var liste = new List<CommandeLivrable>();
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        while (await rd.ReadAsync(ct))
            liste.Add(new CommandeLivrable(rd.GetInt64(0), rd.GetString(1), rd.IsDBNull(2) ? "" : rd.GetString(2),
                rd.GetString(3), rd.GetString(4), rd.GetDecimal(5), Texte(rd, 6)));
        return liste;
    }

    public async Task<IReadOnlyList<ZoneChoix>> ZonesAsync(long entrepriseId, CancellationToken ct = default)
    {
        const string sql = @"
            SELECT z.id, z.nom, t.prix, t.devise_code
            FROM zone_livraison z
            LEFT JOIN LATERAL prix_livraison_zone(z.id) t ON true
            WHERE z.entreprise_id = @e AND z.actif
            ORDER BY z.nom";

        await using var conn = await OuvrirAsync(ct);
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("e", entrepriseId);

        var liste = new List<ZoneChoix>();
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        while (await rd.ReadAsync(ct))
            liste.Add(new ZoneChoix(rd.GetInt64(0), rd.GetString(1),
                rd.IsDBNull(2) ? null : rd.GetDecimal(2), Texte(rd, 3)));
        return liste;
    }

    public async Task<IReadOnlyList<LivreurChoix>> LivreursAsync(long entrepriseId, CancellationToken ct = default)
    {
        const string sql = "SELECT id, nom, email FROM livreur WHERE entreprise_id = @e AND actif ORDER BY nom";

        await using var conn = await OuvrirAsync(ct);
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("e", entrepriseId);

        var liste = new List<LivreurChoix>();
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        while (await rd.ReadAsync(ct))
            liste.Add(new LivreurChoix(rd.GetInt64(0), rd.GetString(1), rd.GetString(2)));
        return liste;
    }

    public async Task<long> DemanderAsync(long commandeId, long zoneId, string adresse, CancellationToken ct = default)
    {
        await using var conn = await OuvrirAsync(ct);
        await using var cmd = new NpgsqlCommand("SELECT demander_livraison(@c, @z, @a)", conn);
        cmd.Parameters.Add(new NpgsqlParameter("c", NpgsqlDbType.Bigint) { Value = commandeId });
        cmd.Parameters.Add(new NpgsqlParameter("z", NpgsqlDbType.Bigint) { Value = zoneId });
        cmd.Parameters.Add(new NpgsqlParameter("a", NpgsqlDbType.Text) { Value = adresse });
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
    }

    public async Task<string?> AssignerAsync(long livraisonId, long livreurId, CancellationToken ct = default)
    {
        await using var conn = await OuvrirAsync(ct);
        await using var cmd = new NpgsqlCommand("SELECT assigner_livreur(@l, @v)", conn);
        cmd.Parameters.Add(new NpgsqlParameter("l", NpgsqlDbType.Bigint) { Value = livraisonId });
        cmd.Parameters.Add(new NpgsqlParameter("v", NpgsqlDbType.Bigint) { Value = livreurId });
        var resultat = await cmd.ExecuteScalarAsync(ct);
        return (resultat is null or DBNull) ? null : Convert.ToString(resultat);
    }

    public async Task<string> ConfirmerAsync(long livraisonId, string? code, byte[]? signature, string receptionnaire, bool autoriserSolde, string? motif, CancellationToken ct = default)
    {
        await using var conn = await OuvrirAsync(ct);
        await using var cmd = new NpgsqlCommand("SELECT confirmer_livraison(@l, @code, @nom, @sig, @auto, @motif)", conn);
        cmd.Parameters.Add(new NpgsqlParameter("l", NpgsqlDbType.Bigint) { Value = livraisonId });
        cmd.Parameters.Add(new NpgsqlParameter("code", NpgsqlDbType.Text) { Value = (object?)code ?? DBNull.Value });
        cmd.Parameters.Add(new NpgsqlParameter("nom", NpgsqlDbType.Text) { Value = receptionnaire });
        cmd.Parameters.Add(new NpgsqlParameter("sig", NpgsqlDbType.Bytea) { Value = (object?)signature ?? DBNull.Value });
        cmd.Parameters.Add(new NpgsqlParameter("auto", NpgsqlDbType.Boolean) { Value = autoriserSolde });
        cmd.Parameters.Add(new NpgsqlParameter("motif", NpgsqlDbType.Text) { Value = (object?)motif ?? DBNull.Value });
        return Convert.ToString(await cmd.ExecuteScalarAsync(ct)) ?? "";
    }

    public async Task AnnulerAsync(long livraisonId, string motif, CancellationToken ct = default)
    {
        await using var conn = await OuvrirAsync(ct);
        await using var cmd = new NpgsqlCommand("SELECT annuler_livraison(@l, @m)", conn);
        cmd.Parameters.Add(new NpgsqlParameter("l", NpgsqlDbType.Bigint) { Value = livraisonId });
        cmd.Parameters.Add(new NpgsqlParameter("m", NpgsqlDbType.Text) { Value = motif });
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task<NpgsqlConnection> OuvrirAsync(CancellationToken ct)
    {
        var conn = await _source.OpenConnectionAsync(ct);
        try
        {
            await using var cmd = new NpgsqlCommand(
                "SELECT set_config('app.nom_poste', @p, false), set_config('app.utilisateur_id', @u, false)", conn);
            cmd.Parameters.AddWithValue("p", _contexte.NomPoste);
            cmd.Parameters.AddWithValue("u", _contexte.UtilisateurId?.ToString() ?? "");
            await cmd.ExecuteNonQueryAsync(ct);
            return conn;
        }
        catch
        {
            await conn.DisposeAsync();
            throw;
        }
    }

    private static string? Texte(NpgsqlDataReader rd, int i) => rd.IsDBNull(i) ? null : rd.GetString(i);
}
