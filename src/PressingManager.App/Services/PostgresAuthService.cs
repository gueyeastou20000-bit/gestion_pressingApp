using Npgsql;
using PressingManager.Core.Auth;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Data;

namespace PressingManager.App.Services;

/// <summary>
/// Connexion réelle par la base (CDC §4.3) : remplace FakeAuthService.
///   1. auth_tenter_connexion : état du compte et empreinte du mot de passe ;
///   2. vérification PBKDF2 par HacheurMotDePasse (EF-21) ;
///   3. auth_enregistrer_succes / auth_enregistrer_echec : journal et verrouillage après 5 échecs (EF-22, EF-24).
/// Le message d'erreur est le même pour un identifiant inconnu et un mauvais mot de passe.
/// </summary>
public sealed class PostgresAuthService : IAuthService
{
    private const string MessageIncorrect = "Identifiant ou mot de passe incorrect.";

    /// <summary>Vrai après une connexion réussie avec un mot de passe provisoire à changer.</summary>
    public bool DoitChangerMotDePasse { get; private set; }

    public async Task<AuthResult> LoginAsync(string userName, string password, CancellationToken cancellationToken = default)
    {
        DoitChangerMotDePasse = false;
        var poste = Environment.MachineName;

        // Aucune entreprise dans le contexte : les fonctions auth_* travaillent avec les droits du propriétaire de la base.
        await using var connexion = await BaseDeDonnees.OuvrirAsync(SessionApp.Source, null, cancellationToken);

        long id;
        string login, nomComplet;
        string? empreinte;
        long? entrepriseId;
        bool estPlateforme, doitChanger, actif, verrouille;
        DateTimeOffset? verrouJusqua;
        int restantes;

        await using (var cmd = new NpgsqlCommand("SELECT * FROM auth_tenter_connexion(@l, @p, NULL)", connexion))
        {
            cmd.Parameters.AddWithValue("l", userName);
            cmd.Parameters.AddWithValue("p", poste);
            await using var lecteur = await cmd.ExecuteReaderAsync(cancellationToken);
            if (!await lecteur.ReadAsync(cancellationToken))
            {
                return AuthResult.Failure(AuthStatus.InvalidCredentials, MessageIncorrect);
            }
            id = lecteur.GetInt64(lecteur.GetOrdinal("utilisateur_id"));
            login = lecteur.GetString(lecteur.GetOrdinal("nom_utilisateur"));
            nomComplet = lecteur.IsDBNull(lecteur.GetOrdinal("nom_complet")) ? login : lecteur.GetString(lecteur.GetOrdinal("nom_complet"));
            empreinte = lecteur.IsDBNull(lecteur.GetOrdinal("mot_de_passe_hash")) ? null : lecteur.GetString(lecteur.GetOrdinal("mot_de_passe_hash"));
            entrepriseId = lecteur.IsDBNull(lecteur.GetOrdinal("entreprise_id")) ? null : lecteur.GetInt64(lecteur.GetOrdinal("entreprise_id"));
            estPlateforme = lecteur.GetBoolean(lecteur.GetOrdinal("est_admin_plateforme"));
            doitChanger = lecteur.GetBoolean(lecteur.GetOrdinal("doit_changer_mot_de_passe"));
            actif = lecteur.GetBoolean(lecteur.GetOrdinal("actif"));
            verrouille = lecteur.GetBoolean(lecteur.GetOrdinal("est_verrouille"));
            verrouJusqua = lecteur.IsDBNull(lecteur.GetOrdinal("verrouille_jusqua"))
                ? null : lecteur.GetFieldValue<DateTimeOffset>(lecteur.GetOrdinal("verrouille_jusqua"));
            restantes = lecteur.GetInt32(lecteur.GetOrdinal("tentatives_restantes"));
        }

        if (!actif)
            return AuthResult.Failure(AuthStatus.AccountDisabled, "Ce compte est désactivé. Adressez-vous à votre responsable.");

        if (verrouille)
            return AuthResult.Failure(AuthStatus.AccountLocked,
                $"Compte bloqué après {AuthPolicy.MaxFailedAttempts} erreurs. Réessayez après {verrouJusqua?.ToLocalTime():HH:mm}.",
                0, verrouJusqua);

        if (!HacheurMotDePasse.Verifier(password, empreinte))
        {
            await using var echec = new NpgsqlCommand("SELECT * FROM auth_enregistrer_echec(@id, @l, @p, NULL)", connexion);
            echec.Parameters.AddWithValue("id", id);
            echec.Parameters.AddWithValue("l", userName);
            echec.Parameters.AddWithValue("p", poste);
            await using var lecteur = await echec.ExecuteReaderAsync(cancellationToken);
            if (await lecteur.ReadAsync(cancellationToken))
            {
                restantes = lecteur.GetInt32(0);
                verrouJusqua = lecteur.IsDBNull(1) ? null : lecteur.GetFieldValue<DateTimeOffset>(1);
            }
            if (verrouJusqua is not null)
                return AuthResult.Failure(AuthStatus.AccountLocked,
                    $"Compte bloqué après {AuthPolicy.MaxFailedAttempts} erreurs. Réessayez après {verrouJusqua.Value.ToLocalTime():HH:mm}.",
                    0, verrouJusqua);
            return AuthResult.Failure(AuthStatus.InvalidCredentials,
                $"{MessageIncorrect} Il vous reste {restantes} tentative(s).", restantes);
        }

        await using (var succes = new NpgsqlCommand("SELECT auth_enregistrer_succes(@id, @l, @p, NULL)", connexion))
        {
            succes.Parameters.AddWithValue("id", id);
            succes.Parameters.AddWithValue("l", userName);
            succes.Parameters.AddWithValue("p", poste);
            await succes.ExecuteNonQueryAsync(cancellationToken);
        }

        DoitChangerMotDePasse = doitChanger;
        return AuthResult.Ok(new UserSession(id, login, nomComplet, entrepriseId, estPlateforme));
    }
}
