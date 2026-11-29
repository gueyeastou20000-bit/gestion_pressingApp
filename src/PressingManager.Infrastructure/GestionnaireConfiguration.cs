using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PressingManager.Infrastructure;

/// <summary>
/// Modèle de stockage local de configuration sécurisée par DPAPI (CurrentUser).
/// Stocké dans %APPDATA%\PressingManager\connexion.json
/// </summary>
public sealed class ConfigurationLocale
{
    public string? ChaineConnexionProtegee { get; set; }
    public string? CleSecretsProtegee { get; set; }
    public long? EntrepriseId { get; set; }
}

/// <summary>
/// Gestionnaire de configuration sécurisée pour Pressing Manager (Tâche 02 bis).
/// Ordre de priorité :
/// 1. Variables d'environnement (PRESSING_CONNECTION, PRESSING_CLE_SECRETS, PRESSING_ENTREPRISE).
/// 2. Fichier local %APPDATA%\PressingManager\connexion.json (mots de passe chiffrés par DPAPI CurrentUser).
/// </summary>
public static class GestionnaireConfiguration
{
    public const string VariableConnexion = "PRESSING_CONNECTION";
    public const string VariableCleSecrets = "PRESSING_CLE_SECRETS";
    public const string VariableEntreprise = "PRESSING_ENTREPRISE";

    public static string DossierConfigPersonnalise { get; set; } = string.Empty;

    private static string ObtenirDossierConfig()
    {
        if (!string.IsNullOrEmpty(DossierConfigPersonnalise))
            return DossierConfigPersonnalise;

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PressingManager");
    }

    public static string ObtenirCheminFichier() =>
        Path.Combine(ObtenirDossierConfig(), "connexion.json");

    /// <summary>
    /// Protège une chaîne de caractères via DPAPI (CurrentUser) en Base64.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static string Proteger(string texteClair)
    {
        if (string.IsNullOrEmpty(texteClair)) return string.Empty;
        if (!OperatingSystem.IsWindows())
        {
            // Repli pour plateformes non-Windows (tests)
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(texteClair));
        }

        var bytes = Encoding.UTF8.GetBytes(texteClair);
        var proteges = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(proteges);
    }

    /// <summary>
    /// Déchiffre une chaîne protégée par DPAPI. Renvoie null si corrompue ou illisible.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static string? Deproteger(string? base64Protege)
    {
        if (string.IsNullOrWhiteSpace(base64Protege)) return null;
        try
        {
            var bytes = Convert.FromBase64String(base64Protege);
            if (!OperatingSystem.IsWindows())
            {
                return Encoding.UTF8.GetString(bytes);
            }

            var clairs = ProtectedData.Unprotect(bytes, null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(clairs);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Enregistre la configuration dans %APPDATA%\PressingManager\connexion.json avec chiffrement DPAPI des données sensibles.
    /// </summary>
    public static void EnregistrerConfiguration(string chaineConnexion, string? cleSecrets = null, long? entrepriseId = null)
    {
        var dossier = ObtenirDossierConfig();
        if (!Directory.Exists(dossier))
        {
            Directory.CreateDirectory(dossier);
        }

        var config = new ConfigurationLocale
        {
            ChaineConnexionProtegee = Proteger(chaineConnexion),
            CleSecretsProtegee = string.IsNullOrEmpty(cleSecrets) ? null : Proteger(cleSecrets),
            EntrepriseId = entrepriseId
        };

        var json = JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(ObtenirCheminFichier(), json, Encoding.UTF8);
    }

    /// <summary>
    /// Lit la chaîne de connexion selon l'ordre :
    /// 1. Variable d'environnement PRESSING_CONNECTION
    /// 2. Fichier %APPDATA%\PressingManager\connexion.json (déchiffré via DPAPI)
    /// </summary>
    public static string? ObtenirChaineConnexion()
    {
        var env = Environment.GetEnvironmentVariable(VariableConnexion);
        if (!string.IsNullOrWhiteSpace(env))
        {
            return env.Trim();
        }

        var chemin = ObtenirCheminFichier();
        if (File.Exists(chemin))
        {
            try
            {
                var json = File.ReadAllText(chemin, Encoding.UTF8);
                var config = JsonSerializer.Deserialize<ConfigurationLocale>(json);
                if (config?.ChaineConnexionProtegee != null)
                {
                    return Deproteger(config.ChaineConnexionProtegee);
                }
            }
            catch
            {
                // Fichier corrompu ou illisible
            }
        }

        return null;
    }

    /// <summary>
    /// Lit la clé de secrets selon l'ordre :
    /// 1. Variable d'environnement PRESSING_CLE_SECRETS
    /// 2. Fichier %APPDATA%\PressingManager\connexion.json
    /// </summary>
    public static string? ObtenirCleSecrets()
    {
        var env = Environment.GetEnvironmentVariable(VariableCleSecrets);
        if (!string.IsNullOrWhiteSpace(env))
        {
            return env.Trim();
        }

        var chemin = ObtenirCheminFichier();
        if (File.Exists(chemin))
        {
            try
            {
                var json = File.ReadAllText(chemin, Encoding.UTF8);
                var config = JsonSerializer.Deserialize<ConfigurationLocale>(json);
                if (config?.CleSecretsProtegee != null)
                {
                    return Deproteger(config.CleSecretsProtegee);
                }
            }
            catch { }
        }

        return null;
    }

    /// <summary>
    /// Lit l'identifiant d'entreprise par défaut.
    /// </summary>
    public static long ObtenirEntrepriseId(long defaut = 1)
    {
        var env = Environment.GetEnvironmentVariable(VariableEntreprise);
        if (long.TryParse(env, out var id))
        {
            return id;
        }

        var chemin = ObtenirCheminFichier();
        if (File.Exists(chemin))
        {
            try
            {
                var json = File.ReadAllText(chemin, Encoding.UTF8);
                var config = JsonSerializer.Deserialize<ConfigurationLocale>(json);
                if (config?.EntrepriseId.HasValue == true)
                {
                    return config.EntrepriseId.Value;
                }
            }
            catch { }
        }

        return defaut;
    }
}
