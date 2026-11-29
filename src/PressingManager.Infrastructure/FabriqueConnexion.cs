using Npgsql;

namespace PressingManager.Infrastructure;

/// <summary>
/// Exception levée lorsque la configuration de connexion à la base de données est absente ou invalide.
/// </summary>
public sealed class ConfigurationConnexionException : Exception
{
    public ConfigurationConnexionException(string message) : base(message) { }
    public ConfigurationConnexionException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>
/// Fabrique de connexion PostgreSQL (CDC §7.1).
/// Lit la variable d'environnement PRESSING_CONNECTION et maintient une instance unique de NpgsqlDataSource.
/// Aucun mot de passe par défaut n'est codé en dur.
/// </summary>
public sealed class FabriqueConnexion : IAsyncDisposable, IDisposable
{
    public const string VariableConnexion = "PRESSING_CONNECTION";

    private static readonly Lazy<FabriqueConnexion> _instance = new(() => new FabriqueConnexion());
    public static FabriqueConnexion Instance => _instance.Value;

    private readonly object _verrou = new();
    private NpgsqlDataSource? _source;
    private bool _estLibere;

    public FabriqueConnexion()
    {
    }

    /// <summary>
    /// Indique si une source NpgsqlDataSource a déjà été initialisée.
    /// </summary>
    public bool EstInitialise
    {
        get
        {
            lock (_verrou)
            {
                return _source is not null && !_estLibere;
            }
        }
    }

    /// <summary>
    /// Obtient l'instance unique de NpgsqlDataSource pour l'application.
    /// Lève ConfigurationConnexionException si la variable PRESSING_CONNECTION est manquante.
    /// </summary>
    public NpgsqlDataSource ObtenirSource()
    {
        lock (_verrou)
        {
            ObjectDisposedException.ThrowIf(_estLibere, this);

            if (_source is not null)
                return _source;

            var chaine = GestionnaireConfiguration.ObtenirChaineConnexion();
            if (string.IsNullOrWhiteSpace(chaine))
            {
                throw new ConfigurationConnexionException(
                    "La configuration de connexion à la base de données est absente.\n\n" +
                    "Veuillez définir la variable PRESSING_CONNECTION ou configurer la connexion via la fenêtre de configuration " +
                    "(enregistrée dans %APPDATA%\\PressingManager\\connexion.json).");
            }

            try
            {
                _source = NpgsqlDataSource.Create(chaine);
                return _source;
            }
            catch (Exception ex)
            {
                throw new ConfigurationConnexionException(
                    "Impossible de créer la source de connexion PostgreSQL : " + ex.Message, ex);
            }
        }
    }

    /// <summary>
    /// Permet de définir une source explicite (utile pour les tests ou contextes spécifiques).
    /// </summary>
    public void DefinirSource(NpgsqlDataSource source)
    {
        lock (_verrou)
        {
            ObjectDisposedException.ThrowIf(_estLibere, this);
            _source = source ?? throw new ArgumentNullException(nameof(source));
        }
    }

    /// <summary>
    /// Réinitialise la source actuelle (pour les tests).
    /// </summary>
    public void Reinitialiser()
    {
        lock (_verrou)
        {
            _source?.Dispose();
            _source = null;
            _estLibere = false;
        }
    }

    public void Dispose()
    {
        lock (_verrou)
        {
            if (_estLibere) return;
            _estLibere = true;
            _source?.Dispose();
            _source = null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        NpgsqlDataSource? sourceToDispose = null;
        lock (_verrou)
        {
            if (_estLibere) return;
            _estLibere = true;
            sourceToDispose = _source;
            _source = null;
        }

        if (sourceToDispose is not null)
        {
            await sourceToDispose.DisposeAsync();
        }
    }
}
