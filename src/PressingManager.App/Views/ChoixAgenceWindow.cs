using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PressingManager.Infrastructure.Organisation;

namespace PressingManager.App.Views;

/// <summary>Choix de l'agence de travail après la connexion (EF-13).</summary>
public sealed class ChoixAgenceWindow : Window
{
    private readonly ListBox _liste;

    /// <summary>Agence choisie ; nulle avec ToutesLesAgences = vrai (propriétaire).</summary>
    public Agence? AgenceChoisie { get; private set; }
    public bool ToutesLesAgences { get; private set; }

    public ChoixAgenceWindow(IReadOnlyList<Agence> agences, bool proposerToutes)
    {
        Title = "Agence de travail";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        FontFamily = new FontFamily("Segoe UI");
        Background = (SolidColorBrush)Application.Current.FindResource("Surface");

        _liste = new ListBox { Height = 220, FontSize = 14, Margin = new Thickness(0, 10, 0, 0) };
        foreach (var a in agences)
            _liste.Items.Add(new ListBoxItem { Content = $"{a.Code} – {a.Nom}", Tag = a, Padding = new Thickness(8, 6, 8, 6) });
        if (proposerToutes)
            _liste.Items.Add(new ListBoxItem { Content = "Toutes les agences (consultation et administration)", Tag = null, Padding = new Thickness(8, 6, 8, 6) });
        _liste.SelectedIndex = 0;
        _liste.MouseDoubleClick += (_, _) => Valider();

        var ok = new Button { Content = "Continuer", IsDefault = true, Width = 120, Height = 34, Margin = new Thickness(0, 16, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        ok.Click += (_, _) => Valider();

        var contenu = new StackPanel { Margin = new Thickness(22) };
        contenu.Children.Add(new TextBlock { Text = "Dans quelle agence travaillez-vous ?", FontSize = 17, FontWeight = FontWeights.SemiBold });
        contenu.Children.Add(new TextBlock { Text = "Vous pourrez en changer sans vous reconnecter.", Foreground = Brushes.SlateGray, Margin = new Thickness(0, 4, 0, 0) });
        contenu.Children.Add(_liste);
        contenu.Children.Add(ok);
        Content = contenu;
    }

    private void Valider()
    {
        if (_liste.SelectedItem is not ListBoxItem item) return;
        AgenceChoisie = item.Tag as Agence;
        ToutesLesAgences = AgenceChoisie is null;
        DialogResult = true;
    }
}

/// <summary>Remplacement du mot de passe provisoire à la première connexion (EF-21, EF-23).</summary>
public sealed class ChangerMotDePasseWindow : Window
{
    private readonly PasswordBox _nouveau = new() { Height = 34, FontSize = 14, Padding = new Thickness(6, 0, 6, 0), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly PasswordBox _confirmation = new() { Height = 34, FontSize = 14, Padding = new Thickness(6, 0, 6, 0), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBlock _erreur = new() { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };

    public string? NouveauMotDePasse { get; private set; }

    public ChangerMotDePasseWindow()
    {
        Title = "Nouveau mot de passe";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        FontFamily = new FontFamily("Segoe UI");
        Background = (SolidColorBrush)Application.Current.FindResource("Surface");

        var ok = new Button { Content = "Enregistrer", IsDefault = true, Width = 120, Height = 34, Margin = new Thickness(0, 16, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        ok.Click += (_, _) => Valider();

        var contenu = new StackPanel { Margin = new Thickness(22) };
        contenu.Children.Add(new TextBlock { Text = "Choisissez votre mot de passe", FontSize = 17, FontWeight = FontWeights.SemiBold });
        contenu.Children.Add(new TextBlock { Text = "Votre mot de passe actuel est provisoire. Au moins 8 caractères.", Foreground = Brushes.SlateGray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 10) });
        contenu.Children.Add(new TextBlock { Text = "Nouveau mot de passe", Margin = new Thickness(0, 6, 0, 3) });
        contenu.Children.Add(_nouveau);
        contenu.Children.Add(new TextBlock { Text = "Confirmation", Margin = new Thickness(0, 10, 0, 3) });
        contenu.Children.Add(_confirmation);
        contenu.Children.Add(_erreur);
        contenu.Children.Add(ok);
        Content = contenu;
        Loaded += (_, _) => _nouveau.Focus();
    }

    private void Valider()
    {
        if (_nouveau.Password.Length < Core.Securite.HacheurMotDePasse.LongueurMinimale)
        {
            _erreur.Text = $"Le mot de passe doit contenir au moins {Core.Securite.HacheurMotDePasse.LongueurMinimale} caractères.";
            return;
        }
        if (_nouveau.Password != _confirmation.Password)
        {
            _erreur.Text = "Les deux saisies ne sont pas identiques.";
            return;
        }
        NouveauMotDePasse = _nouveau.Password;
        DialogResult = true;
    }
}
