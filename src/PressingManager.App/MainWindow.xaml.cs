using System.Windows;
using Npgsql;
using PressingManager.Core.Reporting;
using PressingManager.Infrastructure.Reporting;
using PressingManager.App.ViewModels;
using PressingManager.App.Views;
using PressingManager.Core.Auth;

namespace PressingManager.App;

public partial class MainWindow : Window
{

public MainWindow(UserSession session)
    {
        InitializeComponent();
        Title = $"Pressing Manager - {session.FullName}";
        DataContext = new MainViewModel(session);
    }

    private void Logout_Click(object sender, RoutedEventArgs e)
    {
        var login = new LoginWindow();
        Application.Current.MainWindow = login;
        login.Show();
        Close();
    }
}
