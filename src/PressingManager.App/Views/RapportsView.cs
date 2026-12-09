using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using PressingManager.App.ViewModels;
using PressingManager.Infrastructure.Rapports;

namespace PressingManager.App.Views;

public sealed class RapportsView : UserControl
{
    private readonly DataGrid _grille = new()
    {
        AutoGenerateColumns = true,
        IsReadOnly = true,
        Background = Brush("Surface"),
        BorderThickness = new Thickness(0),
        RowHeight = 34,
        GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
        HorizontalGridLinesBrush = Brush("BordCarte"),
        AlternatingRowBackground = Brush("TableStripeColor"),
        ColumnHeaderStyle = StyleEnTeteGrille()
    };

    private RapportsViewModel? _vm;
    private bool _chargeInitialEffectue;

    public RapportsView()
    {
        var type = new ComboBox
        {
            Width = 270,
            Height = 36,
            Margin = new Thickness(0, 0, 10, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
            ItemsSource = Enum.GetValues<TypeRapport>(),
            SelectedIndex = 0
        };
        type.SelectionChanged += (_, _) => { if (_vm is not null && type.SelectedItem is TypeRapport t) _vm.Type = t; };

        var debut = CreerDatePicker(DateTime.Today.AddDays(-30));
        var fin = CreerDatePicker(DateTime.Today);
        var generer = Bouton("Générer le rapport", true);
        var exporter = Bouton("Exporter CSV", false);

        _grille.SetBinding(ItemsControl.ItemsSourceProperty, new Binding(nameof(RapportsViewModel.Resultat)));

        debut.SelectedDateChanged += (_, _) => { if (_vm is not null && debut.SelectedDate is { } d) _vm.Debut = d; };
        fin.SelectedDateChanged += (_, _) => { if (_vm is not null && fin.SelectedDate is { } d) _vm.Fin = d; };
        generer.Click += async (_, _) => { if (_vm is not null) await _vm.GenererAsyncPublicAsync(); };
        exporter.Click += (_, _) => _vm?.ExporterCommand.Execute(null);

        DataContextChanged += (_, e) => { _vm = e.NewValue as RapportsViewModel; };
        Loaded += async (_, _) =>
        {
            if (_vm is not null && !_chargeInitialEffectue)
            {
                _chargeInitialEffectue = true;
                await _vm.ChargerAsync();
            }
        };

        var titre = new TextBlock { Text = "Rapports", FontSize = 27, FontWeight = FontWeights.Bold, Foreground = Brush("TexteFonce") };
        var sousTitre = new TextBlock { Text = "Produisez les indicateurs d’activité, d’encaissement, de chiffre d’affaires et de performance.", FontSize = 14, Foreground = Brush("TexteSecondaire"), Margin = new Thickness(0, 4, 0, 16) };

        var filtreTitre = new TextBlock { Text = "Paramètres du rapport", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brush("TexteFonce"), Margin = new Thickness(0, 0, 0, 10) };
        var barre = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        barre.Children.Add(type);
        barre.Children.Add(debut);
        barre.Children.Add(fin);
        barre.Children.Add(generer);
        barre.Children.Add(exporter);

        var filtres = new Border
        {
            Background = Brush("OrangeSoftColor"),
            BorderBrush = Brush("BordCarte"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14),
            Margin = new Thickness(0, 0, 0, 18),
            Child = new StackPanel { Children = { filtreTitre, barre } }
        };

        var carte = new Border
        {
            Background = Brush("Surface"),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(14),
            BorderBrush = Brush("BordCarte"),
            BorderThickness = new Thickness(1),
            Child = _grille
        };

        var racine = new DockPanel { Margin = new Thickness(28), Background = Brush("FondColor") };
        DockPanel.SetDock(titre, Dock.Top);
        DockPanel.SetDock(sousTitre, Dock.Top);
        DockPanel.SetDock(filtres, Dock.Top);
        racine.Children.Add(titre);
        racine.Children.Add(sousTitre);
        racine.Children.Add(filtres);
        racine.Children.Add(carte);
        Content = racine;
    }

    private static DatePicker CreerDatePicker(DateTime date) => new()
    {
        Width = 145,
        Height = 36,
        SelectedDate = date,
        Margin = new Thickness(0, 0, 10, 0),
        Padding = new Thickness(6, 4, 6, 4),
        VerticalContentAlignment = VerticalAlignment.Center,
        Background = Brush("Surface"),
        BorderBrush = Brush("BordCarte"),
        BorderThickness = new Thickness(1)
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
        Background = principal ? Brush("NavyLight") : Brush("Surface"),
        Foreground = principal ? Brushes.White : Brush("TexteFonce"),
        BorderBrush = Brush("NavyLight"),
        BorderThickness = new Thickness(1),
        FontWeight = FontWeights.SemiBold,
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
