using PressingManager.App.Common;
using PressingManager.Core.Auth;

namespace PressingManager.App.ViewModels;

public sealed record NavItem(string Key, string Label);

/// <summary>Écran provisoire pour les modules pas encore développés.</summary>
public class PlaceholderViewModel : ViewModelBase
{
    public PlaceholderViewModel(string title) => Title = title;
    public string Title { get; }
}

/// <summary>ViewModel de la fenêtre principale : menu de gauche + écran affiché à droite.</summary>
public class MainViewModel : ViewModelBase
{
    private readonly DashboardViewModel _dashboard;
    private ViewModelBase _currentView;
    private NavItem _selectedNav;

    public MainViewModel(UserSession session)
    {
        Session = session;
        _dashboard = new DashboardViewModel(session);

        // ------------------------------------------------------------------
        // TABLEAU DE BORD : chaque membre branche ICI ses vraies valeurs.
        // N'ajoutez que VOS lignes, sans reformater le fichier (évite les conflits Git).
        // Exemples :
        //   _dashboard.SetIndicator("attente", "12");
        //   _dashboard.SetProgress("En attente", 12, 40);
        //   _dashboard.AddOrder("CMD-001", "Awa Ndiaye", "En attente", "15 000 FCFA");
        //   _dashboard.PeriodChanged += periode => { /* recharger selon la période */ };
        // Clés des cartes : commandes, attente, traitement, pretes, retard, ca, encaisse, reste
        // Libellés des barres : "En attente", "En traitement", "Prêtes à récupérer"
        // ------------------------------------------------------------------

        NavItems = new[]
        {
            new NavItem("dashboard",  "Tableau de bord"),
            new NavItem("clients",    "Clients"),
            new NavItem("commandes",  "Commandes"),
            new NavItem("production", "Production"),
            new NavItem("paiements",  "Paiements"),
            new NavItem("caisse",     "Caisse et dépenses"),
            new NavItem("rapports",   "Rapports"),
            new NavItem("parametres", "Paramètres"),
        };

        _selectedNav = NavItems[0];
        _currentView = _dashboard;
    }

    public UserSession Session { get; }
    public string FullName => Session.FullName;
    public NavItem[] NavItems { get; }

    public ViewModelBase CurrentView
    {
        get => _currentView;
        private set => SetProperty(ref _currentView, value);
    }

    public NavItem SelectedNav
    {
        get => _selectedNav;
        set
        {
            if (value is null) return;
            if (SetProperty(ref _selectedNav, value))
                Navigate(value);
        }
    }

    private void Navigate(NavItem item)
    {
        // Chaque membre branche ICI son écran quand il est prêt, par exemple :
        //   "clients"   => new ClientsViewModel(Session),
        //   "commandes" => new CommandesViewModel(Session),
        CurrentView = item.Key switch
        {
            "dashboard" => _dashboard,
            _ => new PlaceholderViewModel(item.Label)
        };
    }
}