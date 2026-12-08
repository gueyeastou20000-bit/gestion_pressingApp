using System.IO;
using System.Text.Json;

namespace PressingManager.App.Services;

/// <summary>Préférences visuelles locales, isolées par identifiant utilisateur Windows applicatif.</summary>
public static class PreferenceInterface
{
    private static string Chemin(long utilisateurId) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PressingManager", "interface", $"{utilisateurId}.json");

    public static bool MenuReplie(long utilisateurId)
    {
        try
        {
            var chemin = Chemin(utilisateurId);
            return File.Exists(chemin) && JsonSerializer.Deserialize<Preferences>(File.ReadAllText(chemin))?.MenuReplie == true;
        }
        catch { return false; }
    }

    public static void EnregistrerMenu(long utilisateurId, bool replie)
    {
        try
        {
            var chemin = Chemin(utilisateurId);
            Directory.CreateDirectory(Path.GetDirectoryName(chemin)!);
            File.WriteAllText(chemin, JsonSerializer.Serialize(new Preferences(replie)));
        }
        catch { /* Une préférence visuelle ne doit pas empêcher l'ouverture de l'application. */ }
    }

    private sealed record Preferences(bool MenuReplie);
}
