using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using PressingManager.App.ViewModels;
using PressingManager.Core.Fidelite;
using PressingManager.Infrastructure.Clients;

namespace PressingManager.App.Views;

public sealed class FideliteClientView : UserControl
{
    private readonly DataGrid _clients = CreerGrille(185);
    private readonly DataGrid _recompenses = CreerGrille(210);
    private readonly TextBlock _resume = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Brush("#0F2A3F"), TextWrapping = TextWrapping.Wrap };
    private FideliteViewModel? _vm;
    private bool _chargeInitialEffectue;

    public FideliteClientView()
    {
        Col(_clients, "N°", "Numero", 110);
        Col(_clients, "Client", "NomComplet", 230);
        Col(_clients, "Téléphone", "Telephone", 175);

        Col(_recompenses, "Rang", "Rang", 75);
        Col(_recompenses, "Type", "Type", 180);
        Col(_recompenses, "Valeur", "Valeur", 120);
        Col(_recompenses, "Statut", "Statut", 130);
        Col(_recompenses, "Expiration", "ExpireLe", 185);

        var recherche = new TextBox
        {
            Width = 280,
            Height = 36,
            Padding = new Thickness(10, 6, 10, 6),
            VerticalContentAlignment = VerticalAlignment.Center,
            Foreground = Brush("#243746"),
            Background = Brushes.White,
            BorderBrush = Brush("#C7D5DE"),
            BorderThickness = new Thickness(1)
        };
        recherche.SetBinding(TextBox.TextProperty, new Binding("Recherche") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });

        var actualiser = Bouton("Actualiser", false);
        var ajuster = Bouton("Ajuster les points", true);

        actualiser.Click += async (_, _) => { if (_vm is not null) await _vm.ChargerAsync(); };
        ajuster.Click += async (_, _) => { if (_vm is not null) await _vm.AjusterAsyncPublicAsync(); };
        _clients.SelectionChanged += (_, _) => { if (_vm is not null) _vm.ClientSelectionne = _clients.SelectedItem as ClientTrouve; };

        DataContextChanged += (_, e) =>
        {
            _vm = e.NewValue as FideliteViewModel;
            if (_vm is null) return;

            _clients.ItemsSource = _vm.Clients;
            _recompenses.ItemsSource = _vm.Recompenses;
            ajuster.Visibility = _vm.PeutAjuster ? Visibility.Visible : Visibility.Collapsed;

            _vm.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName is nameof(FideliteViewModel.Progression) or nameof(FideliteViewModel.ProgressionTexte))
                    _resume.Text = _vm.ProgressionTexte;
            };
            _resume.Text = _vm.ProgressionTexte;
        };

        Loaded += async (_, _) =>
        {
            if (_vm is not null && !_chargeInitialEffectue)
            {
                _chargeInitialEffectue = true;
                await _vm.ChargerAsync();
            }
        };

        var titre = new TextBlock { Text = "Fidélité client", FontSize = 27, FontWeight = FontWeights.Bold, Foreground = Brush("#0F2A3F") };
        var sousTitre = new TextBlock { Text = "Consultez les commandes cumulées et les récompenses disponibles dans toutes les agences.", FontSize = 14, Foreground = Brush("#667887"), Margin = new Thickness(0, 4, 0, 16) };

        var barre = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        barre.Children.Add(recherche);
        barre.Children.Add(actualiser);
        barre.Children.Add(ajuster);

        var carteFiltre = Carte(barre, new Thickness(0, 0, 0, 14));

        var progression = new Border
        {
            Background = Brush("#EAF5F5"),
            BorderBrush = Brush("#C7E2E5"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16),
            Margin = new Thickness(0, 14, 0, 14),
            Child = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = "PROGRESSION & SOLDE", FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Brush("#14677A"), Margin = new Thickness(0, 0, 0, 4) },
                    _resume
                }
            }
        };

        var contenu = new StackPanel
        {
            Children =
            {
                carteFiltre,
                Carte(new StackPanel { Children = { SectionTitre("Clients"), _clients } }, new Thickness(0)),
                progression,
                Carte(new StackPanel { Children = { SectionTitre("Récompenses du client sélectionné"), _recompenses } }, new Thickness(0))
            }
        };

        var entete = new StackPanel { Margin = new Thickness(0, 0, 0, 12), Children = { titre, sousTitre } };
        var racine = new DockPanel { Margin = new Thickness(28), Background = Brush("#F4F7FA") };
        DockPanel.SetDock(entete, Dock.Top);
        racine.Children.Add(entete);
        racine.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = contenu });
        Content = racine;
    }

    private static Border Carte(UIElement child, Thickness margin) => new()
    {
        Background = Brushes.White,
        CornerRadius = new CornerRadius(14),
        Padding = new Thickness(14),
        Margin = margin,
        BorderBrush = Brush("#E2EAF0"),
        BorderThickness = new Thickness(1),
        Child = child
    };

    private static DataGrid CreerGrille(double hauteur) => new()
    {
        AutoGenerateColumns = false,
        IsReadOnly = true,
        SelectionMode = DataGridSelectionMode.Single,
        Height = hauteur,
        Background = Brushes.White,
        BorderThickness = new Thickness(0),
        RowHeight = 34,
        GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
        HorizontalGridLinesBrush = Brush("#EDF2F6"),
        AlternatingRowBackground = Brush("#F9FBFD"),
        ColumnHeaderStyle = StyleEnTeteGrille()
    };

    private static Style StyleEnTeteGrille()
    {
        var style = new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader));
        style.Setters.Add(new Setter(Control.BackgroundProperty, Brush("#F0F6F8")));
        style.Setters.Add(new Setter(Control.ForegroundProperty, Brush("#0F2A3F")));
        style.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 8, 10, 8)));
        style.Setters.Add(new Setter(Control.BorderBrushProperty, Brush("#DCE6EC")));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 0, 1)));
        return style;
    }

    private static TextBlock SectionTitre(string text) => new()
    {
        Text = text,
        FontSize = 15,
        FontWeight = FontWeights.SemiBold,
        Foreground = Brush("#14677A"),
        Margin = new Thickness(0, 0, 0, 10)
    };

    private static void Col(DataGrid grid, string titre, string chemin, double largeur) =>
        grid.Columns.Add(new DataGridTextColumn { Header = titre, Binding = new Binding(chemin), Width = new DataGridLength(largeur) });

    private static Button Bouton(string texte, bool principal) => new()
    {
        Content = texte,
        Height = 36,
        Padding = new Thickness(16, 4, 16, 4),
        Margin = new Thickness(10, 0, 0, 0),
        Background = principal ? Brush("#14677A") : Brushes.White,
        Foreground = principal ? Brushes.White : Brush("#14677A"),
        BorderBrush = Brush("#14677A"),
        BorderThickness = new Thickness(1),
        FontWeight = FontWeights.SemiBold,
        Cursor = System.Windows.Input.Cursors.Hand
    };

    private static SolidColorBrush Brush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
}