using Npgsql;
using PressingManager.Core.Securite;

namespace PressingManager.Infrastructure.Data;

/// <summary>
/// Point d'accès unique à la base PostgreSQL « pressing », commun à tous les modules.
/// Chaque module reçoit le même <see cref="NpgsqlDataSource"/> (créé une seule fois au démarrage)
/// au lieu de fabriquer sa propre chaîne de connexion.
/// </summary>
public static class BaseDeDonnees
{
    /// <summary>Variable d'environnement contenant la chaîne de connexion (même nom que le service d'e-mails).</summary>
    public const string VariableConnexion = "PRESSING_CONNECTION";

    /// <summary>Valeur utilisée si la variable n'est pas définie : base locale de développement.</summary>
    private const string ConnexionParDefaut =
        "Host=localhost;Port=5432;Database=pressing;Username=pressing_app;Password=pressing_app_dev";

    /// <summary>Chaîne de connexion : variable d'environnement si elle existe, sinon base locale de développement.</summary>
    public static string ChaineConnexion()
    {
        var valeur = Environment.GetEnvironmentVariable(VariableConnexion);
        return string.IsNullOrWhiteSpace(valeur) ? ConnexionParDefaut : valeur;
    }

    /// <summary>Crée la source de connexions. À appeler une seule fois, puis à partager.</summary>
    public static NpgsqlDataSource CreerSource(string? chaineConnexion = null)
    {
        var constructeur = new NpgsqlDataSourceBuilder(chaineConnexion ?? ChaineConnexion());
        if (string.IsNullOrEmpty(constructeur.ConnectionStringBuilder.ApplicationName))
        {
            constructeur.ConnectionStringBuilder.ApplicationName = "PressingManager";
        }
        return constructeur.Build();
    }

    /// <summary>
    /// Ouvre une connexion et transmet le contexte de la session à la base :
    /// app.entreprise_id (cloisonnement des entreprises), app.utilisateur_id (droits et audit),
    /// app.agence_id (agence de travail) et app.nom_poste (audit).
    /// Sans ce contexte, la base ne montre aucune donnée métier.
    /// Npgsql efface ces variables quand la connexion retourne dans le pool.
    /// </summary>
    public static async Task<NpgsqlConnection> OuvrirAsync(
        NpgsqlDataSource source, ContexteSession? contexte, CancellationToken annulation = default)
    {
        var connexion = await source.OpenConnectionAsync(annulation);
        try
        {
            await using var commande = new NpgsqlCommand(
                "SELECT set_config('app.entreprise_id', @e, false), set_config('app.utilisateur_id', @u, false), " +
                "set_config('app.agence_id', @a, false), set_config('app.nom_poste', @p, false)",
                connexion);
            commande.Parameters.AddWithValue("e", contexte?.EntrepriseId?.ToString() ?? string.Empty);
            commande.Parameters.AddWithValue("u", contexte?.UtilisateurId.ToString() ?? string.Empty);
            commande.Parameters.AddWithValue("a", contexte?.AgenceId?.ToString() ?? string.Empty);
            commande.Parameters.AddWithValue("p", contexte?.NomPoste ?? Environment.MachineName);
            await commande.ExecuteNonQueryAsync(annulation);
            return connexion;
        }
        catch
        {
            await connexion.DisposeAsync();
            throw;
        }
    }

    /// <summary>Numéro de la dernière migration appliquée (0 = schéma initial).</summary>
    public static async Task<int> VersionSchemaAsync(NpgsqlDataSource source, CancellationToken annulation = default)
    {
        await using var commande = source.CreateCommand("SELECT COALESCE(max(version), 0) FROM schema_version");
        var resultat = await commande.ExecuteScalarAsync(annulation);
        return Convert.ToInt32(resultat);
    }

    /// <summary>
    /// Transforme une erreur levée par une fonction de la base (RAISE EXCEPTION) en
    /// <see cref="OperationRefuseeException"/> dont le message s'affiche tel quel.
    /// Les autres erreurs (réseau, bogue SQL) sont laissées telles quelles.
    /// </summary>
    public static Exception Traduire(Exception erreur)
    {
        if (erreur is PostgresException pg)
        {
            // 42501 : droit manquant (exiger_permission ou politique de cloisonnement) ; P0001 : règle de gestion
            if (pg.SqlState == PostgresErrorCodes.InsufficientPrivilege)
            {
                var message = pg.MessageText.StartsWith("Vous ", StringComparison.Ordinal) || pg.MessageText.StartsWith("Opération", StringComparison.Ordinal)
                    ? pg.MessageText
                    : "Vous n'avez pas l'autorisation d'effectuer cette opération.";
                return new OperationRefuseeException(message, estDroitManquant: true, pg, pg.Detail);
            }
            if (pg.SqlState == PostgresErrorCodes.RaiseException)
            {
                return new OperationRefuseeException(pg.MessageText, estDroitManquant: false, pg, pg.Detail);
            }
        }
        return erreur;
    }
}
