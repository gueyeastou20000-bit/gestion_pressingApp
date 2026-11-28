using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using PressingManager.Core.Reporting;

namespace PressingManager.App.Views;

/// <summary>Tableau de bord, construit en C# pur (sans XAML).</summary>
public sealed class DashboardView : UserControl
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    private readonly TableauBordService _service;
    private readonly long _entrepriseId;
    private readonly TimeZoneInfo _fuseau = TimeZoneInfo.Local;

    private readonly ComboBox _typePeriode = new() { Width = 130, ItemsSource = new[] { "Jour", "Semaine", "Mois", "Personnalisée" }, SelectedIndex = 0 };
    private readonly DatePicker _du = new() { SelectedDate = DateTime.Today, Width = 120 };
    private readonly DatePicker _au = new() { SelectedDate = DateTime.Today, Width = 120 };
    private readonly Button _actualiser = new() { Content = "Actualiser", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(12, 0, 0, 0) };
    private readonly TextBlock _libelle = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 8) };
    private readonly TextBlock _erreur = new() { Foreground = System.Windows.Media.Brushes.Firebrick, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private readonly StackPanel _cartes = new();
    private readonly DataGrid _grille = new() { AutoGenerateColumns = false, IsReadOnly = true, Margin = new Thickness(0, 12, 0, 0), HeadersVisibility = DataGridHeadersVisibility.Column };

    public DashboardView(TableauBordService service, long entrepriseId)
    {
        _service = service;
        _entrepriseId = entrepriseId;

        ConstruireGrille();

        var barre = new StackPanel { Orientation = Orientation.Horizontal };
        barre.Children.Add(_typePeriode);
        barre.Children.Add(new TextBlock { Text = "du", Margin = new Thickness(12, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        barre.Children.Add(_du);
        barre.Children.Add(new TextBlock { Text = "au", Margin = new Thickness(12, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        barre.Children.Add(_au);
        barre.Children.Add(_actualiser);

        var racine = new StackPanel { Margin = new Thickness(16) };
        racine.Children.Add(barre);
        racine.Children.Add(_libelle);
        racine.Children.Add(_erreur);
        racine.Children.Add(_cartes);
        racine.Children.Add(_grille);
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = racine };

        _actualiser.Click += async (_, _) => await ChargerAsync();
        _typePeriode.SelectionChanged += (_, _) =>
            _au.IsEnabled = _du.IsEnabled = (string?)_typePeriode.SelectedItem is "Personnalisée";
        _du.IsEnabled = _au.IsEnabled = false;
        Loaded += async (_, _) => await ChargerAsync();
    }

    private void ConstruireGrille()
    {
        void Col(string titre, string chemin, string? format = null)
        {
            var b = new System.Windows.Data.Binding(chemin) { StringFormat = format, ConverterCulture = Fr };
            _grille.Columns.Add(new DataGridTextColumn { Header = titre, Binding = b });
        }
        Col("Agence", nameof(LigneTableauBord.AgenceNom));
        Col("Devise", nameof(LigneTableauBord.DeviseCode));
        Col("Commandes (période)", nameof(LigneTableauBord.NbCommandesPeriode));
        Col("En attente", nameof(LigneTableauBord.NbEnAttente));
        Col("En traitement", nameof(LigneTableauBord.NbEnTraitement));
        Col("Terminées (non récupérées)", nameof(LigneTableauBord.NbTerminees));
        Col("En retard", nameof(LigneTableauBord.NbEnRetard));
        Col("Chiffre d'affaires", nameof(LigneTableauBord.ChiffreAffaires), "N0");
        Col("Encaissé net", nameof(LigneTableauBord.EncaisseNet), "N0");
        Col("Reste à percevoir", nameof(LigneTableauBord.SoldeAPercevoir), "N0");
    }

    private PeriodeRapport ConstruirePeriode()
    {
        var aujourdhui = DateOnly.FromDateTime(DateTime.Today);
        return (string?)_typePeriode.SelectedItem switch
        {
            "Semaine" => PeriodeRapport.Semaine(aujourdhui, _fuseau),
            "Mois" => PeriodeRapport.Mois(aujourdhui.Year, aujourdhui.Month, _fuseau),
            "Personnalisée" => PeriodeRapport.Personnalisee(
                DateOnly.FromDateTime(_du.SelectedDate ?? DateTime.Today),
                DateOnly.FromDateTime(_au.SelectedDate ?? DateTime.Today), _fuseau),
            _ => PeriodeRapport.Jour(aujourdhui, _fuseau),
        };
    }

    private async Task ChargerAsync()
    {
        _actualiser.IsEnabled = false;
        _erreur.Visibility = Visibility.Collapsed;
        try
        {
            var resultat = await _service.ChargerAsync(_entrepriseId, ConstruirePeriode());
            _libelle.Text = resultat.Periode.Libelle;
            _grille.ItemsSource = resultat.Lignes;
            AfficherCartes(resultat.TotauxParDevise);
        }
        catch (Exception ex)
        {
            // Les erreurs métier PostgreSQL arrivent déjà en français dans ex.Message.
            _erreur.Text = "Impossible de charger le tableau de bord : " + ex.Message;
            _erreur.Visibility = Visibility.Visible;
        }
        finally
        {
            _actualiser.IsEnabled = true;
        }
    }

    private void AfficherCartes(IReadOnlyList<TotauxDevise> totaux)
    {
        _cartes.Children.Clear();
        if (totaux.Count == 0)
        {
            _cartes.Children.Add(new TextBlock { Text = "Aucune donnée pour cette période.", FontStyle = FontStyles.Italic });
            return;
        }
        foreach (var t in totaux)
        {
            var titre = new TextBlock { Text = $"Devise : {t.DeviseCode}", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 4, 0, 4) };
            var ligne = new WrapPanel();
            ligne.Children.Add(Carte("Commandes", t.NbCommandesPeriode.ToString(Fr)));
            ligne.Children.Add(Carte("En attente", t.NbEnAttente.ToString(Fr)));
            ligne.Children.Add(Carte("En traitement", t.NbEnTraitement.ToString(Fr)));
            ligne.Children.Add(Carte("Terminées (non récupérées)", t.NbTerminees.ToString(Fr)));
            ligne.Children.Add(Carte("En retard", t.NbEnRetard.ToString(Fr)));
            ligne.Children.Add(Carte("Chiffre d'affaires", t.ChiffreAffaires.ToString("N0", Fr)));
            ligne.Children.Add(Carte("Encaissé net", t.EncaisseNet.ToString("N0", Fr)));
            ligne.Children.Add(Carte("Reste à percevoir", t.SoldeAPercevoir.ToString("N0", Fr)));
            _cartes.Children.Add(titre);
            _cartes.Children.Add(ligne);
        }
    }

    private static Border Carte(string titre, string valeur)
    {
        var contenu = new StackPanel();
        contenu.Children.Add(new TextBlock { Text = titre, FontSize = 11, Opacity = 0.7, TextWrapping = TextWrapping.Wrap });
        contenu.Children.Add(new TextBlock { Text = valeur, FontSize = 22, FontWeight = FontWeights.SemiBold });
        return new Border
        {
            Width = 150, MinHeight = 64, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(10),
            BorderBrush = System.Windows.Media.Brushes.LightGray, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6), Child = contenu,
        };
    }
}
