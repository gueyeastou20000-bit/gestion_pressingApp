using System;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using PressingManager.Core.Auth;

namespace PressingManager.Infrastructure.Auth;

/// <summary>
/// Implémentation PostgreSQL du dépôt d'authentification basée sur les fonctions SQL du script 13 (CDC §4.1).
/// Appelle : auth_tenter_connexion, auth_enregistrer_succes, auth_enregistrer_echec, auth_changer_mot_de_passe, auth_reinitialiser_mot_de_passe.
/// </summary>
public sealed class PostgresDepotUtilisateurs : IDepotUtilisateurs
{
    private readonly NpgsqlDataSource _source;

    public PostgresDepotUtilisateurs(NpgsqlDataSource source)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
    }

    public async Task<TentativeConnexionUtilisateur?> TenterConnexionAsync(
        string login,
        string nomPoste,
        string adresseIp,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _source.OpenConnectionAsync(cancellationToken);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT * FROM auth_tenter_connexion(@login, @poste, @ip)";
        cmd.Parameters.AddWithValue("login", login);
        cmd.Parameters.AddWithValue("poste", nomPoste);
        cmd.Parameters.AddWithValue("ip", adresseIp);

        await using var reader = await cmd.ExecuteReaderAsync(CommandBehavior.SingleRow, cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var utilisateurId = reader.GetInt64(reader.GetOrdinal("utilisateur_id"));
        var nomUtilisateur = reader.GetString(reader.GetOrdinal("nom_utilisateur"));
        var nomComplet = reader.GetString(reader.GetOrdinal("nom_complet"));
        
        var motDePasseHashOrd = reader.GetOrdinal("mot_de_passe_hash");
        string? motDePasseHash = reader.IsDBNull(motDePasseHashOrd) ? null : reader.GetString(motDePasseHashOrd);

        var entrepriseIdOrd = reader.GetOrdinal("entreprise_id");
        long? entrepriseId = reader.IsDBNull(entrepriseIdOrd) ? null : reader.GetInt64(entrepriseIdOrd);

        var estAdminPlateforme = reader.GetBoolean(reader.GetOrdinal("est_admin_plateforme"));
        var doitChangerMotDePasse = reader.GetBoolean(reader.GetOrdinal("doit_changer_mot_de_passe"));
        var actif = reader.GetBoolean(reader.GetOrdinal("actif"));
        var estVerrouille = reader.GetBoolean(reader.GetOrdinal("est_verrouille"));

        var verrouilleJusquaOrd = reader.GetOrdinal("verrouille_jusqua");
        DateTimeOffset? verrouilleJusqua = reader.IsDBNull(verrouilleJusquaOrd)
            ? null
            : reader.GetFieldValue<DateTimeOffset>(verrouilleJusquaOrd);

        var tentativesRestantes = reader.GetInt32(reader.GetOrdinal("tentatives_restantes"));

        return new TentativeConnexionUtilisateur(
            utilisateurId,
            nomUtilisateur,
            nomComplet,
            motDePasseHash,
            entrepriseId,
            estAdminPlateforme,
            doitChangerMotDePasse,
            actif,
            estVerrouille,
            verrouilleJusqua,
            tentativesRestantes);
    }

    public async Task EnregistrerSuccesAsync(
        long utilisateurId,
        string login,
        string nomPoste,
        string adresseIp,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _source.OpenConnectionAsync(cancellationToken);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT auth_enregistrer_succes(@utilisateur_id, @login, @poste, @ip)";
        cmd.Parameters.AddWithValue("utilisateur_id", utilisateurId);
        cmd.Parameters.AddWithValue("login", login);
        cmd.Parameters.AddWithValue("poste", nomPoste);
        cmd.Parameters.AddWithValue("ip", adresseIp);

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<(int TentativesRestantes, DateTimeOffset? VerrouilleJusqua)> EnregistrerEchecAsync(
        long utilisateurId,
        string login,
        string nomPoste,
        string adresseIp,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _source.OpenConnectionAsync(cancellationToken);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT tentatives_restantes, verrouille_jusqua FROM auth_enregistrer_echec(@utilisateur_id, @login, @poste, @ip)";
        cmd.Parameters.AddWithValue("utilisateur_id", utilisateurId);
        cmd.Parameters.AddWithValue("login", login);
        cmd.Parameters.AddWithValue("poste", nomPoste);
        cmd.Parameters.AddWithValue("ip", adresseIp);

        await using var reader = await cmd.ExecuteReaderAsync(CommandBehavior.SingleRow, cancellationToken);
        if (await reader.ReadAsync(cancellationToken))
        {
            var restantes = reader.GetInt32(0);
            DateTimeOffset? verrouille = reader.IsDBNull(1) ? null : reader.GetFieldValue<DateTimeOffset>(1);
            return (restantes, verrouille);
        }

        return (0, null);
    }

    public async Task ChangerMotDePasseAsync(
        long utilisateurId,
        string nouveauHash,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _source.OpenConnectionAsync(cancellationToken);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT auth_changer_mot_de_passe(@utilisateur_id, @nouveau_hash)";
        cmd.Parameters.AddWithValue("utilisateur_id", utilisateurId);
        cmd.Parameters.AddWithValue("nouveau_hash", nouveauHash);

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task ReinitialiserMotDePasseAsync(
        long utilisateurId,
        string hashProvisoire,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _source.OpenConnectionAsync(cancellationToken);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT auth_reinitialiser_mot_de_passe(@utilisateur_id, @hash_provisoire)";
        cmd.Parameters.AddWithValue("utilisateur_id", utilisateurId);
        cmd.Parameters.AddWithValue("hash_provisoire", hashProvisoire);

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }
}
