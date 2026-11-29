using System.Collections.ObjectModel;
using PressingManager.App.Common;
using PressingManager.App.Services;
using PressingManager.App.Views;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Clients;

namespace PressingManager.App.ViewModels;

/// <summary>
/// Écran Clients (CDC §4.4). Il s'ouvre sur la liste de tous les clients. La recherche (EF-31) filtre cette liste.
/// « Ajouter un client » ouvre une fenêtre (EF-30, doublons EF-32). Un clic sur un client affiche sa fiche
/// et son historique toutes agences (EF-34) à la place de la liste, avec un bouton Retour.
/// </summary>
public class ClientsViewModel : PageViewModel
{
    private readonly MainViewModel _main;
    private readonly long? _aOuvrir;
    private CancellationTokenSource? _rechercheEnCours;
    private List<ClientTrouve> _tous = new();
    private string _recherche = "";
    private ClientTrouve? _selection;
    private bool _enDetail;
    private FicheClient? _fiche;

    public ClientsViewModel(MainViewModel main, long? clientAOuvrir = null)
    {
        _main = main;
        _aOuvrir = clientAOuvrir;
        AjouterCommand = new RelayCommand(AjouterAsync, () => PeutCreer);
        ActualiserCommand = new RelayCommand(ChargerListeAsync);
        RetourCommand = new RelayCommand(RetourAsync);
        ModifierCommand = new RelayCommand(ModifierAsync, () => Fiche is not null && PeutModifier);
        NouvelleCommandeCommand = new RelayCommand(() => _main.OuvrirNouvelleCommande(Fiche?.Id), () => Fiche is not null && PeutCreerCommande);
        OuvrirCommandeCommand = new RelayCommand<CommandeDuClient>(c => { _main.OuvrirCommande(c.CommandeId); return Task.CompletedTask; });
    }

    // ------------------------------------------------------------------ Droits
    public bool PeutCreer => SessionApp.A(Permissions.ClientCreer);
    public bool PeutModifier => SessionApp.A(Permissions.ClientModifier);
    public bool PeutCreerCommande => SessionApp.A(Permissions.CommandeCreer) && SessionApp.AgenceTravail is not null;

    // ------------------------------------------------------------------ Mode liste / détail
    public bool EnDetail
    {
        get => _enDetail;
        private set { if (SetProperty(ref _enDetail, value)) OnPropertyChanged(nameof(EnListe)); }
    }
    public bool EnListe => !EnDetail;

    // ------------------------------------------------------------------ Liste
    public ObservableCollection<ClientTrouve> Resultats { get; } = new();

    public string Recherche
    {
        get => _recherche;
        set { if (SetProperty(ref _recherche, value)) _ = FiltrerAsync(); }
    }

    public string ResumeListe => Recherche.Trim().Length == 0
        ? $"{Resultats.Count} client(s). Cliquez sur un client pour voir sa fiche."
        : $"{Resultats.Count} client(s) trouvé(s) pour « {Recherche.Trim()} ».";

    public ClientTrouve? Selection
    {
        get => _selection;
        set { if (SetProperty(ref _selection, value) && value is not null) _ = OuvrirFicheAsync(value.Id); }
    }

    public RelayCommand AjouterCommand { get; }
    public RelayCommand ActualiserCommand { get; }

    public override async Task ChargerAsync()
    {
        await ChargerListeAsync();
        if (_aOuvrir is { } id) await OuvrirFicheAsync(id);
    }

    private async Task ChargerListeAsync()
    {
        await ExecuterAsync(async () => _tous = await SessionApp.Clients.ListerAsync(1000));
        await FiltrerAsync(0);
    }

    /// <summary>Moins de 3 caractères : filtre sur la liste déjà chargée. Sinon : recherche complète dans la base (téléphone, numéro…).</summary>
    private async Task FiltrerAsync(int delai = 300)
    {
        _rechercheEnCours?.Cancel();
        var jeton = (_rechercheEnCours = new CancellationTokenSource()).Token;
        try
        {
            if (delai > 0) await Task.Delay(delai, jeton);
            var texte = Recherche.Trim();
            List<ClientTrouve> liste;
            if (texte.Length == 0)
                liste = _tous;
            else if (texte.Length < 3)
                liste = _tous.Where(c => c.NomComplet.Contains(texte, StringComparison.CurrentCultureIgnoreCase)
                                      || c.Numero.Contains(texte, StringComparison.CurrentCultureIgnoreCase)
                                      || c.Telephone.Contains(texte)).ToList();
            else
                liste = await SessionApp.Clients.RechercherAsync(texte, 100, jeton);
            if (jeton.IsCancellationRequested) return;
            Resultats.Clear();
            foreach (var c in liste) Resultats.Add(c);
            OnPropertyChanged(nameof(ResumeListe));
        }
        catch (OperationCanceledException) { }
        catch (OperationRefuseeException e) { AfficherErreur(e.Message); }
    }

    private async Task AjouterAsync()
    {
        if (ClientFicheWindow.Ouvrir() is not { } id) return;
        await ChargerListeAsync();
        await OuvrirFicheAsync(id);
        if (Fiche is not null) AfficherInfo($"Client {Fiche.Numero} enregistré.");
    }

    // ------------------------------------------------------------------ Détail
    public FicheClient? Fiche
    {
        get => _fiche;
        private set
        {
            SetProperty(ref _fiche, value);
            foreach (var p in new[] { nameof(NomComplet), nameof(Contact), nameof(EmailTexte), nameof(Creation), nameof(ObservationsTexte) })
                OnPropertyChanged(p);
        }
    }

    public string NomComplet => Fiche is null ? "" : string.IsNullOrWhiteSpace(Fiche.Prenom) ? Fiche.Nom : $"{Fiche.Prenom} {Fiche.Nom}";
    public string Contact => Fiche is null ? "" : Fiche.Telephone + (string.IsNullOrWhiteSpace(Fiche.Adresse) ? "" : " · " + Fiche.Adresse);
    public string EmailTexte => Fiche is null ? "" : string.IsNullOrWhiteSpace(Fiche.Email) ? "Pas d'e-mail" :
        Fiche.Email + (Fiche.ConsentementEmail ? " (accepte les e-mails de suivi)" : " (refuse les e-mails)");
    public string Creation => Fiche is null ? "" : $"Client depuis le {DateCourte(Fiche.CreeLe)}" +
        (Fiche.AgenceCreation is null ? "" : $", agence {Fiche.AgenceCreation}");
    public string ObservationsTexte => string.IsNullOrWhiteSpace(Fiche?.Observations) ? "Aucune observation." : Fiche!.Observations!;

    public ObservableCollection<CommandeDuClient> Historique { get; } = new();
    public string ResumeHistorique => Historique.Count == 0 ? "Aucune commande pour ce client." :
        $"{Historique.Count} commande(s) · reste dû : " +
        MoneyFormatter.Format(Historique.Where(h => h.Statut != "ANNULEE").Sum(h => h.SoldeRestant), Historique[0].Devise);

    public RelayCommand RetourCommand { get; }
    public RelayCommand ModifierCommand { get; }
    public RelayCommand NouvelleCommandeCommand { get; }
    public RelayCommand<CommandeDuClient> OuvrirCommandeCommand { get; }

    private async Task OuvrirFicheAsync(long id)
    {
        var ok = await ExecuterAsync(async () =>
        {
            Fiche = await SessionApp.Clients.ObtenirAsync(id) ?? throw new OperationRefuseeException("Client introuvable.", false);
            Historique.Clear();
            foreach (var h in await SessionApp.Clients.HistoriqueAsync(id)) Historique.Add(h);
            OnPropertyChanged(nameof(ResumeHistorique));
        });
        if (ok) EnDetail = true;
        // Libère la ligne choisie : un nouveau clic sur le même client rouvrira sa fiche.
        _selection = null;
        OnPropertyChanged(nameof(Selection));
    }

    private async Task ModifierAsync()
    {
        if (Fiche is null) return;
        if (ClientFicheWindow.Ouvrir(Fiche.Id) is not { } id) return;
        await OuvrirFicheAsync(id);
        AfficherInfo("Fiche enregistrée.");
    }

    private async Task RetourAsync()
    {
        EnDetail = false;
        Fiche = null;
        Historique.Clear();
        Erreur = null;
        Info = null;
        await ChargerListeAsync();
    }
}
