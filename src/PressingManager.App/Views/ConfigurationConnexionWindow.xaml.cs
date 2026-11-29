using System;
using System.Windows;
using Npgsql;
using PressingManager.Infrastructure;

namespace PressingManager.App.Views;

public partial class ConfigurationConnexionWindow : Window
{
    public ConfigurationConnexionWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => MotDePasseBox.Focus();
    }

    private string ConstruireChaineConnexion()
    {
        var hote = string.IsNullOrWhiteSpace(ServeurBox.Text) ? "localhost" : ServeurBox.Text.Trim();
        var port = int.TryParse(PortBox.Text, out var p) ? p : 5432;
        var baseNom = string.IsNullOrWhiteSpace(BaseBox.Text) ? "pressing" : BaseBox.Text.Trim();
        var user = string.IsNullOrWhiteSpace(UtilisateurBox.Text) ? "postgres" : UtilisateurBox.Text.Trim();
        var mdp = MotDePasseBox.Password;

        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = hote,
            Port = port,
            Database = baseNom,
            Username = user,
            Password = mdp
        };

        return builder.ConnectionString;
    }

    private async void Tester_Click(object sender, RoutedEventArgs e)
    {
        MessageStatut.Visibility = Visibility.Collapsed;
        var connStr = ConstruireChaineConnexion();

        try
        {
            await using var source = NpgsqlDataSource.Create(connStr);
            await using var conn = await source.OpenConnectionAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT 1";
            await cmd.ExecuteScalarAsync();

            AfficherMessage("Connexion réussie à la base PostgreSQL !", false);
        }
        catch (Exception ex)
        {
            AfficherMessage("Échec de connexion : " + ex.Message, true);
        }
    }

    private async void Enregistrer_Click(object sender, RoutedEventArgs e)
    {
        var connStr = ConstruireChaineConnexion();

        // Valide la connexion avant de l'enregistrer
        try
        {
            await using var source = NpgsqlDataSource.Create(connStr);
            await using var conn = await source.OpenConnectionAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT 1";
            await cmd.ExecuteScalarAsync();
        }
        catch (Exception ex)
        {
            var rep = MessageBox.Show(
                "Le test de connexion a échoué :\n" + ex.Message + "\n\nVoulez-vous quand même enregistrer ?",
                "Avertissement",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (rep != MessageBoxResult.Yes) return;
        }

        GestionnaireConfiguration.EnregistrerConfiguration(connStr);
        DialogResult = true;
        Close();
    }

    private void Quitter_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void AfficherMessage(string texte, bool erreur)
    {
        MessageStatut.Text = texte;
        MessageStatut.Foreground = erreur ? (System.Windows.Media.Brush)FindResource("DangerBrush") : System.Windows.Media.Brushes.DarkGreen;
        MessageStatut.Visibility = Visibility.Visible;
    }
}
