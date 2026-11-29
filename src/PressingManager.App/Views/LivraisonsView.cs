using System.Windows;
using System.Windows.Controls;
using PressingManager.App.ViewModels;
using PressingManager.Core.Livraisons;

namespace PressingManager.App.Views;

public sealed class LivraisonsView : UserControl
{
    private readonly DataGrid _grille = new() { AutoGenerateColumns = false, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Single };
    private readonly ComboBox _filtre = new() { Width = 160, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBlock _message = new() { Margin = new Thickness(0, 8, 0, 8), TextWrapping = TextWrapping.Wrap };
    private LivraisonsViewModel? _vm;

    public LivraisonsView()
    {
        ConstruireColonnes();
        _filtre.ItemsSource = new[] { ("Toutes", (string?)null), ("À assigner", StatutsLivraison.Demandee),
            ("En cours", StatutsLivraison.Assignee), ("Livrées", StatutsLivraison.Livree), ("Non livrées", StatutsLivraison.NonLivree) };
        _filtre.DisplayMemberPath = "Item1";
        _filtre.SelectedIndex = 0;
        var actualiser = Bouton("Actualiser");
        var demander = Bouton("Nouvelle livraison");
        var affecter = Bouton("Affecter");
        var confirmer = Bouton("Confirmer");
        var annuler = Bouton("Annuler");
        actualiser.Click += async (_, _) => { if (_vm is not null) await _vm.ActualiserAsync(); };
        _filtre.SelectionChanged += async (_, _) => { if (_vm is not null && _filtre.SelectedItem is ValueTuple<string, string?> f) { _vm.StatutFiltre = f.Item2; await _vm.ActualiserAsync(); } };
        demander.Click += async (_, _) => await DemanderAsync();
        affecter.Click += async (_, _) => await AffecterAsync();
        confirmer.Click += async (_, _) => await ConfirmerAsync();
        annuler.Click += async (_, _) => await AnnulerAsync();
        _grille.SelectionChanged += (_, _) => { affecter.IsEnabled = _grille.SelectedItem is LivraisonLigne; confirmer.IsEnabled = _grille.SelectedItem is LivraisonLigne; annuler.IsEnabled = _grille.SelectedItem is LivraisonLigne; };
        DataContextChanged += (_, e) => { _vm = e.NewValue as LivraisonsViewModel; if (_vm is not null) { _grille.ItemsSource = _vm.Livraisons; Loaded += async (_, _) => await _vm.ChargerAsync(); } };
        var barre = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var element in new UIElement[] { _filtre, actualiser, demander, affecter, confirmer, annuler }) barre.Children.Add(element);
        var racine = new DockPanel { Margin = new Thickness(18) };
        DockPanel.SetDock(barre, Dock.Top); racine.Children.Add(barre); DockPanel.SetDock(_message, Dock.Top); racine.Children.Add(_message); racine.Children.Add(_grille); Content = racine;
    }

    private void ConstruireColonnes()
    {
        void C(string titre, string chemin) => _grille.Columns.Add(new DataGridTextColumn { Header = titre, Binding = new System.Windows.Data.Binding(chemin) });
        C("N°", nameof(LivraisonLigne.Id)); C("Commande", nameof(LivraisonLigne.NumeroCommande)); C("Client", nameof(LivraisonLigne.Client));
        C("Zone", nameof(LivraisonLigne.Zone)); C("Adresse", nameof(LivraisonLigne.Adresse)); C("Livreur", nameof(LivraisonLigne.Livreur));
        C("Statut", nameof(LivraisonLigne.Statut)); C("Frais", nameof(LivraisonLigne.Prix)); C("Réceptionnaire", nameof(LivraisonLigne.NomReceptionnaire));
    }

    private static Button Bouton(string texte) => new() { Content = texte, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(10, 5, 10, 5) };
    private LivraisonLigne? Selection => _grille.SelectedItem as LivraisonLigne;

    private async Task DemanderAsync()
    {
        if (_vm is null) return;
        var commandes = await _vm.Service.CommandesLivrablesAsync(); var zones = await _vm.Service.ZonesAsync();
        if (commandes.Count == 0 || zones.Count == 0) { MessageBox.Show("Aucune commande ou zone disponible.", "Livraisons"); return; }
        var c = commandes[0]; var adresse = SaisieDialog.Demander("Adresse", $"Adresse pour {c.Libelle}", c.AdresseClient ?? "", true, true); if (adresse is null) return;
        await _vm.Service.DemanderAsync(c.Id, zones[0].Id, adresse); await _vm.ActualiserAsync();
    }

    private async Task AffecterAsync()
    {
        if (_vm is null || Selection is null) return;
        var livreurs = await _vm.Service.LivreursAsync(); if (livreurs.Count == 0) { MessageBox.Show("Aucun livreur actif."); return; }
        var resultat = await _vm.Service.AssignerAsync(Selection.Id, livreurs[0].Id); MessageBox.Show(resultat.Message, "Livraisons"); await _vm.ActualiserAsync();
    }

    private async Task ConfirmerAsync()
    {
        if (_vm is null || Selection is null) return;
        var code = SaisieDialog.Demander("Confirmation", "Code à 6 chiffres (laisser vide si signature non disponible)", "", false); if (code is null) return;
        var nom = SaisieDialog.Demander("Réceptionnaire", "Nom de la personne qui réceptionne"); if (nom is null) return;
        var resultat = await _vm.Service.ConfirmerAsync(Selection.Id, code, null, nom, false, null);
        MessageBox.Show(resultat.Message, "Livraisons"); if (resultat.Succes) await _vm.ActualiserAsync();
    }

    private async Task AnnulerAsync()
    {
        if (_vm is null || Selection is null) return;
        var motif = SaisieDialog.Demander("Annulation", "Motif obligatoire", "", true, true); if (motif is null) return;
        await _vm.Service.AnnulerAsync(Selection.Id, motif); await _vm.ActualiserAsync();
    }
}
