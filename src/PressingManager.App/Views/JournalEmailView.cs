using System.Windows;
using System.Windows.Controls;
using PressingManager.App.ViewModels;
using PressingManager.Core.Email;

namespace PressingManager.App.Views;

public sealed class JournalEmailView : UserControl
{
    private readonly DataGrid _grille = new() { AutoGenerateColumns = false, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Single };
    private readonly ComboBox _filtre = new() { Width = 170, Margin = new Thickness(0, 0, 8, 0) };
    private JournalEmailViewModel? _vm;

    public JournalEmailView()
    {
        AjouterColonnes();
        _filtre.ItemsSource = new[] { ("Tous", (string?)null), ("En attente", "EN_ATTENTE"), ("Envoyés", "ENVOYE"), ("En échec", "ECHEC") };
        _filtre.DisplayMemberPath = "Item1";
        _filtre.SelectedIndex = 0;
        var actualiser = Bouton("Actualiser");
        var renvoyer = Bouton("Renvoyer l’échec");
        _filtre.SelectionChanged += async (_, _) => { if (_vm is not null && _filtre.SelectedItem is ValueTuple<string, string?> f) { _vm.Statut = f.Item2; await _vm.ChargerAsync(); } };
        actualiser.Click += async (_, _) => { if (_vm is not null) await _vm.ChargerAsync(); };
        renvoyer.Click += async (_, _) => { if (_vm is not null && _grille.SelectedItem is JournalEmailLigne e) await _vm.RenvoyerAsync(e.Id); };
        DataContextChanged += (_, e) => { _vm = e.NewValue as JournalEmailViewModel; if (_vm is not null) { _grille.ItemsSource = _vm.Emails; Loaded += async (_, _) => await _vm.ChargerAsync(); } };
        var barre = new StackPanel { Orientation = Orientation.Horizontal };
        barre.Children.Add(_filtre); barre.Children.Add(actualiser); barre.Children.Add(renvoyer);
        var racine = new DockPanel { Margin = new Thickness(18) };
        DockPanel.SetDock(barre, Dock.Top); racine.Children.Add(barre); racine.Children.Add(_grille); Content = racine;
    }

    private void AjouterColonnes()
    {
        void C(string titre, string chemin) => _grille.Columns.Add(new DataGridTextColumn { Header = titre, Binding = new System.Windows.Data.Binding(chemin) });
        C("N°", nameof(JournalEmailLigne.Id)); C("Type", nameof(JournalEmailLigne.TypeEmail)); C("Destinataire", nameof(JournalEmailLigne.DestinataireEmail));
        C("Statut", nameof(JournalEmailLigne.Statut)); C("Tentatives", nameof(JournalEmailLigne.Tentatives)); C("Créé le", nameof(JournalEmailLigne.CreeLe)); C("Erreur", nameof(JournalEmailLigne.DerniereErreur));
    }

    private static Button Bouton(string texte) => new() { Content = texte, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(10, 5, 10, 5) };
}
