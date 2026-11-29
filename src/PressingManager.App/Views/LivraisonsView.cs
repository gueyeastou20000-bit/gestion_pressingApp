using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using PressingManager.Core.Livraisons;

namespace PressingManager.App.Views;

/// <summary>
/// Écran des livraisons (CDC §4.9) : liste, nouvelle livraison, affectation d'un livreur, confirmation par QR ou code.
/// Contrôle autonome : il ne connaît ni sa fenêtre ni la connexion à la base, il reçoit un ServiceLivraisons
/// (qui porte les droits). Il se place tel quel dans LivraisonsWindow, ou plus tard dans le tableau de bord.
/// Scan : un lecteur de QR (USB ou intégré à la tablette) qui « tape » le contenu suivi de Entrée dans la zone de scan.
/// </summary>
public sealed class LivraisonsView : UserControl
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    private sealed record Filtre(string Libelle, string? Valeur);
    private sealed record Ligne(
        long Id, string Commande, string Client, string Zone, string Adresse, string Livreur,
        string Statut, string Prix, string Essais, string RecuPar, string Date, LivraisonLigne Source);

    private static readonly Filtre[] Filtres =
    {
        new("Toutes", null),
        new("À assigner", StatutsLivraison.Demandee),
        new("En cours", StatutsLivraison.Assignee),
        new("Livrées", StatutsLivraison.Livree),
        new("Non livrées", StatutsLivraison.NonLivree),
    };

    private ServiceLivraisons? _service;
    private long _entrepriseId;

    private readonly ComboBox _filtre = new() { Width = 150, ItemsSource = Filtres, DisplayMemberPath = nameof(Filtre.Libelle), SelectedIndex = 0 };
    private readonly Button _actualiser = Ui.Bouton("Actualiser");
    private readonly Button _nouvelle = Ui.Bouton("Nouvelle livraison");
    private readonly Button _assigner = Ui.Bouton("Affecter un livreur");
    private readonly Button _confirmer = Ui.Bouton("Confirmer la remise");
    private readonly Button _annuler = Ui.Bouton("Annuler livraison");
    private readonly StackPanel _barreScan = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBox _scan = new()
    {
        Width = 230,
        ToolTip = "Placez le curseur ici puis scannez le QR code du client (le lecteur valide avec Entrée).",
    };
    private readonly TextBlock _message = new() { Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly DataGrid _grille = new()
    {
        AutoGenerateColumns = false, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Single,
        Margin = new Thickness(0, 8, 0, 0), HeadersVisibility = DataGridHeadersVisibility.Column,
    };

    private IReadOnlyList<LivraisonLigne> _lignes = Array.Empty<LivraisonLigne>();

    public LivraisonsView()
    {
        Language = XmlLanguage.GetLanguage("fr-FR");
        ConstruireInterface();

        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is ViewModels.LivraisonsViewModel vm)
            {
                Initialiser(vm.Service, vm.EntrepriseId);
            }
        };

        Loaded += async (_, _) =>
        {
            if (_service is not null)
                await ExecuterAsync(ChargerAsync);
        };
    }

    public LivraisonsView(ServiceLivraisons service, long entrepriseId) : this()
    {
        Initialiser(service, entrepriseId);
    }

    public void Initialiser(ServiceLivraisons service, long entrepriseId)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _entrepriseId = entrepriseId;

        _nouvelle.Visibility = service.Droits.Demander ? Visibility.Visible : Visibility.Collapsed;
        _assigner.Visibility = service.Droits.Affecter ? Visibility.Visible : Visibility.Collapsed;
        _confirmer.Visibility = service.Droits.Confirmer ? Visibility.Visible : Visibility.Collapsed;
        _barreScan.Visibility = service.Droits.Confirmer ? Visibility.Visible : Visibility.Collapsed;
        _scan.IsEnabled = service.Droits.Confirmer;

        MettreAJourBoutons();

        if (IsLoaded)
        {
            _ = ExecuterAsync(ChargerAsync);
        }
    }

    private void ConstruireInterface()
    {
        ConstruireColonnes();

        _barreScan.Visibility = Visibility.Collapsed;

        var barre = new StackPanel { Orientation = Orientation.Horizontal };
        barre.Children.Add(_filtre);
        barre.Children.Add(_actualiser);
        barre.Children.Add(_nouvelle);
        barre.Children.Add(_assigner);
        barre.Children.Add(_confirmer);
        barre.Children.Add(_annuler);

        _barreScan.Children.Add(new TextBlock { Text = "Scan du QR :", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        _barreScan.Children.Add(_scan);

        var racine = new DockPanel { Margin = new Thickness(16) };
        var haut = new StackPanel();
        haut.Children.Add(barre);
        haut.Children.Add(_barreScan);
        haut.Children.Add(_message);
        DockPanel.SetDock(haut, Dock.Top);
        racine.Children.Add(haut);
        racine.Children.Add(_grille);
        Content = racine;

        _filtre.SelectionChanged += async (_, _) => await ExecuterAsync(ChargerAsync);
        _actualiser.Click += async (_, _) => await ExecuterAsync(ChargerAsync);
        _nouvelle.Click += async (_, _) => await ExecuterAsync(NouvelleAsync);
        _assigner.Click += async (_, _) => await ExecuterAsync(AssignerAsync);
        _confirmer.Click += async (_, _) => await ExecuterAsync(ConfirmerSelectionAsync);
        _annuler.Click += async (_, _) => await ExecuterAsync(AnnulerSelectionAsync);
        _grille.SelectionChanged += (_, _) => MettreAJourBoutons();
        _scan.KeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            var contenu = _scan.Text;
            _scan.Clear();   // le contenu du QR porte le code : on ne le garde pas à l'écran
            await ExecuterAsync(() => TraiterScanAsync(contenu));
        };

        MettreAJourBoutons();
    }

    private void ConstruireColonnes()
    {
        void Col(string titre, string chemin, bool aDroite = false)
        {
            var colonne = new DataGridTextColumn { Header = titre, Binding = new Binding(chemin) };
            if (aDroite)
            {
                var style = new Style(typeof(TextBlock));
                style.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));
                colonne.ElementStyle = style;
            }
            _grille.Columns.Add(colonne);
        }
        Col("N°", nameof(Ligne.Id));
        Col("Commande", nameof(Ligne.Commande));
        Col("Client", nameof(Ligne.Client));
        Col("Zone", nameof(Ligne.Zone));
        Col("Adresse", nameof(Ligne.Adresse));
        Col("Livreur", nameof(Ligne.Livreur));
        Col("Statut", nameof(Ligne.Statut));
        Col("Frais", nameof(Ligne.Prix), aDroite: true);
        Col("Essais", nameof(Ligne.Essais), aDroite: true);
        Col("Reçu par", nameof(Ligne.RecuPar));
        Col("Date", nameof(Ligne.Date));
    }

    private async Task ChargerAsync()
    {
        if (_service is null) return;
        var statut = (_filtre.SelectedItem as Filtre)?.Valeur;
        _lignes = await _service.ListerAsync(_entrepriseId, statut);
        _grille.ItemsSource = _lignes.Select(Convertir).ToList();
        MettreAJourBoutons();
    }

    private static Ligne Convertir(LivraisonLigne l) => new(
        l.Id, l.NumeroCommande, l.Client, l.Zone, l.Adresse, l.Livreur ?? "-",
        StatutsLivraison.Libelle(l.Statut) + (l.MotifRemiseSolde is null ? "" : " (solde impayé)"),
        $"{l.Prix.ToString("N0", Fr)} {l.Devise}",
        l.Tentatives > 0 ? l.Tentatives.ToString(Fr) : "",
        l.NomReceptionnaire ?? "",
        l.DateReference.ToLocalTime().ToString("dd/MM/yyyy HH:mm", Fr),
        l);

    private void MettreAJourBoutons()
    {
        var statut = (_grille.SelectedItem as Ligne)?.Source.Statut;
        _assigner.IsEnabled = statut is StatutsLivraison.Demandee or StatutsLivraison.Assignee;
        _confirmer.IsEnabled = statut == StatutsLivraison.Assignee;
        _annuler.IsEnabled = statut is StatutsLivraison.Demandee or StatutsLivraison.Assignee or StatutsLivraison.NonLivree;
    }

    private async Task AnnulerSelectionAsync()
    {
        if (_service is null || _grille.SelectedItem is not Ligne ligne) return;
        var fenetre = new AnnulationLivraisonWindow(_service, ligne.Id, $"{ligne.Commande} - {ligne.Client}")
        {
            Owner = Window.GetWindow(this)
        };
        if (fenetre.ShowDialog() == true)
        {
            Info("Livraison annulée.", false);
            await ChargerAsync();
        }
    }

    private async Task NouvelleAsync()
    {
        if (_service is null) return;
        var commandes = await _service.CommandesLivrablesAsync(_entrepriseId);
        var zones = await _service.ZonesAsync(_entrepriseId);
        if (commandes.Count == 0) { Info("Aucune commande ne peut être livrée à domicile actuellement.", false); return; }
        if (zones.Count == 0) { Info("Aucune zone de livraison n'est définie pour cette entreprise.", true); return; }

        var fenetre = new DemandeLivraisonWindow(_service, commandes, zones) { Owner = Window.GetWindow(this) };
        if (fenetre.ShowDialog() == true)
        {
            Info("Livraison créée. Affectez maintenant un livreur.", false);
            await ChargerAsync();
        }
    }

    private async Task AssignerAsync()
    {
        if (_service is null || _grille.SelectedItem is not Ligne ligne) return;
        var livreurs = await _service.LivreursAsync(_entrepriseId);
        if (livreurs.Count == 0) { Info("Aucun livreur actif : ajoutez-en un d'abord.", true); return; }

        var fenetre = new AssignationWindow(_service, ligne.Source, livreurs) { Owner = Window.GetWindow(this) };
        if (fenetre.ShowDialog() == true)
        {
            Info("Livreur affecté.", false);
            await ChargerAsync();
        }
    }

    private Task ConfirmerSelectionAsync()
    {
        if (_grille.SelectedItem is not Ligne ligne) return Task.CompletedTask;
        return OuvrirConfirmationAsync(ligne.Id, $"{ligne.Commande} - {ligne.Client}", null);
    }

    private async Task TraiterScanAsync(string contenu)
    {
        if (_service is null) return;
        var scan = ServiceLivraisons.AnalyserScan(contenu);
        if (scan is null)
        {
            Info("QR non reconnu : ce n'est pas un QR de livraison Pressing Manager.", true);
            return;
        }
        var (id, code) = scan.Value;
        var connue = _lignes.FirstOrDefault(l => l.Id == id);
        var libelle = connue is null ? $"Livraison n° {id}" : $"{connue.NumeroCommande} - {connue.Client}";
        await OuvrirConfirmationAsync(id, libelle, code);
    }

    private async Task OuvrirConfirmationAsync(long livraisonId, string libelle, string? code)
    {
        if (_service is null) return;
        var fenetre = new ConfirmationWindow(_service, livraisonId, libelle, code) { Owner = Window.GetWindow(this) };
        if (fenetre.ShowDialog() == true)
        {
            Info(fenetre.MessageResultat ?? "Livraison confirmée.", false);
            await ChargerAsync();
        }
    }

    private async Task ExecuterAsync(Func<Task> action)
    {
        try { await action(); }
        catch (Exception ex) { Info(Ui.Texte(ex), true); }
    }

    private void Info(string texte, bool erreur)
    {
        _message.Text = texte;
        _message.Foreground = erreur ? System.Windows.Media.Brushes.Firebrick : System.Windows.Media.Brushes.DarkGreen;
    }
}
