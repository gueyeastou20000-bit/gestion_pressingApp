using System;
using System.Threading.Tasks;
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
        Title = $"KING PRESSING - {SessionApp.NomComplet} - {SessionApp.AgenceLibelle}";
        _vm = new MainViewModel();
        DataContext = _vm;
        Closed += async (_, _) => await _vm.ArreterAsync();

        // L'interface reste cachée tant que le profil n'est pas vérifié.
        ((UIElement)Content).Visibility = Visibility.Hidden;
        Loaded += async (_, _) => await VerifierProfilAsync();
    }

    private async Task VerifierProfilAsync()
    {
        try
        {
            bool estProprietaire = await SessionApp.EstProprietaireAsync();

            if (estProprietaire == LoginViewModel.ProprietaireChoisi)
            {
                ((UIElement)Content).Visibility = Visibility.Visible;
                return;
            }

            MessageBox.Show(this,
                estProprietaire
                    ? "Ce compte est un compte propriétaire. Choisissez « Propriétaire »."
                    : "Ce compte est un compte employé. Choisissez « Employé ».",
                "KING PRESSING", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception e)
        {
            App.Journaliser(e);
            MessageBox.Show(this, "Impossible de vérifier votre profil. Réessayez.", "KING PRESSING");
        }

        await DeconnecterAsync();
    }

    private async void Logout_Click(object sender, RoutedEventArgs e) => await DeconnecterAsync();

    private async Task DeconnecterAsync()
    {
        await _vm.ArreterAsync();
        SessionApp.Fermer();
        var login = new LoginWindow();
        Application.Current.MainWindow = login;
        login.Show();
        Close();
    }
}