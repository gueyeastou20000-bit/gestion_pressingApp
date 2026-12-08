using System.Collections.ObjectModel;
using PressingManager.App.Common;
using PressingManager.App.Services;
using PressingManager.App.Views;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Commandes;

namespace PressingManager.App.ViewModels;

public sealed record Choix<T>(T Valeur, string Libelle);

/// <summary>
/// Articles non réclamés : repérer les commandes prêtes que personne ne vient chercher, envoyer le dernier
/// avertissement, puis, une fois le délai écoulé, décider (vente, don ou destruction). La base contrôle les délais.
/// </summary>
public class NonReclamesViewModel : PageViewModel
{
    private Choix<EtapeNonReclame?> _etape;
    private CommandeNonReclamee? _selection;
    private Choix<ModeAvertissement> _mode;
    private string _compteRendu = "";
    private Choix<DecisionNonReclame> _decision;
    private string _motif = "";
    private string _montantVente = "";
    private string _beneficiaire = "";
    private bool _enDetail;

    public NonReclamesViewModel()
    {
        Etapes = new[]
        {
            new Choix<EtapeNonReclame?>(null, "Toutes les étapes"),
            new Choix<EtapeNonReclame?>(EtapeNonReclame.AAvertir, "À avertir"),
            new Choix<EtapeNonReclame?>(EtapeNonReclame.EnDelai, "Averti, délai en cours"),
            new Choix<EtapeNonReclame?>(EtapeNonReclame.ADecider, "Décision à prendre"),
        };
        Modes = new[]
        {
            new Choix<ModeAvertissement>(ModeAvertissement.Telephone, "Appel téléphonique"),
            new Choix<ModeAvertissement>(ModeAvertissement.Sms, "SMS"),
            new Choix<ModeAvertissement>(ModeAvertissement.Email, "E-mail"),
            new Choix<ModeAvertissement>(ModeAvertissement.Courrier, "Courrier"),
            new Choix<ModeAvertissement>(ModeAvertissement.EnPersonne, "En personne"),
        };
        Decisions = new[]
        {
            new Choix<DecisionNonReclame>(DecisionNonReclame.Vente, "Vente"),
            new Choix<DecisionNonReclame>(DecisionNonReclame.Don, "Don"),
            new Choix<DecisionNonReclame>(DecisionNonReclame.Destruction, "Destruction"),
        };
        _etape = Etapes[0];
        _mode = Modes[0];
        _decision = Decisions[0];

        ActualiserCommand = new RelayCommand(ChargerAsync);
        RetourCommand = new RelayCommand(() => { Selection = null; EnDetail = false; Erreur = null; Info = null; });
        AvertirCommand = new RelayCommand(AvertirAsync, () => Selection is { Etape: EtapeNonReclame.AAvertir } && !Occupe);
        DeciderCommand = new RelayCommand(DeciderAsync,
            () => Selection is { Etape: EtapeNonReclame.ADecider } && PeutDecider && !Occupe);
    }

    public Choix<EtapeNonReclame?>[] Etapes { get; }
    public Choix<ModeAvertissement>[] Modes { get; }
    public Choix<DecisionNonReclame>[] Decisions { get; }
    public ObservableCollection<CommandeNonReclamee> Commandes { get; } = new();
    public ObservableCollection<DecisionEnregistree> DecisionsRecentes { get; } = new();

    public bool PeutDecider => SessionApp.A(Permissions.ArticleNonReclameDecider);
    public string Resume => Commandes.Count == 0 ? "Aucune commande non réclamée pour ce filtre." :
        $"{Commandes.Count} commande(s) : {Commandes.Count(c => c.Etape == EtapeNonReclame.AAvertir)} à avertir, " +
        $"{Commandes.Count(c => c.Etape == EtapeNonReclame.EnDelai)} en délai, " +
        $"{Commandes.Count(c => c.Etape == EtapeNonReclame.ADecider)} à décider.";

    public Choix<EtapeNonReclame?> Etape
    {
        get => _etape;
        set { if (SetProperty(ref _etape, value)) _ = ChargerAsync(); }
    }

    public CommandeNonReclamee? Selection
    {
        get => _selection;
        set
        {
            if (!SetProperty(ref _selection, value)) return;
            if (value is not null) EnDetail = true;
            foreach (var p in new[] { nameof(ASelection), nameof(EstAAvertir), nameof(EstEnDelai), nameof(EstADecider), nameof(EtapeTexte) })
                OnPropertyChanged(p);
        }
    }

    public bool ASelection => Selection is not null;

    /// <summary>Vrai : la commande choisie occupe la page ; faux : la liste.</summary>
    public bool EnDetail
    {
        get => _enDetail;
        private set { if (SetProperty(ref _enDetail, value)) OnPropertyChanged(nameof(EnListe)); }
    }
    public bool EnListe => !EnDetail;
    public bool EstAAvertir => Selection?.Etape == EtapeNonReclame.AAvertir;
    public bool EstEnDelai => Selection?.Etape == EtapeNonReclame.EnDelai;
    public bool EstADecider => Selection?.Etape == EtapeNonReclame.ADecider;

    public string EtapeTexte => Selection switch
    {
        null => "",
        { Etape: EtapeNonReclame.AAvertir } s =>
            $"Prête depuis {s.JoursDepuisRetrait} jours après la date de retrait. Envoyez le dernier avertissement." +
            (s.EmailPossible ? "" : " (Pas d'e-mail possible : téléphone, SMS ou courrier.)"),
        { Etape: EtapeNonReclame.EnDelai } s =>
            $"Averti le {DateCourte(s.AvertiLe)} ({s.ModeAvertissement}). Décision possible à partir du {s.DecisionPossibleLe:dd/MM/yyyy}.",
        { } s => $"Averti le {DateCourte(s.AvertiLe)}, délai écoulé : décidez du sort des articles." +
                 (s.SoldeRestant > 0 ? $" Solde impayé : {MoneyFormatter.Format(s.SoldeRestant, s.Devise)}." : "")
    };

    public Choix<ModeAvertissement> Mode { get => _mode; set => SetProperty(ref _mode, value); }
    public string CompteRendu { get => _compteRendu; set => SetProperty(ref _compteRendu, value); }

    public Choix<DecisionNonReclame> Decision
    {
        get => _decision;
        set { if (SetProperty(ref _decision, value)) { OnPropertyChanged(nameof(EstVente)); OnPropertyChanged(nameof(EstDon)); } }
    }
    public bool EstVente => Decision.Valeur == DecisionNonReclame.Vente;
    public bool EstDon => Decision.Valeur == DecisionNonReclame.Don;
    public string Motif { get => _motif; set => SetProperty(ref _motif, value); }
    public string MontantVente { get => _montantVente; set => SetProperty(ref _montantVente, value); }
    public string Beneficiaire { get => _beneficiaire; set => SetProperty(ref _beneficiaire, value); }

    public RelayCommand ActualiserCommand { get; }
    public RelayCommand RetourCommand { get; }
    public RelayCommand AvertirCommand { get; }
    public RelayCommand DeciderCommand { get; }

    public override async Task ChargerAsync()
    {
        var garde = Selection?.CommandeId;
        await ExecuterAsync(async () =>
        {
            var liste = await SessionApp.NonReclames.ListerAsync(Etape.Valeur);
            Commandes.Clear();
            foreach (var c in liste) Commandes.Add(c);
            Selection = Commandes.FirstOrDefault(c => c.CommandeId == garde);
            if (Selection is null) EnDetail = false;   // commande traitée : elle a quitté la liste

            DecisionsRecentes.Clear();
            var maintenant = DateTimeOffset.Now;
            try
            {
                foreach (var d in await SessionApp.NonReclames.DecisionsAsync(maintenant.AddDays(-90), maintenant.AddDays(1)))
                    DecisionsRecentes.Add(d);
            }
            catch (OperationRefuseeException e) when (e.EstDroitManquant)
            {
                // Le journal des décisions est réservé à certains rôles : la liste reste vide.
            }
        });
        OnPropertyChanged(nameof(Resume));
    }

    private async Task AvertirAsync()
    {
        if (Selection is not { } s) return;
        if (await ExecuterAsync(() => SessionApp.NonReclames.AvertirAsync(s.CommandeId, Mode.Valeur,
                string.IsNullOrWhiteSpace(CompteRendu) ? null : CompteRendu.Trim())))
        {
            CompteRendu = "";
            await ChargerAsync();
            AfficherInfo($"Dernier avertissement enregistré pour {s.Numero} ({s.Client}).");
        }
    }

    private async Task DeciderAsync()
    {
        if (Selection is not { } s) return;
        if (string.IsNullOrWhiteSpace(Motif)) { AfficherErreur("Le motif de la décision est obligatoire."); return; }
        decimal? montant = null;
        if (EstVente)
        {
            montant = LireNombre(MontantVente);
            if (montant is null or < 0) { AfficherErreur("Indiquez le montant de la vente."); return; }
        }
        if (!SaisieDialog.Confirmer("Décision définitive",
                $"{Decision.Libelle} des articles de la commande {s.Numero} ({s.Client}).\n\nCette décision ne pourra pas être annulée. Continuer ?"))
            return;

        if (await ExecuterAsync(() => SessionApp.NonReclames.DeciderAsync(s.CommandeId, Decision.Valeur, Motif.Trim(), montant,
                EstDon && !string.IsNullOrWhiteSpace(Beneficiaire) ? Beneficiaire.Trim() : null)))
        {
            Motif = ""; MontantVente = ""; Beneficiaire = "";
            await ChargerAsync();
            AfficherInfo($"Décision enregistrée pour {s.Numero} : {Decision.Libelle.ToLowerInvariant()}.");
        }
    }
}
