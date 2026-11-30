using System.Windows;
using System.Windows.Controls;
using PressingManager.App.ViewModels;
using PressingManager.Core.Livraisons;

namespace PressingManager.App.Views;

public partial class LivraisonsView : UserControl
{
    private LivraisonsViewModel? _vm;

    public LivraisonsView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            _vm = e.NewValue as LivraisonsViewModel;
            if (_vm is null) return;
            Visibility Demander() => _vm.PeutDemander ? Visibility.Visible : Visibility.Collapsed;
            Visibility Affecter() => _vm.PeutAffecter ? Visibility.Visible : Visibility.Collapsed;
            Visibility Executer() => _vm.PeutExecuter ? Visibility.Visible : Visibility.Collapsed;
            DemanderButton.Visibility = Demander();
            AffecterButton.Visibility = Affecter();
            ConfirmerButton.Visibility = Executer();
            AnnulerButton.Visibility = _vm.PeutAnnuler ? Visibility.Visible : Visibility.Collapsed;
        };
    }

    private async void FiltreStatut_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_vm is null || FiltreStatut.SelectedItem is not ComboBoxItem item) return;
        _vm.StatutFiltre = item.Tag as string;
        await _vm.ActualiserAsync();
    }

    private async void Demander_Click(object sender, RoutedEventArgs e)
    {
        if (_vm is null || !_vm.PeutDemander) return;
        try
        {
            var commandes = await _vm.Service.CommandesLivrablesAsync();
            var zones = await _vm.Service.ZonesAsync();
            if (commandes.Count == 0 || zones.Count == 0)
            {
                MessageBox.Show("Aucune commande ou zone disponible.", "Livraisons");
                return;
            }

            var commande = commandes[0];
            var zone = zones[0];
            var adresse = SaisieDialog.Demander("Adresse",
                $"Adresse pour {commande.Libelle} (zone : {zone.Libelle})",
                commande.AdresseClient ?? "", obligatoire: true);
            if (adresse is null) return;

            await _vm.Service.DemanderAsync(commande.Id, zone.Id, adresse);
            await _vm.ActualiserAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show("Impossible de créer la livraison : " + ex.Message, "Livraisons",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void Affecter_Click(object sender, RoutedEventArgs e)
    {
        if (_vm is null || !_vm.PeutAffecter || Grille.SelectedItem is not LivraisonLigne ligne) return;
        try
        {
            var livreurs = await _vm.Service.LivreursAsync();
            if (livreurs.Count == 0)
            {
                MessageBox.Show("Aucun livreur actif.", "Livraisons");
                return;
            }
            var resultat = await _vm.Service.AssignerAsync(ligne.Id, livreurs[0].Id);
            MessageBox.Show(resultat.Message, "Livraisons");
            await _vm.ActualiserAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show("Impossible d'affecter : " + ex.Message, "Livraisons",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void Confirmer_Click(object sender, RoutedEventArgs e)
    {
        if (_vm is null || !_vm.PeutExecuter || Grille.SelectedItem is not LivraisonLigne ligne) return;
        try
        {
            var code = SaisieDialog.Demander("Confirmation",
                "Code à 6 chiffres communiqué par le client (laisser vide si signature non disponible)",
                "", obligatoire: false);
            if (code is null) return;

            var nom = SaisieDialog.Demander("Réceptionnaire",
                "Nom de la personne qui réceptionne", obligatoire: true);
            if (nom is null) return;

            var resultat = await _vm.Service.ConfirmerAsync(ligne.Id, code, null, nom, false, null);
            MessageBox.Show(resultat.Message, "Livraisons");
            if (resultat.Succes) await _vm.ActualiserAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show("Impossible de confirmer : " + ex.Message, "Livraisons",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void Annuler_Click(object sender, RoutedEventArgs e)
    {
        if (_vm is null || !_vm.PeutAnnuler || Grille.SelectedItem is not LivraisonLigne ligne) return;
        try
        {
            var motif = SaisieDialog.Demander("Annulation",
                "Motif obligatoire de l'annulation", obligatoire: true);
            if (motif is null) return;

            await _vm.Service.AnnulerAsync(ligne.Id, motif);
            await _vm.ActualiserAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show("Impossible d'annuler : " + ex.Message, "Livraisons",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
