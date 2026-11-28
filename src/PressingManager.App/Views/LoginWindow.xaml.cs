using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using PressingManager.App.Services;
using PressingManager.App.ViewModels;
using PressingManager.Core.Auth;

namespace PressingManager.App.Views;

public partial class LoginWindow : Window
{
    private readonly LoginViewModel _vm;

    public LoginWindow()
    {
        InitializeComponent();

        // TEMPORAIRE : service de démonstration (admin / admin123).
        // À l'étape suivante, on le remplace par le vrai service branché sur la base.
        _vm = new LoginViewModel(new FakeAuthService());
        DataContext = _vm;

        _vm.LoginSucceeded += OnLoginSucceeded;
        _vm.LoginFailed += OnLoginFailed;

        Loaded += (_, _) => UserBox.Focus();
    }

    private void OnLoginSucceeded(UserSession session)
    {
        // Ouvre la fenêtre principale (pour l'instant : la fenêtre vide du modèle)
        var main = new MainWindow { Title = $"Pressing Manager - {session.FullName}" };
        Application.Current.MainWindow = main;
        main.Show();
        Close();
    }

    private void OnLoginFailed()
    {
        // Vide le mot de passe, secoue le formulaire et remet le curseur dans le champ
        PwdBox.Clear();
        ((Storyboard)Resources["ShakeStoryboard"]).Begin(this);

        if (ShowPwd.IsChecked == true) PwdVisible.Focus();
        else PwdBox.Focus();
    }

    // Le PasswordBox ne peut pas être lié directement : on recopie le mot de passe dans le ViewModel
    private void PwdBox_PasswordChanged(object sender, RoutedEventArgs e) =>
        _vm.Password = PwdBox.Password;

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
