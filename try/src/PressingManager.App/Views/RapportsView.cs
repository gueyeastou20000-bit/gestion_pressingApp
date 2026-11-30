using System.Data;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using PressingManager.App.ViewModels;
using PressingManager.Infrastructure.Rapports;

namespace PressingManager.App.Views;

public sealed class RapportsView : UserControl
{
    private readonly DataGrid _grille = new() { AutoGenerateColumns = true, IsReadOnly = true, Background = Brushes.White, BorderThickness = new Thickness(0), RowHeight = 32 };
    private RapportsViewModel? _vm;

    public RapportsView()
    {
        var type = new ComboBox { Width = 280, Height = 35, Margin = new Thickness(0, 0, 10, 0), ItemsSource = Enum.GetValues<TypeRapport>(), DisplayMemberPath = "" };
        type.SelectionChanged += (_, _) => { if (_vm is not null && type.SelectedItem is TypeRapport t) _vm.Type = t; };
        type.SelectedIndex = 0;
        var debut = DatePicker(DateTime.Today.AddDays(-30));
        var fin = DatePicker(DateTime.Today);
        var generer = Bouton("Générer le rapport", true);
        var exporter = Bouton("Exporter CSV", false);
        _grille.SetBinding(ItemsControl.ItemsSourceProperty, new Binding(nameof(RapportsViewModel.Resultat)));
        debut.SelectedDateChanged += (_, _) => { if (_vm is not null && debut.SelectedDate is { } d) _vm.Debut = d; };
        fin.SelectedDateChanged += (_, _) => { if (_vm is not null && fin.SelectedDate is { } d) _vm.Fin = d; };
        generer.Click += async (_, _) => { if (_vm is not null) await _vm.GenererAsyncPublicAsync(); };
        exporter.Click += (_, _) => _vm?.ExporterCommand.Execute(null);
        DataContextChanged += (_, e) => { _vm = e.NewValue as RapportsViewModel; if (_vm is not null) Loaded += async (_, _) => await _vm.ChargerAsync(); };

        var titre = new TextBlock { Text = "Rapports", FontSize = 27, FontWeight = FontWeights.Bold, Foreground = Brush("#0F2A3F") };
        var sousTitre = new TextBlock { Text = "Produisez les indicateurs d’activité, d’encaissement, de chiffre d’affaires et de performance.", FontSize = 14, Foreground = Brush("#667887"), Margin = new Thickness(0, 5, 0, 20) };
        var filtreTitre = new TextBlock { Text = "Paramètres du rapport", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brush("#14677A"), Margin = new Thickness(0, 0, 0, 8) };
        var barre = new StackPanel { Orientation = Orientation.Horizontal };
        barre.Children.Add(type); barre.Children.Add(debut); barre.Children.Add(fin); barre.Children.Add(generer); barre.Children.Add(exporter);
        var filtres = new Border { Background = Brush("#EAF5F5"), CornerRadius = new CornerRadius(10), Padding = new Thickness(14), Margin = new Thickness(0, 0, 0, 18) };
        var fp = new StackPanel(); fp.Children.Add(filtreTitre); fp.Children.Add(barre); filtres.Child = fp;
        var carte = new Border { Background = Brushes.White, CornerRadius = new CornerRadius(14), Padding = new Thickness(16), BorderBrush = Brush("#E2EAF0"), BorderThickness = new Thickness(1) }; carte.Child = _grille;
        var racine = new DockPanel { Margin = new Thickness(28), Background = Brush("#F4F7FA") };
        DockPanel.SetDock(titre, Dock.Top); DockPanel.SetDock(sousTitre, Dock.Top); Dock.SetDock(filtres, Dock.Top); racine.Children.Add(titre); racine.Children.Add(sousTitre); racine.Children.Add(filtres); racine.Children.Add(carte); Content = racine;
    }

    private static DatePicker DatePicker(DateTime date) => new() { Width = 145, Height = 35, SelectedDate = date, Margin = new Thickness(0, 0, 10, 0), Padding = new Thickness(5) };
    private static Button Bouton(string texte, bool principal) => new() { Content = texte, Height = 35, Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 0, 10, 0), Background = principal ? Brush("#14677A") : Brushes.White, Foreground = principal ? Brushes.White : Brush("#14677A"), BorderBrush = Brush("#14677A"), BorderThickness = new Thickness(1), FontWeight = FontWeights.SemiBold };
    private static SolidColorBrush Brush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
}
