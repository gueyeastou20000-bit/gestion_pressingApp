using System.Data.Common;
using Npgsql;
using PressingManager.Core.Reporting;

namespace PressingManager.Infrastructure.Reporting;

public sealed class PostgresRapportRepository : IRapportRepository
{
    private readonly NpgsqlDataSource _source;
    private readonly ContexteUtilisateur _contexte;

    public PostgresRapportRepository(NpgsqlDataSource source, ContexteUtilisateur contexte)
    {
        _source = source;
        _contexte = contexte;
    }

    public async Task<IReadOnlyList<LigneTableauBord>> ObtenirTableauBordAsync(
        long entrepriseId, PeriodeRapport periode, CancellationToken ct = default)
    {
        await using var conn = await _source.OpenConnectionAsync(ct);
        await DeclarerContexteAsync(conn, ct);

        // Les timestamptz Npgsql exigent un DateTime UTC : on convertit les bornes locales.
        await using var cmd = new NpgsqlCommand("SELECT * FROM tableau_bord(@e, @d, @f)", conn);
        cmd.Parameters.AddWithValue("e", entrepriseId);
        cmd.Parameters.AddWithValue("d", NpgsqlTypes.NpgsqlDbType.TimestampTz, periode.Debut.UtcDateTime);
        cmd.Parameters.AddWithValue("f", NpgsqlTypes.NpgsqlDbType.TimestampTz, periode.FinExclue.UtcDateTime);

        var lignes = new List<LigneTableauBord>();
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        while (await rd.ReadAsync(ct))
        {
            lignes.Add(new LigneTableauBord(
                AgenceId: Long(rd, "agence_id"),
                AgenceNom: Texte(rd, "agence_nom", "agence_code", "agence"),
                DeviseCode: Texte(rd, "devise_code", "devise") ?? "?",
                NbCommandesPeriode: (int)Long(rd, "nb_commandes_periode"),
                NbEnAttente: (int)Long(rd, "nb_en_attente"),
                NbEnTraitement: (int)Long(rd, "nb_en_traitement"),
                NbTerminees: (int)Long(rd, "nb_terminees"),
                NbEnRetard: (int)Long(rd, "nb_en_retard"),
                ChiffreAffaires: Montant(rd, "chiffre_affaires"),
                EncaisseNet: Montant(rd, "encaisse_net"),
                SoldeAPercevoir: Montant(rd, "solde_a_percevoir")));
        }
        return lignes;
    }

    /// <summary>Renseigne les variables lues par les triggers d'audit.</summary>
    private async Task DeclarerContexteAsync(NpgsqlConnection conn, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(
            "SELECT set_config('app.nom_poste', @p, false), set_config('app.utilisateur_id', @u, false)", conn);
        cmd.Parameters.AddWithValue("p", _contexte.NomPoste);
        cmd.Parameters.AddWithValue("u", _contexte.UtilisateurId?.ToString() ?? "");
        await cmd.ExecuteNonQueryAsync(ct);
    }

    // --- Lecture par nom de colonne : un nom absent donne une erreur lisible, pas un décalage silencieux.
    private static int Ordinal(DbDataReader rd, params string[] noms)
    {
        foreach (var n in noms)
            for (int i = 0; i < rd.FieldCount; i++)
                if (string.Equals(rd.GetName(i), n, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    private static long Long(DbDataReader rd, string nom)
    {
        int i = Ordinal(rd, nom);
        if (i < 0) throw new InvalidOperationException($"Colonne « {nom} » absente du résultat de tableau_bord.");
        return rd.IsDBNull(i) ? 0 : Convert.ToInt64(rd.GetValue(i));
    }

    private static decimal Montant(DbDataReader rd, string nom)
    {
        int i = Ordinal(rd, nom);
        if (i < 0) throw new InvalidOperationException($"Colonne « {nom} » absente du résultat de tableau_bord.");
        return rd.IsDBNull(i) ? 0m : Convert.ToDecimal(rd.GetValue(i));
    }

    private static string? Texte(DbDataReader rd, params string[] noms)
    {
        int i = Ordinal(rd, noms);
        return i < 0 || rd.IsDBNull(i) ? null : Convert.ToString(rd.GetValue(i));
    }
}
