using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using PressingManager.App.ViewModels;
using PressingManager.Core.Email;

namespace PressingManager.App.Views;

public sealed class JournalEmailView : UserControl
{
    private readonly DataGrid _grille = CreerGrille();
    private readonly ComboBox _filtre = new() { Width = 190, Height = 36, Margin = new Thickness(0, 0, 10, 0), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBlock _etat = new() { Foreground = Brush("TexteSecondaire"), FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
    private readonly Button _actualiser = Bouton("Actualiser", false);
    private readonly Button _traiterFile = Bouton("Lancer EmailService", false);
    private readonly Button _renvoyer = Bouton("Renvoyer l’échec", true);
    private readonly Button _configurer = Bouton("Configurer l’e-mail", false);
    private readonly Button _envoyerManuel = Bouton("Envoyer un mail", true);
    private JournalEmailViewModel? _vm;
    private bool _chargeInitialEffectue;

    public JournalEmailView()
    {
        AjouterColonnes();

        _filtre.Items.Add(new ComboBoxItem { Content = "Tous les messages", Tag = null });
        _filtre.Items.Add(new ComboBoxItem { Content = "En attente", Tag = "EN_ATTENTE" });
        _filtre.Items.Add(new ComboBoxItem { Content = "Envoyés", Tag = "ENVOYE" });
        _filtre.Items.Add(new ComboBoxItem { Content = "En échec", Tag = "ECHEC" });
        _filtre.SelectedIndex = 0;

        _renvoyer.IsEnabled = false;

        _filtre.SelectionChanged += async (_, _) =>
        {
            if (_vm is null || _filtre.SelectedItem is not ComboBoxItem item) return;
            _vm.Statut = item.Tag as string;
            await _vm.ChargerAsync();
            ActualiserEtat(_grille.SelectedItem as JournalEmailLigne);
        };

        _actualiser.Click += async (_, _) =>
        {
            if (_vm is null) return;
            await _vm.ChargerAsync();
            ActualiserEtat(_grille.SelectedItem as JournalEmailLigne);
        };

        _traiterFile.Click += async (_, _) =>
        {
            if (_vm is null) return;
            await _vm.LancerServiceEmailAsync();
            ActualiserEtat(_grille.SelectedItem as JournalEmailLigne);
        };

        _renvoyer.Click += async (_, _) =>
        {
            if (_vm is not null && _grille.SelectedItem is JournalEmailLigne e && e.Statut == "ECHEC")
            {
                await _vm.RenvoyerAsync(e.Id);
                ActualiserEtat(_grille.SelectedItem as JournalEmailLigne);
            }
        };

        _configurer.Click += (_, _) =>
        {
            var fenetre = new ConfigurationEmailWindow { Owner = Application.Current.MainWindow };
            fenetre.ShowDialog();
        };

        _envoyerManuel.Click += (_, _) =>
        {
            var fenetre = new EnvoiEmailClientWindow { Owner = Application.Current.MainWindow };
            fenetre.ShowDialog();
            if (fenetre.DialogResult == true && _vm is not null) _ = _vm.ChargerAsync();
        };

        _grille.SelectionChanged += (_, _) =>
        {
            var ligne = _grille.SelectedItem as JournalEmailLigne;
            if (_vm is not null) _vm.Selection = ligne;
            ActualiserEtat(ligne);
        };

        DataContextChanged += (_, e) =>
        {
            _vm = e.NewValue as JournalEmailViewModel;
            if (_vm is null) return;
            _grille.ItemsSource = _vm.Emails;
            _renvoyer.Visibility = _vm.PeutRenvoyer ? Visibility.Visible : Visibility.Collapsed;
            _configurer.Visibility = _vm.PeutConfigurer ? Visibility.Visible : Visibility.Collapsed;
            _envoyerManuel.Visibility = _vm.PeutEnvoyerManuel ? Visibility.Visible : Visibility.Collapsed;
            ActualiserEtat(null);
        };

        Loaded += async (_, _) =>
        {
            if (_vm is not null && !_chargeInitialEffectue)
            {
                _chargeInitialEffectue = true;
                await _vm.ChargerAsync();
                ActualiserEtat(null);
            }
        };

        var titre = new TextBlock { Text = "Journal des e-mails", FontSize = 27, FontWeight = FontWeights.Bold, Foreground = Brush("TexteFonce") };
        var sousTitre = new TextBlock { Text = "Suivez la file automatique : commande prête, livraison, fidélité et dernier avertissement.", FontSize = 14, Foreground = Brush("TexteSecondaire"), Margin = new Thickness(0, 4, 0, 16) };

        var barre = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        barre.Children.Add(_filtre);
        barre.Children.Add(_actualiser);
        barre.Children.Add(_traiterFile);
        barre.Children.Add(_renvoyer);
        barre.Children.Add(_configurer);
        barre.Children.Add(_envoyerManuel);

        var bandeauAction = new Border
        {
            Background = Brush("OrangeSoftColor"),
            BorderBrush = Brush("BordCarte"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14),
            Child = new StackPanel { Children = { barre, _etat } }
        };

        var entete = new StackPanel { Margin = new Thickness(0, 0, 0, 16), Children = { titre, sousTitre, bandeauAction } };

        var carteGrille = new Border
        {
            Background = Brush("Surface"),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(14),
            BorderBrush = Brush("BordCarte"),
            BorderThickness = new Thickness(1),
            Child = _grille
        };

        var racine = new DockPanel { Margin = new Thickness(28), Background = Brush("FondColor") };
        DockPanel.SetDock(entete, Dock.Top);
        racine.Children.Add(entete);
        racine.Children.Add(carteGrille);
        Content = racine;
    }

    private void ActualiserEtat(JournalEmailLigne? ligne)
    {
        _renvoyer.IsEnabled = ligne?.Statut == "ECHEC" && _vm?.PeutRenvoyer == true;
        var dernierEchec = ligne is null ? _vm?.Emails.FirstOrDefault(e => e.Statut == "ECHEC") : null;
        _etat.Text = ligne is null && dernierEchec is not null
            ? $"ALERTE — l’e-mail #{dernierEchec.Id} vers {dernierEchec.DestinataireEmail} n’a pas été envoyé : {dernierEchec.DerniereErreur ?? "erreur SMTP inconnue"}. Sélectionnez-le pour le renvoyer."
            : ligne is null
            ? "Sélectionnez un message pour voir son état. Un message EN_ATTENTE est traité par PressingManager.EmailService."
            : ligne.Statut switch
            {
                "EN_ATTENTE" => $"Message #{ligne.Id} en attente ({ligne.Tentatives} tentative(s)) : lancez PressingManager.EmailService pour l’envoyer.",
                "ENVOYE" => $"Message #{ligne.Id} envoyé avec succès à {ligne.DestinataireEmail}.",
                "ECHEC" => $"Échec sur #{ligne.Id} : {ligne.DerniereErreur ?? "erreur SMTP"}. Vous pouvez cliquer sur « Renvoyer l’échec ».",
                _ => $"Message #{ligne.Id} — Statut : {ligne.Statut}"
            };
    }

    private void AjouterColonnes()
    {
        void Col(string titre, string chemin, double largeur = double.NaN) =>
            _grille.Columns.Add(new DataGridTextColumn
            {
                Header = titre,
                Binding = new Binding(chemin),
                Width = double.IsNaN(largeur) ? new DataGridLength(1, DataGridLengthUnitType.Star) : new DataGridLength(largeur)
            });

        Col("N°", nameof(JournalEmailLigne.Id), 70);
        Col("Type", nameof(JournalEmailLigne.TypeEmail), 210);
        Col("Destinataire", nameof(JournalEmailLigne.DestinataireEmail), 230);
        Col("Statut", nameof(JournalEmailLigne.Statut), 125);
        Col("Tentatives", nameof(JournalEmailLigne.Tentatives), 95);
        Col("Créé le", nameof(JournalEmailLigne.CreeLe), 185);
        Col("Erreur", nameof(JournalEmailLigne.DerniereErreur));
    }

    private static DataGrid CreerGrille() => new()
    {
        AutoGenerateColumns = false,
        IsReadOnly = true,
        SelectionMode = DataGridSelectionMode.Single,
        Background = Brush("Surface"),
        BorderThickness = new Thickness(0),
        RowHeight = 36,
        GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
        HorizontalGridLinesBrush = Brush("BordCarte"),
        AlternatingRowBackground = Brush("TableStripeColor"),
        ColumnHeaderStyle = StyleEnTeteGrille()
    };

    private static Style StyleEnTeteGrille()
    {
        var style = new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader));
        style.Setters.Add(new Setter(Control.BackgroundProperty, Brush("FondColor")));
        style.Setters.Add(new Setter(Control.ForegroundProperty, Brush("TexteFonce")));
        style.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 8, 10, 8)));
        style.Setters.Add(new Setter(Control.BorderBrushProperty, Brush("BordCarte")));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 0, 1)));
        return style;
    }

    private static Button Bouton(string texte, bool principal) => new()
    {
        Content = texte,
        Height = 36,
        Padding = new Thickness(16, 4, 16, 4),
        Margin = new Thickness(0, 0, 10, 0),
        Style = (Style)Application.Current.FindResource(principal ? "BoutonPrincipal" : "BoutonSecondaire"),
        Cursor = System.Windows.Input.Cursors.Hand
    };

    private static SolidColorBrush Brush(string key)
    {
        var resource = Application.Current.FindResource(key);
        return resource switch
        {
            SolidColorBrush brush => brush,
            Color color => new SolidColorBrush(color),
            _ => throw new InvalidOperationException($"Le jeton de couleur « {key} » est invalide.")
        };
    }
}
