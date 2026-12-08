using Npgsql;
using PressingManager.Core.Email;

namespace PressingManager.Infrastructure.Email;

/// <summary>Configuration SMTP propre à chaque entreprise (RG-76). Le mot de passe est chiffré en base.</summary>
public sealed class PostgresConfigurationSmtpRepository : IConfigurationSmtpRepository
{
    private readonly NpgsqlDataSource _source;
    private readonly ISecretProtector _protecteur;

    public PostgresConfigurationSmtpRepository(NpgsqlDataSource source, ISecretProtector protecteur)
    {
        _source = source;
        _protecteur = protecteur;
    }

    public async Task<ConfigurationSmtp?> ObtenirAsync(long entrepriseId, CancellationToken ct = default)
    {
        const string sql = @"
            SELECT hote, port, securite, identifiant, mot_de_passe_chiffre,
                   adresse_expediteur, nom_expediteur, adresse_reponse, limite_par_heure
            FROM configuration_smtp
            WHERE entreprise_id = @e AND actif";

        await using var conn = await _source.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("e", entrepriseId);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        if (!await rd.ReadAsync(ct)) return null;

        return new ConfigurationSmtp(
            Hote: rd.GetString(0),
            Port: rd.GetInt32(1),
            Securite: rd.GetString(2) == "SSLTLS" ? SecuriteSmtp.SslTls : SecuriteSmtp.StartTls,
            Identifiant: rd.GetString(3),
            MotDePasse: _protecteur.Reveler(rd.GetString(4)),
            AdresseExpediteur: rd.GetString(5),
            NomExpediteur: rd.GetString(6),
            AdresseReponse: rd.IsDBNull(7) ? null : rd.GetString(7),
            LimiteParHeure: rd.GetInt32(8));
    }

    public async Task EnregistrerAsync(long entrepriseId, ConfigurationSmtp c, CancellationToken ct = default)
    {
        const string sql = @"
            INSERT INTO configuration_smtp (entreprise_id, hote, port, securite, identifiant, mot_de_passe_chiffre,
                                            adresse_expediteur, nom_expediteur, adresse_reponse, limite_par_heure, actif, modifie_le)
            VALUES (@e, @hote, @port, @securite, @id, @mdp, @exp, @nom, @rep, @limite, true, now())
            ON CONFLICT (entreprise_id) DO UPDATE SET
                hote = EXCLUDED.hote, port = EXCLUDED.port, securite = EXCLUDED.securite,
                identifiant = EXCLUDED.identifiant, mot_de_passe_chiffre = EXCLUDED.mot_de_passe_chiffre,
                adresse_expediteur = EXCLUDED.adresse_expediteur, nom_expediteur = EXCLUDED.nom_expediteur,
                adresse_reponse = EXCLUDED.adresse_reponse, limite_par_heure = EXCLUDED.limite_par_heure,
                actif = true, modifie_le = now()";

        await using var conn = await _source.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("e", entrepriseId);
        cmd.Parameters.AddWithValue("hote", c.Hote);
        cmd.Parameters.AddWithValue("port", c.Port);
        cmd.Parameters.AddWithValue("securite", c.Securite == SecuriteSmtp.SslTls ? "SSLTLS" : "STARTTLS");
        cmd.Parameters.AddWithValue("id", c.Identifiant);
        cmd.Parameters.AddWithValue("mdp", _protecteur.Proteger(c.MotDePasse));
        cmd.Parameters.AddWithValue("exp", c.AdresseExpediteur);
        cmd.Parameters.AddWithValue("nom", c.NomExpediteur);
        cmd.Parameters.AddWithValue("rep", (object?)c.AdresseReponse ?? DBNull.Value);
        cmd.Parameters.AddWithValue("limite", c.LimiteParHeure);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<int> CompterEnvoyesDerniereHeureAsync(long entrepriseId, CancellationToken ct = default)
    {
        const string sql = @"
            SELECT count(*) FROM email_sortant
            WHERE entreprise_id = @e AND statut = 'ENVOYE' AND envoye_le > now() - interval '1 hour'";

        await using var conn = await _source.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("e", entrepriseId);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
    }
}
