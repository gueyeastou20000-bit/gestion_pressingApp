using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PressingManager.App.ViewModels;
using PressingManager.Core.Fidelite;
using PressingManager.Infrastructure.Clients;

namespace PressingManager.App.Views;

public sealed class FideliteClientView : UserControl
{
    private readonly DataGrid _clients = Grille(190);
    private readonly DataGrid _recompenses = Grille(220);
    private readonly TextBlock _resume = new() { FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Brush("#0F2A3F") };
    private FideliteViewModel? _vm;

    public FideliteClientView()
    {
        Col(_clients, "N°", "Numero", 100); Col(_clients, "Client", "NomComplet", 220); Col(_clients, "Téléphone", "Telephone", 170);
        Col(_recompenses, "Rang", "Rang", 70); Col(_recompenses, "Type", "Type", 180); Col(_recompenses, "Valeur", "Valeur", 110); Col(_recompenses, "Statut", "Statut", 120); Col(_recompenses, "Expiration", "ExpireLe", 180);
        var recherche = new TextBox { Width = 270, Height = 35, Padding = new Thickness(10, 6, 10, 6), Foreground = Brush("#243746"), BorderBrush = Brush("#C7D5DE"), BorderThickness = new Thickness(1) };
        recherche.SetBinding(TextBox.TextProperty, "Recherche");
        var actualiser = Bouton("Actualiser", false);
        var ajuster = Bouton("Ajuster les points", true);
        actualiser.Click += async (_, _) => { if (_vm is not null) await _vm.ChargerAsync(); };
        ajuster.Click += async (_, _) => { if (_vm is not null) await _vm.AjusterAsyncPublicAsync(); };
        _clients.SelectionChanged += (_, _) => { if (_vm is not null) _vm.ClientSelectionne = _clients.SelectedItem as ClientTrouve; };
        DataContextChanged += (_, e) =>
        {
            _vm = e.NewValue as FideliteViewModel;
            if (_vm is null) return;
            _clients.ItemsSource = _vm.Clients; _recompenses.ItemsSource = _vm.Recompenses;
            ajuster.Visibility = _vm.PeutAjuster ? Visibility.Visible : Visibility.Collapsed;
            _vm.PropertyChanged += (_, args) => { if (args.PropertyName is nameof(FideliteViewModel.Progression) or nameof(FideliteViewModel.ProgressionTexte)) _resume.Text = _vm.ProgressionTexte; };
            _resume.Text = _vm.ProgressionTexte;
            Loaded += async (_, _) => await _vm.ChargerAsync();
        };

        var titre = new TextBlock { Text = "Fidélité client", FontSize = 27, FontWeight = FontWeights.Bold, Foreground = Brush("#0F2A3F") };
        var sousTitre = new TextBlock { Text = "Consultez les commandes cumulées et les récompenses disponibles dans toutes les agences.", FontSize = 14, Foreground = Brush("#667887"), Margin = new Thickness(0, 5, 0, 20) };
        var barre = new StackPanel { Orientation = Orientation.Horizontal }; barre.Children.Add(recherche); barre.Children.Add(actualiser); barre.Children.Add(ajuster);
        var clientTitre = Label("Clients");
        var recompenseTitre = Label("Récompenses du client sélectionné");
        var progression = new Border { Background = Brush("#EAF5F5"), CornerRadius = new CornerRadius(10), Padding = new Thickness(14), Margin = new Thickness(0, 12, 0, 14) }; progression.Child = _resume;
        var cartes = new StackPanel(); cartes.Children.Add(clientTitre); cartes.Children.Add(_clients); cartes.Children.Add(progression); cartes.Children.Add(recompenseTitre); cartes.Children.Add(_recompenses);
        var racine = new DockPanel { Margin = new Thickness(28), Background = Brush("#F4F7FA") }; DockPanel.SetDock(titre, Dock.Top); DockPanel.SetDock(sousTitre, Dock.Top); DockPanel.SetDock(barre, Dock.Top); racine.Children.Add(titre); racine.Children.Add(sousTitre); racine.Children.Add(barre); racine.Children.Add(cartes); Content = racine;
    }

    private static DataGrid Grille(double hauteur) => new() { AutoGenerateColumns = false, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Single, Height = hauteur, Background = Brushes.White, BorderThickness = new Thickness(0), RowHeight = 32 };
    private static TextBlock Label(string text) => new() { Text = text, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brush("#14677A"), Margin = new Thickness(0, 10, 0, 7) };
    private static void Col(DataGrid grid, string titre, string chemin, double largeur) => grid.Columns.Add(new DataGridTextColumn { Header = titre, Binding = new System.Windows.Data.Binding(chemin), Width = largura(largeur) });
    private static DataGridLength largura(double value) => new(value);
    private static Button Bouton(string texte, bool principal) => new() { Content = texte, Height = 35, Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(10, 0, 0, 0), Background = principal ? Brush("#14677A") : Brushes.White, Foreground = principal ? Brushes.White : Brush("#14677A"), BorderBrush = Brush("#14677A"), BorderThickness = new Thickness(1), FontWeight = FontWeights.SemiBold };
    private static SolidColorBrush Brush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
}
