using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PressingManager.App.Views;

/// <summary>Petits utilitaires d'interface partagés par les fenêtres de livraison (interface construite en C#, sans XAML).</summary>
internal static class Ui
{
    /// <summary>Les erreurs métier de PostgreSQL arrivent déjà en français : on affiche le texte brut, sans le code SQL.</summary>
    public static string Texte(Exception ex) => ex is Npgsql.PostgresException pe ? pe.MessageText : ex.Message;

    public static TextBlock Etiquette(string texte) =>
        new() { Text = texte, Margin = new Thickness(0, 8, 0, 2), FontWeight = FontWeights.SemiBold };

    public static Button Bouton(string texte, bool parDefaut = false, bool annuler = false) =>
        new() { Content = texte, MinWidth = 90, Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(6, 0, 0, 0),
                IsDefault = parDefaut, IsCancel = annuler };

    public static TextBlock BlocErreur() =>
        new() { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0),
                Visibility = Visibility.Collapsed };

    public static void Afficher(TextBlock bloc, string message)
    {
        bloc.Text = message;
        bloc.Visibility = Visibility.Visible;
    }

    public static StackPanel BarreBoutons(params Button[] boutons)
    {
        var barre = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        foreach (var b in boutons) barre.Children.Add(b);
        return barre;
    }

    public static void ConfigurerDialogue(Window fenetre, string titre, double largeur)
    {
        fenetre.Title = titre;
        fenetre.Width = largeur;
        fenetre.SizeToContent = SizeToContent.Height;
        fenetre.ResizeMode = ResizeMode.NoResize;
        fenetre.ShowInTaskbar = false;
        fenetre.WindowStartupLocation = WindowStartupLocation.CenterOwner;
    }
}
