using System.Windows;
using PressingManager.Core.Auth;

namespace PressingManager.App.Views;

public partial class ChoixAgenceWindow : Window
{
    public ChoixAgenceWindow(ISessionService session)
    {
        InitializeComponent();
        DataContext = session.Agences;
    }

    public AgenceUtilisateur? Choix { get; private set; }

    private void Choisir_Click(object sender, RoutedEventArgs e)
    {
        Choix = ListeAgences.SelectedItem as AgenceUtilisateur;
        if (Choix is null)
        {
            MessageBox.Show("Choisissez une agence de travail.", "Agence requise",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        DialogResult = true;
    }

    private void Annuler_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}