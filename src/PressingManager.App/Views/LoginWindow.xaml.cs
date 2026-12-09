using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using PressingManager.App.Services;
using PressingManager.App.ViewModels;
using PressingManager.Core.Auth;
using PressingManager.Core.Securite;

namespace PressingManager.App.Views;

public partial class LoginWindow : Window
{
    private readonly LoginViewModel _vm;
    private readonly PostgresAuthService _auth = new();

    public LoginWindow()
    {
        InitializeComponent();

        // Connexion réelle par la base PostgreSQL (database/LISEZ_MOI.md)
        _vm = new LoginViewModel(_auth);
        DataContext = _vm;

        _vm.LoginSucceeded += OnLoginSucceeded;
        _vm.LoginFailed += OnLoginFailed;

        Loaded += (_, _) => UserBox.Focus();
    }

    private async void OnLoginSucceeded(UserSession session)
    {
        try
        {
            SessionApp.Ouvrir(session);

            // 1. Mot de passe provisoire : à changer avant d'aller plus loin
            if (_auth.DoitChangerMotDePasse)
            {
                var fenetre = new ChangerMotDePasseWindow { Owner = this };
                if (fenetre.ShowDialog() != true || fenetre.NouveauMotDePasse is null)
                {
                    SessionApp.Fermer();
                    return;
                }
                await SessionApp.ChangerMotDePasseAsync(fenetre.NouveauMotDePasse);
            }

            // 2. Agence de travail (EF-13)
            if (session.CompanyId is not null)
            {
                var agences = await SessionApp.AgencesPossiblesAsync();
                var proprietaire = await SessionApp.EstProprietaireAsync();

                if (agences.Count == 0 && !proprietaire)
                {
                    MessageBox.Show("Vous n'êtes affecté à aucune agence. Adressez-vous à votre responsable.",
                        "KING PRESSING", MessageBoxButton.OK, MessageBoxImage.Information);
                    SessionApp.Fermer();
                    return;
                }
                if (agences.Count == 1 && !proprietaire)
                {
                    await SessionApp.ChoisirAgenceAsync(agences[0]);
                }
                else if (agences.Count == 0)
                {
                    await SessionApp.ChoisirAgenceAsync(null);   // propriétaire d'une entreprise sans agence : il crée la première
                }
                else
                {
                    var choix = new ChoixAgenceWindow(agences, proposerToutes: proprietaire) { Owner = this };
                    if (choix.ShowDialog() != true)
                    {
                        SessionApp.Fermer();
                        return;
                    }
                    await SessionApp.ChoisirAgenceAsync(choix.AgenceChoisie);
                }
            }
            else
            {
                await SessionApp.ChoisirAgenceAsync(null);   // administrateur de la plateforme
            }

            try { await SessionApp.DemarrerPresenceAsync(); }
            catch (Exception presenceError) { App.Journaliser(presenceError); }

            var main = new MainWindow();
            Application.Current.MainWindow = main;
            main.Show();
            Close();
        }
        catch (OperationRefuseeException e)
        {
            await SessionApp.ArreterPresenceAsync();
            SessionApp.Fermer();
            MessageBox.Show(e.Message, "KING PRESSING", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception e)
        {
            await SessionApp.ArreterPresenceAsync();
            SessionApp.Fermer();
            MessageBox.Show("Connexion impossible : " + e.Message, "KING PRESSING", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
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
