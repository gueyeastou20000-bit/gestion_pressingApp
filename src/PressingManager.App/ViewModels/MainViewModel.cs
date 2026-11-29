using System.Linq;
using PressingManager.App.Common;
using PressingManager.Core.Auth;

namespace PressingManager.App.ViewModels;

public sealed record NavItem(string Key, string Label, string? Permission = null, string[]? PermissionsAlternatives = null);

public class PlaceholderViewModel : ViewModelBase
{
    public PlaceholderViewModel(string title) => Title = title;
    public string Title { get; }
}

public class MainViewModel : ViewModelBase
{
    private readonly DashboardViewModel _dashboard;
    private readonly ISessionService? _session;   // ← ajout : était manquant
    private ViewModelBase _currentView;
    private NavItem _selectedNav;

    public MainViewModel(UserSession session, ISessionService sessionService)
    {
        Session = session;
        _session = sessionService ?? throw new System.ArgumentNullException(nameof(sessionService));
        _dashboard = new DashboardViewModel(session);

        var tousNavItems = new[]
        {
            new NavItem("dashboard",  "Tableau de bord"),
            new NavItem("clients",    "Clients",            "CLIENT_CONSULTER"),
            new NavItem("commandes",  "Commandes",          "COMMANDE_CONSULTER"),
            new NavItem("production", "Production",         "PRODUCTION_CONSULTER"),
            new NavItem("paiements",  "Paiements",          "PAIEMENT_CONSULTER"),
            new NavItem("caisse",     "Caisse et dépenses", "CAISSE_CONSULTER"),
            new NavItem("livraisons", "Livraisons", null,
                new[] { "LIVRAISON_DEMANDER", "LIVRAISON_AFFECTER", "LIVRAISON_EXECUTER" }),
            new NavItem("rapports",   "Rapports",           "RAPPORT_CONSULTER"),
            new NavItem("parametres", "Paramètres",         "PARAMETRE_GERER"),
        };

        NavItems = tousNavItems.Where(n => EstVisible(n, sessionService)).ToArray();
        _selectedNav = NavItems.Length > 0 ? NavItems[0] : tousNavItems[0];
        _currentView = _dashboard;
    }

    private static bool EstVisible(NavItem n, ISessionService s)
    {
        if (n.Permission is null && n.PermissionsAlternatives is null) return true;
        if (n.Permission is not null && s.PossedePermission(n.Permission)) return true;
        if (n.PermissionsAlternatives is not null)
            return n.PermissionsAlternatives.Any(p => s.PossedePermission(p));
        return false;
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
            if (SetProperty(ref _selectedNav, value)) Navigate(value);
        }
    }

    private void Navigate(NavItem item)
    {
        CurrentView = item.Key switch
        {
            "dashboard" => _dashboard,
            "livraisons" when _session is not null
                         => Composition.CreerLivraisonsViewModel(_session),
            _ => new PlaceholderViewModel(item.Label)
        };
    }

    /// <summary>Constructeur de compatibilité (autres membres) : session de secours sans dépôt.</summary>
    public MainViewModel(UserSession session) : this(session, new SessionService(session)) { }
}