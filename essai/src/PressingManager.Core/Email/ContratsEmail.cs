namespace PressingManager.Core.Email;

/// <summary>Envoie un message avec la configuration SMTP d'une entreprise.</summary>
public interface IExpediteurEmail
{
    /// <exception cref="ReseauIndisponibleException">Connexion impossible (coupure Internet, serveur injoignable).</exception>
    Task EnvoyerAsync(ConfigurationSmtp configuration, MessageEmail message, CancellationToken ct = default);
}

public interface IGenerateurQr
{
    byte[] GenererPng(string contenu);
}

/// <summary>Chiffrement du mot de passe SMTP en base (CDC §4.14.2).</summary>
public interface ISecretProtector
{
    string Proteger(string clair);
    string Reveler(string protege);
}

/// <summary>
/// Un e-mail réservé pour traitement (FOR UPDATE SKIP LOCKED, CDC §7.11). Il faut appeler exactement UNE des
/// trois méthodes. Sans appel, la libération annule la réservation et l'e-mail reste en attente.
/// </summary>
public interface IReservationEmail : IAsyncDisposable
{
    EmailSortant Email { get; }
    Task MarquerEnvoyeAsync(CancellationToken ct = default);
    Task MarquerEchecAsync(string erreur, CancellationToken ct = default);
    Task ReporterAsync(TimeSpan delai, string raison, CancellationToken ct = default);
}

public interface IFileEmailRepository
{
    /// <summary>Réserve le prochain e-mail dû, ou renvoie null s'il n'y en a plus.</summary>
    Task<IReservationEmail?> ReserverProchainAsync(CancellationToken ct = default);
}

/// <summary>Réservation ciblée permettant d'envoyer immédiatement le message qui vient d'être créé.</summary>
public interface IFileEmailCiblable : IFileEmailRepository
{
    Task<IReservationEmail?> ReserverAsync(long id, CancellationToken ct = default);
}

public interface IConfigurationSmtpRepository
{
    Task<ConfigurationSmtp?> ObtenirAsync(long entrepriseId, CancellationToken ct = default);
    Task<int> CompterEnvoyesDerniereHeureAsync(long entrepriseId, CancellationToken ct = default);
}
