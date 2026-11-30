using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using PressingManager.App.ViewModels;
using PressingManager.Core.Email;

namespace PressingManager.App.Views;

public sealed class JournalEmailView : UserControl
{
    private readonly DataGrid _grille = new() { AutoGenerateColumns = false, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Single, Background = Brushes.White, BorderThickness = new Thickness(0), RowHeight = 34 };
    private readonly ComboBox _filtre = new() { Width = 180, Height = 34, Margin = new Thickness(0, 0, 10, 0) };
    private readonly TextBlock _etat = new() { Foreground = Brush("#526777"), FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };
    private Button? _renvoyer;
    private JournalEmailViewModel? _vm;

    public JournalEmailView()
    {
        AjouterColonnes();
        _filtre.Items.Add(new ComboBoxItem { Content = "Tous les messages", Tag = null });
        _filtre.Items.Add(new ComboBoxItem { Content = "En attente", Tag = "EN_ATTENTE" });
        _filtre.Items.Add(new ComboBoxItem { Content = "Envoyés", Tag = "ENVOYE" });
        _filtre.Items.Add(new ComboBoxItem { Content = "En échec", Tag = "ECHEC" });
        _filtre.SelectedIndex = 0;

        var actualiser = Bouton("Actualiser", false);
        _renvoyer = Bouton("Renvoyer l’échec", true);
        _renvoyer.IsEnabled = false;
        _filtre.SelectionChanged += async (_, _) =>
        {
            if (_vm is null || _filtre.SelectedItem is not ComboBoxItem item) return;
            _vm.Statut = item.Tag as string;
            await _vm.ChargerAsync();
            ActualiserEtat(null);
        };
        actualiser.Click += async (_, _) => { if (_vm is not null) await _vm.ChargerAsync(); };
        _renvoyer.Click += async (_, _) =>
        {
            if (_vm is not null && _grille.SelectedItem is JournalEmailLigne e && e.Statut == "ECHEC")
            {
                await _vm.RenvoyerAsync(e.Id);
                ActualiserEtat(null);
            }
        };
        _grille.SelectionChanged += (_, _) => ActualiserEtat(_grille.SelectedItem as JournalEmailLigne);

        DataContextChanged += (_, e) =>
        {
            _vm = e.NewValue as JournalEmailViewModel;
            if (_vm is null) return;
            _grille.ItemsSource = _vm.Emails;
            _renvoyer.Visibility = _vm.PeutRenvoyer ? Visibility.Visible : Visibility.Collapsed;
            Loaded += async (_, _) => await _vm.ChargerAsync();
        };

        var titre = new TextBlock { Text = "Journal des e-mails", FontSize = 27, FontWeight = FontWeights.Bold, Foreground = Brush("#0F2A3F") };
        var sousTitre = new TextBlock { Text = "Suivez la file automatique : commande prête, livraison, fidélité et dernier avertissement.", FontSize = 14, Foreground = Brush("#667887"), Margin = new Thickness(0, 5, 0, 20) };
        var barre = new StackPanel { Orientation = Orientation.Horizontal };
        barre.Children.Add(_filtre); barre.Children.Add(actualiser); barre.Children.Add(_renvoyer);
        var entete = new StackPanel(); entete.Children.Add(titre); entete.Children.Add(sousTitre); entete.Children.Add(barre); entete.Children.Add(_etat);
        var carte = new Border { Background = Brushes.White, CornerRadius = new CornerRadius(14), Padding = new Thickness(16), Margin = new Thickness(0, 18, 0, 0), BorderBrush = Brush("#E2EAF0"), BorderThickness = new Thickness(1) };
        carte.Child = _grille;
        var racine = new DockPanel { Margin = new Thickness(28), Background = Brush("#F4F7FA") };
        DockPanel.SetDock(entete, Dock.Top); racine.Children.Add(entete); racine.Children.Add(carte); Content = racine;
    }

    private void ActualiserEtat(JournalEmailLigne? ligne)
    {
        if (_renvoyer is null) return;
        _renvoyer.IsEnabled = ligne?.Statut == "ECHEC" && _vm?.PeutRenvoyer == true;
        _etat.Text = ligne is null
            ? "Sélectionnez un message pour voir son état. Un message EN_ATTENTE sera envoyé par PressingManager.EmailService."
            : ligne.Statut switch
            {
                "EN_ATTENTE" => "Message en attente : lancez PressingManager.EmailService pour traiter la file automatiquement.",
                "ENVOYE" => "Message envoyé avec succès.",
                "ECHEC" => "Échec d’envoi : vous pouvez sélectionner cette ligne puis la renvoyer.",
                _ => $"Statut : {ligne.Statut}"
            };
    }

    private void AjouterColonnes()
    {
        void C(string titre, string chemin, double largeur = double.NaN) => _grille.Columns.Add(new DataGridTextColumn { Header = titre, Binding = new Binding(chemin), Width = largeur is double.NaN ? new DataGridLength(1, DataGridLengthUnitType.Auto) : new DataGridLength(largeur) });
        C("N°", nameof(JournalEmailLigne.Id), 65); C("Type", nameof(JournalEmailLigne.TypeEmail), 220); C("Destinataire", nameof(JournalEmailLigne.DestinataireEmail), 230); C("Statut", nameof(JournalEmailLigne.Statut), 110); C("Tentatives", nameof(JournalEmailLigne.Tentatives), 90); C("Créé le", nameof(JournalEmailLigne.CreeLe), 180); C("Erreur", nameof(JournalEmailLigne.DerniereErreur), double.NaN);
    }

    private static Button Bouton(string texte, bool principal) => new() { Content = texte, Height = 34, Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 0, 10, 0), Background = principal ? Brush("#14677A") : Brushes.White, Foreground = principal ? Brushes.White : Brush("#14677A"), BorderBrush = Brush("#14677A"), BorderThickness = new Thickness(1), FontWeight = FontWeights.SemiBold };
    private static SolidColorBrush Brush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
}
