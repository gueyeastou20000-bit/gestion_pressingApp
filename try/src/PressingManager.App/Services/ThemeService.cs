using System;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace PressingManager.App.Services;

/// <summary>Préférences propres à ce poste (enregistrées dans %AppData%\PressingManager\preferences.json).</summary>
public class PreferencesLocales
{
    public bool ThemeSombre { get; set; }
    public int InactiviteMinutes { get; set; }              // 0 = désactivée

    private static readonly string Chemin = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "PressingManager", "preferences.json");

    public static PreferencesLocales Actuelles { get; private set; } = new();

    public static void Charger()
    {
        try
        {
            if (File.Exists(Chemin))
                Actuelles = JsonSerializer.Deserialize<PreferencesLocales>(File.ReadAllText(Chemin)) ?? new();
        }
        catch { Actuelles = new(); }
    }

    public static void Enregistrer()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Chemin)!);
            File.WriteAllText(Chemin, JsonSerializer.Serialize(Actuelles));
        }
        catch { /* une préférence non sauvegardée ne doit jamais bloquer l'application */ }
    }
}

public static class ThemeService
{
    private static ResourceDictionary? _courant;

    /// <summary>À appeler UNE fois, au début de App.OnStartup, avant d'ouvrir une fenêtre.</summary>
    public static void Demarrer()
    {
        PreferencesLocales.Charger();
        Application.Current.Resources.MergedDictionaries.Clear();
        _courant = null;
        Appliquer(PreferencesLocales.Actuelles.ThemeSombre);
    }

    /// <summary>Change le thème immédiatement, sans redémarrage (les écrans utilisent DynamicResource).</summary>
    public static void Appliquer(bool sombre)
    {
        var dicos = Application.Current.Resources.MergedDictionaries;
        var ancien = _courant;

        // ThemeClair.xaml / ThemeSombre.xaml regroupent la palette puis Theme.xaml.
        _courant = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/Themes/{(sombre ? "ThemeSombre" : "ThemeClair")}.xaml")
        };
        dicos.Add(_courant);                       // le nouveau d'abord…
        if (ancien != null) dicos.Remove(ancien);  // …puis on retire l'ancien : aucune ressource ne disparaît
    }
}

/// <summary>Déconnexion automatique après inactivité (clavier / souris).</summary>
public static class InactiviteService
{
    private static DispatcherTimer? _minuteur;

    /// <summary>À appeler après la connexion. Ne fait rien si le délai est « Jamais ».</summary>
    public static void Demarrer(Action surExpiration)
    {
        Arreter();
        var minutes = PreferencesLocales.Actuelles.InactiviteMinutes;
        if (minutes <= 0) return;

        _minuteur = new DispatcherTimer { Interval = TimeSpan.FromMinutes(minutes) };
        _minuteur.Tick += (_, _) => { Arreter(); surExpiration(); };
        InputManager.Current.PreProcessInput += Activite;
        _minuteur.Start();
    }

    /// <summary>À appeler à la déconnexion.</summary>
    public static void Arreter()
    {
        InputManager.Current.PreProcessInput -= Activite;
        _minuteur?.Stop();
        _minuteur = null;
    }

    private static void Activite(object sender, PreProcessInputEventArgs e)
    {
        if (e.StagingItem.Input is MouseEventArgs or KeyboardEventArgs)
        {
            _minuteur?.Stop();
            _minuteur?.Start();
        }
    }
}