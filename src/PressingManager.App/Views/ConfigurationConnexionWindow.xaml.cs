using System;
using System.Windows;
using PressingManager.App.Services;

namespace PressingManager.App.Views;

public partial class ConfigurationConnexionWindow : Window
{
    public ConfigurationConnexionWindow()
    {
        InitializeComponent();
        var ancienne = ConfigurationConnexion.Charger();
        if (ancienne is not null)
        {
            HoteBox.Text = ancienne.Hote;
            PortBox.Text = ancienne.Port.ToString();
            BaseBox.Text = ancienne.Base;
            UtilisateurBox.Text = ancienne.Utilisateur;
            MotDePasseBox.Password = ancienne.MotDePasse;
        }
    }

    private async void Valider_Click(object sender, RoutedEventArgs e)
    {
        MessageErreur.Text = "";
        MessageErreur.Visibility = Visibility.Collapsed;

        if (!int.TryParse(PortBox.Text, out var port) || port is < 1 or > 65535)
        {
            AfficherErreur("Le port doit être un nombre compris entre 1 et 65535.");
            return;
        }
        var parametres = new ParametresConnexion(HoteBox.Text, port, BaseBox.Text, UtilisateurBox.Text, MotDePasseBox.Password);
        if (string.IsNullOrWhiteSpace(parametres.Hote) || string.IsNullOrWhiteSpace(parametres.Base) ||
            string.IsNullOrWhiteSpace(parametres.Utilisateur) || string.IsNullOrEmpty(parametres.MotDePasse))
        {
            AfficherErreur("Tous les champs sont obligatoires.");
            return;
        }

        ValiderButton.IsEnabled = false;
        ValiderButton.Content = "Test en cours…";
        try
        {
            await ConfigurationConnexion.TesterAsync(parametres);
            ConfigurationConnexion.Enregistrer(parametres);
            ConfigurationConnexion.Activer(parametres);
            DialogResult = true;
        }
        catch (Exception ex)
        {
            AfficherErreur("Connexion impossible. Vérifiez l'hôte, le port, la base, l'utilisateur et le mot de passe.\n\n" + ex.Message);
        }
        finally
        {
            ValiderButton.IsEnabled = true;
            ValiderButton.Content = "Tester et continuer";
        }
    }

    private void Annuler_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    // --------- Barre de titre (drag + boutons) ---------
    private void DragZone_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ButtonState == System.Windows.Input.MouseButtonState.Pressed) DragMove();
    }
    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    // --------- Mot de passe : PasswordBox → TextBox miroir ---------
    private void MotDePasseBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (MotDePasseVisible is not null && MotDePasseVisible.Visibility == Visibility.Visible)
            MotDePasseVisible.Text = MotDePasseBox.Password;
    }
    private void ShowPwd_Checked(object sender, RoutedEventArgs e)
    {
        MotDePasseVisible.Text = MotDePasseBox.Password;
        MotDePasseVisible.Visibility = Visibility.Visible;
        MotDePasseBox.Visibility = Visibility.Collapsed;
        MotDePasseVisible.Focus();
        MotDePasseVisible.CaretIndex = MotDePasseVisible.Text.Length;
    }
    private void ShowPwd_Unchecked(object sender, RoutedEventArgs e)
    {
        MotDePasseBox.Password = MotDePasseVisible.Text;
        MotDePasseBox.Visibility = Visibility.Visible;
        MotDePasseVisible.Visibility = Visibility.Collapsed;
        MotDePasseBox.Focus();
    }

    private void AfficherErreur(string message)
    {
        MessageErreur.Text = message;
        MessageErreur.Visibility = Visibility.Visible;
    }
}