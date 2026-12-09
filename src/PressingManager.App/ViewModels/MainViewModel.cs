using System.Windows;
using PressingManager.App.Common;
using PressingManager.App.Services;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Notifications;
using System.Windows.Media;

namespace PressingManager.App.ViewModels;

public sealed record NavItem(string Key, string Label)
{
    public Geometry Icon => PressingManager.App.Services.SvgIcones.Obtenir(Key);
}

/// <summary>Écran provisoire pour les modules pas encore développés.</summary>
public class PlaceholderViewModel : ViewModelBase
{
    public PlaceholderViewModel(string title) => Title = title;
    public string Title { get; }
}

/// <summary>
/// Fenêtre principale : menu de gauche (selon les droits de l'agence de travail), écran affiché à droite,
/// compteur d'alertes. Les écrans s'ouvrent les uns les autres par OuvrirNouvelleCommande / OuvrirCommande.
/// </summary>
public class MainViewModel : ViewModelBase
{
    private readonly DashboardViewModel _dashboard;
    private readonly SurveillanceNotifications _surveillance;
    private ViewModelBase _currentView;
    private NavItem? _selectedNav;
    private NavItem[] _navItems = Array.Empty<NavItem>();
    private int _alertes;
    private bool _menuReplie;

    public MainViewModel()
    {
        _dashboard = new DashboardViewModel(SessionApp.Utilisateur!);
        _dashboard.PeriodChanged += periode => _ = ChargerTableauDeBordAsync();
        _currentView = _dashboard;
        _menuReplie = PreferenceInterface.MenuReplie(SessionApp.Utilisateur!.UserId);

        _surveillance = new SurveillanceNotifications(SessionApp.Notifications);
        _surveillance.NombreNonLuesChange += n => Application.Current?.Dispatcher.Invoke(() => Alertes = n);
        _surveillance.ErreurSurvenue += _ => { };

        ChangerAgenceCommand = new RelayCommand(ChangerAgenceAsync);
        BasculerMenuCommand = new RelayCommand(() => MenuReplie = !MenuReplie);
        OuvrirProductionCommand = new RelayCommand(() => NaviguerVers("production"), () => NavItems.Any(n => n.Key == "production"));
        OuvrirPaiementsCommand = new RelayCommand(() => NaviguerVers("paiements"), () => NavItems.Any(n => n.Key == "paiements"));
        OuvrirCaisseCommand = new RelayCommand(() => NaviguerVers("caisse"), () => NavItems.Any(n => n.Key == "caisse"));
        ConstruireMenu();
        if (SessionApp.Contexte?.EntrepriseId is not null) _surveillance.Demarrer();
        _ = ChargerTableauDeBordAsync();
    }

    public string FullName => SessionApp.NomComplet;
    public string AgenceLibelle => SessionApp.AgenceLibelle;

    public NavItem[] NavItems
    {
        get => _navItems;
        private set => SetProperty(ref _navItems, value);
    }

    public int Alertes
    {
        get => _alertes;
        private set { if (SetProperty(ref _alertes, value)) OnPropertyChanged(nameof(AlertesTexte)); }
    }
    public string AlertesTexte => Alertes == 0 ? "Aucune alerte" : Alertes == 1 ? "1 alerte non lue" : $"{Alertes} alertes non lues";

    public RelayCommand ChangerAgenceCommand { get; }
    public RelayCommand BasculerMenuCommand { get; }
    public RelayCommand OuvrirProductionCommand { get; }
    public RelayCommand OuvrirPaiementsCommand { get; }
    public RelayCommand OuvrirCaisseCommand { get; }
    public bool MenuReplie
    {
        get => _menuReplie;
        set
        {
            if (!SetProperty(ref _menuReplie, value)) return;
            PreferenceInterface.EnregistrerMenu(SessionApp.Utilisateur!.UserId, value);
        }
    }

    public ViewModelBase CurrentView
    {
        get => _currentView;
        private set => SetProperty(ref _currentView, value);
    }

    public NavItem? SelectedNav
    {
        get => _selectedNav;
        set
        {
            if (value is null) return;
            if (SetProperty(ref _selectedNav, value))
                Navigate(value);
        }
    }

    /// <summary>Menu selon les permissions dans l'agence de travail (CDC §7.4, EF-152).</summary>
    private void ConstruireMenu()
    {
        var items = new List<NavItem> { new("dashboard", "Tableau de bord") };
        if (SessionApp.A(Permissions.ClientConsulter)) items.Add(new("clients", "Clients"));
        if (SessionApp.A(Permissions.CommandeCreer) && SessionApp.AgenceTravail is not null) items.Add(new("nouvelle", "Nouvelle commande"));
        if (SessionApp.A(Permissions.CommandeConsulter)) items.Add(new("commandes", "Commandes"));
        if (SessionApp.A(Permissions.CommandeConsulter)) items.Add(new("nonreclames", "Articles non réclamés"));
        if (SessionApp.A(Permissions.CatalogueConsulter)) items.Add(new("catalogue", "Catalogue"));

        if (SessionApp.A(Permissions.LivraisonDemander) || SessionApp.A(Permissions.LivraisonAffecter) ||
            SessionApp.A(Permissions.LivraisonExecuter) || SessionApp.A(Permissions.ZoneLivraisonGerer))
            items.Add(new("livraisons", "Livraisons"));
        if (SessionApp.A(Permissions.FideliteConsulter) || SessionApp.A(Permissions.FideliteParametrer) ||
            SessionApp.A(Permissions.FideliteAjuster)) items.Add(new("fidelite", "Fidélité"));
        if (SessionApp.A(Permissions.EmailJournalConsulter) || SessionApp.A(Permissions.EmailParametrer))
            items.Add(new("emails", "E-mails"));
        if (SessionApp.A(Permissions.CommandeConsulter)) items.Add(new("alertes", "Alertes"));
        if (SessionApp.A(Permissions.ProductionConsulter) || SessionApp.A(Permissions.ProductionMettreAJour)) items.Add(new("production", "Production"));
        if (SessionApp.A(Permissions.PaiementEnregistrer) || SessionApp.A(Permissions.PaiementAnnuler) || SessionApp.A(Permissions.RemboursementEffectuer)) items.Add(new("paiements", "Paiements"));
        if (SessionApp.A(Permissions.CaisseOuvrirFermer) || SessionApp.A(Permissions.CaisseMouvement) || SessionApp.A(Permissions.DepenseEnregistrer) || SessionApp.A(Permissions.CaisseRapport)) items.Add(new("caisse", "Caisse"));
        if (SessionApp.A(Permissions.RapportAgence) || SessionApp.A(Permissions.RapportConsolide) ||
            SessionApp.A(Permissions.RapportExporter)) items.Add(new("rapports", "Rapports"));
        if (SessionApp.A(Permissions.UtilisateurGerer))
        {
            items.Add(new("personnel", "Personnel"));
            items.Add(new("sessions", "Comptes connectés"));
        }
        if (SessionApp.Contexte?.EntrepriseId is not null) items.Add(new("assistant", "Assistant IA"));
        // Paramètres : toujours visible. Les catégories Apparence et Sécurité concernent tout le monde ;
        // les autres (Entreprise, Règles, Agences, Employés) ne s'affichent que selon les droits.
        items.Add(new("parametres", "Paramètres"));
        if (SessionApp.Utilisateur?.IsPlatformAdmin == true)
            items.Add(new("licence", "Clés d’abonnement"));
        NavItems = items.ToArray();
        _selectedNav = NavItems[0];
        OnPropertyChanged(nameof(SelectedNav));
        CurrentView = _dashboard;
    }

    private void Navigate(NavItem item)
    {
        ViewModelBase vue = item.Key switch
        {
            "dashboard" => _dashboard,
            "clients" => new ClientsViewModel(this),
            "nouvelle" => new NouvelleCommandeViewModel(this, null),
            "commandes" => new CommandesViewModel(this, null),
            "nonreclames" => new NonReclamesViewModel(),
            "catalogue" => new CatalogueViewModel(),
            "alertes" => new AlertesViewModel(this, _surveillance),
            "livraisons" => new LivraisonsViewModel(),
            "fidelite" => new FideliteViewModel(),
            "emails" => new JournalEmailViewModel(),
            "rapports" => new RapportsViewModel(),
            "production" => new AtelierFinanceViewModel("production"),
            "paiements" => new AtelierFinanceViewModel("paiements"),
            "caisse" => new AtelierFinanceViewModel("caisse"),
            "parametres" => new ParametresViewModel(),
            "personnel" => new GestionPersonnelViewModel(),
            "sessions" => new ComptesConnectesViewModel(),
            "assistant" => new AssistantIaViewModel(),
            "licence" => new EmissionCleLicenceViewModel(),
            _ => new PlaceholderViewModel(item.Label)
        };
        Afficher(vue);
        if (vue == _dashboard) _ = ChargerTableauDeBordAsync();
    }

    private void NaviguerVers(string cle)
    {
        var entree = NavItems.FirstOrDefault(n => n.Key == cle);
        if (entree is not null) SelectedNav = entree;
    }

    private void Afficher(ViewModelBase vue)
    {
        CurrentView = vue;
        if (vue is PageViewModel page) _ = page.ChargerAsync();
    }

    private void Selectionner(string cle)
    {
        _selectedNav = NavItems.FirstOrDefault(n => n.Key == cle);
        OnPropertyChanged(nameof(SelectedNav));
    }

    /// <summary>Depuis la fiche client : nouvelle commande pour ce client.</summary>
    public void OuvrirNouvelleCommande(long? clientId)
    {
        Selectionner("nouvelle");
        Afficher(new NouvelleCommandeViewModel(this, clientId));
    }

    /// <summary>Depuis une commande : fiche du client.</summary>
    public void OuvrirClient(long clientId)
    {
        Selectionner("clients");
        Afficher(new ClientsViewModel(this, clientId));
    }

    /// <summary>Après création, ou depuis l'historique du client : détail d'une commande.</summary>
    public void OuvrirCommande(long commandeId)
    {
        Selectionner("commandes");
        Afficher(new CommandesViewModel(this, commandeId));
    }

    public void OuvrirPaiement(long commandeId)
    {
        Selectionner("paiements");
        Afficher(new AtelierFinanceViewModel("paiements", commandeId));
    }

    public void OuvrirDemandeLivraison(long commandeId)
    {
        Selectionner("livraisons");
        Afficher(new LivraisonsViewModel(commandeId));
    }

    private async Task ChangerAgenceAsync()
    {
        var agences = await SessionApp.AgencesPossiblesAsync();
        var proprietaire = await SessionApp.EstProprietaireAsync();
        if (agences.Count <= 1 && !proprietaire)
        {
            MessageBox.Show("Vous n'êtes affecté qu'à une seule agence.", "KING PRESSING");
            return;
        }
        var choix = new Views.ChoixAgenceWindow(agences, proprietaire) { Owner = Application.Current.MainWindow };
        if (choix.ShowDialog() != true) return;
        await SessionApp.ChoisirAgenceAsync(choix.AgenceChoisie);
        OnPropertyChanged(nameof(AgenceLibelle));
        ConstruireMenu();
        await _surveillance.RafraichirAsync();
        await ChargerTableauDeBordAsync();
    }

    private bool _arrete;

    /// <summary>Arrête la surveillance des alertes (déconnexion ou fermeture). Sans effet la deuxième fois.</summary>
    public async ValueTask ArreterAsync()
    {
        if (_arrete) return;
        _arrete = true;
        await SessionApp.ArreterPresenceAsync();
        await _surveillance.DisposeAsync();
    }

    // ------------------------------------------------------------------ Tableau de bord (vraies valeurs)

    private async Task ChargerTableauDeBordAsync()
    {
        if (SessionApp.Contexte?.EntrepriseId is not { } entreprise) return;
        try
        {
            var (debut, fin) = PeriodeDe(_dashboard.SelectedPeriod);
            var lignes = await TableauBordService.ChargerAsync(entreprise, debut, fin, SessionApp.AgenceTravail?.Id);
            var devise = lignes.FirstOrDefault()?.Devise ?? SessionApp.Devise;

            long commandes = lignes.Sum(l => l.NbCommandes), attente = lignes.Sum(l => l.EnAttente),
                 traitement = lignes.Sum(l => l.EnTraitement), pretes = lignes.Sum(l => l.Terminees), retard = lignes.Sum(l => l.EnRetard);
            _dashboard.SetIndicator("commandes", MoneyFormatter.Number(commandes));
            _dashboard.SetIndicator("attente", MoneyFormatter.Number(attente));
            _dashboard.SetIndicator("traitement", MoneyFormatter.Number(traitement));
            _dashboard.SetIndicator("pretes", MoneyFormatter.Number(pretes));
            _dashboard.SetIndicator("retard", MoneyFormatter.Number(retard));
            _dashboard.SetIndicator("ca", MoneyFormatter.Format(lignes.Sum(l => l.ChiffreAffaires), devise));
            _dashboard.SetIndicator("encaisse", MoneyFormatter.Format(lignes.Sum(l => l.Encaisse), devise));
            _dashboard.SetIndicator("reste", MoneyFormatter.Format(lignes.Sum(l => l.Reste), devise));

            var enCours = Math.Max(attente + traitement + pretes, 1);
            _dashboard.SetProgress("En attente", (int)attente, 100.0 * attente / enCours);
            _dashboard.SetProgress("En traitement", (int)traitement, 100.0 * traitement / enCours);
            _dashboard.SetProgress("Prêtes à récupérer", (int)pretes, 100.0 * pretes / enCours);

            _dashboard.Orders.Clear();
            if (SessionApp.A(Permissions.CommandeConsulter))
            {
                foreach (var c in await SessionApp.Commandes.RechercherAsync(limite: 8))
                    _dashboard.AddOrder(c.Numero, c.Client, c.StatutLibelle, MoneyFormatter.Format(c.MontantTotal, c.Devise));
            }
            _dashboard.Refresh();
        }
        catch (Exception)
        {
            // Le tableau de bord reste à zéro si la base ne répond pas ; les autres écrans affichent l'erreur.
        }
    }

    private static (DateTimeOffset Debut, DateTimeOffset Fin) PeriodeDe(string periode)
    {
        var aujourdhui = new DateTimeOffset(DateTime.Today);
        return periode switch
        {
            "Semaine" => (aujourdhui.AddDays(-(((int)DateTime.Today.DayOfWeek + 6) % 7)), aujourdhui.AddDays(1)),
            "Mois" => (new DateTimeOffset(new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1)), aujourdhui.AddDays(1)),
            "Année" => (new DateTimeOffset(new DateTime(DateTime.Today.Year, 1, 1)), aujourdhui.AddDays(1)),
            _ => (aujourdhui, aujourdhui.AddDays(1))
        };
    }
}
