using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using PressingManager.App.ViewModels;
using PressingManager.App.Views;
using PressingManager.Core.Auth;

namespace PressingManager.App;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _inactiviteTimer;
    private readonly UserSession _session;
    private readonly ISessionService _sessionService;

    public MainWindow(ISessionService sessionService)
    {
        InitializeComponent();
        _sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));
        _session = sessionService.SessionCourante ?? throw new InvalidOperationException("Aucune session active.");

        Title = $"Pressing Manager - {_session.FullName}";
        DataContext = new MainViewModel(_session, _sessionService);

        _inactiviteTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(15) };
        _inactiviteTimer.Tick += OnInactiviteExpiree;
        InputManager.Current.PreProcessInput += OnInteractionUtilisateur;
        _inactiviteTimer.Start();
    }

    private void OnInteractionUtilisateur(object? sender, PreProcessInputEventArgs e)
    {
        if (e.StagingItem.Input is MouseEventArgs or KeyboardEventArgs)
        {
            _inactiviteTimer.Stop();
            _inactiviteTimer.Start();
        }
    }

    private void OnInactiviteExpiree(object? sender, EventArgs e)
    {
        _inactiviteTimer.Stop();
        InputManager.Current.PreProcessInput -= OnInteractionUtilisateur;

        MessageBox.Show(
            "Votre session a expiré après 15 minutes d'inactivité. Veuillez vous reconnecter.",
            "Session expirée", MessageBoxButton.OK, MessageBoxImage.Information);

        var login = Composition.CreerLoginWindow();
        Application.Current.MainWindow = login;
        login.Show();
        Close();
    }

    private void Logout_Click(object sender, RoutedEventArgs e)
    {
        _inactiviteTimer.Stop();
        InputManager.Current.PreProcessInput -= OnInteractionUtilisateur;

        var login = Composition.CreerLoginWindow();
        Application.Current.MainWindow = login;
        login.Show();
        Close();
    }

    // async void autorisé : gestionnaire d'évènement.
    private async void ChangerAgence_Click(object sender, RoutedEventArgs e)
    {
        if (_sessionService.Agences.Count <= 1) return;

        var choix = new ChoixAgenceWindow(_sessionService) { Owner = this };
        if (choix.ShowDialog() != true || choix.Choix is null) return;

        try
        {
            await _sessionService.ChangerAgenceAsync(choix.Choix.Id, choix.Choix.Nom);
            DataContext = new MainViewModel(_session, _sessionService);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Impossible de changer d'agence : {ex.Message}",
                "Changement d'agence", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}