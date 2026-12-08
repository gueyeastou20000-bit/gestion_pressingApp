using System.Collections.ObjectModel;
using System.Windows;
using PressingManager.App.Common;
using PressingManager.App.Services;
using PressingManager.App.Views;
using PressingManager.Core.Email;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Commandes;
using PressingManager.Infrastructure.Email;
using PressingManager.Infrastructure.Finance;

namespace PressingManager.App.ViewModels;

public sealed class AtelierFinanceViewModel : PageViewModel
{
    private string _recherche = "";
    private string _montantPaiement = "";
    private string _montantCaisse = "";
    private string _montantRemboursement = "";
    private string _referencePaiement = "";
    private string _emailFacture = "";
    private string _motif = "";
    private string _motifRemboursement = "";
    private string _typeMouvement = "Entrée";
    private string _filtreEtape = "Toutes les étapes";
    private string _recherchePaiement = "";
    private string _filtreMoyen = "Tous les modes";
    private string _filtreStatutPaiement = "Tous les statuts";
    private string _filtrePeriode = "Toutes les dates";
    private CommandeResume? _commande;
    private MoyenPaiement? _moyen;
    private PaiementResume? _paiement;
    private SessionCaisseInfo? _sessionCaisse;
    private readonly long? _commandeASelectionner;
    private bool _selectionInitialeFaite;

    public int OngletInitial { get; }

    public AtelierFinanceViewModel(string onglet = "production", long? commandeId = null)
    {
        _commandeASelectionner = commandeId;
        OngletInitial = onglet switch { "paiements" => 1, "caisse" => 2, _ => 0 };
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
    public ObservableCollection<string> ModesFiltres { get; } = new() { "Tous les modes" };
    public ObservableCollection<PaiementResume> Paiements { get; } = new();
    public ObservableCollection<PaiementResume> PaiementsAffiches { get; } = new();
    public ObservableCollection<SessionCaisseResume> HistoriqueCaisses { get; } = new();
    public bool ProductionVisible => SessionApp.A(Permissions.ProductionConsulter) || SessionApp.A(Permissions.ProductionMettreAJour);
    public bool PaiementsVisible => SessionApp.A(Permissions.PaiementEnregistrer) || SessionApp.A(Permissions.PaiementAnnuler) || SessionApp.A(Permissions.RemboursementEffectuer);
    public bool CaisseVisible => SessionApp.A(Permissions.CaisseOuvrirFermer) || SessionApp.A(Permissions.CaisseMouvement) || SessionApp.A(Permissions.DepenseEnregistrer) || SessionApp.A(Permissions.CaisseRapport);
    public bool RapportCaisseVisible => SessionApp.A(Permissions.CaisseRapport);
    public string AgenceActive => SessionApp.AgenceLibelle;
    public bool AgenceCaisseValide => SessionApp.AgenceTravail is not null;
    public string TitrePage => OngletInitial switch { 1 => "Paiements", 2 => "Caisse", _ => "Production" };
    public string SousTitre => OngletInitial switch
    {
        1 => "Suivez les encaissements, références et remboursements. Un paiement en espèces est rattaché à la caisse ouverte.",
        2 => "Ouvrez la caisse, tracez les mouvements et clôturez avec un écart vérifiable.",
        _ => "Pilotez les commandes à chaque étape jusqu’à leur mise à disposition."
    };
    public string CommandeDetailTexte => Commande is null
        ? "Sélectionnez une commande dans la file pour voir son état, son solde et la prochaine action."
        : $"{Commande.Numero}\n{Commande.Client}\nÉtape : {Commande.StatutLibelle}\nMontant restant : {MoneyFormatter.Format(Commande.SoldeRestant, Commande.Devise)}\nRetrait prévu : {Commande.DateRetraitPrevue:dd/MM/yyyy}";

    public string Recherche { get => _recherche; set => SetProperty(ref _recherche, value); }
    public string MontantPaiement { get => _montantPaiement; set => SetProperty(ref _montantPaiement, value); }
    public string MontantCaisse { get => _montantCaisse; set => SetProperty(ref _montantCaisse, value); }
    public string MontantRemboursement { get => _montantRemboursement; set => SetProperty(ref _montantRemboursement, value); }
    public string ReferencePaiement { get => _referencePaiement; set => SetProperty(ref _referencePaiement, value); }
    public string EmailFacture { get => _emailFacture; set => SetProperty(ref _emailFacture, value); }
    public string Motif { get => _motif; set => SetProperty(ref _motif, value); }
    public string MotifRemboursement { get => _motifRemboursement; set => SetProperty(ref _motifRemboursement, value); }
    public string TypeMouvement { get => _typeMouvement; set => SetProperty(ref _typeMouvement, value); }
    public string FiltreEtape
    {
        get => _filtreEtape;
        set { if (SetProperty(ref _filtreEtape, value)) _ = ChargerCommandesAsync(); }
    }
    public string RecherchePaiement
    {
        get => _recherchePaiement;
        set { if (SetProperty(ref _recherchePaiement, value)) FiltrerPaiements(); }
    }
    public string FiltreMoyen
    {
        get => _filtreMoyen;
        set { if (SetProperty(ref _filtreMoyen, value)) FiltrerPaiements(); }
    }
    public string FiltreStatutPaiement
    {
        get => _filtreStatutPaiement;
        set { if (SetProperty(ref _filtreStatutPaiement, value)) FiltrerPaiements(); }
    }
    public string FiltrePeriode
    {
        get => _filtrePeriode;
        set { if (SetProperty(ref _filtrePeriode, value)) FiltrerPaiements(); }
    }
    public string PaiementSelectionneTexte => Paiement is null ? "Sélectionnez une transaction pour consulter son reçu et son remboursement." :
        $"Reçu {Paiement.NumeroRecu} · {Paiement.NumeroCommande} · {Paiement.Montant:N0} {Paiement.Devise}" +
        (string.IsNullOrWhiteSpace(Paiement.Reference) ? "" : $" · Réf. {Paiement.Reference}");
    public string PaiementsTotalTexte => $"Historique des paiements ({PaiementsAffiches.Count})";
    public CommandeResume? Commande
    {
        get => _commande;
        set
        {
            if (!SetProperty(ref _commande, value)) return;
            OnPropertyChanged(nameof(SoldeCommande));
            OnPropertyChanged(nameof(CommandeDetailTexte));
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }
    public MoyenPaiement? Moyen { get => _moyen; set => SetProperty(ref _moyen, value); }
    public PaiementResume? Paiement { get => _paiement; set { if (SetProperty(ref _paiement, value)) OnPropertyChanged(nameof(PaiementSelectionneTexte)); } }
    public SessionCaisseInfo? SessionCaisse
    {
        get => _sessionCaisse;
        private set
        {
            if (!SetProperty(ref _sessionCaisse, value)) return;
            OnPropertyChanged(nameof(CaisseOuverte));
            OnPropertyChanged(nameof(CaisseFermee));
            OnPropertyChanged(nameof(OuvrirCaisseVisible));
            OnPropertyChanged(nameof(MouvementEntreeVisible));
            OnPropertyChanged(nameof(MouvementSortieVisible));
            OnPropertyChanged(nameof(CloturerCaisseVisible));
            OnPropertyChanged(nameof(SoldeCaisse));
        }
    }
    public bool CaisseOuverte => SessionCaisse is not null;
    public bool CaisseFermee => SessionCaisse is null;
    public bool OuvrirCaisseVisible => CaisseFermee && SessionApp.A(Permissions.CaisseOuvrirFermer);
    public bool MouvementEntreeVisible => CaisseOuverte && SessionApp.A(Permissions.CaisseMouvement);
    public bool MouvementSortieVisible => CaisseOuverte && SessionApp.A(Permissions.DepenseEnregistrer);
    public bool CloturerCaisseVisible => CaisseOuverte && SessionApp.A(Permissions.CaisseOuvrirFermer);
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
            ModesFiltres.Clear();
            ModesFiltres.Add("Tous les modes");
            Paiements.Clear();
            if (!string.Equals(FiltreMoyen, "Tous les modes", StringComparison.Ordinal) || !ModesFiltres.Contains(FiltreMoyen))
            {
                _filtreMoyen = "Tous les modes";
                OnPropertyChanged(nameof(FiltreMoyen));
            }
            var paiementAccessible = SessionApp.A(Permissions.PaiementEnregistrer) || SessionApp.A(Permissions.PaiementAnnuler) || SessionApp.A(Permissions.RemboursementEffectuer);
            if (SessionApp.A(Permissions.PaiementEnregistrer))
                foreach (var moyen in await SessionApp.Finance.MoyensPaiementAsync())
                {
                    Moyens.Add(moyen);
                    ModesFiltres.Add(moyen.Libelle);
                }
            if (paiementAccessible)
            foreach (var paiement in await SessionApp.Finance.PaiementsRecentsAsync()) Paiements.Add(paiement);
            FiltrerPaiements();
            SessionCaisse = paiementAccessible || CaisseVisible ? await SessionApp.Finance.SessionOuverteAsync() : null;
            HistoriqueCaisses.Clear();
            if (SessionApp.A(Permissions.CaisseRapport))
            foreach (var session in await SessionApp.Finance.HistoriqueCaissesAsync()) HistoriqueCaisses.Add(session);
        });
    }

    private async Task ChargerCommandesAsync()
    {
        var idConserve = Commande?.Id;   // avant le Clear, qui vide la sélection
        await ExecuterAsync(async () =>
        {
            var statut = FiltreEtape == "Toutes les étapes" ? null : FiltreEtape;
            var liste = await SessionApp.Commandes.RechercherAsync(Recherche, statut, limite: 200);
            Commandes.Clear();
            foreach (var commande in liste) Commandes.Add(commande);

            // La commande demandée à l'ouverture de l'écran n'est reprise qu'au premier chargement
            var premiere = !_selectionInitialeFaite;
            _selectionInitialeFaite = true;
            var cible = premiere ? _commandeASelectionner : idConserve;
            if (cible is { } id)
            {
                Commande = Commandes.FirstOrDefault(c => c.Id == id);
                if (Commande is null && premiere && _commandeASelectionner is not null)
                    AfficherErreur("Cette commande n'est pas accessible dans l'agence sélectionnée ou son solde est déjà réglé.");
            }
            if (Commande is null && Commandes.Count == 1) Commande = Commandes[0];

            if (!string.IsNullOrWhiteSpace(Recherche))
            {
                if (Commandes.Count == 0) AfficherInfo($"Aucune commande trouvée pour « {Recherche.Trim()} ».");
                else if (Commandes.Count > 1) AfficherInfo($"{Commandes.Count} commandes trouvées : choisissez-en une dans la liste.");
            }
        });
    }

    private void FiltrerPaiements()
    {
        DateTimeOffset? depuis = FiltrePeriode switch
        {
            "30 derniers jours" => DateTimeOffset.Now.AddDays(-30),
            "90 derniers jours" => DateTimeOffset.Now.AddDays(-90),
            "Cette année" => new DateTimeOffset(DateTime.Today.Year, 1, 1, 0, 0, 0, DateTimeOffset.Now.Offset),
            _ => null
        };
        var recherche = RecherchePaiement.Trim();
        var resultats = Paiements.Where(p =>
            (depuis is null || p.DatePaiement >= depuis) &&
            (FiltreMoyen == "Tous les modes" || p.Moyen == FiltreMoyen) &&
            (FiltreStatutPaiement == "Tous les statuts" || (FiltreStatutPaiement == "Remboursements" ? p.Type == "REMBOURSEMENT" : p.Type == "PAIEMENT")) &&
            (recherche.Length == 0 || p.NumeroCommande.Contains(recherche, StringComparison.CurrentCultureIgnoreCase) ||
                p.Client.Contains(recherche, StringComparison.CurrentCultureIgnoreCase) || p.NumeroRecu.Contains(recherche, StringComparison.CurrentCultureIgnoreCase) ||
                (p.Reference?.Contains(recherche, StringComparison.CurrentCultureIgnoreCase) ?? false)));
        PaiementsAffiches.Clear();
        foreach (var paiement in resultats) PaiementsAffiches.Add(paiement);
        OnPropertyChanged(nameof(PaiementsTotalTexte));
    }

    private async Task EncaisserAsync()
    {
        if (Commande is not { } commande || Moyen is not { } moyen) return;
        var montant = LireNombre(MontantPaiement);
        if (montant is null or <= 0) { AfficherErreur("Saisissez un montant supérieur à zéro."); return; }
        if (!string.IsNullOrWhiteSpace(EmailFacture) &&
            (!System.Net.Mail.MailAddress.TryCreate(EmailFacture.Trim(), out var adresse) || !string.Equals(adresse.Address, EmailFacture.Trim(), StringComparison.OrdinalIgnoreCase)))
        { AfficherErreur("Saisissez une adresse e-mail valide pour le reçu."); return; }
        var sessionId = moyen.Especes ? SessionCaisse?.Id : null;
        if (moyen.Especes && sessionId is null) { AfficherErreur("Ouvrez une session de caisse avant un encaissement en espèces."); return; }
        long paiementId = 0;
        if (await ExecuterAsync(async () => paiementId = await SessionApp.Finance.EnregistrerPaiementAsync(
                commande.Id, montant.Value, moyen.Id, sessionId, ReferencePaiement, EmailFacture),
            "Paiement enregistré et reçu numéroté par la base."))
        {
            MontantPaiement = "";
            ReferencePaiement = "";
            EmailFacture = "";
            await ChargerToutAsync();
            await DemarrerEnvoiRecuAsync(paiementId);
        }
    }

    private async Task DemarrerEnvoiRecuAsync(long paiementId)
    {
        try
        {
            var email = await SessionApp.Finance.EmailRecuPaiementAsync(paiementId);
            if (email is null)
            {
                AfficherInfo("Paiement enregistré. Aucun e-mail de reçu n’a été créé : le client n’a pas d’adresse e-mail consentie et aucune adresse n’a été saisie pour ce paiement.");
                return;
            }

            if (email.Statut == "ENVOYE")
            {
                AfficherInfo("Paiement enregistré. Le reçu PDF a déjà été envoyé au client.");
                return;
            }

            if (email.Statut != "EN_ATTENTE")
            {
                AfficherInfo($"Paiement enregistré. Le reçu e-mail est au statut {email.Statut}; consultez le journal e-mails pour le renvoyer.");
                return;
            }

            AfficherInfo("Paiement enregistré. Envoi du reçu PDF lancé en arrière-plan…");
            _ = EnvoyerRecuEnArrierePlanAsync(email.Id);
        }
        catch (Exception ex)
        {
            AfficherInfo("Paiement enregistré. Le reçu e-mail reste à vérifier dans le journal : " + ex.Message);
        }
    }

    private async Task EnvoyerRecuEnArrierePlanAsync(long emailId)
    {
        try
        {
            var contexte = SessionApp.Contexte ?? throw new InvalidOperationException("La session est fermée.");
            var configurations = new PostgresConfigurationSmtpRepository(
                SessionApp.Source,
                ProtecteurSecretAesGcm.DepuisBase64(SessionApp.CleEmailBase64),
                () => contexte);
            var service = new ServiceEnvoiEmails(
                new PostgresFileEmailRepository(SessionApp.Source, () => contexte),
                configurations,
                new ExpediteurMailKit(),
                new GenerateurQrCode(),
                generateurDocuments: new GenerateurDocumentEmail());
            var resultat = await service.EnvoyerImmediatementAsync(emailId);
            if (resultat is { Envoyes: > 0 })
                AfficherInfo("Reçu PDF envoyé au client. Le paiement et la transaction sont enregistrés.");
            else
                AfficherInfo("Paiement enregistré. Le reçu est déjà pris en charge ou reste dans la file; consultez le journal e-mails.");
        }
        catch (Exception ex)
        {
            AfficherInfo("Paiement enregistré, mais l’envoi immédiat du reçu a échoué. Le message reste dans le journal e-mails : " + ex.Message);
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