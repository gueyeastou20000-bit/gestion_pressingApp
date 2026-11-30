using System.Data;
using Npgsql;
using PressingManager.Core.Securite;

namespace PressingManager.Infrastructure.Data;

/// <summary>
/// Base commune des dépôts : ouverture d'une connexion avec le contexte de la session,
/// paramètres nuls gérés, erreurs de la base traduites en <see cref="OperationRefuseeException"/>.
/// Dans les requêtes, chaque paramètre est typé (@id::bigint) pour que PostgreSQL accepte les valeurs nulles.
/// </summary>
public abstract class DepotBase
{
    private readonly NpgsqlDataSource _source;
    private readonly Func<ContexteSession?> _contexte;

    /// <param name="source">Source de connexions partagée (BaseDeDonnees.CreerSource).</param>
    /// <param name="contexte">Fonction qui rend la session courante (elle change quand l'agence de travail change).</param>
    protected DepotBase(NpgsqlDataSource source, Func<ContexteSession?> contexte)
    {
        _source = source;
        _contexte = contexte;
    }

    protected ContexteSession? Session => _contexte();

    protected Task<NpgsqlConnection> OuvrirAsync(CancellationToken ct) => BaseDeDonnees.OuvrirAsync(_source, _contexte(), ct);

    protected static NpgsqlCommand Commande(NpgsqlConnection connexion, string sql, params (string Nom, object? Valeur)[] parametres)
    {
        var commande = new NpgsqlCommand(sql, connexion);
        foreach (var (nom, valeur) in parametres)
        {
            commande.Parameters.AddWithValue(nom, Normaliser(valeur));
        }
        return commande;
    }

    private static object Normaliser(object? valeur) => valeur switch
    {
        null => DBNull.Value,
        // Npgsql exige des dates UTC pour timestamptz
        DateTimeOffset d => d.ToUniversalTime(),
        DateTime { Kind: DateTimeKind.Local } d => d.ToUniversalTime(),
        _ => valeur!
    };

    protected async Task<int> ExecuterAsync(string sql, CancellationToken ct, params (string, object?)[] parametres)
    {
        try
        {
            await using var connexion = await OuvrirAsync(ct);
            await using var commande = Commande(connexion, sql, parametres);
            return await commande.ExecuteNonQueryAsync(ct);
        }
        catch (PostgresException e) { throw BaseDeDonnees.Traduire(e); }
    }

    protected async Task<T?> ValeurAsync<T>(string sql, CancellationToken ct, params (string, object?)[] parametres)
    {
        try
        {
            await using var connexion = await OuvrirAsync(ct);
            await using var commande = Commande(connexion, sql, parametres);
            var resultat = await commande.ExecuteScalarAsync(ct);
            if (resultat is null || resultat is DBNull) return default;
            var cible = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
            return (T)Convert.ChangeType(resultat, cible);
        }
        catch (PostgresException e) { throw BaseDeDonnees.Traduire(e); }
    }

    protected async Task<List<T>> ListeAsync<T>(string sql, Func<NpgsqlDataReader, T> lire, CancellationToken ct,
        params (string, object?)[] parametres)
    {
        try
        {
            await using var connexion = await OuvrirAsync(ct);
            await using var commande = Commande(connexion, sql, parametres);
            await using var lecteur = await commande.ExecuteReaderAsync(ct);
            var liste = new List<T>();
            while (await lecteur.ReadAsync(ct)) liste.Add(lire(lecteur));
            return liste;
        }
        catch (PostgresException e) { throw BaseDeDonnees.Traduire(e); }
    }

    /// <summary>Résultat brut dans une DataTable (affichage direct dans un DataGrid WPF, export).</summary>
    protected async Task<DataTable> TableAsync(string sql, CancellationToken ct, params (string, object?)[] parametres)
    {
        try
        {
            await using var connexion = await OuvrirAsync(ct);
            await using var commande = Commande(connexion, sql, parametres);
            await using var lecteur = await commande.ExecuteReaderAsync(ct);
            var table = new DataTable();
            table.Load(lecteur);
            return table;
        }
        catch (PostgresException e) { throw BaseDeDonnees.Traduire(e); }
    }

    // Lecture tolérante aux valeurs nulles
    protected static string? Texte(NpgsqlDataReader r, string colonne) =>
        r.IsDBNull(r.GetOrdinal(colonne)) ? null : r.GetString(r.GetOrdinal(colonne));

    protected static long? Entier(NpgsqlDataReader r, string colonne) =>
        r.IsDBNull(r.GetOrdinal(colonne)) ? null : Convert.ToInt64(r.GetValue(r.GetOrdinal(colonne)));

    protected static DateTimeOffset? Date(NpgsqlDataReader r, string colonne) =>
        r.IsDBNull(r.GetOrdinal(colonne)) ? null : r.GetFieldValue<DateTimeOffset>(r.GetOrdinal(colonne));

    protected static bool Booleen(NpgsqlDataReader r, string colonne) =>
        !r.IsDBNull(r.GetOrdinal(colonne)) && r.GetBoolean(r.GetOrdinal(colonne));
}
