using System;
using System.Windows;
using PressingManager.Core.Auth;

namespace PressingManager.App.Views;

public partial class ChangementMotDePasseWindow : Window
{
    private readonly IAuthService _auth;
    private readonly UserSession _session;

    public ChangementMotDePasseWindow(IAuthService auth, UserSession session)
    {
        InitializeComponent();
        _auth = auth ?? throw new ArgumentNullException(nameof(auth));
        _session = session ?? throw new ArgumentNullException(nameof(session));

        Loaded += (_, _) => NouveauBox.Focus();
    }

    private async void Enregistrer_Click(object sender, RoutedEventArgs e)
    {
        ErreurText.Visibility = Visibility.Collapsed;

        var mdp = NouveauBox.Password;
        var confirm = ConfirmationBox.Password;

        if (string.IsNullOrWhiteSpace(mdp) || mdp.Length < ServiceAuthentification.LongueurMinimaleMotDePasse)
        {
            AfficherErreur($"Le mot de passe doit comporter au moins {ServiceAuthentification.LongueurMinimaleMotDePasse} caractères.");
            return;
        }

        if (mdp != confirm)
        {
            AfficherErreur("Les deux mots de passe ne correspondent pas.");
            return;
        }

        try
        {
            await _auth.ChangerMotDePasseAsync(_session.UserId, string.Empty, mdp);
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            AfficherErreur("Impossible de modifier le mot de passe : " + ex.Message);
        }
    }

    private void Annuler_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void AfficherErreur(string msg)
    {
        ErreurText.Text = msg;
        ErreurText.Visibility = Visibility.Visible;
    }
}
