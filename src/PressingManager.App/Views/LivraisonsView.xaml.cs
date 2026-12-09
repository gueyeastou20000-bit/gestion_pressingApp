using System.Windows;
using System.Windows.Controls;
using PressingManager.App.ViewModels;
using PressingManager.Core.Email;
using PressingManager.Core.Livraisons;

namespace PressingManager.App.Views;

public partial class LivraisonsView : UserControl
{
    private LivraisonsViewModel? _vm;
    private bool _demandePreselectionLancee;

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
        Loaded += (_, _) =>
        {
            if (!_demandePreselectionLancee && _vm?.CommandePreselectionneeId is not null)
            {
                _demandePreselectionLancee = true;
                Demander_Click(this, new RoutedEventArgs());
            }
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
            if (commandes.Count == 0)
            {
                MessageBox.Show("Aucune commande terminée et non encore livrée n’est disponible.", "Livraisons");
                return;
            }
            if (zones.Count == 0)
            {
                MessageBox.Show("Aucune zone de livraison active n’est configurée. Ajoutez une zone et un tarif courant avant de demander une livraison.", "Livraisons");
                return;
            }

            var commande = _vm.CommandePreselectionneeId is { } preselectionnee
                ? commandes.FirstOrDefault(c => c.Id == preselectionnee) ?? Choisir("Choisir une commande", commandes, c => c.Libelle)
                : Choisir("Choisir une commande", commandes, c => c.Libelle);
            if (commande is null) return;
            var zonesDisponibles = zones.Where(z => z.Devise == commande.Devise).ToList();
            if (zonesDisponibles.Count == 0)
            {
                MessageBox.Show("Aucune zone avec un tarif dans la devise de cette commande.", "Livraisons");
                return;
            }
            var zone = Choisir("Choisir une zone", zonesDisponibles, z =>
                $"{z.Libelle} · {(z.Prix is null ? "tarif absent" : z.Prix.Value.ToString("N0") + " " + z.Devise)}");
            if (zone is null) return;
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
            var livreur = Choisir("Choisir un livreur", livreurs, l => l.Nom);
            if (livreur is null) return;
            var resultat = await _vm.Service.AssignerAsync(ligne.Id, livreur.Id);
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
                "Code de confirmation à 6 chiffres communiqué par le client",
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

    private async void ConfirmerTournee_Click(object sender, RoutedEventArgs e)
    {
        if (_vm is null || !_vm.EstLivreur || TourneeGrille.SelectedItem is not LivraisonTournee ligne) return;
        var code = SaisieDialog.Demander("Confirmation de livraison",
            $"Code à 6 chiffres pour la commande {ligne.NumeroCommande}", "", obligatoire: true);
        if (code is null) return;
        await ConfirmerLivreurAsync(ligne.LivraisonId, code);
    }

    private async void ScannerQr_Click(object sender, RoutedEventArgs e)
    {
        if (_vm is null || !_vm.EstLivreur) return;
        var contenu = SaisieDialog.Demander("Scanner le QR",
            "Scannez le QR avec un lecteur USB/Bluetooth ou collez son contenu PMLIV|id|code.",
            "PMLIV|", obligatoire: true);
        if (contenu is null) return;
        if (!LivraisonQr.TryAnalyser(contenu, out var livraisonId, out var code))
        {
            MessageBox.Show("QR invalide. Le format attendu est PMLIV|id_livraison|code.", "Livraisons",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (_vm.Tournee.All(x => x.LivraisonId != livraisonId))
        {
            MessageBox.Show("Cette livraison ne figure pas dans votre tournée du jour.", "Livraisons",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        await ConfirmerLivreurAsync(livraisonId, code);
    }

    private async Task ConfirmerLivreurAsync(long livraisonId, string code)
    {
        if (_vm is null) return;
        var nom = SaisieDialog.Demander("Réceptionnaire",
            "Nom de la personne qui réceptionne", obligatoire: true);
        if (nom is null) return;
        try
        {
            var resultat = await _vm.Service.ConfirmerAsync(livraisonId, code, null, nom, false, null);
            MessageBox.Show(resultat.Message, "Livraisons");
            if (resultat.Succes) await _vm.ChargerTourneeAsync();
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

    private static T? Choisir<T>(string titre, IReadOnlyList<T> options, Func<T, string> libelle) where T : class
    {
        var liste = new ComboBox { DisplayMemberPath = nameof(OptionAffichee<T>.Libelle),
            Height = 38, Margin = new Thickness(0, 10, 0, 0), SelectedIndex = 0 };
        var affichees = options.Select(o => new OptionAffichee<T>(o, libelle(o))).ToList();
        liste.ItemsSource = affichees;
        var fenetre = new Window { Title = titre, Width = 460, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = Application.Current.MainWindow,
            ResizeMode = ResizeMode.NoResize, Background = (System.Windows.Media.SolidColorBrush)System.Windows.Application.Current.FindResource("Surface"),
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI"), ShowInTaskbar = false };
        var ok = new Button { Content = "Continuer", IsDefault = true, Width = 120, Height = 38,
            Margin = new Thickness(0, 16, 0, 0), Background = new System.Windows.Media.SolidColorBrush(
                (System.Windows.Media.Color)((System.Windows.Media.SolidColorBrush)System.Windows.Application.Current.FindResource("Orange")).Color),
            Foreground = (System.Windows.Media.SolidColorBrush)System.Windows.Application.Current.FindResource("Surface"), BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Right };
        ok.Click += (_, _) => fenetre.DialogResult = true;
        var panneau = new StackPanel { Margin = new Thickness(22) };
        panneau.Children.Add(new TextBlock { Text = titre, FontSize = 19, FontWeight = FontWeights.SemiBold,
            Foreground = new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)((System.Windows.Media.SolidColorBrush)System.Windows.Application.Current.FindResource("TexteFonce")).Color) });
        panneau.Children.Add(liste);
        panneau.Children.Add(ok);
        fenetre.Content = panneau;
        return fenetre.ShowDialog() == true && liste.SelectedItem is OptionAffichee<T> selection ? selection.Valeur : null;
    }

    private sealed record OptionAffichee<T>(T Valeur, string Libelle);
}
