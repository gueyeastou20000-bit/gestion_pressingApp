using System.Configuration;
using System.Data;
using System.Windows;
using PressingManager.App.Views;

namespace PressingManager.App;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(
                args.Exception.ToString(),
                "Erreur de l'application",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            args.Handled = true;
        };

        var login = new LoginWindow();
        MainWindow = login;
        login.Show();
    }
}

