using System.IO;
using System.Windows;
using System.Windows.Threading;
using Npgsql;
using PressingManager.App.Services;
using PressingManager.App.Views;
using PressingManager.Core.Securite;

namespace PressingManager.App;

public partial class App : Application
{
    /// <summary>Journal des erreurs : %LOCALAPPDATA%\PressingManager\erreurs.log</summary>
    public static string FichierJournal { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PressingManager", "erreurs.log");

    public App()
    {
        // Dernier filet de sécurité : aucune erreur ne ferme (ou ne bloque) l'application sans message.
        DispatcherUnhandledException += OnErreurNonGeree;
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Journaliser(e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { Journaliser(e.Exception); e.SetObserved(); };
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        ThemeService.Demarrer();   // <-- LIGNE AJOUTÉE : charge le thème avant toute fenêtre

        var parametres = ConfigurationConnexion.Charger();
        if (parametres is null)
        {
            var configuration = new ConfigurationConnexionWindow();
            if (configuration.ShowDialog() != true)
            {
                Shutdown(0);
                return;
            }
        }
        else
        {
            ConfigurationConnexion.Activer(parametres);
        }

        var login = new LoginWindow();
        MainWindow = login;
        login.Show();
    }

    private void OnErreurNonGeree(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Journaliser(e.Exception);
        var racine = e.Exception;
        while (racine.InnerException is not null && racine is System.Windows.Markup.XamlParseException or System.Reflection.TargetInvocationException)
            racine = racine.InnerException;

        var message = racine switch
        {
            OperationRefuseeException refus => refus.Message,
            NpgsqlException => "La base de données est injoignable. Vérifiez que PostgreSQL est démarré, puis réessayez.\n\n" + racine.Message,
            _ => "Une erreur inattendue est survenue :\n\n" + racine.Message
        };
        MessageBox.Show(message + $"\n\nDétail enregistré dans :\n{FichierJournal}", "KING PRESSING",
            MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;

        // Erreur au démarrage : aucune fenêtre visible, on quitte au lieu de rester bloqué en arrière-plan.
        if (!Windows.OfType<Window>().Any(w => w.IsVisible)) Shutdown(1);
    }

    public static void Journaliser(Exception? e)
    {
        if (e is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FichierJournal)!);
            File.AppendAllText(FichierJournal, $"===== {DateTime.Now:yyyy-MM-dd HH:mm:ss} =====\n{e}\n\n");
        }
        catch
        {
            // Le journal ne doit jamais provoquer lui-même une erreur.
        }
    }
}