using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PressingManager.App.Views;

/// <summary>
/// Petite fenêtre de saisie (motif d'annulation, remise, compte rendu…), construite en code
/// pour rester légère. Renvoie null si l'utilisateur annule.
/// </summary>
public static class SaisieDialog
{
    public static string? Demander(string titre, string question, string valeurInitiale = "", bool obligatoire = true,
        bool multiligne = false)
    {
        var fenetre = new Window
        {
            Title = titre,
            Width = 460,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            Owner = Application.Current.MainWindow,
            FontFamily = new FontFamily("Segoe UI"),
            Background = (SolidColorBrush)Application.Current.FindResource("Surface"),
            ShowInTaskbar = false
        };

        var texte = new TextBox
        {
            Text = valeurInitiale,
            Height = multiligne ? 80 : 34,
            Padding = new Thickness(8, multiligne ? 6 : 0, 8, 0),
            VerticalContentAlignment = multiligne ? VerticalAlignment.Top : VerticalAlignment.Center,
            TextWrapping = multiligne ? TextWrapping.Wrap : TextWrapping.NoWrap,
            AcceptsReturn = multiligne,
            FontSize = 13.5,
            Margin = new Thickness(0, 8, 0, 0)
        };
        var erreur = new TextBlock { Foreground = Brushes.Firebrick, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };

        var ok = new Button { Content = "Valider", IsDefault = true, Width = 100, Height = 32, Margin = new Thickness(0, 0, 8, 0) };
        var annuler = new Button { Content = "Annuler", IsCancel = true, Width = 100, Height = 32 };
        string? resultat = null;
        ok.Click += (_, _) =>
        {
            if (obligatoire && string.IsNullOrWhiteSpace(texte.Text))
            {
                erreur.Text = "Ce champ est obligatoire.";
                erreur.Visibility = Visibility.Visible;
                return;
            }
            resultat = texte.Text.Trim();
            fenetre.DialogResult = true;
        };

        var boutons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        boutons.Children.Add(ok);
        boutons.Children.Add(annuler);

        var contenu = new StackPanel { Margin = new Thickness(20) };
        contenu.Children.Add(new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap, FontSize = 13.5 });
        contenu.Children.Add(texte);
        contenu.Children.Add(erreur);
        contenu.Children.Add(boutons);
        fenetre.Content = contenu;
        fenetre.Loaded += (_, _) => { texte.Focus(); texte.SelectAll(); };

        return fenetre.ShowDialog() == true ? resultat : null;
    }

    public static bool Confirmer(string titre, string question) =>
        MessageBox.Show(question, titre, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
}
