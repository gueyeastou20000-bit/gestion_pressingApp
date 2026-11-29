using System.Collections.ObjectModel;
using PressingManager.App.Common;
using PressingManager.App.Services;
using PressingManager.App.Views;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Catalogue;
using PressingManager.Infrastructure.Clients;
using PressingManager.Infrastructure.Commandes;

namespace PressingManager.App.ViewModels;

/// <summary>Un supplément proposé, à cocher pour la ligne en cours de saisie.</summary>
public class SupplementACocher : ViewModelBase
{
    private bool _coche;
    public SupplementACocher(Supplement supplement) => Supplement = supplement;
    public Supplement Supplement { get; }
    public string Libelle => Supplement.Libelle;
    public bool Coche { get => _coche; set => SetProperty(ref _coche, value); }
}

/// <summary>Ligne ajoutée à la commande en préparation (montant estimé, le montant final vient de la base).</summary>
public sealed record LigneEnPreparation(PrestationProposee Prestation, decimal Quantite, string? Instructions,
    IReadOnlyList<Supplement> Supplements, decimal MontantEstime)
{
    public string Libelle => Prestation.Libelle;
    public string QuantiteTexte => Prestation.Unite switch { "M2" => $"{Quantite:0.##} m²", "KG" => $"{Quantite:0.##} kg", _ => $"{Quantite:0}" };
    public string SupplementsTexte => string.Join(", ", Supplements.Select(s => s.Nom));
}

/// <summary>
/// Nouvelle commande (CDC §4.6, EF-50 à EF-52). Le poste choisit articles, prestations, quantités et suppléments,
/// affiche une estimation ; la base calcule le vrai montant, numérote et propose la date de retrait.
/// </summary>
public class NouvelleCommandeViewModel : PageViewModel
{
    private readonly MainViewModel _main;
    private readonly long? _clientInitial;
    private CancellationTokenSource? _rechercheEnCours;
    private List<PrestationProposee> _grille = new();

    private string _rechercheClient = "";
    private ClientTrouve? _clientChoisi;
    private string? _articleChoisi;
    private PrestationProposee? _prestationChoisie;
    private string _quantite = "1";
    private string _instructions = "";
    private DateTime? _dateRetrait;
    private bool _livraison;
    private string _observations = "";
    private long? _derniereCommande;

    public NouvelleCommandeViewModel(MainViewModel main, long? clientId)
    {
        _main = main;
        _clientInitial = clientId;
        AjouterLigneCommand = new RelayCommand(AjouterLigne, () => PrestationChoisie is not null);
        RetirerLigneCommand = new RelayCommand<LigneEnPreparation>(l => { Lignes.Remove(l); MajTotal(); return Task.CompletedTask; });
        EnregistrerCommand = new RelayCommand(EnregistrerAsync, () => !Occupe && ClientChoisi is not null && Lignes.Count > 0);
        VoirCommandeCommand = new RelayCommand(() => { if (_derniereCommande is { } id) _main.OuvrirCommande(id); }, () => _derniereCommande is not null);
        ChangerClientCommand = new RelayCommand(() => { ClientChoisi = null; RechercheClient = ""; });
        NouveauClientCommand = new RelayCommand(NouveauClientAsync, () => SessionApp.A(Permissions.ClientCreer));
    }

    public string Agence => SessionApp.AgenceLibelle;

    public override async Task ChargerAsync()
    {
        await ExecuterAsync(async () =>
        {
            _grille = await SessionApp.Catalogue.GrilleAsync();
            Articles.Clear();
            foreach (var a in _grille.Select(g => g.Article).Distinct()) Articles.Add(a);
            Supplements.Clear();
            foreach (var s in await SessionApp.Catalogue.SupplementsAsync()) Supplements.Add(new SupplementACocher(s));
            if (_grille.Count == 0)
                AfficherErreur("Aucun prix n'est défini pour cette agence : renseignez d'abord les prix dans « Catalogue et prix ».");

            if (_clientInitial is { } id && await SessionApp.Clients.ObtenirAsync(id) is { } fiche)
            {
                ClientChoisi = new ClientTrouve(fiche.Id, fiche.Numero, fiche.Nom, fiche.Prenom, fiche.Telephone, fiche.Email,
                    fiche.ConsentementEmail, 0, null, 0, fiche.EstRegulier);
            }
        });
    }

    // ------------------------------------------------------------------ Client
    public string RechercheClient
    {
        get => _rechercheClient;
        set { if (SetProperty(ref _rechercheClient, value)) _ = RechercherClientsAsync(); }
    }
    public ObservableCollection<ClientTrouve> ClientsTrouves { get; } = new();

    public ClientTrouve? ClientChoisi
    {
        get => _clientChoisi;
        set { if (SetProperty(ref _clientChoisi, value)) { OnPropertyChanged(nameof(ClientEstChoisi)); OnPropertyChanged(nameof(ClientNonChoisi)); } }
    }
    public bool ClientEstChoisi => ClientChoisi is not null;
    public bool ClientNonChoisi => ClientChoisi is null;

    private async Task RechercherClientsAsync()
    {
        _rechercheEnCours?.Cancel();
        var jeton = (_rechercheEnCours = new CancellationTokenSource()).Token;
        try
        {
            await Task.Delay(300, jeton);
            var texte = RechercheClient.Trim();
            var liste = texte.Length < 3 ? new List<ClientTrouve>() : await SessionApp.Clients.RechercherAsync(texte, 10, jeton);
            if (jeton.IsCancellationRequested) return;
            ClientsTrouves.Clear();
            foreach (var c in liste) ClientsTrouves.Add(c);
        }
        catch (OperationCanceledException) { }
        catch (OperationRefuseeException e) { AfficherErreur(e.Message); }
    }

    // ------------------------------------------------------------------ Saisie d'une ligne
    public ObservableCollection<string> Articles { get; } = new();
    public ObservableCollection<PrestationProposee> PrestationsDisponibles { get; } = new();
    public ObservableCollection<SupplementACocher> Supplements { get; } = new();

    public string? ArticleChoisi
    {
        get => _articleChoisi;
        set
        {
            if (!SetProperty(ref _articleChoisi, value)) return;
            PrestationsDisponibles.Clear();
            foreach (var p in _grille.Where(g => g.Article == value)) PrestationsDisponibles.Add(p);
            PrestationChoisie = PrestationsDisponibles.FirstOrDefault();
        }
    }

    public PrestationProposee? PrestationChoisie
    {
        get => _prestationChoisie;
        set { if (SetProperty(ref _prestationChoisie, value)) OnPropertyChanged(nameof(PrixUnitaireTexte)); }
    }

    public string PrixUnitaireTexte => PrestationChoisie is null ? "" :
        $"{MoneyFormatter.Format(PrestationChoisie.Prix, PrestationChoisie.Devise)} " +
        (PrestationChoisie.Unite switch { "M2" => "le m²", "KG" => "le kg", _ => "la pièce" }) +
        (PrestationChoisie.Niveau == "AGENCE" ? " (prix de l'agence)" : "");

    public string Quantite { get => _quantite; set => SetProperty(ref _quantite, value); }
    public string Instructions { get => _instructions; set => SetProperty(ref _instructions, value); }

    public ObservableCollection<LigneEnPreparation> Lignes { get; } = new();
    public string TotalEstime => Lignes.Count == 0 ? "" :
        $"Estimation : {MoneyFormatter.Format(Lignes.Sum(l => l.MontantEstime), Lignes[0].Prestation.Devise)} (le montant exact est calculé à l'enregistrement)";

    public DateTime? DateRetrait { get => _dateRetrait; set => SetProperty(ref _dateRetrait, value); }
    public bool Livraison { get => _livraison; set => SetProperty(ref _livraison, value); }
    public string Observations { get => _observations; set => SetProperty(ref _observations, value); }

    public RelayCommand AjouterLigneCommand { get; }
    public RelayCommand<LigneEnPreparation> RetirerLigneCommand { get; }
    public RelayCommand EnregistrerCommand { get; }
    public RelayCommand VoirCommandeCommand { get; }
    public RelayCommand ChangerClientCommand { get; }
    public RelayCommand NouveauClientCommand { get; }

    /// <summary>Client pas encore enregistré : fenêtre « Ajouter un client », puis il est choisi pour la commande.</summary>
    private async Task NouveauClientAsync()
    {
        if (ClientFicheWindow.Ouvrir() is not { } id) return;
        await ExecuterAsync(async () =>
        {
            if (await SessionApp.Clients.ObtenirAsync(id) is { } fiche)
                ClientChoisi = new ClientTrouve(fiche.Id, fiche.Numero, fiche.Nom, fiche.Prenom, fiche.Telephone, fiche.Email,
                    fiche.ConsentementEmail, 0, null, 0, fiche.EstRegulier);
        });
    }

    private void AjouterLigne()
    {
        if (PrestationChoisie is not { } p) return;
        var q = LireNombre(Quantite);
        if (q is null || q <= 0) { AfficherErreur("Quantité invalide."); return; }
        if (p.Unite == "PIECE" && q != decimal.Truncate(q.Value)) { AfficherErreur($"« {p.Article} » se compte à la pièce : nombre entier."); return; }

        var choisis = Supplements.Where(s => s.Coche).Select(s => s.Supplement).ToList();
        var montant = q.Value * p.Prix + choisis.Sum(s => s.Type == "FIXE" ? s.Valeur * q.Value : q.Value * p.Prix * s.Valeur / 100);
        Lignes.Add(new LigneEnPreparation(p, q.Value, string.IsNullOrWhiteSpace(Instructions) ? null : Instructions.Trim(), choisis, montant));

        Quantite = "1";
        Instructions = "";
        foreach (var s in Supplements) s.Coche = false;
        Erreur = null;
        MajTotal();
    }

    private void MajTotal() => OnPropertyChanged(nameof(TotalEstime));

    private async Task EnregistrerAsync()
    {
        if (ClientChoisi is null || Lignes.Count == 0) return;
        var lignes = Lignes.Select(l => new LigneSaisie(l.Prestation.ArticleId, l.Prestation.PrestationId, l.Quantite, l.Instructions,
            l.Supplements.Count == 0 ? null : l.Supplements.Select(s => s.Id).ToList())).ToList();
        DateTimeOffset? retrait = DateRetrait is { } d ? new DateTimeOffset(d.Date.AddHours(17)) : null;

        CommandeDetail? detail = null;
        var ok = await ExecuterAsync(async () =>
        {
            var id = await SessionApp.Commandes.CreerAsync(ClientChoisi.Id, lignes, retrait, Livraison,
                string.IsNullOrWhiteSpace(Observations) ? null : Observations.Trim());
            detail = await SessionApp.Commandes.ObtenirAsync(id);
        });
        if (!ok || detail is null) return;

        _derniereCommande = detail.Id;
        AfficherInfo($"Commande {detail.Numero} enregistrée : {MoneyFormatter.Format(detail.MontantTotal, detail.Devise)}, " +
                     $"retrait prévu le {DateCourte(detail.DateRetraitPrevue)}.");
        Lignes.Clear();
        Observations = "";
        DateRetrait = null;
        Livraison = false;
        MajTotal();
    }
}
