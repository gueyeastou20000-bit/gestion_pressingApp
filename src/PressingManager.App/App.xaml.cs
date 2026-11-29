using System;
using System.Windows;
using PressingManager.Infrastructure;

namespace PressingManager.App;

/// <summary>
/// Point d'entrée de l'application WPF.
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        bool initialise = false;
        while (!initialise)
        {
            try
            {
                Composition.Initialiser();
                initialise = true;
            }
            catch (ConfigurationConnexionException)
            {
                // La configuration est absente ou invalide : on ouvre la fenêtre de saisie de configuration
                var configWin = new Views.ConfigurationConnexionWindow();
                if (configWin.ShowDialog() != true)
                {
                    Shutdown(0);
                    return;
                }
            }
            catch (Exception ex)
            {
                var rep = MessageBox.Show(
                    "Impossible de joindre la base de données :\n\n" + ex.Message + "\n\nSouhaitez-vous modifier les paramètres de connexion ?",
                    "Pressing Manager - Connexion impossible",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Error);

                if (rep == MessageBoxResult.Yes)
                {
                    var configWin = new Views.ConfigurationConnexionWindow();
                    if (configWin.ShowDialog() != true)
                    {
                        Shutdown(0);
                        return;
                    }
                }
                else
                {
                    Shutdown(1);
                    return;
                }
            }
        }

        var login = Composition.CreerLoginWindow();
        MainWindow = login;
        login.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Composition.Arreter();
        base.OnExit(e);
    }
}
