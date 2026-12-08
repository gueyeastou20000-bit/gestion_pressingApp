using System.Collections.ObjectModel;
using System.Windows;
using PressingManager.App.Common;
using PressingManager.App.Services;
using PressingManager.App.Views;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Commandes;
using PressingManager.Infrastructure.Finance;

namespace PressingManager.App.ViewModels;

public sealed class AtelierFinanceViewModel : PageViewModel
{
    private string _recherche = "";
    private string _montantPaiement = "";
    private string _montantCaisse = "";
    private string _montantRemboursement = "";
    private string _referencePaiement = "";
    private string _motif = "";
    private string _motifRemboursement = "";
    private string _typeMouvement = "Entrée";
    private CommandeResume? _commande;
    private MoyenPaiement? _moyen;
    private PaiementResume? _paiement;
    private SessionCaisseInfo? _sessionCaisse;

    public int OngletInitial { get; }

    public AtelierFinanceViewModel(string onglet = "production")
    {
        RechercherCommand = new RelayCommand(ChargerCommandesAsync);
        ChangerAgenceCommand = new RelayCommand(ChangerAgenceAsync);
        ActualiserCommand = new RelayCommand(ChargerToutAsync);
        EncaisserCommand = new RelayCommand(EncaisserAsync, () => Commande is not null && Moyen is not null && SessionApp.A(Permissions.PaiementEnregistrer));
        RembourserCommand = new RelayCommand(RembourserAsync, () => Paiement is { Type: "PAIEMENT" } && SessionApp.A(Permissions.RemboursementEffectuer));
        DemarrerCommand = new RelayCommand(() => AvancerAsync(false), () => Commande?.Statut == "EN_ATTENTE" && SessionApp.A(Permissions.ProductionMettreAJour));
        TerminerCommand = new RelayCommand(() => AvancerAsync(true), () => Commande?.Statut == "EN_TRAITEMENT" && SessionApp.A(Permissions.ProductionMettreAJour));
        OuvrirCaisseCommand = new RelayCommand(OuvrirCaisseAsync, () => SessionCaisse is null && SessionApp.A(Permissions.CaisseOuvrirFermer));
        EnregistrerMouvementCommand = new RelayCommand<string>(EnregistrerMouvementAsync,
            type => SessionCaisse is not null && (type == "SORTIE"
                ? SessionApp.A(Permissions.DepenseEnregistrer)
                : SessionApp.A(Permissions.CaisseMouvement)));
        CloturerCaisseCommand = new RelayCommand(CloturerCaisseAsync, () => SessionCaisse is not null && SessionApp.A(Permissions.CaisseOuvrirFermer));
    }

    public ObservableCollection<CommandeResume> Commandes { get; } = new();
    public ObservableCollection<MoyenPaiement> Moyens { get; } = new();
    public ObservableCollection<PaiementResume> Paiements { get; } = new();
    public ObservableCollection<SessionCaisseResume> HistoriqueCaisses { get; } = new();
    public bool ProductionVisible => SessionApp.A(Permissions.ProductionConsulter) || SessionApp.A(Permissions.ProductionMettreAJour);
    public bool PaiementsVisible => SessionApp.A(Permissions.PaiementEnregistrer) || SessionApp.A(Permissions.PaiementAnnuler) || SessionApp.A(Permissions.RemboursementEffectuer);
    public bool CaisseVisible => SessionApp.A(Permissions.CaisseOuvrirFermer) || SessionApp.A(Permissions.CaisseMouvement) || SessionApp.A(Permissions.DepenseEnregistrer) || SessionApp.A(Permissions.CaisseRapport);
    public bool RapportCaisseVisible => SessionApp.A(Permissions.CaisseRapport);
    public string AgenceActive => SessionApp.AgenceLibelle;
    public bool AgenceCaisseValide => SessionApp.AgenceTravail is not null;

    public string Recherche { get => _recherche; set => SetProperty(ref _recherche, value); }
    public string MontantPaiement { get => _montantPaiement; set => SetProperty(ref _montantPaiement, value); }
    public string MontantCaisse { get => _montantCaisse; set => SetProperty(ref _montantCaisse, value); }
    public string MontantRemboursement { get => _montantRemboursement; set => SetProperty(ref _montantRemboursement, value); }
    public string ReferencePaiement { get => _referencePaiement; set => SetProperty(ref _referencePaiement, value); }
    public string Motif { get => _motif; set => SetProperty(ref _motif, value); }
    public string MotifRemboursement { get => _motifRemboursement; set => SetProperty(ref _motifRemboursement, value); }
    public string TypeMouvement { get => _typeMouvement; set => SetProperty(ref _typeMouvement, value); }
    public CommandeResume? Commande { get => _commande; set { if (SetProperty(ref _commande, value)) OnPropertyChanged(nameof(SoldeCommande)); } }
    public MoyenPaiement? Moyen { get => _moyen; set => SetProperty(ref _moyen, value); }
    public PaiementResume? Paiement { get => _paiement; set => SetProperty(ref _paiement, value); }
    public SessionCaisseInfo? SessionCaisse { get => _sessionCaisse; private set { SetProperty(ref _sessionCaisse, value); OnPropertyChanged(nameof(CaisseOuverte)); OnPropertyChanged(nameof(SoldeCaisse)); } }
    public bool CaisseOuverte => SessionCaisse is not null;
    public string SoldeCaisse => SessionCaisse is null ? "Aucune session ouverte" : MoneyFormatter.Format(SessionCaisse.SoldeTheorique, SessionApp.Devise);
    public string SoldeCommande => Commande is null ? "Sélectionnez une commande" : $"Solde : {MoneyFormatter.Format(Commande.SoldeRestant, Commande.Devise)}";

    public RelayCommand RechercherCommand { get; }
    public RelayCommand ChangerAgenceCommand { get; }
    public RelayCommand ActualiserCommand { get; }
    public RelayCommand EncaisserCommand { get; }
    public RelayCommand RembourserCommand { get; }
    public RelayCommand DemarrerCommand { get; }
    public RelayCommand TerminerCommand { get; }
    public RelayCommand OuvrirCaisseCommand { get; }
    public RelayCommand<string> EnregistrerMouvementCommand { get; }
    public RelayCommand CloturerCaisseCommand { get; }

    public override Task ChargerAsync() => ChargerToutAsync();

    private async Task ChangerAgenceAsync()
    {
        var choix = new ChoixAgenceWindow(await SessionApp.AgencesPossiblesAsync(), await SessionApp.EstProprietaireAsync())
        { Owner = Application.Current.MainWindow };
        if (choix.ShowDialog() != true) return;
        await SessionApp.ChoisirAgenceAsync(choix.AgenceChoisie);
        OnPropertyChanged(nameof(AgenceActive));
        OnPropertyChanged(nameof(AgenceCaisseValide));
        await ChargerToutAsync();
    }

    private async Task ChargerToutAsync()
    {
        if (ProductionVisible || PaiementsVisible) await ChargerCommandesAsync();
        await ExecuterAsync(async () =>
        {
            Moyens.Clear();
            Paiements.Clear();
            var paiementAccessible = SessionApp.A(Permissions.PaiementEnregistrer) || SessionApp.A(Permissions.PaiementAnnuler) || SessionApp.A(Permissions.RemboursementEffectuer);
            if (SessionApp.A(Permissions.PaiementEnregistrer))
                foreach (var moyen in await SessionApp.Finance.MoyensPaiementAsync()) Moyens.Add(moyen);
            if (paiementAccessible)
                foreach (var paiement in await SessionApp.Finance.PaiementsRecentsAsync()) Paiements.Add(paiement);
            SessionCaisse = paiementAccessible || CaisseVisible ? await SessionApp.Finance.SessionOuverteAsync() : null;
            HistoriqueCaisses.Clear();
            if (SessionApp.A(Permissions.CaisseRapport))
            foreach (var session in await SessionApp.Finance.HistoriqueCaissesAsync()) HistoriqueCaisses.Add(session);
        });
    }

    private async Task ChargerCommandesAsync()
    {
        await ExecuterAsync(async () =>
        {
            var liste = await SessionApp.Commandes.RechercherAsync(Recherche, limite: 100);
            Commandes.Clear();
            foreach (var commande in liste) Commandes.Add(commande);
        });
    }

    private async Task EncaisserAsync()
    {
        if (Commande is not { } commande || Moyen is not { } moyen) return;
        var montant = LireNombre(MontantPaiement);
        if (montant is null or <= 0) { AfficherErreur("Saisissez un montant supérieur à zéro."); return; }
        var sessionId = moyen.Especes ? SessionCaisse?.Id : null;
        if (moyen.Especes && sessionId is null) { AfficherErreur("Ouvrez une session de caisse avant un encaissement en espèces."); return; }
        if (await ExecuterAsync(async () => await SessionApp.Finance.EnregistrerPaiementAsync(commande.Id, montant.Value, moyen.Id, sessionId, ReferencePaiement),
            "Paiement enregistré et reçu numéroté par la base."))
        {
            MontantPaiement = "";
            ReferencePaiement = "";
            await ChargerToutAsync();
        }
    }

    private async Task RembourserAsync()
    {
        if (Paiement is not { Type: "PAIEMENT" } paiement) return;
        var montant = LireNombre(MontantRemboursement);
        if (montant is null or <= 0 || string.IsNullOrWhiteSpace(MotifRemboursement)) { AfficherErreur("Indiquez un montant positif et le motif du remboursement."); return; }
        if (await ExecuterAsync(async () => { await SessionApp.Finance.RembourserAsync(paiement.Id, montant.Value, MotifRemboursement, SessionCaisse?.Id); }, "Remboursement enregistré."))
        {
            MontantRemboursement = ""; MotifRemboursement = ""; await ChargerToutAsync();
        }
    }

    private async Task AvancerAsync(bool terminer)
    {
        if (Commande is not { } commande) return;
        var action = terminer ? SessionApp.Commandes.MarquerPreteAsync(commande.Id) : SessionApp.Commandes.MettreEnTraitementAsync(commande.Id);
        if (await ExecuterAsync(() => action, terminer ? "Commande marquée prête." : "Commande passée en traitement.")) await ChargerCommandesAsync();
    }

    private async Task OuvrirCaisseAsync()
    {
        if (SessionApp.AgenceTravail is null) { AfficherErreur("Sélectionnez une agence avant d'ouvrir sa caisse."); return; }
        var fond = LireNombre(MontantCaisse);
        if (fond is null or < 0) { AfficherErreur("Le fond initial doit être un montant positif ou nul."); return; }
        if (await ExecuterAsync(async () => _ = await SessionApp.Finance.OuvrirCaisseAsync(fond.Value), "Session de caisse ouverte."))
        { MontantCaisse = ""; SessionCaisse = await SessionApp.Finance.SessionOuverteAsync(); }
    }

    private async Task EnregistrerMouvementAsync(string type)
    {
        if (SessionApp.AgenceTravail is null) { AfficherErreur("Sélectionnez une agence avant d'enregistrer un mouvement."); return; }
        if (SessionCaisse is not { } session) return;
        var montant = LireNombre(MontantCaisse);
        if (montant is null or <= 0 || string.IsNullOrWhiteSpace(Motif)) { AfficherErreur("Indiquez un montant positif et un motif."); return; }
        if (await ExecuterAsync(() => SessionApp.Finance.EnregistrerMouvementAsync(session.Id, type != "SORTIE", montant.Value, Motif), "Mouvement de caisse enregistré."))
        { MontantCaisse = ""; Motif = ""; SessionCaisse = await SessionApp.Finance.SessionOuverteAsync(); }
    }

    private async Task CloturerCaisseAsync()
    {
        if (SessionCaisse is not { } session) return;
        var compte = LireNombre(MontantCaisse);
        if (compte is null or < 0) { AfficherErreur("Saisissez le montant compté, égal ou supérieur à zéro."); return; }
        decimal ecart = 0;
        if (await ExecuterAsync(async () => { ecart = await SessionApp.Finance.CloturerCaisseAsync(session.Id, compte.Value, Motif); }))
        {
            MontantCaisse = ""; Motif = ""; SessionCaisse = null;
            AfficherInfo("Caisse clôturée. Écart : " + MoneyFormatter.Format(ecart, SessionApp.Devise));
        }
    }
}
