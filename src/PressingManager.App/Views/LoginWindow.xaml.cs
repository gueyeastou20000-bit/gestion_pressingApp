using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using PressingManager.App.Services;
using PressingManager.App.ViewModels;
using PressingManager.App.Views;
using PressingManager.Core.Auth;

namespace PressingManager.App.Views;

public partial class LoginWindow : Window
{
    private readonly IAuthService _auth;
    private readonly LoginViewModel _vm;

    public LoginWindow() : this(new FakeAuthService()) { }

    public LoginWindow(IAuthService authService)
    {
        InitializeComponent();
        _auth = authService ?? throw new ArgumentNullException(nameof(authService));
        _vm = new LoginViewModel(_auth);
        DataContext = _vm;
        _vm.LoginSucceeded += OnLoginSucceeded;
        _vm.LoginFailed += OnLoginFailed;
        Loaded += (_, _) => UserBox.Focus();
    }

    // async void autorisé : gestionnaire d'évènement (prompt maître §3).
    private async void OnLoginSucceeded(UserSession session)
    {
        try
        {
            if (session.MustChangePassword)
            {
                var dialogue = new ChangementMotDePasseWindow(_auth, session) { Owner = this };
                if (dialogue.ShowDialog() != true) { PwdBox.Clear(); return; }
            }

            ISessionService sessionService;
            try
            {
                sessionService = await Composition.CreerSessionServiceAsync(session);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Impossible de charger vos droits d'accès : {ex.Message}",
                    "Connexion", MessageBoxButton.OK, MessageBoxImage.Error);
                PwdBox.Clear();
                return;
            }

            if (sessionService.Agences.Count > 1)
            {
                var choix = new ChoixAgenceWindow(sessionService) { Owner = this };
                if (choix.ShowDialog() != true || choix.Choix is null) { PwdBox.Clear(); return; }
                await sessionService.ChangerAgenceAsync(choix.Choix.Id, choix.Choix.Nom);
            }
            else if (sessionService.Agences.Count == 1 && sessionService.AgenceCouranteId is null)
            {
                var unique = sessionService.Agences[0];
                await sessionService.ChangerAgenceAsync(unique.Id, unique.Nom);
            }

            var main = new MainWindow(sessionService);
            Application.Current.MainWindow = main;
            main.Show();
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Erreur inattendue à la connexion : {ex.Message}",
                "Connexion", MessageBoxButton.OK, MessageBoxImage.Error);
            PwdBox.Clear();
        }
    }

    private void OnLoginFailed()
    {
        PwdBox.Clear();
        ((Storyboard)Resources["ShakeStoryboard"]).Begin(this);
        if (ShowPwd.IsChecked == true) PwdVisible.Focus();
        else PwdBox.Focus();
    }

    private void PwdBox_PasswordChanged(object sender, RoutedEventArgs e) => _vm.Password = PwdBox.Password;

    private void ShowPwd_Checked(object sender, RoutedEventArgs e)
    {
        PwdVisible.Visibility = Visibility.Visible;
        PwdBox.Visibility = Visibility.Collapsed;
        PwdVisible.Focus();
        PwdVisible.CaretIndex = PwdVisible.Text.Length;
    }

    private void ShowPwd_Unchecked(object sender, RoutedEventArgs e)
    {
        PwdBox.Password = _vm.Password;
        PwdBox.Visibility = Visibility.Visible;
        PwdVisible.Visibility = Visibility.Collapsed;
        PwdBox.Focus();
    }

    private void DragZone_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}