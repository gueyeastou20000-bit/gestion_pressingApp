using System;
using System.Diagnostics;
using System.Windows;
using PressingManager.App.Services;

namespace PressingManager.App.Views;

// Complément de LoginWindow : bouton « Configurer l'adresse du serveur ».
public partial class LoginWindow
{
    private void Serveur_Click(object sender, RoutedEventArgs e)
    {
        var fenetre = new ConfigurationConnexionWindow { Owner = this };
        if (fenetre.ShowDialog() != true) return;

        // Redémarre l'application pour utiliser la nouvelle adresse.
        Process.Start(Environment.ProcessPath!);
        Application.Current.Shutdown();
    }
}