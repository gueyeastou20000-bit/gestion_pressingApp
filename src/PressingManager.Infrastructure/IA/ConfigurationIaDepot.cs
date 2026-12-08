using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;
using PressingManager.Core.Email;
using PressingManager.Core.IA;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Data;

namespace PressingManager.Infrastructure.IA;

/// <summary>
/// Persiste la configuration IA (clé Gemini chiffrée AES-GCM en base + repli local DPAPI/JSON)
/// ainsi que les fils de conversation en JSON compressé GZip (disque + PostgreSQL).
/// </summary>
public sealed class ConfigurationIaDepot : DepotBase
{
    private readonly ISecretProtector _protecteur;

    private static readonly string DossierLocal = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PressingManager", "IA");

    public ConfigurationIaDepot(
        NpgsqlDataSource source,
        ISecretProtector protecteur,
        Func<ContexteSession?> contexte) : base(source, contexte)
    {
        _protecteur = protecteur;
    }

    public async Task<ConfigurationIa> LireConfigurationAsync(CancellationToken ct = default)
    {
        if (Session?.EntrepriseId is { } entId)
        {
            try
            {
                var liste = await ListeAsync(
                    """
                    SELECT mode_fournisseur, ollama_url, modele_local, modele_gemini,
                           cle_gemini_chiffree, thinking_actif, limite_contexte, temperature
                      FROM ia_configuration
                     WHERE entreprise_id = @e::bigint
                    """,
                    r =>
                    {
                        string? cle = null;
                        var chiffre = Texte(r, "cle_gemini_chiffree");
                        if (!string.IsNullOrWhiteSpace(chiffre))
                        {
                            try { cle = _protecteur.Reveler(chiffre); }
                            catch (Exception ex) when (ex is CryptographicException or InvalidOperationException) { cle = null; }
                        }

                        var mode = (Texte(r, "mode_fournisseur") ?? "AUTO") switch
                        {
                            "LOCAL" => ModeFournisseurIa.Local,
                            "GEMINI" => ModeFournisseurIa.Gemini,
                            _ => ModeFournisseurIa.Auto
                        };

                        return new ConfigurationIa(
                            mode,
                            Texte(r, "ollama_url") ?? "http://localhost:11434",
                            Texte(r, "modele_local") ?? "qwen3.5:2b-q4_K_M",
                            Texte(r, "modele_gemini") ?? ConfigurationIa.ModeleGeminiDefaut,
                            cle ?? Environment.GetEnvironmentVariable("GEMINI_API_KEY"),
                            Booleen(r, "thinking_actif"),
                            Math.Clamp(r.GetInt32(r.GetOrdinal("limite_contexte")), 25000, 40000),
                            Convert.ToDouble(r.GetValue(r.GetOrdinal("temperature"))));
                    },
                    ct, ("e", entId));

                if (liste.Count > 0) return liste[0];
            }
            catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.UndefinedFunction)
            {
                // Repli local si la migration 021 n'est pas encore appliquée.
            }
        }

        return ChargerConfigLocale();
    }

    public async Task EnregistrerConfigurationAsync(ConfigurationIa config, CancellationToken ct = default)
    {
        var normalise = config with { LimiteContexte = config.ContexteBorne };
        SauvegarderConfigLocale(normalise);

        if (Session?.EntrepriseId is null) return;

        var mode = normalise.Mode switch
        {
            ModeFournisseurIa.Local => "LOCAL",
            ModeFournisseurIa.Gemini => "GEMINI",
            _ => "AUTO"
        };
        var cleChiffree = string.IsNullOrWhiteSpace(normalise.CleApiGemini)
            ? null
            : _protecteur.Proteger(normalise.CleApiGemini.Trim());

        try
        {
            await ExecuterAsync(
                "SELECT ia_config_enregistrer(@m::text, @u::text, @ml::text, @mg::text, @cle::text, @th::boolean, @ctx::integer, @t::numeric)",
                ct,
                ("m", mode),
                ("u", normalise.OllamaUrl.Trim()),
                ("ml", normalise.ModeleLocal.Trim()),
                ("mg", normalise.ModeleGemini.Trim()),
                ("cle", cleChiffree),
                ("th", normalise.ThinkingActif),
                ("ctx", normalise.ContexteBorne),
                ("t", Math.Round(normalise.Temperature, 2)));
        }
        catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.UndefinedFunction)
        {
            // Déjà persisté localement.
        }
    }

    public async Task<FilConversationCompacte> ChargerConversationAsync(string cleFil = "principal", CancellationToken ct = default)
    {
        var chemin = CheminFichierConversation(cleFil);
        if (Session?.EntrepriseId is { } entId && Session?.UtilisateurId is { } userId)
        {
            try
            {
                var archives = await ListeAsync(
                    """
                    SELECT contenu_compresse
                      FROM ia_conversation_archive
                     WHERE entreprise_id = @e::bigint AND utilisateur_id = @u::bigint AND cle_fil = @f::text
                    """,
                    r => (byte[])r[0],
                    ct, ("e", entId), ("u", userId), ("f", cleFil));
                if (archives.Count > 0 && archives[0].Length > 0)
                {
                    var filDb = StockageConversationCompressee.Decompresser(archives[0]);
                    StockageConversationCompressee.SauvegarderFichier(chemin, filDb);
                    return filDb;
                }
            }
            catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.UndefinedTable)
            {
                // Repli fichier local compressé.
            }
        }

        return StockageConversationCompressee.ChargerFichier(chemin);
    }

    public async Task SauvegarderConversationAsync(FilConversationCompacte fil, string cleFil = "principal", CancellationToken ct = default)
    {
        var chemin = CheminFichierConversation(cleFil);
        var compresses = StockageConversationCompressee.Compresser(fil);
        Directory.CreateDirectory(Path.GetDirectoryName(chemin)!);
        await File.WriteAllBytesAsync(chemin, compresses, ct);

        if (Session?.EntrepriseId is null || Session?.UtilisateurId is null) return;

        var totalTokens = fil.Messages.Sum(m => m.Tokens) +
                          StockageConversationCompressee.EstimerTokens(fil.Resume?.Synthese);
        try
        {
            await ExecuterAsync(
                "SELECT ia_conversation_sauvegarder(@f::text, @r::text, @c::bytea, @n::integer, @t::integer)",
                ct,
                ("f", cleFil),
                ("r", fil.Resume?.Synthese),
                ("c", compresses),
                ("n", fil.Messages.Count),
                ("t", totalTokens));
        }
        catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.UndefinedFunction)
        {
            // Déjà sauvegardé en .json.gz localement.
        }
    }

    private string CheminFichierConversation(string cleFil)
    {
        var ent = Session?.EntrepriseId ?? 0;
        var usr = Session?.UtilisateurId ?? 0;
        var nom = $"conv_{ent}_{usr}_{cleFil}.json.gz";
        return Path.Combine(DossierLocal, "Conversations", nom);
    }

    private ConfigurationIa ChargerConfigLocale()
    {
        var fichier = Path.Combine(DossierLocal, $"config_{Session?.EntrepriseId ?? 0}.json");
        try
        {
            if (File.Exists(fichier))
            {
                var dto = JsonSerializer.Deserialize<ConfigLocaleDto>(File.ReadAllText(fichier));
                if (dto is not null)
                {
                    string? cle = null;
                    if (!string.IsNullOrWhiteSpace(dto.CleGeminiProtegee))
                    {
                        try { cle = _protecteur.Reveler(dto.CleGeminiProtegee); }
                        catch { cle = null; }
                    }
                    return new ConfigurationIa(
                        dto.Mode,
                        dto.OllamaUrl ?? "http://localhost:11434",
                        dto.ModeleLocal ?? "qwen3.5:2b-q4_K_M",
                        dto.ModeleGemini ?? ConfigurationIa.ModeleGeminiDefaut,
                        cle ?? Environment.GetEnvironmentVariable("GEMINI_API_KEY"),
                        dto.ThinkingActif,
                        Math.Clamp(dto.LimiteContexte, 25000, 40000),
                        dto.Temperature);
                }
            }
        }
        catch { }

        return new ConfigurationIa(
            CleApiGemini: Environment.GetEnvironmentVariable("GEMINI_API_KEY"),
            ThinkingActif: false,
            LimiteContexte: 25000);
    }

    private void SauvegarderConfigLocale(ConfigurationIa config)
    {
        try
        {
            Directory.CreateDirectory(DossierLocal);
            var fichier = Path.Combine(DossierLocal, $"config_{Session?.EntrepriseId ?? 0}.json");
            var dto = new ConfigLocaleDto(
                config.Mode,
                config.OllamaUrl,
                config.ModeleLocal,
                config.ModeleGemini,
                string.IsNullOrWhiteSpace(config.CleApiGemini) ? null : _protecteur.Proteger(config.CleApiGemini),
                config.ThinkingActif,
                config.ContexteBorne,
                config.Temperature);
            File.WriteAllText(fichier, JsonSerializer.Serialize(dto));
        }
        catch { }
    }

    private sealed record ConfigLocaleDto(
        ModeFournisseurIa Mode,
        string? OllamaUrl,
        string? ModeleLocal,
        string? ModeleGemini,
        string? CleGeminiProtegee,
        bool ThinkingActif,
        int LimiteContexte,
        double Temperature);
}
