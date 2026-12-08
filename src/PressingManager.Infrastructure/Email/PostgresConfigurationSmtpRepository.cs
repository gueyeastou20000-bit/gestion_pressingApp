using System.Security.Cryptography;
using Npgsql;
using PressingManager.Core.Email;

namespace PressingManager.Infrastructure.Email;

/// <summary>Configuration SMTP propre à chaque entreprise (RG-76). Le mot de passe est chiffré en base.</summary>
public sealed class PostgresConfigurationSmtpRepository : IConfigurationSmtpRepository
{
    private readonly NpgsqlDataSource _source;
    private readonly ISecretProtector _protecteur;
    private readonly Func<PressingManager.Core.Securite.ContexteSession?>? _contexte;

    public PostgresConfigurationSmtpRepository(NpgsqlDataSource source, ISecretProtector protecteur,
        Func<PressingManager.Core.Securite.ContexteSession?>? contexte = null)
    {
        _source = source;
        _protecteur = protecteur;
        _contexte = contexte;
    }

    public async Task<ConfigurationSmtp?> ObtenirAsync(long entrepriseId, CancellationToken ct = default)
    {
        const string sql = @"
            SELECT hote, port, securite, identifiant, mot_de_passe_chiffre,
                   adresse_expediteur, nom_expediteur, adresse_reponse, limite_par_heure,
                   logo_email_mime, logo_email_contenu
            FROM configuration_smtp
            WHERE entreprise_id = @e AND actif";

        await using var conn = await OuvrirAsync(ct);
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("e", entrepriseId);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        if (!await rd.ReadAsync(ct)) return null;

        string motDePasse;
        try { motDePasse = _protecteur.Reveler(rd.GetString(4)); }
        catch (Exception ex) when (ex is CryptographicException or InvalidOperationException) { motDePasse = ""; }
        return new ConfigurationSmtp(
            Hote: rd.GetString(0),
            Port: rd.GetInt32(1),
            Securite: rd.GetString(2) == "SSLTLS" ? SecuriteSmtp.SslTls : SecuriteSmtp.StartTls,
            Identifiant: rd.GetString(3),
            MotDePasse: motDePasse,
            AdresseExpediteur: rd.GetString(5),
            NomExpediteur: rd.GetString(6),
            AdresseReponse: rd.IsDBNull(7) ? null : rd.GetString(7),
            LimiteParHeure: rd.GetInt32(8),
            LogoMime: rd.IsDBNull(9) ? null : rd.GetString(9),
            Logo: rd.IsDBNull(10) ? null : (byte[])rd[10]);
    }

    public async Task EnregistrerAsync(long entrepriseId, ConfigurationSmtp c, CancellationToken ct = default)
    {
        const string sql = @"
            INSERT INTO configuration_smtp (entreprise_id, hote, port, securite, identifiant, mot_de_passe_chiffre,
                                            adresse_expediteur, nom_expediteur, adresse_reponse, limite_par_heure,
                                            logo_email_mime, logo_email_contenu, actif, modifie_le)
            VALUES (@e, @hote, @port, @securite, @id, @mdp, @exp, @nom, @rep, @limite, @logoMime, @logo, true, now())
            ON CONFLICT (entreprise_id) DO UPDATE SET
                hote = EXCLUDED.hote, port = EXCLUDED.port, securite = EXCLUDED.securite,
                identifiant = EXCLUDED.identifiant, mot_de_passe_chiffre = EXCLUDED.mot_de_passe_chiffre,
                adresse_expediteur = EXCLUDED.adresse_expediteur, nom_expediteur = EXCLUDED.nom_expediteur,
                adresse_reponse = EXCLUDED.adresse_reponse, limite_par_heure = EXCLUDED.limite_par_heure,
                logo_email_mime = EXCLUDED.logo_email_mime, logo_email_contenu = EXCLUDED.logo_email_contenu,
                actif = true, modifie_le = now()";

        await using var conn = await OuvrirAsync(ct);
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
        cmd.Parameters.AddWithValue("logoMime", (object?)c.LogoMime ?? DBNull.Value);
        cmd.Parameters.AddWithValue("logo", (object?)c.Logo ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<int> CompterEnvoyesDerniereHeureAsync(long entrepriseId, CancellationToken ct = default)
    {
        const string sql = @"
            SELECT count(*) FROM email_sortant
            WHERE entreprise_id = @e AND statut = 'ENVOYE' AND envoye_le > now() - interval '1 hour'";

        await using var conn = await OuvrirAsync(ct);
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("e", entrepriseId);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
    }

    private async Task<NpgsqlConnection> OuvrirAsync(CancellationToken ct) => _contexte is null
        ? await _source.OpenConnectionAsync(ct)
        : await PressingManager.Infrastructure.Data.BaseDeDonnees.OuvrirAsync(_source, _contexte(), ct);
}
