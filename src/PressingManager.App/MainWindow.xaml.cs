using System.Windows;
using PressingManager.App.Services;
using PressingManager.App.ViewModels;
using PressingManager.App.Views;

namespace PressingManager.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;

    public MainWindow()
    {
        InitializeComponent();
        Title = $"Pressing Manager - {SessionApp.NomComplet} - {SessionApp.AgenceLibelle}";
        _vm = new MainViewModel();
        DataContext = _vm;
        Closed += async (_, _) => await _vm.ArreterAsync();
    }

    private async void Logout_Click(object sender, RoutedEventArgs e)
    {
        await _vm.ArreterAsync();
        SessionApp.Fermer();
        var login = new LoginWindow();
        Application.Current.MainWindow = login;
        login.Show();
        Close();
    }
}
